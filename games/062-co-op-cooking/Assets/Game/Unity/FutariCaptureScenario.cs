#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 062</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、2 人とも操縦役（<see cref="ChefBot"/>）が
    /// 実際のプレイと同じキーの押下・解放（<see cref="KeyPilot"/>）で動かす。実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// タイトル・遊び方・よーい・切る・焼く・盛る・焼き上がりの警告・提供・一時停止・そこまで・結果を撮る。
    /// </summary>
    public sealed class FutariCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 30_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<FutariGame>();
            if (game == null) { throw new InvalidOperationException("FutariGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var brigade = new Brigade();
            var bots = new[] { new ChefBot(0, brigade), new ChefBot(1, brigade) };
            var pilots = new[] { new KeyPilot(0), new KeyPilot(1) };
            capture.Record("pilot", "2 人とも操縦役（注文を受け持ち、キーの押下・解放で動かす）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var s = flow.Shift;
                var state = s == null ? "" : $" (tick={s.Tick}, score={s.Score}, hash=0x{s.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Press(int player, InputButton b)
            {
                flow.Press(player, b);
                flow.Release(player, b);
                flow.StepTicks(1);
            }

            void Drive()
            {
                var s = flow.Shift!;
                if (flow.Screen == FlowScreen.Kitchen)
                {
                    for (var p = 0; p < 2; p++)
                    {
                        foreach (var it in pilots[p].Diff(bots[p].Next(s))) { flow.Enqueue(it); }
                    }
                }

                flow.StepTicks(1);
            }

            void Run(Func<bool> done, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    Drive();
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {flow.Shift?.Tick}）");
            }

            bool Any(Func<Station, bool> test)
            {
                foreach (var st in flow.Shift!.Stations)
                {
                    if (test(st)) { return true; }
                }

                return false;
            }

            await Shoot("01_title", "タイトル");
            Press(0, InputButton.Down);
            Press(0, InputButton.Down);
            Press(0, InputButton.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Press(0, InputButton.Confirm); // タイトルへ（選択は先頭）
            Press(0, InputButton.Confirm); // ふたりで遊ぶ
            if (flow.Screen != FlowScreen.Ready) { throw new InvalidOperationException("よーいになりません"); }
            flow.StepTicks(20);
            await Shoot("03_ready", "よーい（キッチンと最初の注文）");
            Run(() => flow.Screen == FlowScreen.Kitchen, "営業の始め");

            var s = flow.Shift!;
            Run(() => Any(st => st.Kind == StationKind.Board && st.Worker >= 0 && s.ProgressPermille(st.Item) >= 500), "切っている");
            await Shoot("04_chop", "まな板で切る（ゲージ）");

            Run(() => Any(st => st.Kind == StationKind.Stove && st.Item.IsFood && s.Book.Next(st.Item.Node)?.To is int to && !s.Book.IsWaste(to) && s.ProgressPermille(st.Item) >= 400), "焼いている");
            await Shoot("05_grill", "コンロで焼く（ゲージ）");

            Run(() => Any(st => st.Kind == StationKind.Counter && st.Item.IsPlate && st.Item.Plate.Count >= 2), "盛り付け");
            await Shoot("06_plating", "作業台の皿に盛る");

            Run(() => Any(st => st.Kind == StationKind.Stove && st.Item.IsFood && s.Book.Next(st.Item.Node)?.To is int to && s.Book.IsWaste(to)), "焼き上がり");
            await Shoot("07_cooked", "焼き上がり（置いたままだと焦げる警告）");

            var served = -1;
            Run(() =>
            {
                foreach (var e in s.Events)
                {
                    if (e.Kind == ShiftEventKind.Served && s.History.Count > 2) { served = e.Order; }
                }

                return served >= 0;
            }, "提供");
            await Shoot("08_served", $"提供（注文 {served + 1}）");

            foreach (var p in pilots) { p.Forget(); }
            Press(0, InputButton.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止");
            Press(0, InputButton.Cancel);
            if (flow.Screen != FlowScreen.Kitchen) { throw new InvalidOperationException("再開しません"); }

            Run(() => flow.Screen == FlowScreen.Finish, "そこまで");
            await Shoot("10_finish", "そこまで（時間切れ）");

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            await Shoot("11_result", "結果（得点・星・注文履歴）");
        }
    }
}
