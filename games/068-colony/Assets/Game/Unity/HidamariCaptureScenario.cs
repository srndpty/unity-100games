#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 068</c> の撮影台本。試合は撮影のシードで作り、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 指示は全て台本が人と同じ入力（道具のキー・マスの画面の点を押して、動かして、離す・優先度表のボタンを押す）で出す。
    /// 素直な計画（<see cref="Plans.Plan.Straight"/>）を止めたまま出してから動かし、働く様子・夜とたいまつ・優先度の変更・飢えによる中断・結果を撮る。
    /// </summary>
    public sealed class HidamariCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HidamariGame>();
            if (game == null) { throw new InvalidOperationException("HidamariGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            var map = flow.Rules.Map;
            var orders = Plans.Orders(map, Plans.Plan.Straight);
            capture.Record("pilot", "指示は全て台本が人と同じキー・ドラッグ・クリックで出す（素直な計画を止めたまま出してから動かす）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (tick={r.Tick}, day={r.Day}, alive={r.AliveCount}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            // 人と同じ経路：道具をキーで合わせ、始めのマスの画面の点を押して、終わりのマスへ動かす（離すのは呼ぶ側）
            void Press(ColonyCommand c)
            {
                var tool = c.Kind == CommandKind.Chop ? ToolKind.Chop : (ToolKind)c.Structure;
                if (flow.Tool != tool) { Key(Overseer.ToolKey(tool)); }
                game.PressAt(game.ScreenOfCell(c.A), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                game.MoveTo(game.ScreenOfCell(c.B));
            }

            void Release(ColonyCommand c)
            {
                var executed = flow.Executed;
                game.ReleaseAt(game.ScreenOfCell(c.B), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                if (flow.Executed != executed + 1 || !flow.LastOutcome.Accepted || flow.Log[flow.Log.Count - 1].Command != c)
                {
                    throw new InvalidOperationException($"{c} が受理されません（{flow.LastOutcome}）");
                }
            }

            void Click(PickTarget target, int value)
            {
                var bounds = game.Hud!.ButtonBounds(target, value);
                if (bounds.width <= 0f || game.ScreenOfPanel(bounds.center) is not { } screen) { throw new InvalidOperationException($"{target} {value} のボタンが見えません"); }
                game.PressAt(screen, PointerButton.Left, double.NaN);
                flow.FlushIntents();
            }

            // 時計の刻みで進める（案内が消えるのも遊ぶときと同じ）。1 倍は 2 刻みに 1 Tick
            void Run(Func<bool> done, string what)
            {
                var limit = (flow.Rules.TotalTicks * FlowSettings.StepsPerTick) + 10;
                for (var i = 0; i < limit; i++)
                {
                    if (done()) { return; }
                    flow.Step(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {flow.Run?.Tick}）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // タイトルへ戻ると選択は「はじめる」。試合は止まった状態で始まる
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing || flow.Speed != GameSpeed.Stopped) { throw new InvalidOperationException("止まった状態ではじまりません"); }
            var run = flow.Run!;
            game.MoveTo(game.ScreenOfCell(map.CellOf(9, 12)));
            await Shoot("03_start", "はじめ（止まった状態。住民 3 人・木材と食事の山・肥沃な土・森・岩・水）");

            // 畑を引く途中（プレビュー）
            var field = orders[0].Command;
            if (field.Structure != StructureKind.Field) { throw new InvalidOperationException("計画の最初が畑ではありません"); }
            Press(field);
            await Shoot("04_drag_field", "畑を肥沃な土の上にドラッグする途中（離すと緑の範囲が畑になる）");
            Release(field);
            for (var i = 1; i < orders.Count; i++)
            {
                Press(orders[i].Command);
                Release(orders[i].Command);
            }

            game.MoveTo(game.ScreenOfCell(map.CellOf(12, 10)));
            await Shoot("05_orders", "指示を出し終えた（設計図は青く透ける。森に伐採の印。まだ止まっている）");

            // 動かして、働く様子
            Key(InputKey.Stop);
            Run(() => run.Tick >= 900, "30 秒");
            game.MoveTo(game.ScreenOfCell(map.CellOf(8, 8)));
            await Shoot("06_working", "動かして 30 秒（運搬・建設・伐採を分担。右の札は選んだ住民の行動・理由・候補の効用・記録）");

            // 夜とたいまつ
            Run(() => run.IsNight && run.TimeOfDay >= flow.Rules.NightStart + 150, "最初の夜");
            game.MoveTo(Vector2.one);
            await Shoot("07_night", "最初の夜（たいまつの周りだけ明るい。暗い所の作業は半分の速さ）");

            // 優先度表をクリックで変える（ミナの運搬 2 → 3）
            const int colonist = 1;
            Click(PickTarget.Colonist, colonist);
            var before = run.ColonistAt(colonist).PriorityOf(JobKind.Haul);
            Click(PickTarget.Priority, (colonist * Kinds.JobCount) + (int)JobKind.Haul);
            if (run.ColonistAt(colonist).PriorityOf(JobKind.Haul) != (before + 1) % 5) { throw new InvalidOperationException("優先度のクリックが効きません"); }
            await Shoot("08_priority", "優先度表のクリック（ミナの運搬を 1 つ下げた。次に仕事を選ぶときから効く）");

            // 飢えによる中断
            var starving = -1;
            Run(
                () =>
                {
                    foreach (var e in run.Events)
                    {
                        if (e.Kind == ColonyEventKind.Interrupted && e.Value == (int)ReasonKind.StarvingInterrupt) { starving = e.Colonist; }
                    }

                    return starving >= 0;
                },
                "飢えによる中断");
            if (flow.Selected != starving) { Click(PickTarget.Colonist, starving); }
            Run(() => run.ColonistAt(starving).Action == ActionKind.Eat, "食べに行く");
            await Shoot("09_starving", $"{run.ColonistAt(starving).Name}が飢えて仕事を中断し、食べに行く（記録に中断の理由が残る）");

            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("10_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            if (run.Result != ColonyOutcome.Won) { throw new InvalidOperationException($"勝てません（{run.Result}）"); }
            await Shoot("11_result", "結果（7 日を生き延びた。星と記録）");
        }
    }
}
