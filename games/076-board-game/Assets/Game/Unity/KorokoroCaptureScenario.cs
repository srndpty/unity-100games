#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 076</c> の撮影台本。試合のシードは <see cref="MatchSeed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// タイトル・遊び方・手番の順は台本がキーの意図を送り、人の席は操縦役（<see cref="Pilot"/>）が同じキーの意図で振る（最初の番だけ台本が小さいサイコロを選んで見せる）。
    /// 場面は「条件が成り立った最初の Tick」で撮る。1 Tick に当たる出来事は 1 つなので、別の場面が同じ画像にならない（075）。
    /// </summary>
    public sealed class KorokoroCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MatchSeed = 7601;
        public const int MaxTicks = 20000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<KorokoroGame>();
            if (game == null) { throw new InvalidOperationException("KorokoroGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(MatchSeed);
            var flow = game.Flow;
            capture.Record("matchSeed", MatchSeed.ToString(CultureInfo.InvariantCulture));
            capture.Record("pilot", "人の席は操縦役が期待値で種類を選んで振る（最初の番だけ台本が小さいサイコロを選んでから）。CPU は Flow の CPU");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var match = flow.Match;
                var state = match == null ? "" : $" (seed={flow.Seed}, round={match.Round}, hash={match.Hash()})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k, int value = 0)
            {
                flow.Enqueue(Intent.Press(k, value, flow.InputVersion, double.NaN));
                flow.Advance(double.NaN);
                game.Render();
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方（8 種のマスの効果は設定の数から）");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing || flow.Phase != PlayPhase.OrderReveal) { throw new InvalidOperationException("試合が始まりません"); }
            await Shoot("03_order", "手番の順の発表（シードから並べ替え）");

            var pilot = new Pilot(flow);
            var shots = new HashSet<string>();
            var landings = new int[(int)SquareKind.Rest + 1];
            var resting = new bool[PartyConfig.Players];
            var humanSteps = 0;

            // 条件を確かめ、成り立った場面を 1 回だけ撮る
            async Awaitable Check()
            {
                var events = game.LastEvents;
                var view = flow.View;
                if (!shots.Contains("04") && flow.CanRoll)
                {
                    shots.Add("04");
                    Key(InputKey.Die, (int)DieKind.Small);
                    if (flow.SelectedDie != DieKind.Small) { throw new InvalidOperationException("小さいサイコロを選べません"); }
                    await Shoot("04_choose", "あなたの番：→ で小さいサイコロ（1〜3）を選んだところ");
                }

                if ((events & FlowEvents.Rolled) != 0 && view.Mover == PartyFlow.HumanSeat)
                {
                    humanSteps = 0;
                    if (shots.Add("05")) { await Shoot("05_rolled", $"あなたが振った（{Texts.DieName(view.Die)} で {view.Face}）"); }
                }

                if ((events & FlowEvents.Stepped) != 0 && view.Mover == PartyFlow.HumanSeat && ++humanSteps == 2 && shots.Add("06"))
                {
                    await Shoot("06_moving", "駒が 1 マスずつ進む（通ったマスでは何も起きない）");
                }

                for (var k = 0; k < landings.Length; k++)
                {
                    var now = flow.LandingsOn((SquareKind)k);
                    if (now == landings[k]) { continue; }
                    landings[k] = now;
                    switch ((SquareKind)k)
                    {
                        case SquareKind.Swap when shots.Add("07"):
                            await Shoot("07_swap", "入れ替えのマスに止まった");
                            break;
                        case SquareKind.Forward or SquareKind.Back when shots.Add("08"):
                            await Shoot("08_move", $"{Texts.SquareName((SquareKind)k)}のマスに止まった（移った先では何も起きない）");
                            break;
                        case SquareKind.Donate when shots.Add("09"):
                            await Shoot("09_donate", "寄付のマスに止まった（他の全員に払う）");
                            break;
                    }
                }

                for (var s = 0; s < resting.Length; s++)
                {
                    var was = resting[s];
                    resting[s] = view.RestingOf(s);
                    if (was && !resting[s] && (events & FlowEvents.Rest) != 0 && shots.Add("10"))
                    {
                        await Shoot("10_rested", $"{Texts.SeatName(s)} の番は休み（振らずに次の人へ）");
                    }
                }

                if ((events & FlowEvents.Lap) != 0 && shots.Add("11")) { await Shoot("11_lap", "スタートを通過（周回の報酬）"); }
            }

            var ticks = 0;
            while (flow.Screen == FlowScreen.Playing && ticks < MaxTicks)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                game.Render();
                await Check();
                flow.StepTick();
                ticks++;
                game.Render();
                await Check();
            }

            pilot.Finish();
            if (!pilot.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", pilot.Failures)); }
            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException($"結果に着きません（{ticks} Tick）"); }
            foreach (var id in new[] { "04", "05", "06", "07", "08", "09", "10", "11" })
            {
                if (!shots.Contains(id)) { throw new InvalidOperationException($"場面 {id} がこの試合にありません（シード {MatchSeed}）"); }
            }

            await Shoot("12_result", "結果（コインと周回で順位、同じなら同順位）");
        }
    }
}
