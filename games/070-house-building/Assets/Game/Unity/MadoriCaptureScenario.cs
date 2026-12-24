#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 070</c> の撮影台本。時間も乱数もない題材なので、同じビルドなら毎回同じ画像になる。保存先はメモリにする（遊ぶ人のセーブに触れない）。
    /// メニュー・札・ボタンは画面の点のクリック（人と同じ経路）、敷地の操作は操縦役（<see cref="Architect"/>、人と同じ意図だけを送る）で行い、
    /// ふたり暮らしの家を設計図どおりに建てて合格させる。途中でドラッグのプレビュー・扉の拒否・家具の回転・取り消し・保存を撮る。
    /// 最後に、既存のセーブを読めない起動から、上書き・破棄の確認と復旧の案内を撮る。
    /// </summary>
    public sealed class MadoriCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        private const int Brief = 1;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<MadoriGame>();
            if (game == null) { throw new InvalidOperationException("MadoriGame がありません。"); }
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            capture.Record("pilot", "メニュー・札・ボタンは画面の点のクリック、敷地の操作は操縦役 Architect（人と同じ意図だけを送る）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var b = flow.Builder;
                var state = b == null ? "" : $" (spent={b.Spent}, undo={b.UndoCount}, house=0x{b.HouseHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey key)
            {
                flow.Enqueue(Intent.KeyPress(key));
                flow.FlushIntents();
            }

            // 表示を切り替えた直後は配置が済んでいないので、要素が並ぶまでフレームを待ってから押す
            async Awaitable Click(Func<UnityEngine.Rect> bounds, string what)
            {
                game.Render();
                await capture.WaitUntilAsync(() => bounds().width > 0f && !float.IsNaN(bounds().x), 5f);
                if (game.ScreenOfPanel(bounds().center) is not { } screen) { throw new InvalidOperationException($"{what}が見えません"); }
                game.PressAt(screen, double.NaN);
                flow.FlushIntents();
            }

            await Shoot("01_title", "タイトル（後ろはふたり暮らしの設計図の家）");
            Key(InputKey.Down);
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Title, BuildFlow.TitleStart), "「はじめる」");
            if (flow.Screen != FlowScreen.Briefs) { throw new InvalidOperationException("依頼選びが開きません"); }
            await Shoot("03_briefs", "依頼選び（3 件の予算と要件）");
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Briefs, Brief), "ふたり暮らし");
            if (flow.Screen != FlowScreen.Editing || flow.Builder == null) { throw new InvalidOperationException("編集が始まりません"); }
            var b = flow.Builder;
            await Shoot("04_start", "空の敷地（右に道具・床・家具 20 種・要件の一覧）");

            var plan = Blueprints.For(flow.Rules, Brief);
            var pilot = new Architect(plan);
            void BuildUntil(Func<Command, bool> stopBefore, string what)
            {
                while (!pilot.Done && !stopBefore(plan[pilot.Next])) { pilot.Step(flow); }
                if (pilot.Failures.Count > 0) { throw new InvalidOperationException($"操縦役の命令が確かめられません：{string.Join(" / ", pilot.Failures)}"); }
                if (pilot.Done) { throw new InvalidOperationException($"{what}の手前で止まりません"); }
            }

            // 内側の壁を引く途中：押した角から今の点までの幽霊と、離したら払う額
            var wall = Command.BuildWalls(new Vec2i(2, 6), new Vec2i(12, 6));
            BuildUntil(c => c == wall, "内側の壁");
            Key(InputKey.ToolWall);
            flow.Enqueue(Intent.Press(LotPoint.CornerPoint(wall.From), flow.PickVersion));
            flow.FlushIntents();
            game.HoverOverride = new Vec2i(LotPoint.CornerPoint(wall.To).X + 9, LotPoint.CornerPoint(wall.To).Y - 14);
            await Shoot("05_wall_drag", "壁のドラッグ中（角から角へまっすぐ。離すと置く辺と額が下に出る）");
            Key(InputKey.Back);
            if (flow.Dragging) { throw new InvalidOperationException("ドラッグを取り消せません"); }

            // 扉の道具で壁のない辺を指す：赤い幽霊と理由。押しても家は変わらない
            BuildUntil(c => c.Kind == CommandKind.PlaceDoor, "扉");
            Key(InputKey.ToolDoor);
            var nowhere = LotPoint.EdgePoint(Edge.Horizontal(9, 4));
            game.HoverOverride = nowhere;
            var hash = b.StateHash();
            flow.Enqueue(Intent.Press(nowhere, flow.PickVersion));
            flow.Enqueue(Intent.Release(nowhere, flow.PickVersion));
            flow.FlushIntents();
            if (flow.LastRefusal != Refusal.NoWall || b.StateHash() != hash) { throw new InvalidOperationException($"壁のない辺の扉が拒否されません（{flow.LastRefusal}）"); }
            await Shoot("06_door_refused", "壁のない辺に扉は付かない（赤い幽霊と理由。家も予算も変わらない）");

            // 満たしていない要件の行を指す：詳しい条件と、いちばん揃っている部屋に足りないものが下に出る
            var results = b.Evaluate().Results;
            var unmet = 0;
            while (unmet < results.Count && results[unmet].Passed) { unmet++; }
            if (unmet == results.Count) { throw new InvalidOperationException("満たしていない要件がありません"); }
            game.HoverOverride = null;
            game.PanelHoverOverride = game.Hud!.RequirementBounds(unmet).center;
            game.Render();
            if (game.Hud!.HoveredRequirement != unmet || game.Hud!.HintText != Texts.Help(b, results[unmet])) { throw new InvalidOperationException("要件の説明が出ません"); }
            await Shoot("07_help", "満たしていない要件の行を指す（詳しい条件と、いちばん揃っている部屋に足りないもの）");
            game.PanelHoverOverride = null;

            // テレビ台を R で 2 回回して、北の壁に背を付ける幽霊
            var tv = plan[plan.Count - 2];
            BuildUntil(c => c == tv, "テレビ台");
            await Click(() => game.Hud!.FurnitureBounds(tv.Furniture), "テレビ台の札");
            Key(InputKey.Rotate);
            Key(InputKey.Rotate);
            game.HoverOverride = LotPoint.CellCenter(tv.From);
            await Shoot("08_rotate", "テレビ台を R で 2 回まわす（正面の矢印が上。背面に壁が要る家具）");

            game.HoverOverride = null;
            pilot.BuildAll(flow);
            if (pilot.Failures.Count > 0 || pilot.Confirmed != plan.Count) { throw new InvalidOperationException($"設計図を建て切れません：{string.Join(" / ", pilot.Failures)}"); }
            if (!b.Evaluate().Passed) { throw new InvalidOperationException("設計図の家が要件を満たしません"); }
            await Shoot("09_built", "設計図どおりに建てた（要件が全て ✔、部屋に種類の印、玄関の扉は橙）");

            await Click(() => game.Hud!.ButtonBounds(PickTarget.Undo), "「戻す」");
            if (b.Evaluate().Passed) { throw new InvalidOperationException("取り消してもまだ合格しています"); }
            await Shoot("10_undo", "戻す（最後に置いたソファが消え、居間の要件が ✖ に戻り、額も戻る）");
            await Click(() => game.Hud!.ButtonBounds(PickTarget.Redo), "「やり直す」");
            if (!b.Evaluate().Passed) { throw new InvalidOperationException("やり直しても合格しません"); }

            Key(InputKey.Back);
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave), "「保存する」");
            if (flow.SaveFailed || flow.Cues.Save != 1) { throw new InvalidOperationException("保存できません"); }
            await Shoot("11_saved", "一時停止から保存（1 枠・家の状態だけ）");
            Key(InputKey.Back);

            await Click(() => game.Hud!.ButtonBounds(PickTarget.Submit), "「完成を申告」");
            if (flow.Screen != FlowScreen.Result || flow.LastEvaluation == null || !flow.LastEvaluation.Passed) { throw new InvalidOperationException("申告で合格しません"); }
            await Shoot("12_passed", "完成を申告して合格（要件ごとの結果と使った額）");

            // 保存の守り：今のセーブ（11 で保存した家）を読めないことにして起動し直す
            var store = (MemorySaveStore)game.Store;
            var saved = store.Content;
            store.ReadFailure = "他のプロセスが使用中のため、ファイルを開けません（撮影用の失敗）";
            game.Reinitialize();
            flow = game.Flow;
            if (flow.Existing != ExistingSave.Unreadable) { throw new InvalidOperationException("読めないセーブになりません"); }
            await Shoot("13_unreadable", "セーブを読めない起動（理由と、元のまま残っていること。新しく始めることはできる）");

            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Title, BuildFlow.TitleStart), "「はじめる」");
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Briefs, 0), "ひとり暮らし");
            pilot = new Architect(Blueprints.For(flow.Rules, 0));
            while (!pilot.Done && pilot.Next < pilot.Total / 2) { pilot.Step(flow); }
            if (pilot.Failures.Count > 0) { throw new InvalidOperationException(string.Join(" / ", pilot.Failures)); }
            Key(InputKey.Back);
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave), "「保存する」");
            if (flow.Screen != FlowScreen.Paused || !flow.SaveFailed || store.Content != saved) { throw new InvalidOperationException("読めないセーブを守っていません"); }
            await Shoot("14_save_blocked", "読めないセーブには書かない（理由を出して一時停止に留まる。家はそのまま）");

            store.ReadFailure = null;
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSaveAndTitle), "「保存してタイトルへ」");
            if (flow.Screen != FlowScreen.OverwriteConfirm || store.Content != saved) { throw new InvalidOperationException("上書きを確かめません"); }
            await Shoot("15_overwrite", "読めるようになったセーブは確かめてから上書きする（失うものと保存するもの、既定は「やめる」）");
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.OverwriteConfirm, BuildFlow.ConfirmCancel), "「やめる」");

            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseTitle), "「保存せずにタイトルへ」");
            if (flow.Screen != FlowScreen.DiscardConfirm) { throw new InvalidOperationException("破棄を確かめません"); }
            await Shoot("16_discard", "保存していない変更を捨てるかの確認（既定は「やめる」）");
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.DiscardConfirm, BuildFlow.ConfirmYes), "「捨ててタイトルへ」");
            if (flow.Screen != FlowScreen.Title || !flow.FoundSave || store.Content != saved) { throw new InvalidOperationException("元のセーブが残っていません"); }
            await Shoot("17_found", "読めるようになったセーブの案内（続きから始められる）");
        }
    }
}
