using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 保存領域がどの呼び出しで例外を投げても、例外は呼び出し側へ伝わり、画面・店・確認・保存できていない印の組は有効なまま残る。
    /// 原因がなくなれば、そこから操作を続けられる。
    /// </summary>
    public sealed class StoreExceptionTests
    {
        private static readonly string _a = FlowLab.MorningSave(11);
        private static readonly string _b = FlowLab.MorningSave(12);

        /// <summary>最後の決定の直前まで進んだ場面。</summary>
        public enum Scene
        {
            Start,
            Continue,
            ConfirmedStart,
            StartRefusedByAChange,
            CancelStart,
            NextMorning,
            LastNight,
            Retry,
            RetryFindsAnotherSave,
            ConfirmedRetry,
            LeaveSaved,
            LeaveUnsaved,
            ResultToTitle,
            ResultToTitleWithLeftover,
            AgainWithLeftover,
            HowToToTitle,
        }

        private static void AssertConsistent(ShopFlow flow, ProbeStore store, string trace)
        {
            var playing = flow.Screen switch
            {
                FlowScreen.Title or FlowScreen.HowTo => false,
                FlowScreen.Confirm => flow.Run != null,
                _ => true,
            };
            Assert.That(flow.Run != null, Is.EqualTo(playing), $"{trace}：{flow.Screen} と店の有無");
            Assert.That(flow.Confirming != ConfirmKind.None, Is.EqualTo(flow.Screen == FlowScreen.Confirm), $"{trace}：{flow.Screen} と {flow.Confirming}");
            Assert.That(flow.ConfirmQuestion.Length > 0, Is.EqualTo(flow.Screen == FlowScreen.Confirm), $"{trace}：確認の文");
            if (flow.Run is not { Finished: false } run)
            {
                Assert.That((flow.SaveProblem, flow.Standing), Is.EqualTo(("", SaveStanding.None)), trace);
                return;
            }

            if (flow.SaveFailed) { return; }
            var saved = SaveProtectionTests.Read(store.Content);
            Assert.That((saved.Seed, saved.Day, flow.SavedDay), Is.EqualTo((run.Seed, run.Day, run.Day)), $"{trace}：保存できたと見せるなら、今朝のセーブがある");
        }

        private static ShopFlow Prepare(Scene scene, ProbeStore store)
        {
            ShopFlow flow;
            switch (scene)
            {
                case Scene.Start:
                    return FlowLab.NewFlow(store);
                case Scene.Continue:
                    store.Content = _a;
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Select(flow, ShopFlow.TitleContinue);
                    return flow;
                case Scene.ConfirmedStart:
                case Scene.StartRefusedByAChange:
                case Scene.CancelStart:
                    store.Content = _a;
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.StartNew));
                    if (scene == Scene.CancelStart) { return flow; }
                    if (scene == Scene.StartRefusedByAChange) { store.Content = _b; }
                    FlowLab.Select(flow, ShopFlow.ConfirmYes);
                    return flow;
                case Scene.NextMorning:
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    FlowLab.PlayToNight(flow);
                    return flow;
                case Scene.LastNight:
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    while (flow.Run!.Day < 7) { FlowLab.PlayDay(flow); }
                    FlowLab.PlayToNight(flow);
                    return flow;
                case Scene.Retry:
                case Scene.LeaveUnsaved:
                    store.WriteFailure = "書けません";
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    store.WriteFailure = null;
                    FlowLab.Tap(flow, InputKey.Cancel);
                    if (scene == Scene.LeaveUnsaved)
                    {
                        FlowLab.Choose(flow, ShopFlow.PauseTitle);
                        Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.LeaveTitle));
                        FlowLab.Select(flow, ShopFlow.ConfirmYes);
                        return flow;
                    }

                    FlowLab.Select(flow, ShopFlow.PauseSave);
                    return flow;
                case Scene.RetryFindsAnotherSave:
                case Scene.ConfirmedRetry:
                    (store.Content, store.ReadFailure) = (_a, "ロック中");
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    store.ReadFailure = null;
                    FlowLab.Tap(flow, InputKey.Cancel);
                    FlowLab.Select(flow, ShopFlow.PauseSave);
                    if (scene == Scene.RetryFindsAnotherSave) { return flow; }
                    FlowLab.Tap(flow, InputKey.Confirm);
                    Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.SaveMorning));
                    FlowLab.Select(flow, ShopFlow.ConfirmYes);
                    return flow;
                case Scene.LeaveSaved:
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    FlowLab.Tap(flow, InputKey.Cancel);
                    FlowLab.Select(flow, ShopFlow.PauseTitle);
                    return flow;
                case Scene.ResultToTitle:
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Start(flow);
                    FlowLab.PlayToResult(flow);
                    FlowLab.Select(flow, ShopFlow.ResultTitle);
                    return flow;
                case Scene.ResultToTitleWithLeftover:
                case Scene.AgainWithLeftover:
                    flow = SaveProtectionTests.FinishWithUndeletable(store);
                    store.DeleteFailure = null;
                    FlowLab.Select(flow, scene == Scene.AgainWithLeftover ? ShopFlow.ResultAgain : ShopFlow.ResultTitle);
                    return flow;
                case Scene.HowToToTitle:
                    flow = FlowLab.NewFlow(store);
                    FlowLab.Choose(flow, ShopFlow.TitleHowTo);
                    return flow;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scene));
            }
        }

        /// <summary>読む・書く・消す × 何回目の呼び出しか、の全ての組。例外が起きた数（読む・書く・消す）も確かめ、素通りを成功に数えない。</summary>
        [TestCase(Scene.Start, 2, 1, 0)]
        [TestCase(Scene.Continue, 1, 0, 0)]
        [TestCase(Scene.ConfirmedStart, 1, 1, 0)]
        [TestCase(Scene.StartRefusedByAChange, 2, 0, 0)]
        [TestCase(Scene.CancelStart, 1, 0, 0)]
        [TestCase(Scene.NextMorning, 0, 1, 0)]
        [TestCase(Scene.LastNight, 1, 0, 1)]
        [TestCase(Scene.Retry, 1, 1, 0)]
        [TestCase(Scene.RetryFindsAnotherSave, 1, 0, 0)]
        [TestCase(Scene.ConfirmedRetry, 1, 1, 0)]
        [TestCase(Scene.LeaveSaved, 1, 0, 0)]
        [TestCase(Scene.LeaveUnsaved, 1, 0, 0)]
        [TestCase(Scene.ResultToTitle, 1, 0, 0)]
        [TestCase(Scene.ResultToTitleWithLeftover, 2, 0, 1)]
        [TestCase(Scene.AgainWithLeftover, 3, 1, 1)]
        [TestCase(Scene.HowToToTitle, 1, 0, 0)]
        public void AnyThrowingCall_LeavesAValidState_AndCanGoOn(Scene scene, int reads, int writes, int deletes)
        {
            var thrown = new int[3];
            for (var op = 0; op < 3; op++)
            {
                for (var nth = 1; nth <= 4; nth++)
                {
                    var trace = $"{scene}・{(op == 0 ? "読む" : op == 1 ? "書く" : "消す")} の {nth} 回目";
                    var store = new ProbeStore();
                    var flow = Prepare(scene, store);
                    AssertConsistent(flow, store, trace);
                    var hash = flow.Run?.StateHash();
                    (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (op == 0 ? nth : 0, op == 1 ? nth : 0, op == 2 ? nth : 0);
                    try { FlowLab.Tap(flow, scene is Scene.CancelStart or Scene.HowToToTitle ? InputKey.Cancel : InputKey.Confirm); }
                    catch (NotSupportedException) { thrown[op]++; }
                    (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (0, 0, 0);
                    AssertConsistent(flow, store, trace);
                    if (scene is Scene.Retry or Scene.RetryFindsAnotherSave or Scene.ConfirmedRetry) { Assert.That(flow.Run!.StateHash(), Is.EqualTo(hash), trace); }
                    Recover(flow, store, trace);
                }
            }

            Assert.That((thrown[0], thrown[1], thrown[2]), Is.EqualTo((reads, writes, deletes)), "例外が起きた回数");
        }

        /// <summary>どの画面からでもタイトルへ戻り、新しい店を始めて、翌朝まで保存できる。</summary>
        private static void Recover(ShopFlow flow, ProbeStore store, string trace)
        {
            void Yes()
            {
                if (flow.Screen == FlowScreen.Confirm) { FlowLab.Choose(flow, ShopFlow.ConfirmYes); }
            }

            Yes();
            if (flow.Screen == FlowScreen.Morning) { FlowLab.Tap(flow, InputKey.Cancel); }
            if (flow.Screen == FlowScreen.Paused)
            {
                if (flow.SaveFailed)
                {
                    FlowLab.Choose(flow, ShopFlow.PauseSave);
                    Yes();
                    Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, false)), $"{trace}：{flow.SaveProblem}");
                    AssertConsistent(flow, store, trace);
                }

                FlowLab.Choose(flow, ShopFlow.PauseTitle);
            }

            if (flow.Screen == FlowScreen.Result) { FlowLab.Choose(flow, ShopFlow.ResultTitle); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), trace);
            FlowLab.Start(flow);
            Yes();
            FlowLab.PlayDay(flow);
            Assert.That((flow.Screen, flow.SaveProblem, flow.Run!.Day), Is.EqualTo((FlowScreen.Morning, "", 2)), trace);
            AssertConsistent(flow, store, trace);
        }

        /// <summary>例外で画面だけが替わったとき、同じフレームに届いていた前の画面のキーを次のフレームで当てない。</summary>
        [Test]
        public void KeysOfTheOldScreen_AreDroppedWhenTheStoreThrows()
        {
            var store = new ProbeStore();
            var flow = Prepare(Scene.NextMorning, store);
            (store.ThrowAtRead, store.ThrowAtWrite, store.ThrowAtDelete) = (0, 1, 0);
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            Assert.Throws<NotSupportedException>(flow.FlushIntents);
            flow.FlushIntents();
            Assert.That((flow.Screen, flow.Run!.Day), Is.EqualTo((FlowScreen.Morning, 2)), "開店しない");
        }

        /// <summary>消し残しの片付けで例外。実際に消えていてもいなくても、やり直せば「続きから」に出ず、別のセーブは消さない。</summary>
        [Test]
        public void LeftoverDeleteThrows_IsRetried([Values(false, true)] bool landed, [Values(false, true)] bool replaced)
        {
            var store = new ProbeStore();
            var flow = Prepare(Scene.ResultToTitleWithLeftover, store);
            (store.DeleteThrows, store.DeleteLands) = (true, landed);
            Assert.Throws<NotSupportedException>(() => FlowLab.Tap(flow, InputKey.Confirm));
            Assert.That((flow.Screen, flow.CanContinue, flow.Notice.Length > 0), Is.EqualTo((FlowScreen.Title, false, true)));
            (store.DeleteThrows, store.DeleteLands) = (false, false);
            if (replaced) { store.Content = _a; }
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, store.Content), Is.EqualTo(replaced ? (FlowScreen.Morning, _a) : (FlowScreen.Title, (string?)null)));
        }
    }
}
