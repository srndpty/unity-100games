#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 074</c> の撮影台本。盤のシードは <see cref="RoundSeed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 組みかけの案（積みすぎ）は台本が HUD の札の画面の点をクリックして作り、出発する案は操縦役（<see cref="Dispatcher"/>）が初期ルートと同じ案を
    /// 人と同じクリックの意図で組む（この盤では敗北）。再生の途中・結果（あなたの案と最適値の地図）を撮り、同じ注文で最適化後の案を組み直した結果も撮る。
    /// </summary>
    public sealed class HakobiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxSteps = 10_000;

        /// <summary>
        /// 撮影の盤。初期ルートが最適値の +30% を超えて敗北し、最適化が 4 段で縮み（735 km）、最適化後と最適値（670 km）も違い、通行止めが 2 区間ある
        /// （測定 <c>RoutingProbe.CaptureCandidates</c> で選んだ。既定の規則を変えたら選び直す）。
        /// </summary>
        public const int RoundSeed = 45;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HakobiGame>();
            if (game == null) { throw new InvalidOperationException("HakobiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(RoundSeed);
            var flow = game.Flow;
            capture.Record("roundSeed", RoundSeed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            capture.Record("pilot", "積みすぎの案は台本が HUD の札をクリックして作り、出発する案は操縦役が初期ルート（最安挿入）と同じ案、組み直しでは最適化後と同じ案をクリックの意図で組む");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var state = flow.Round == null ? "" : $" (seed={flow.Seed}, total={(flow.Evaluation == null ? 0 : flow.Evaluation.TotalDistance)}, tick={flow.Playback?.Tick ?? 0})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k, int value = 0)
            {
                flow.Enqueue(Intent.KeyPress(k, value));
                flow.FlushIntents();
                game.Render();
            }

            // 人と同じ経路：HUD のボタンの画面の点をクリックする
            void Click(PickTarget target, int value, bool command = true)
            {
                var at = game.ScreenOfButton(target, value) ?? throw new InvalidOperationException($"ボタン {target} {value} が見えません");
                var executed = flow.Executed;
                game.ClickAt(at, double.NaN);
                flow.FlushIntents();
                game.Render();
                if (command && flow.Executed != executed + 1) { throw new InvalidOperationException($"ボタン {target} {value} が命令になりません"); }
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Planning) { throw new InvalidOperationException("はじめられません"); }
            var round = flow.Round!;
            await Shoot("03_planning", "計画の始め（注文・トラック・通行止め）");

            // トラック1 に、倉庫A の注文を容量を超えるまで積む
            Click(PickTarget.Vehicle, 0);
            var load = 0;
            var capacity = round.Vehicles[0].Capacity;
            for (var o = 0; o < round.Orders.Count && load <= capacity; o++)
            {
                if (round.Orders[o].Depot != round.Vehicles[0].Home) { continue; }
                Click(PickTarget.Order, o);
                load += round.Orders[o].Amount;
            }

            if (load <= capacity) { throw new InvalidOperationException("積みすぎの場面を作れません"); }
            await Shoot("04_overload", "組みかけ（積みすぎで出発できない理由が出る）");
            Key(InputKey.Back);
            await Shoot("05_pause", "一時停止");
            Key(InputKey.Back);
            while (flow.CanUndo) { Key(InputKey.Undo); }

            // 操縦役が初期ルートをクリックの意図で組む（出発の直前で止めて撮る）
            var pilot = new Dispatcher(flow, ShownPlan.Initial);
            BuildUntil(flow, pilot, () => flow.Evaluation!.IsComplete, "初期ルートを組めません");
            game.Render();
            await Shoot("06_ready", "出発できる案（初期ルートと同じ）");
            Depart(flow, pilot);
            flow.AdvanceTicks(flow.Playback!.EndTick / 2);
            await Shoot("07_playback", "配送中（荷物を積んで走る）");
            Key(InputKey.Skip);
            Key(InputKey.Skip);
            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果になりません"); }
            await Shoot("08_result", "結果（あなたの案と、初期ルート・最適化後・最適値の比較）");
            Click(PickTarget.View, (int)ShownPlan.Exact, command: false);
            if (flow.Shown != ShownPlan.Exact) { throw new InvalidOperationException("地図を最適値に切り替えられません"); }
            await Shoot("09_result_exact", "結果（地図を最適値の案に切り替え）");

            // 同じ注文で、最適化後の案を組み直す
            while (flow.Screen == FlowScreen.Result && flow.MenuCursor != RoutingFlow.ResultRetry) { Key(InputKey.Up); }
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Planning || flow.Round!.Seed != RoundSeed) { throw new InvalidOperationException("同じ注文で組み直せません"); }
            var second = new Dispatcher(flow, ShownPlan.Optimized);
            Depart(flow, second);
            Key(InputKey.Skip);
            Key(InputKey.Skip);
            if (flow.Screen != FlowScreen.Result || flow.GradeOf(ShownPlan.Human).Lost) { throw new InvalidOperationException("最適化後の案で星が付きません"); }
            await Shoot("10_result_optimized", "同じ注文で最適化後の案を組み直した結果（星が付く）");
        }

        private static void BuildUntil(RoutingFlow flow, Dispatcher pilot, Func<bool> done, string failure)
        {
            for (var i = 0; i < MaxSteps && !done(); i++)
            {
                pilot.Step();
                flow.FlushIntents();
            }

            if (!done()) { throw new InvalidOperationException(failure); }
        }

        /// <summary>操縦役に出発まで組ませ、送った意図を全て照合する。</summary>
        private static void Depart(RoutingFlow flow, Dispatcher pilot)
        {
            BuildUntil(flow, pilot, () => flow.Screen != FlowScreen.Planning, "出発できません");
            if (flow.Screen != FlowScreen.Playback) { throw new InvalidOperationException("出発できません"); }
            pilot.Finish();
            if (!pilot.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", pilot.Failures)); }
        }
    }
}
