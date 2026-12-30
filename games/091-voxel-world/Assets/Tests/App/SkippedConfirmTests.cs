using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 確認の画面で処理落ちし、飛ばした Tick の間の取消・方向が失われて、後の承認だけが効く不具合（3E9-01）。
    /// 承認すると新しい世界が始まり、次の自動保存で正常なセーブを置き換える。
    /// </summary>
    public sealed class SkippedConfirmTests
    {
        private const int A = 1;
        private const int B = 2;
        private const int Limit = VoxelFlow.FrameTickLimit;

        private readonly string _original = SaveSteps.World(7);

        private static void Key(VoxelFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + 1, device);

        private static void Press(VoxelFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static double Now(VoxelFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Tap(VoxelFlow flow, FlowKey key, int device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        /// <summary>正常なセーブがある状態で、新しく始める確認を開く。</summary>
        private static VoxelFlow Ask(ProbeStore store, bool rest = true, bool yes = false)
        {
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Pick(flow, Texts.NewWorld);
            SaveSteps.AssertAsking(flow);
            if (rest) { SaveSteps.Wait(flow); }
            if (yes) { Tap(flow, FlowKey.Down); Assert.That(flow.Cursor, Is.EqualTo(1)); }
            return flow;
        }

        /// <summary>何も始まらず、その後に自動保存を試しても元のセーブがそのまま残り、続きから開ける。</summary>
        private void AssertProtected(VoxelFlow flow, ProbeStore store)
        {
            Assert.That((flow.Screen, flow.Run == null), Is.EqualTo((FlowScreen.Title, true)));
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _original)));
            SaveSteps.Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo((FlowScreen.Play, 7)));
        }

        private void AssertStillAsking(VoxelFlow flow, ProbeStore store)
        {
            Assert.That((flow.Screen, flow.Run == null), Is.EqualTo((FlowScreen.Confirm, true)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _original)));
        }

        /// <summary>新しく始まり、保存は次の自動保存で 1 回。</summary>
        private void AssertApproved(VoxelFlow flow, ProbeStore store)
        {
            Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo((FlowScreen.Play, 42)));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _original)));
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((1, 0, SaveSteps.Encode(flow.Run!))));
        }

        /// <summary>
        /// 飛ばした区間の取消・方向の後の承認は、1 Tick ずつ進めたときと同じく効かない。
        /// reversed は取消を承認より後に登録する。split は承認が次のフレームで届く。
        /// </summary>
        [Test]
        public void LaterApprovalDoesNotWin(
            [Values("escape", "no", "noClick", "direction", "directionNo", "roundTrip", "twoWays", "left", "leftSpace")] string action,
            [Values] bool clickAnswer,
            [Values("same", "reversed", "split", "normal")] string advance)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: action is not ("no" or "noClick" or "roundTrip"));
            var start = flow.TimeOf(flow.Tick);
            var version = flow.ScreenVersion;
            void Cancel()
            {
                switch (action)
                {
                    case "escape": Press(flow, start + 0.5, FlowKey.Back); break;
                    case "no": Press(flow, start + 0.5, FlowKey.Confirm); break;
                    case "noClick": flow.Click(start + 0.5, version, 0, start + 0.5); break;
                    case "roundTrip": Press(flow, start + 0.5, FlowKey.Down); break;
                    case "left": Press(flow, start + 0.5, FlowKey.Left); break;
                    case "leftSpace":
                        Press(flow, start + 0.5, FlowKey.Left);
                        Press(flow, start + 0.5, FlowKey.Jump);
                        break;
                    case "twoWays":
                        Press(flow, start + 0.5, FlowKey.Down);
                        Press(flow, start + 0.51, FlowKey.Up, B);
                        Press(flow, start + 0.52, FlowKey.Up);
                        Press(flow, start + 0.53, FlowKey.Confirm);
                        break;
                    default:
                        Press(flow, start + 0.5, FlowKey.Up);
                        if (action == "directionNo") { Press(flow, start + 0.5, FlowKey.Confirm); }
                        break;
                }
            }

            void Answer()
            {
                if (action == "roundTrip") { Press(flow, start + 1.002, FlowKey.Up); }
                if (clickAnswer) { flow.Click(start + 1.004, version, 1, start + 0.01); }
                else { Press(flow, start + 1.004, FlowKey.Confirm, B); }
            }

            if (advance == "reversed") { Answer(); }
            Cancel();
            if (advance is "same" or "normal") { Answer(); }
            if (advance != "normal")
            {
                var before = flow.Tick;
                flow.Advance(start + 1.008);
                Assert.That(flow.Tick - before, Is.EqualTo(Limit), "Tick を飛ばしている");
            }

            if (advance == "split") { Answer(); }
            SaveSteps.Wait(flow, 70);
            if (clickAnswer && (action is "direction" or "roundTrip" or "left"))
            {
                // 方向では取り消していない。承認の項目を明示的にクリックしたので始まる。
                AssertApproved(flow, store);
                return;
            }

            if (flow.Screen == FlowScreen.Confirm)
            {
                AssertStillAsking(flow, store);
                Tap(flow, FlowKey.Back);
            }

            AssertProtected(flow, store);
        }

        /// <summary>進む Tick が上限の前後でも、飛ばした区間の端でも、取消は失われない。</summary>
        [Test]
        public void CancelAtTheEdgeOfTheSkippedSpan(
            [Values(-1, 0, 1, 60)] int over, [Values("start", "beforeEnd", "end", "afterEnd")] string place, [Values] bool clickAnswer)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            var end = flow.TimeOf(flow.Tick + System.Math.Max(over, 1));
            var time = place switch { "start" => start, "beforeEnd" => end - 0.0005, "end" => end, _ => end + 0.0005 };
            Press(flow, time, FlowKey.Back);
            var last = flow.TimeOf(flow.Tick + Limit + over);
            if (clickAnswer) { flow.Click(last - 0.0005, flow.ScreenVersion, 1, start); }
            else { Press(flow, last - 0.0005, FlowKey.Confirm, B); }
            var before = flow.Tick;
            flow.Advance(last + 0.001);
            Assert.That(flow.Tick - before, Is.EqualTo(System.Math.Min(Limit, Limit + over)));
            SaveSteps.Wait(flow);
            AssertProtected(flow, store);
        }

        /// <summary>
        /// 開いた直後の 30 Tick は、飛ばした区間の取消も受け付けず、連打として待ちを延ばす。
        /// remaining は残りの待ち。late は解禁の前に押し、解禁の後に飛ばした区間で届いた取消（lateClick は離しだけが解禁の後）。
        /// </summary>
        [Test]
        public void GuardStillRefusesASkippedCancel(
            [Values(20, 1, 0)] int remaining, [Values("escape", "no", "noClick", "late", "lateClick")] string action)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, rest: false);
            SaveSteps.Wait(flow, VoxelFlow.GuardTicks - 1 - remaining);
            var start = flow.TimeOf(flow.Tick);
            var time = action == "late" ? start - 0.01 : start + 0.2;
            if (action == "no") { Press(flow, time, FlowKey.Confirm); }
            else if (action == "lateClick") { flow.Click(time, flow.ScreenVersion, 0, start - 0.01); }
            else if (action == "noClick") { flow.Click(time, flow.ScreenVersion, 0, time); }
            else { Press(flow, time, FlowKey.Back); }
            flow.Advance(start + 0.5);
            if (remaining == 0 && action is not ("late" or "lateClick"))
            {
                AssertProtected(flow, store);
                return;
            }

            AssertStillAsking(flow, store);
            if (remaining > 0)
            {
                Tap(flow, FlowKey.Down);
                SaveSteps.Wait(flow, 15);
                Tap(flow, FlowKey.Confirm);
                AssertStillAsking(flow, store);
            }

            SaveSteps.Wait(flow);
            if (flow.Cursor == 0) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
            AssertApproved(flow, store);
        }

        /// <summary>飛ばした後に改めて選び直した承認は 1 回で効く。捨てるのは飛ばした区間の承認と、曖昧な選択への決定だけ。</summary>
        [Test]
        public void AFreshAnswerStillWorks(
            [Values("click", "reselect", "blind", "settled", "approve", "approveClick", "heldEscape", "release",
                "oldScreen", "reopen", "stillHeld", "reset", "focus")] string path)
        {
            var store = new ProbeStore(_original);
            var flow = SaveSteps.NewFlow(store);
            if (path == "heldEscape") { Key(flow, Now(flow), FlowKey.Back, true); }
            var titleVersion = flow.ScreenVersion;
            SaveSteps.Pick(flow, Texts.NewWorld);
            SaveSteps.Wait(flow);
            Tap(flow, FlowKey.Down);
            if (path == "release")
            {
                Key(flow, Now(flow), FlowKey.Up, true);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.Zero);
            }

            var start = flow.TimeOf(flow.Tick);
            var at = start + 0.3;
            switch (path)
            {
                case "approve": Press(flow, at, FlowKey.Confirm); break;
                case "approveClick": flow.Click(at, flow.ScreenVersion, 1, at); break;
                case "heldEscape": Key(flow, at, FlowKey.Back, true); break;
                case "release": Key(flow, at, FlowKey.Up, false); break;
                case "oldScreen": flow.Click(at, titleVersion, 0, at); break;
                case "reopen": Press(flow, at, FlowKey.Back); break;
                case "stillHeld": Key(flow, at, FlowKey.Back, true); break;
                default: Press(flow, at, FlowKey.Up); break;
            }

            flow.Advance(start + 0.6);
            if (path is "reopen" or "stillHeld")
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                SaveSteps.Pick(flow, Texts.NewWorld);
                SaveSteps.Wait(flow);
                if (path == "stillHeld")
                {
                    // 押したままの Esc は次の確認を取り消さない。離して押し直すと取り消す。
                    Key(flow, Now(flow), FlowKey.Back, true);
                    flow.StepOneTick();
                    AssertStillAsking(flow, store);
                    Key(flow, Now(flow), FlowKey.Back, false);
                    flow.StepOneTick();
                    Press(flow, Now(flow), FlowKey.Back);
                    flow.StepOneTick();
                    AssertProtected(flow, store);
                    return;
                }

                Tap(flow, FlowKey.Down);
            }

            AssertStillAsking(flow, store);
            switch (path)
            {
                case "click":
                    flow.Click(Now(flow), flow.ScreenVersion, 1, Now(flow));
                    flow.StepOneTick();
                    AssertApproved(flow, store);
                    return;
                case "release":
                    Tap(flow, FlowKey.Down);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Up, A);
                    Assert.That(flow.Cursor, Is.Zero, "離した後の押し直し");
                    Tap(flow, FlowKey.Down);
                    break;
                case "settled":
                    SaveSteps.Wait(flow);
                    Tap(flow, FlowKey.Up);
                    Tap(flow, FlowKey.Down);
                    break;
                case "blind":
                case "reselect":
                case "reset":
                case "focus":
                    if (path == "reset") { flow.ResetInput(); }
                    if (path == "focus")
                    {
                        flow.FocusLost();
                        Assert.That(flow.Cursor, Is.Zero, "選択は「やめる」へ戻る");
                        Tap(flow, FlowKey.Down);
                    }

                    if (path == "blind") { Tap(flow, FlowKey.Up); Tap(flow, FlowKey.Down); }
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Confirm);
                    AssertStillAsking(flow, store);
                    Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
                    Tap(flow, FlowKey.Down);
                    break;
            }

            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            AssertApproved(flow, store);
        }

        /// <summary>選び直して始めた同意も最初の保存の 1 回だけ。失敗したら、確かめ直すまで元のセーブを守る。</summary>
        [Test]
        public void ConsentAfterASkipIsStillUsedOnce()
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Up);
            flow.Advance(start + 0.6);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            store.WriteFailure = SaveSteps.Locked;
            Assert.That(flow.SaveNow(), Is.False);
            store.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.False, "同意は使い切っている");
            Assert.That((store.SuccessfulWrites, store.Memory.Content), Is.EqualTo((0, _original)));
            SaveSteps.Pause(flow, Texts.Save);
            SaveSteps.Yes(flow);
            Assert.That((store.SuccessfulWrites, store.DeleteCalls, store.Memory.Content),
                Is.EqualTo((1, 0, SaveSteps.Encode(flow.Run!))));
        }

        /// <summary>1 台目の Esc を押したままでも、2 台目の Esc は飛ばした区間で取り消す。</summary>
        [Test]
        public void AnotherKeyboardCancelsInTheSkippedSpan()
        {
            var store = new ProbeStore(_original);
            var flow = SaveSteps.NewFlow(store);
            Key(flow, Now(flow), FlowKey.Back, true);
            SaveSteps.Pick(flow, Texts.NewWorld);
            SaveSteps.Wait(flow);
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Back, B);
            Press(flow, start + 0.59, FlowKey.Confirm, 3);
            flow.Advance(start + 0.6);
            AssertProtected(flow, store);
        }

        /// <summary>飛ばした区間でも、同じ時刻の入力は登録した順に扱う。</summary>
        [Test]
        public void SameTimeKeepsTheRegisteredOrder([Values] bool directionFirst)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store);
            var start = flow.TimeOf(flow.Tick);
            if (directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            Press(flow, start + 0.3, FlowKey.Confirm, B);
            if (!directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            flow.Advance(start + 0.6);
            if (directionFirst) { AssertStillAsking(flow, store); }
            else { AssertProtected(flow, store); }
        }

        /// <summary>前の確認で残った曖昧さは、次の確認の取消を妨げない。</summary>
        [Test]
        public void TheNextQuestionStartsClean()
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Down);
            flow.Advance(start + 0.6);
            Tap(flow, FlowKey.Back);
            SaveSteps.Pick(flow, Texts.NewWorld);
            SaveSteps.Wait(flow);
            start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Confirm);
            flow.Advance(start + 0.6);
            AssertProtected(flow, store);
        }

        /// <summary>前の確認へ向けた取消は、開き直した確認を閉じない。</summary>
        [Test]
        public void ACancelForTheOldQuestionDoesNotCloseTheNewOne()
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store);
            var version = flow.ScreenVersion;
            Tap(flow, FlowKey.Back);
            SaveSteps.Pick(flow, Texts.NewWorld);
            SaveSteps.Wait(flow);
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            flow.Click(start + 0.3, version, 0, start + 0.3);
            flow.Advance(start + 0.6);
            AssertStillAsking(flow, store);
            Tap(flow, FlowKey.Confirm);
            AssertApproved(flow, store);
        }

        /// <summary>同じ入力を、どう分けて進めても承認にならない。</summary>
        [Test]
        public void NoSplitTurnsACancelIntoAnApproval(
            [Values("escape", "direction", "directionNo")] string action, [Values(1, 2, 3, 4, 5, 6)] int seed)
        {
            var random = new System.Random(seed);
            for (var round = 0; round < 10; round++)
            {
                var store = new ProbeStore(_original);
                var flow = Ask(store, yes: true);
                var start = flow.TimeOf(flow.Tick);
                Press(flow, start + 0.3, action == "escape" ? FlowKey.Back : FlowKey.Up);
                if (action == "directionNo") { Press(flow, start + 0.31, FlowKey.Confirm); }
                Press(flow, start + 0.6, FlowKey.Confirm, B);
                for (var time = start; time < start + 0.7;)
                {
                    time += random.Next(1, 30) / 60d;
                    flow.Advance(time);
                }

                Assert.That((flow.Run == null, store.WriteCalls, store.Memory.Content), Is.EqualTo((true, 0, _original)));
            }
        }

        /// <summary>保存せずに出る確認でも、取消が残って今の世界を失わず、その後の達成と自動保存が働く。</summary>
        [Test]
        public void SkippedCancelKeepsTheCurrentRun()
        {
            var store = new ProbeStore(SaveSteps.AlmostDone());
            var flow = SaveSteps.Continue(store);
            var run = flow.Run;
            store.WriteFailure = SaveSteps.Locked;
            SaveSteps.Pause(flow, Texts.Save);
            SaveSteps.Pause(flow, Texts.LeaveWithoutSaving);
            store.WriteFailure = null;
            SaveSteps.AssertAsking(flow);
            SaveSteps.Wait(flow);
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Back);
            Press(flow, start + 0.59, FlowKey.Confirm, B);
            flow.Advance(start + 0.6);
            Assert.That((flow.Screen, flow.Run), Is.EqualTo((FlowScreen.Paused, run)));
            Assert.That((store.SuccessfulWrites, flow.HasUnsaved), Is.EqualTo((0, true)));
            SaveSteps.Wait(flow);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            SaveSteps.Wait(flow);
            SaveSteps.Achieve(flow);
            Assert.That((store.SuccessfulWrites, store.DeleteCalls, flow.HasUnsaved), Is.EqualTo((1, 0, false)));
        }

        /// <summary>
        /// 方向だけが飛ばされて、取消のつもりの決定が後の Tick で届いても、それより前に押し始めた承認のクリックは効かない。
        /// 「やめる」に戻った画面を描くまでに押した物も同じ。描いた後に押し直したクリック（fresh）は効く。
        /// </summary>
        [Test]
        public void AnOlderClickDoesNotOutliveTheAmbiguousNo(
            [Values("beforeEnd", "end", "afterEnd", "nextFrame")] string enter,
            [Values("before", "sameTime", "unseen", "fresh")] string pressed,
            [Values("same", "reversed", "split", "normal")] string advance,
            [Values("same", "other", "leftSpace")] string keys)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            var version = flow.ScreenVersion;
            var end = start + (52 / 60d);
            var no = enter switch { "beforeEnd" => end - 0.0005, "end" => end, "afterEnd" => end + 0.0005, _ => start + 1.03 };
            var down = pressed switch { "before" => start + 0.01, "sameTime" => no, "unseen" => no + 0.0005, _ => start + 1.2 };
            var up = start + (pressed == "fresh" || advance == "split" ? 1.25 : enter == "nextFrame" ? 1.05 : 1.0075);
            if (advance == "reversed") { flow.Click(up, version, 1, down); }
            Press(flow, start + 0.5, keys == "leftSpace" ? FlowKey.Left : FlowKey.Up);
            Press(flow, no, keys == "leftSpace" ? FlowKey.Jump : FlowKey.Confirm, keys == "same" ? A : B);
            if (advance is "same" or "normal") { flow.Click(up, version, 1, down); }
            if (advance != "normal")
            {
                var before = flow.Tick;
                flow.Advance(start + 1.008);
                Assert.That(flow.Tick - before, Is.EqualTo(Limit), "Tick を飛ばしている");
                if (advance == "split") { flow.Click(up, version, 1, down); }
                flow.Advance(start + 1.1);
            }

            SaveSteps.Wait(flow, 70);
            if (pressed == "fresh" && advance != "normal")
            {
                AssertApproved(flow, store);
                return;
            }

            if (flow.Screen == FlowScreen.Confirm) { Tap(flow, FlowKey.Back); }
            AssertProtected(flow, store);
        }

        /// <summary>保持と区別できない方向の通知の後も、決定と同じ時刻の押下まで同じ。「やめる」のクリックは、前から押していても取消になる。</summary>
        [Test]
        public void AnOlderClickDoesNotOutliveAnUncertainNotice([Values] bool sameTime)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: true);
            var start = Now(flow);
            var pressed = sameTime ? start + 0.002 : start;
            flow.UncertainDirection(start + 0.001);
            Press(flow, start + 0.002, FlowKey.Confirm);
            flow.StepOneTick();
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 0)));
            flow.Click(Now(flow), flow.ScreenVersion, 1, pressed);
            flow.StepOneTick();
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Confirm, 0)));
            flow.Click(Now(flow), flow.ScreenVersion, 0, pressed);
            flow.StepOneTick();
            SaveSteps.Wait(flow, 70);
            AssertProtected(flow, store);
        }

        /// <summary>解禁の前に押した決定は、曖昧な選択への決定にも数えない。解禁の後に押し始めたクリックは効く。</summary>
        [Test]
        public void ALateRefusedEnterDoesNotVoidTheClick()
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, rest: false);
            flow.UncertainDirection(Now(flow));
            SaveSteps.Wait(flow, VoxelFlow.GuardTicks - 1);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start - 0.01, FlowKey.Confirm);
            flow.Advance(start + 0.5);
            AssertStillAsking(flow, store);
            flow.Click(start + 0.51, flow.ScreenVersion, 1, start + 0.01);
            flow.Advance(start + 0.55);
            AssertApproved(flow, store);
        }

        /// <summary>
        /// 曖昧な選択への決定で「やめる」へ戻したことを、まだ描いていない間に押した方向では、選び直したことにしない（3E10-02）。
        /// straddle は決定だけが次のフレーム、atDraw は描いた時刻とちょうど同じ時刻の方向。描いた後に選び直した方向（fresh）と、その後の押し直しは効く。
        /// </summary>
        [Test]
        public void AChoiceMadeBeforeTheRedrawDoesNotApprove(
            [Values("sameTime", "sameFrame", "straddle", "atDraw", "fresh")] string when,
            [Values] bool skipped, [Values] bool otherKeyboard, [Values] bool held)
        {
            var store = new ProbeStore(_original);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            void Send(double time, FlowKey key, bool down, int device) => flow.Key(time, key, down, (int)key + 1, device);
            void Stroke(double time, FlowKey key, int device) { Send(time, key, true, device); Send(time, key, false, device); }
            var first = start + (52 / 60d) + 0.003;
            var drawn = start + 1.008;
            var direction = when switch { "sameTime" => first, "atDraw" => drawn, "fresh" => drawn + 0.02, _ => first + 0.03 };
            var answer = when switch { "sameTime" => first, "sameFrame" => first + 0.06, _ => drawn + 0.05 };
            var device = otherKeyboard ? 2 : 1;
            if (skipped) { Stroke(start + 0.5, FlowKey.Up, 1); } else { flow.UncertainDirection(first - 0.001); }
            Stroke(first, FlowKey.Confirm, 1);
            Send(direction, FlowKey.Down, true, device);
            if (!held) { Send(direction, FlowKey.Down, false, device); }
            Stroke(answer, FlowKey.Confirm, device);
            flow.Advance(start + 1.008);
            flow.Advance(start + 1.1);
            flow.Advance(start + 1.2);
            if (when != "fresh")
            {
                Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                    Is.EqualTo((FlowScreen.Confirm, 0, 0, _original)));
                if (!held) { Assert.That(flow.Cursor, Is.Zero); }
                var now = start + 1.21;
                Send(now, FlowKey.Down, false, device);
                flow.Advance(start + 1.25);
                if (flow.Cursor == 1) { Stroke(start + 1.26, FlowKey.Up, device); flow.Advance(start + 1.3); }
                Stroke(start + 1.31, FlowKey.Down, device);
                flow.Advance(start + 1.35);
                Assert.That(flow.Cursor, Is.EqualTo(1));
                Stroke(start + 1.36, FlowKey.Confirm, device);
                flow.Advance(start + 1.4);
            }

            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Play, 0, 0)));
        }
    }
}
