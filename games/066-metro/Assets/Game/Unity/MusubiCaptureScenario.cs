#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 066</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 路線は全て台本が人と同じドラッグ（駅の画面の点を押して、動かして、離す）で引く。計画は操縦役の「はじめから 3 本」（<see cref="Dispatcher.PlanFor"/>）を、
    /// まず赤線だけ引いて 1 日走らせ（届かない乗客が薄く残る）、その後に青線と黄線を足す。混雑の円弧・一時停止・結果を撮る。
    /// </summary>
    public sealed class MusubiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 200_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<MusubiGame>();
            if (game == null) { throw new InvalidOperationException("MusubiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var plan = Dispatcher.PlanFor(flow.Rules, DispatchStrategy.Network);
            capture.Record("pilot", "路線は全て台本が駅から駅へのドラッグで引く（操縦役の「はじめから 3 本」の計画。赤線を 1 日走らせてから青線と黄線を足す）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (day={r.Day + 1}, ticks={r.Ticks}, delivered={r.Delivered}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            // 人と同じ経路のドラッグ：駅の画面の点を押して、動かして、離す
            void Drag(int from, int to, bool release = true)
            {
                game.PressAt(game.ScreenOfStation(from), double.NaN);
                flow.FlushIntents();
                game.MoveTo(game.ScreenOfStation(to));
                if (!release) { return; }
                var executed = flow.Executed;
                game.ReleaseAt(game.ScreenOfStation(to), double.NaN);
                flow.FlushIntents();
                if (flow.Executed != executed + 1 || !flow.LastOutcome.Accepted)
                {
                    throw new InvalidOperationException($"ドラッグ {from} → {to} が編集になりません（{flow.LastOutcome}）");
                }
            }

            void Build(LinePlan line)
            {
                Key((InputKey)((int)InputKey.Line1 + line.Slot));
                for (var i = 1; i < line.Stops.Count; i++) { Drag(line.Stops[i - 1], line.Stops[i]); }
            }

            void Run(Func<bool> done, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、{flow.Run?.Day + 1} 日目）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // タイトルへ戻ると選択は「はじめる」
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing) { throw new InvalidOperationException("はじめられません"); }
            var run = flow.Run!;

            // 乗客が現れてから、赤線の最初の区間を引く途中（プレビュー）
            Run(() => run.Counters.Spawned >= 4, "乗客が 4 人");
            var red = plan[0];
            Key(InputKey.Line1);
            Drag(red.Stops[0], red.Stops[1], release: false);
            await Shoot("03_drag_preview", "駅から駅へ引く途中（離すと赤線ができる）");
            game.ReleaseAt(game.ScreenOfStation(red.Stops[1]), double.NaN);
            flow.FlushIntents();
            if (!flow.LastOutcome.Accepted) { throw new InvalidOperationException($"赤線を引けません（{flow.LastOutcome}）"); }
            for (var i = 2; i < red.Stops.Count; i++) { Drag(red.Stops[i - 1], red.Stops[i]); }

            // 赤線だけで 1 日：赤線にない駅の乗客と、赤線の形へ届かない乗客は薄く待つ
            var built = run.Ticks;
            Run(() => run.Ticks >= built + run.Rules.TicksPerDay, "赤線で 1 日");
            await Shoot("04_red_only", "赤線だけ（列車が往復して運ぶ。今の路線で届かない乗客は薄い）");

            // 青線と黄線を足すと、薄かった乗客も乗り換えて届く
            for (var k = 1; k < plan.Count; k++) { Build(plan[k]); }
            Run(() => run.Day >= 5, "6 日目");
            await Shoot("05_network", "3 本の路線（乗り換えで全ての形へ届く）");

            // 発生が速くなり、駅に乗客があふれ始める
            Run(() => AnyCrowd(run) * 2 >= run.Rules.CrowdLimit, "混雑");
            await Shoot("06_crowd", "混雑の円弧（駅で閾値を超えて待つ間に伸び、1 周であふれる）");
            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("07_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            await Shoot("08_result", "結果（あふれた駅・運んだ人数・日数・星）");
        }

        private static int AnyCrowd(MetroRun run)
        {
            var max = 0;
            for (var s = 0; s < run.Rules.StationCount; s++) { max = Math.Max(max, run.Crowd(s)); }
            return max;
        }
    }
}
