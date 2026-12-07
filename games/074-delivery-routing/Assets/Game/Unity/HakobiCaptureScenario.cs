#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 074</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 組みかけの案（積みすぎ）は台本が HUD の札の画面の点をクリックして作り、出発する案は操縦役（<see cref="Dispatcher"/>）が初期ルートと同じ案を
    /// 人と同じクリックの意図で組む。再生の途中・結果（あなたの案と最適値の地図）を撮る。
    /// </summary>
    public sealed class HakobiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxSteps = 10_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HakobiGame>();
            if (game == null) { throw new InvalidOperationException("HakobiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            capture.Record("pilot", "積みすぎの案は台本が HUD の札をクリックして作り、出発する案は操縦役が初期ルート（最安挿入）と同じ案をクリックの意図で組む");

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
            for (var i = 0; i < MaxSteps && !flow.Evaluation!.IsComplete; i++)
            {
                pilot.Step();
                flow.FlushIntents();
            }

            if (!flow.Evaluation!.IsComplete) { throw new InvalidOperationException("初期ルートを組めません"); }
            game.Render();
            await Shoot("06_ready", "出発できる案（初期ルートと同じ）");
            for (var i = 0; i < MaxSteps && flow.Screen == FlowScreen.Planning; i++)
            {
                pilot.Step();
                flow.FlushIntents();
            }

            if (flow.Screen != FlowScreen.Playback) { throw new InvalidOperationException("出発できません"); }
            pilot.Finish();
            if (!pilot.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", pilot.Failures)); }
            flow.AdvanceTicks(flow.Playback!.EndTick / 2);
            await Shoot("07_playback", "配送中（荷物を積んで走る）");
            Key(InputKey.Skip);
            Key(InputKey.Skip);
            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果になりません"); }
            await Shoot("08_result", "結果（あなたの案と、初期ルート・最適化後・最適値の比較）");
            Click(PickTarget.View, (int)ShownPlan.Exact, command: false);
            if (flow.Shown != ShownPlan.Exact) { throw new InvalidOperationException("地図を最適値に切り替えられません"); }
            await Shoot("09_result_exact", "結果（地図を最適値の案に切り替え）");
        }
    }
}
