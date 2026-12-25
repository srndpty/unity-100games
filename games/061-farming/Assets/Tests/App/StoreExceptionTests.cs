using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 画面を移る途中で保存領域が例外を投げても、例外は呼び出し側へ伝わり、画面と農場の組は有効なまま残る。
    /// 原因がなくなれば、そこから操作を続けられる。
    /// </summary>
    public sealed class StoreExceptionTests
    {
        private static readonly string _a = OverwriteRegressionTests.ProgressedSave(11);

        /// <summary>タイトルへ戻る操作の、最後の決定の直前まで進んだ場面。</summary>
        public enum Scene
        {
            SaveAndLeave,
            LeaveWithoutSaving,
            Result,
            ResultWithLeftover,
            CancelOverwriteFromTitle,
            OverwriteThenLeave,
            StartRefusedByAChange,
            HowTo,
        }

        public enum Op
        {
            Read,
            Write,
            Delete,
        }

        /// <summary>どの画面にいても成り立つこと。</summary>
        private static void AssertConsistent(FarmFlow flow, string trace)
        {
            var playing = flow.Screen switch
            {
                FlowScreen.Title or FlowScreen.HowTo => false,
                FlowScreen.Confirm => flow.State != null,
                _ => true,
            };
            Assert.That(flow.State != null, Is.EqualTo(playing), $"{trace}：{flow.Screen} と農場の有無");
            Assert.That(flow.Confirming != ConfirmKind.None, Is.EqualTo(flow.Screen == FlowScreen.Confirm), $"{trace}：{flow.Screen} と {flow.Confirming}");
            Assert.That(flow.ConfirmQuestion.Length > 0, Is.EqualTo(flow.Screen == FlowScreen.Confirm), $"{trace}：確認の文");
        }

        private static FarmFlow Prepare(Scene scene, ProbeStore store)
        {
            FarmFlow flow;
            switch (scene)
            {
                case Scene.SaveAndLeave:
                    flow = AppLab.NewFlow(store: store);
                    AppLab.StartFarm(flow);
                    SaveProtectionTests.Pause(flow);
                    Select(flow, FarmFlow.PauseSaveTitle);
                    return flow;
                case Scene.LeaveWithoutSaving:
                    store.WriteFailure = "書けません";
                    flow = AppLab.NewFlow(store: store);
                    AppLab.StartFarm(flow);
                    SaveProtectionTests.Pause(flow);
                    SaveProtectionTests.Choose(flow, FarmFlow.PauseLeave);
                    Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.LeaveTitle));
                    store.WriteFailure = null;
                    Select(flow, FarmFlow.ConfirmYes);
                    return flow;
                case Scene.Result:
                    flow = AppLab.NewFlow(store: store);
                    AppLab.StartFarm(flow);
                    OverwriteRegressionTests.SleepToResult(flow);
                    Select(flow, FarmFlow.ResultTitle);
                    return flow;
                case Scene.ResultWithLeftover:
                    flow = SaveProtectionTests.FinishWithUndeletable(store);
                    store.DeleteFailure = null;
                    Select(flow, FarmFlow.ResultTitle);
                    return flow;
                case Scene.CancelOverwriteFromTitle:
                case Scene.StartRefusedByAChange:
                    store.Content = _a;
                    flow = AppLab.NewFlow(store: store);
                    AppLab.StartFarm(flow);
                    Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.StartNew));
                    if (scene == Scene.CancelOverwriteFromTitle) { return flow; }
                    store.Content = OverwriteRegressionTests.ProgressedSave(12);
                    Select(flow, FarmFlow.ConfirmYes);
                    return flow;
                case Scene.OverwriteThenLeave:
                    (store.Content, store.ReadFailure) = (_a, "ロック中");
                    flow = AppLab.NewFlow(store: store);
                    AppLab.StartFarm(flow);
                    store.ReadFailure = null;
                    SaveProtectionTests.Pause(flow);
                    SaveProtectionTests.Choose(flow, FarmFlow.PauseSaveTitle);
                    Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.SaveTitle));
                    Select(flow, FarmFlow.ConfirmYes);
                    return flow;
                case Scene.HowTo:
                    flow = AppLab.NewFlow(store: store);
                    SaveProtectionTests.Choose(flow, FarmFlow.TitleHowTo);
                    return flow;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scene));
            }
        }

        private static void Select(FarmFlow flow, int item)
        {
            while (flow.MenuCursor != item) { AppLab.Tap(flow, InputButton.Down); }
        }

        /// <summary>例外を起こす操作 × 何回目の呼び出しか、の全ての組。例外が起きた数も確かめ、素通りを成功に数えない。</summary>
        [TestCase(Scene.SaveAndLeave, 2)]
        [TestCase(Scene.LeaveWithoutSaving, 1)]
        [TestCase(Scene.Result, 1)]
        [TestCase(Scene.ResultWithLeftover, 3)]
        [TestCase(Scene.CancelOverwriteFromTitle, 1)]
        [TestCase(Scene.StartRefusedByAChange, 2)]
        [TestCase(Scene.OverwriteThenLeave, 3)]
        [TestCase(Scene.HowTo, 1)]
        public void LeavingForTheTitle_StaysConsistent_AndCanGoOn(Scene scene, int expected)
        {
            var thrown = 0;
            foreach (var op in new[] { Op.Read, Op.Write, Op.Delete })
            {
                for (var nth = 1; nth <= 3; nth++)
                {
                    var trace = $"{scene}・{op} の {nth} 回目";
                    var store = new ProbeStore();
                    var flow = Prepare(scene, store);
                    AssertConsistent(flow, trace);
                    var button = scene is Scene.CancelOverwriteFromTitle or Scene.HowTo ? InputButton.Cancel : InputButton.Confirm;
                    (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (op == Op.Read ? nth : 0, op == Op.Write ? nth : 0, op == Op.Delete ? nth : 0);
                    var before = store.Content;
                    var threw = false;
                    try { AppLab.Tap(flow, button); }
                    catch (NotSupportedException) { threw = true; }
                    AssertConsistent(flow, trace);
                    (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (0, 0, 0);
                    if (!threw)
                    {
                        Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), trace);
                        continue;
                    }

                    thrown++;
                    if (op == Op.Write && scene is Scene.SaveAndLeave or Scene.OverwriteThenLeave && flow.State != null)
                    {
                        Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Paused, before)), $"{trace}：書けなければ農場を捨てない");
                    }
                    else if (flow.Screen == FlowScreen.Title) { Assert.That(flow.Notice, Is.Not.Empty, $"{trace}：確かめられなかったことを知らせる"); }

                    // 原因がなくなれば、タイトルを経て新しい農場を始めて保存できる
                    Recover(flow, trace);
                    Assert.That(SaveProtectionTests.Read(flow, store.Content).Seed, Is.EqualTo(flow.State!.Seed), trace);
                }
            }

            Assert.That(thrown, Is.EqualTo(expected), "例外が起きた場面の数");
        }

        private static void Recover(FarmFlow flow, string trace)
        {
            if (flow.Screen == FlowScreen.Paused)
            {
                SaveProtectionTests.Choose(flow, FarmFlow.PauseSaveTitle);
                if (flow.Screen == FlowScreen.Confirm) { AppLab.AnswerYes(flow); }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), trace);
            AssertConsistent(flow, trace);
            AppLab.StartFarm(flow);
            if (flow.Screen == FlowScreen.Confirm) { AppLab.AnswerYes(flow); }
            Assert.That((flow.Screen, flow.SaveProblem), Is.EqualTo((FlowScreen.Farm, "")), trace);
            AssertConsistent(flow, trace);
        }

        /// <summary>保存は済んだが、タイトルで読み直せなかった。保存した農場は「続きから」で戻れる。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void SavedThenTheTitleCannotRead_TheFarmIsStillThere(bool throws)
        {
            var store = new ProbeStore();
            var flow = Prepare(Scene.SaveAndLeave, store);
            var seed = flow.State!.Seed;
            store.ReadFailure = throws ? null : "ロック中";
            (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (throws ? 1 : 0, 0, 0);
            if (throws) { Assert.Throws<NotSupportedException>(() => AppLab.Tap(flow, InputButton.Confirm)); }
            else { AppLab.Tap(flow, InputButton.Confirm); }
            AssertConsistent(flow, "保存した後");
            Assert.That((flow.Screen, flow.CanContinue, flow.Notice.Contains("読み直せます", StringComparison.Ordinal)), Is.EqualTo((FlowScreen.Title, false, true)), flow.Notice);
            Assert.That(SaveProtectionTests.Read(flow, store.Content).Seed, Is.EqualTo(seed));
            store.ReadFailure = null;
            SaveProtectionTests.Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, flow.State!.Seed, store.DeleteCalls), Is.EqualTo((FlowScreen.Farm, seed, 0)));
        }

        /// <summary>消し残しの片付けで例外。実際に消えていてもいなくても、やり直せば「続きから」に出ず、別のセーブは消さない。</summary>
        [Test]
        public void LeftoverDeleteThrows_IsRetried([Values(false, true)] bool landed, [Values(false, true)] bool replaced)
        {
            var store = new ProbeStore();
            var flow = Prepare(Scene.ResultWithLeftover, store);
            (store.DeleteThrows, store.DeleteLands) = (true, landed);
            Assert.Throws<NotSupportedException>(() => AppLab.Tap(flow, InputButton.Confirm));
            AssertConsistent(flow, "消せなかった後");
            Assert.That((flow.Screen, flow.CanContinue, flow.Notice.Length > 0), Is.EqualTo((FlowScreen.Title, false, true)));
            (store.DeleteThrows, store.DeleteLands) = (false, false);
            if (replaced) { store.Content = _a; }
            SaveProtectionTests.Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, store.Content), Is.EqualTo(replaced ? (FlowScreen.Farm, _a) : (FlowScreen.Title, (string?)null)));
        }

        /// <summary>
        /// 消し残しがあって読めない間に始めた農場の「はじめのセーブ」の、消し残しの片付けで例外。
        /// 書いていないことが分かり、一時停止から「セーブせずに」も選べ、直れば次の朝に保存できる。
        /// </summary>
        [Test]
        public void LeftoverCleanupThrowsBeforeTheFirstSave_IsShownAsUnsaved()
        {
            var store = new ProbeStore();
            var flow = SaveProtectionTests.FinishWithUndeletable(store);
            var finished = store.Content;
            var (writes, deletes) = (store.WriteCalls, store.DeleteCalls);
            store.ReadFailure = "ロック中";
            Select(flow, FarmFlow.ResultAgain);

            // 読むのは、始める前の片付け・始める前の読み直し・書く前の片付け
            store.ThrowAtRead = 3;
            Assert.Throws<NotSupportedException>(() => AppLab.Tap(flow, InputButton.Confirm));
            AssertConsistent(flow, "はじめのセーブ");
            Assert.That((flow.Screen, flow.State!.Day, store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((FlowScreen.Farm, 1, writes, deletes, finished)));
            AssertUnsaved(flow);

            (store.ReadFailure, store.DeleteFailure) = (null, null);
            AppLab.Tap(flow, InputButton.Cancel);
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That((flow.SaveProblem, store.WriteCalls), Is.EqualTo(("", writes + 1)));
            Assert.That((SaveProtectionTests.Read(flow, store.Content).Seed, flow.State!.Day), Is.EqualTo((flow.State!.Seed, 2)));
        }

        /// <summary>朝の自動の保存と「セーブしてタイトルへ」でも同じ。前に保留していた理由を残さず、今回終えられなかったと示す。</summary>
        [Test]
        public void LeftoverCleanupThrowsWhileSavingAgain_IsShownAsUnsaved([Values(false, true)] bool fromPause)
        {
            var store = new ProbeStore();
            var flow = SaveProtectionTests.FinishWithUndeletable(store);
            var finished = store.Content;
            store.ReadFailure = "ロック中";
            SaveProtectionTests.Choose(flow, FarmFlow.ResultAgain);
            Assert.That(flow.SaveProblem.Contains("保留", StringComparison.Ordinal), Is.True, flow.SaveProblem);
            var state = flow.State;
            var writes = store.WriteCalls;
            if (fromPause)
            {
                SaveProtectionTests.Pause(flow);
                Select(flow, FarmFlow.PauseSaveTitle);
            }

            store.ThrowAtRead = 1;
            Assert.Throws<NotSupportedException>(() =>
            {
                if (fromPause) { AppLab.Tap(flow, InputButton.Confirm); }
                else { AppLab.Sleep(flow); }
            });
            AssertConsistent(flow, "片付けの例外");
            Assert.That((flow.Screen, store.WriteCalls, store.Content), Is.EqualTo((fromPause ? FlowScreen.Paused : FlowScreen.Night, writes, finished)));
            Assert.That(flow.State, Is.SameAs(state));
            Assert.That(flow.SaveProblem, Is.EqualTo(fromPause ? "セーブを終えられませんでした" : "朝のセーブを終えられませんでした"));

            (store.ReadFailure, store.DeleteFailure) = (null, null);
            if (!fromPause)
            {
                AppLab.Tap(flow, InputButton.Confirm);
                SaveProtectionTests.Pause(flow);
            }

            SaveProtectionTests.Choose(flow, FarmFlow.PauseSaveTitle);
            Assert.That((flow.Screen, flow.CanContinue, store.WriteCalls), Is.EqualTo((FlowScreen.Title, true, writes + 1)));
            Assert.That(SaveProtectionTests.Read(flow, store.Content).Seed, Is.EqualTo(state!.Seed));
        }

        /// <summary>保存できていないと見え、一時停止に「セーブせずにタイトルへ」が出る。一時停止のまま返る。</summary>
        private static void AssertUnsaved(FarmFlow flow)
        {
            Assert.That(flow.SaveProblem, Is.EqualTo("はじめのセーブを終えられませんでした"));
            SaveProtectionTests.Pause(flow);
            Assert.That(flow.PauseItems, Is.EqualTo(FarmFlow.PauseLeave + 1));
        }
    }
}
