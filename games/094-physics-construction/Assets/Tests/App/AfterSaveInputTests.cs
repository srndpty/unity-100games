using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存・開始の直後の編集：古い「保存しました。」を残さない、メニューのダブルクリックで盤を変えない、保存の案内に余計な割り当てをしない。</summary>
    public sealed class AfterSaveInputTests
    {
        /// <summary>手動で保存して、編集の画面へ戻ったところ。案内は「保存しました。」。</summary>
        private static ContraptionFlow SavedInEdit(out ProbeStore store)
        {
            store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            Pause(flow, Texts.Save);
            Pick(flow, Texts.Resume);
            Assert.That((flow.Screen, flow.Notice, flow.HasUnsaved), Is.EqualTo((FlowScreen.Edit, Texts.Saved, false)));
            return flow;
        }

        [TestCase("置く", true)]
        [TestCase("別の部品に替える", true)]
        [TestCase("消す", true)]
        [TestCase("コアを動かす", true)]
        [TestCase("置いて消す", true)]
        [TestCase("課題の切替", true)]
        [TestCase("実行の開始", true)]
        [TestCase("実行の開始と停止", true)]
        [TestCase("同じ部品を置く", false)]
        [TestCase("空を消す", false)]
        [TestCase("盤の外に置く", false)]
        [TestCase("盤の外を消す", false)]
        [TestCase("数字で部品の選択", false)]
        [TestCase("札で部品の選択", false)]
        [TestCase("ホイール", false)]
        public void SavedNoticeLastsOnlyWhileItIsTrue(string operation, bool gone)
        {
            var flow = SavedInEdit(out _);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            switch (operation)
            {
                case "置く": Cell(flow, 12, 8); break;
                case "別の部品に替える": Place(flow, 0, 0, flow.Machine.At(0, 0) == Part.Iron ? Part.Wood : Part.Iron); break;
                case "消す": Cell(flow, 0, 0, erase: true); break;
                case "コアを動かす": Place(flow, 12, 8, Part.Core); break;
                case "置いて消す": Place(flow, 12, 8, Part.Wood); Cell(flow, 12, 8, erase: true); break;
                case "課題の切替": Tap(flow, FlowKey.NextChallenge); break;
                case "実行の開始": Tap(flow, FlowKey.ToggleRun); break;
                case "実行の開始と停止": Tap(flow, FlowKey.ToggleRun); Tap(flow, FlowKey.ToggleRun); break;
                case "同じ部品を置く": Place(flow, 0, 0, flow.Machine.At(0, 0)); break;
                case "空を消す": Cell(flow, 12, 8, erase: true); break;
                case "盤の外に置く": Cell(flow, Machine.Width, 0); break;
                case "盤の外を消す": Cell(flow, -1, 0, erase: true); break;
                case "数字で部品の選択": Tap(flow, FlowKey.Digit8); break;
                case "札で部品の選択": flow.PartClick(time, Part.Balloon); break;
                default: flow.Wheel(time, 1); break;
            }

            flow.StepOneTick();
            Assert.That(flow.Notice, Is.EqualTo(gone ? null : Texts.Saved));
            Assert.That(flow.HasUnsaved, Is.EqualTo(gone && operation != "置いて消す"));
        }

        /// <summary>実行の途中で保存して再開すると、実行時間がまた進むので、案内を残さない。</summary>
        [Test]
        public void SavedNoticeGoesWhenTheRunContinues()
        {
            var flow = Continue(new ProbeStore(Saved(false, false, false)));
            Tap(flow, FlowKey.ToggleRun);
            Wait(flow, 10);
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, flow.Notice, flow.HasUnsaved), Is.EqualTo((FlowScreen.Paused, Texts.Saved, false)));
            Pick(flow, Texts.Resume);
            Assert.That((flow.Screen, flow.Notice, flow.HasUnsaved), Is.EqualTo((FlowScreen.Run, default(string), true)));
        }

        /// <summary>編集で消すのは「保存しました。」だけ。保存できない理由・未保存の達成・遊びの案内は残す。</summary>
        [Test]
        public void EditingKeepsEveryOtherMessage()
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Solve(flow);
            LeaveGoal(flow);
            var message = flow.SaveMessage;
            Assert.That((message, flow.UnsavedClears), Is.EqualTo((Texts.SaveFailed(Full), "課題 1")));
            Place(flow, 12, 8, Part.Core);
            Cell(flow, 12, 8, erase: true);
            flow.StepOneTick();
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Notice, Is.EqualTo("コアがありません。"));
            Place(flow, 12, 8, Part.Wood);
            Assert.That((flow.Notice, flow.SaveMessage, flow.UnsavedClears), Is.EqualTo(("コアがありません。", message, "課題 1")));
        }

        // ---- メニューのクリックで編集の画面へ移った直後 ----

        /// <summary>クリックで編集の画面へ移る直前のメニューまで進め、押す項目を返す。</summary>
        private static ContraptionFlow BeforeEdit(string item, out int index)
        {
            var content = item == Texts.NewRun ? null : Saved(true, false, false);
            var flow = item == Texts.PlayAgain ? WrittenResult(new ProbeStore()) : NewFlow(new ProbeStore(content));
            if (item == Texts.Resume) { Pick(flow, Texts.Continue); }
            if (item == Texts.Resume) { Tap(flow, FlowKey.Back); }
            index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            Wait(flow);
            return flow;
        }

        /// <summary>ダブルクリックの 2 回目は、同じ Tick でも後の Tick でも、始まった盤と部品の選択を変えない。間が空けば効く。</summary>
        [Test]
        public void SecondClickOnAMenuItemDoesNotEdit(
            [Values(Texts.Continue, Texts.NewRun, Texts.PlayAgain, Texts.Resume)] string item, [Values(0, 1, 12, 29)] int ticksBetween)
        {
            var flow = BeforeEdit(item, out var index);
            Click(flow, index);
            if (ticksBetween > 0)
            {
                Wait(flow, ticksBetween);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            }

            Cell(flow, 12, 8);
            Cell(flow, 4, 2, erase: true);
            flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, Part.Balloon);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            var expected = item is Texts.NewRun or Texts.PlayAgain ? Part.Core : SampleDesigns.For(1).At(4, 2);
            Assert.That((flow.Machine.At(12, 8), flow.Machine.At(4, 2), flow.Selected), Is.EqualTo((Part.Empty, expected, Part.Wood)));
            Wait(flow);
            Place(flow, 12, 8, Part.Balloon);
        }

        /// <summary>盤へのクリックが続いても、受け付けない時間は延びない。</summary>
        [Test]
        public void ClicksOnTheBoardDoNotExtendTheDelay()
        {
            var flow = BeforeEdit(Texts.Resume, out var index);
            Click(flow, index);
            flow.StepOneTick();
            for (var i = 1; i < ContraptionFlow.GuardTicks; i++)
            {
                Cell(flow, 12, 8);
                flow.StepOneTick();
                Assert.That(flow.Machine.At(12, 8), Is.EqualTo(Part.Empty), $"{i}");
            }

            Cell(flow, 12, 8);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(12, 8), Is.EqualTo(Part.Wood));
        }

        /// <summary>クリックで始めても、キーとホイールは待たせない。</summary>
        [Test]
        public void KeysWorkRightAfterAClickedStart(
            [Values(Texts.Continue, Texts.NewRun, Texts.PlayAgain, Texts.Resume)] string item)
        {
            var flow = BeforeEdit(item, out var index);
            Click(flow, index);
            flow.StepOneTick();
            var challenge = flow.Challenge;
            Tap(flow, FlowKey.Digit4);
            Assert.That(flow.Selected, Is.EqualTo(Part.Wheel));
            flow.Wheel(flow.TimeOf(flow.Tick) + 0.001, 1);
            Tap(flow, FlowKey.NextChallenge);
            Assert.That((flow.Selected, flow.Challenge), Is.EqualTo((Part.Spring, (challenge + 1) % 3)));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        /// <summary>キーで始めたら、直後の盤のクリックも待たせない。</summary>
        [Test]
        public void ClicksWorkRightAfterAKeyedStart(
            [Values(Texts.Continue, Texts.NewRun, Texts.PlayAgain, Texts.Resume)] string item)
        {
            var flow = BeforeEdit(item, out var index);
            while (flow.Cursor < index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Place(flow, 12, 8, Part.Iron);
        }

        /// <summary>確認の「はい」も同じ：クリックで答えたときだけ、盤のクリックを待たせる。</summary>
        [Test]
        public void AnswerDelaysTheBoardOnlyWhenItWasClicked([Values(true, false)] bool clicked)
        {
            var flow = NewFlow(new ProbeStore(Saved(true, false, false)));
            Pick(flow, Texts.NewRun);
            AssertAsking(flow);
            Wait(flow);
            if (clicked) { Click(flow, 1); }
            else { Tap(flow, FlowKey.Down); Press(flow, FlowKey.Confirm); }
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Cell(flow, 12, 8);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(12, 8), Is.EqualTo(clicked ? Part.Empty : Part.Wood));
        }

        /// <summary>確かめて始めた直後の Esc は捨てるが、押し続けても待ちは延びず、決まった間が過ぎれば一時停止できる。</summary>
        [Test]
        public void EscapeAfterAConfirmedStartWaitsOnlyOnce()
        {
            var flow = NewFlow(new ProbeStore(Saved(true, false, false)));
            Pick(flow, Texts.NewRun);
            Yes(flow);
            for (var i = 1; i < ContraptionFlow.GuardTicks; i++)
            {
                Tap(flow, FlowKey.Back);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit), $"{i}");
            }

            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        // ---- 毎フレーム読まれる案内 ----

        /// <summary>HUD が毎フレーム読む「未保存の達成」は、示すものがなければ割り当てをしない。</summary>
#if UNITY_EDITOR
        [Explicit("Mono では割り当てを計測できない。通常の検査は .NET で行う。")]
#endif
        [Test]
        public void UnsavedClearsAllocatesNothingWhenThereIsNothingToShow()
        {
            var flow = Continue(new ProbeStore(Saved(true, false, false)));
            const int count = 1000;
            _ = Texts.WithClears(flow.SaveMessage, flow.UnsavedClears);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var probe = new byte[4096];
            var counted = GC.GetAllocatedBytesForCurrentThread() - before;
            if (counted < probe.Length) { Assert.Ignore("この実行環境（Mono）は割り当てを数えない"); }
            before = GC.GetAllocatedBytesForCurrentThread();
            var length = 0;
            for (var i = 0; i < count; i++) { length += Texts.WithClears(flow.SaveMessage, flow.UnsavedClears).Length; }
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.WriteLine($"1 回あたり {bytes / (double)count} バイト");
            Assert.That((length, bytes), Is.EqualTo((0, 0L)));
        }
    }
}
