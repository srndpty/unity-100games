using System;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 「つくりなおす」の確認で処理落ちし、飛ばした Tick の間の取消・方向が失われて、後の承認だけが効く不具合（3E9-02）。
    /// 承認するとその場で、読めない記録を空の記録で置き換える。
    /// </summary>
    public sealed class SkippedConfirmTests
    {
        private const int A = 1;
        private const int B = 2;
        private const int Limit = 8;

        private static void Key(RallyFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + 1, device);

        private static void Press(RallyFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static void Tap(RallyFlow flow, FlowKey key, int device = B)
        {
            Press(flow, SaveSteps.Now(flow), key, device);
            flow.StepOneTick();
        }

        private static void Wait(RallyFlow flow, int ticks)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>読めない記録がある状態で、つくりなおす確認を開く。</summary>
        private static RallyFlow Ask(ProbeStore store, bool rest = true, bool yes = false)
        {
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            if (rest) { SaveSteps.Rest(flow); }
            if (yes) { Tap(flow, FlowKey.Down); Assert.That(flow.Cursor, Is.EqualTo(1)); }
            return flow;
        }

        /// <summary>確認は閉じ、読めない記録に触れていない。読み直しても守ったまま。</summary>
        private static void AssertProtected(RallyFlow flow, ProbeStore store)
        {
            Assert.That((flow.Screen, flow.IsProtected), Is.EqualTo((FlowScreen.Title, true)));
            AssertUntouched(store);
            Assert.That(SaveSteps.NewFlow(store).IsProtected, Is.True);
        }

        private static void AssertStillAsking(RallyFlow flow, ProbeStore store)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            AssertUntouched(store);
        }

        private static void AssertUntouched(ProbeStore store) =>
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, SaveSteps.Broken)));

        /// <summary>1 回だけ書いて、新しい記録として読める。</summary>
        private static void AssertRemade(RallyFlow flow, ProbeStore store)
        {
            Assert.That((flow.Screen, flow.IsProtected), Is.EqualTo((FlowScreen.Title, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls, SaveSteps.Stored(store.Memory.Content)), Is.EqualTo((1, 0, (0, 0))));
        }

        /// <summary>
        /// 飛ばした区間の取消・方向の後の承認は、1 Tick ずつ進めたときと同じく効かない。
        /// reversed は取消を承認より後に登録する。split は承認が次のフレームで届く。
        /// </summary>
        [Test]
        public void LaterApprovalDoesNotWin(
            [Values("escape", "no", "noClick", "direction", "directionNo", "roundTrip", "twoWays")] string action,
            [Values] bool clickAnswer,
            [Values("same", "reversed", "split", "normal")] string advance)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, yes: action is not ("no" or "noClick" or "roundTrip"));
            var start = flow.TimeOf(flow.Tick);
            var version = flow.MenuVersion;
            void Cancel()
            {
                switch (action)
                {
                    case "escape": Press(flow, start + 0.5, FlowKey.Back); break;
                    case "no": Press(flow, start + 0.5, FlowKey.Confirm); break;
                    case "noClick": flow.MenuClick(start + 0.5, version, 0, start + 0.5); break;
                    case "roundTrip": Press(flow, start + 0.5, FlowKey.Down); break;
                    case "twoWays":
                        Press(flow, start + 0.5, FlowKey.Down);
                        Press(flow, start + 0.51, FlowKey.Up, B);
                        Press(flow, start + 0.52, FlowKey.Down);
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
                if (clickAnswer) { flow.MenuClick(start + 1.004, version, 1, start + 0.01); }
                else { Press(flow, start + 1.004, FlowKey.Confirm, B); }
            }

            if (advance == "reversed") { Answer(); }
            Cancel();
            if (advance is "same" or "normal") { Answer(); }
            if (advance != "normal") { Skip(flow, start + 1.008); }
            if (advance == "split") { Answer(); }
            Wait(flow, 70);
            if (clickAnswer && action is "direction" or "roundTrip" && clickAnswer)
            {
                // 方向では取り消していない。承認の項目を明示的にクリックしたので作り直す。
                AssertRemade(flow, store);
                return;
            }

            if (flow.Screen == FlowScreen.RemakeConfirm)
            {
                AssertStillAsking(flow, store);
                Tap(flow, FlowKey.Back);
            }

            AssertProtected(flow, store);
        }

        private static void Skip(RallyFlow flow, double now)
        {
            var before = flow.Tick;
            flow.Advance(now);
            Assert.That(flow.Tick - before, Is.EqualTo(Limit), "Tick を飛ばしている");
        }

        /// <summary>進む Tick が上限の前後でも、飛ばした区間の端でも、取消は失われない。</summary>
        [Test]
        public void CancelAtTheEdgeOfTheSkippedSpan(
            [Values(-1, 0, 1, 60)] int over, [Values("start", "beforeEnd", "end", "afterEnd")] string place, [Values] bool clickAnswer)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            // 飛ばす区間は、上限まで進めた後。
            var from = flow.TimeOf(flow.Tick + Limit + Math.Min(over, 0));
            var last = flow.TimeOf(flow.Tick + Limit + over);
            var time = place switch { "start" => from, "beforeEnd" => last - 0.0006, "end" => last, _ => last + 0.0005 };
            Press(flow, time, FlowKey.Back);
            if (clickAnswer) { flow.MenuClick(last + 0.0007, flow.MenuVersion, 1, start); }
            else { Press(flow, last + 0.0007, FlowKey.Confirm, B); }
            var before = flow.Tick;
            flow.Advance(last + 0.001);
            Assert.That(flow.Tick - before, Is.EqualTo(Math.Min(Limit, Limit + over)));
            flow.Advance(last + 0.02);
            AssertProtected(flow, store);
        }

        /// <summary>
        /// 開いた直後の 30 Tick は、飛ばした区間でも決定を受け付けない。Esc は待ちの間でも閉じる。
        /// remaining は残りの待ち。late は解禁の前に押し、解禁の後に飛ばした区間で届いた決定（lateClick は離しだけが解禁の後）。
        /// </summary>
        [Test]
        public void EscapeWorksEvenInTheGuardButAnswersDoNot(
            [Values(20, 1, 0)] int remaining, [Values("escape", "no", "noClick", "late", "lateClick")] string action)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, rest: false);
            // 上限の Tick は待ちに数えるので、飛ばす区間の始めに残りが remaining になる。
            Wait(flow, RallyFlow.GuardTicks - 1 - Limit - remaining);
            var start = flow.TimeOf(flow.Tick);
            var unlocked = flow.TimeOf(flow.Tick + Limit);
            var time = action == "late" ? unlocked - 0.0005 : start + 0.3;
            switch (action)
            {
                case "escape": Press(flow, time, FlowKey.Back); break;
                case "lateClick": flow.MenuClick(time, flow.MenuVersion, 0, unlocked - 0.0005); break;
                case "noClick": flow.MenuClick(time, flow.MenuVersion, 0, time); break;
                default: Press(flow, time, FlowKey.Confirm); break;
            }

            Skip(flow, start + 0.5);
            if (action == "escape" || (remaining == 0 && action is not ("late" or "lateClick")))
            {
                AssertProtected(flow, store);
                return;
            }

            AssertStillAsking(flow, store);
            SaveSteps.Rest(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            AssertRemade(flow, store);
        }

        /// <summary>解禁の時刻ちょうどに押し始めた答えは、処理落ちの後でも効く。</summary>
        [Test]
        public void AnAnswerPressedAtTheUnlockIsAccepted([Values] bool click, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, rest: false);
            Tap(flow, FlowKey.Down);
            Wait(flow, RallyFlow.GuardTicks - 2);
            var pressed = flow.TimeOf(flow.Tick) + (offset * 0.0001);
            if (click) { flow.MenuClick(pressed + 0.001, flow.MenuVersion, 1, pressed); }
            else { Press(flow, pressed, FlowKey.Confirm); }
            flow.Advance(flow.TimeOf(flow.Tick) + 0.5);
            if (offset < 0) { AssertStillAsking(flow, store); }
            else { AssertRemade(flow, store); }
        }

        /// <summary>飛ばした後に改めて選び直した承認は 1 回で効く。捨てるのは飛ばした区間の承認と、曖昧な選択への決定だけ。</summary>
        [Test]
        public void AFreshAnswerStillWorks(
            [Values("click", "reselect", "blind", "settled", "approve", "approveClick", "heldEscape", "release",
                "oldScreen", "reopen", "stillHeld", "removed", "reset", "focus")] string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (path == "heldEscape") { Key(flow, SaveSteps.Now(flow), FlowKey.Back, true); }
            var titleVersion = flow.MenuVersion;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            Tap(flow, FlowKey.Down);
            if (path == "release")
            {
                Key(flow, SaveSteps.Now(flow), FlowKey.Up, true);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.Zero);
            }

            var start = flow.TimeOf(flow.Tick);
            var at = start + 0.3;
            switch (path)
            {
                case "approve": Press(flow, at, FlowKey.Confirm); break;
                case "approveClick": flow.MenuClick(at, flow.MenuVersion, 1, at); break;
                case "heldEscape": Key(flow, at, FlowKey.Back, true); break;
                case "release": Key(flow, at, FlowKey.Up, false); break;
                case "oldScreen": flow.MenuClick(at, titleVersion, 0, at); break;
                case "reopen": Press(flow, at, FlowKey.Back); break;
                case "stillHeld":
                case "removed": Key(flow, at, FlowKey.Back, true); break;
                default: Press(flow, at, FlowKey.Up); break;
            }

            Skip(flow, start + 0.6);
            if (path is "reopen" or "stillHeld" or "removed")
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Rest(flow);
                if (path != "reopen")
                {
                    // 押したままの Esc は次の確認を取り消さない。離して押し直すか、付け直した端末（別の番号）なら取り消す。
                    Key(flow, SaveSteps.Now(flow), FlowKey.Back, true);
                    flow.StepOneTick();
                    AssertStillAsking(flow, store);
                    Key(flow, SaveSteps.Now(flow), FlowKey.Back, false);
                    flow.StepOneTick();
                    Press(flow, SaveSteps.Now(flow), FlowKey.Back, path == "removed" ? 3 : A);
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
                    flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1, SaveSteps.Now(flow));
                    flow.StepOneTick();
                    AssertRemade(flow, store);
                    return;
                case "release":
                    Tap(flow, FlowKey.Down);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Up, A);
                    Assert.That(flow.Cursor, Is.Zero, "離した後の押し直し");
                    Tap(flow, FlowKey.Down);
                    break;
                case "settled":
                    SaveSteps.Rest(flow);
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
            AssertRemade(flow, store);
        }

        /// <summary>1 台目の Esc を押したままでも、2 台目の Esc は飛ばした区間で取り消す。</summary>
        [Test]
        public void AnotherKeyboardCancelsInTheSkippedSpan()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            Key(flow, SaveSteps.Now(flow), FlowKey.Back, true);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Back, B);
            Press(flow, start + 0.601, FlowKey.Confirm, 3);
            Skip(flow, start + 0.6);
            flow.Advance(start + 0.65);
            AssertProtected(flow, store);
        }

        /// <summary>飛ばした区間でも、同じ時刻の入力は登録した順に扱う。</summary>
        [Test]
        public void SameTimeKeepsTheRegisteredOrder([Values] bool directionFirst)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store);
            var start = flow.TimeOf(flow.Tick);
            if (directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            Press(flow, start + 0.3, FlowKey.Confirm, B);
            if (!directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            Skip(flow, start + 0.6);
            if (directionFirst) { AssertStillAsking(flow, store); }
            else { AssertProtected(flow, store); }
        }

        /// <summary>前の確認で残った曖昧さは次の確認の取消を妨げず、前の確認へ向けた取消は次の確認を閉じない。</summary>
        [Test]
        public void TheNextQuestionStartsClean([Values] bool oldCancel)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store);
            var version = flow.MenuVersion;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Down);
            Skip(flow, start + 0.6);
            Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            start = flow.TimeOf(flow.Tick);
            if (oldCancel) { flow.MenuClick(start + 0.3, version, 0, start + 0.3); }
            else { Press(flow, start + 0.3, FlowKey.Confirm); }
            Skip(flow, start + 0.6);
            if (oldCancel) { AssertStillAsking(flow, store); }
            else { AssertProtected(flow, store); }
        }

        /// <summary>同じ入力を、どう分けて進めても承認にならない。</summary>
        [Test]
        public void NoSplitTurnsACancelIntoAnApproval(
            [Values("escape", "direction", "directionNo")] string action, [Values(1, 2, 3, 4, 5, 6)] int seed)
        {
            var random = new Random(seed);
            for (var round = 0; round < 10; round++)
            {
                var store = new ProbeStore(SaveSteps.Broken);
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

                AssertUntouched(store);
            }
        }

        /// <summary>飛ばした区間は末を含まない。その前の承認は捨て、末ちょうどの承認は次の Tick で効く。</summary>
        [Test]
        public void AnApprovalAtTheEndIsNotSkipped([Values] bool click, [Values] bool atEnd)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, yes: true);
            var last = flow.TimeOf(flow.Tick + 30);
            var time = atEnd ? last : last - 0.0001;
            if (click) { flow.MenuClick(time, flow.MenuVersion, 1, time); }
            else { Press(flow, time, FlowKey.Confirm); }
            Skip(flow, last + 0.001);
            AssertStillAsking(flow, store);
            flow.StepOneTick();
            if (atEnd) { AssertRemade(flow, store); }
            else { AssertStillAsking(flow, store); }
        }

        /// <summary>時計の原点を替えると、飛ばした区間の曖昧さと押し始めの制限を新しい時計へ持ち越さない。</summary>
        [Test]
        public void ANewClockDoesNotInheritTheSkippedSpan([Values(0, 300)] int origin)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Up);
            Press(flow, start + 0.31, FlowKey.Confirm);
            Skip(flow, start + 0.6);
            flow.Start(origin);
            flow.StepOneTick();
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1, SaveSteps.Now(flow));
            flow.StepOneTick();
            AssertRemade(flow, store);
        }

        /// <summary>
        /// 未保存の勝敗を持ったまま処理落ちしても、取消では書かず、失わない。後の正規の承認で 1 回だけ足す。
        /// 確認の間に restored は正常な記録へ戻る、changed は別の壊れた記録に替わる、missing は消える、unreadable は読めない場合。
        /// </summary>
        [Test]
        public void PendingRecordSurvivesASkippedCancel(
            [Values("broken", "restored", "changed", "missing", "unreadable", "locked", "throws")] string storage, [Values] bool direction)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, true);
            Assert.That((flow.Screen, flow.HasUnsaved, SaveSteps.Shown(flow)), Is.EqualTo((FlowScreen.Result, true, (1, 0))));
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            Tap(flow, FlowKey.Down);
            var saved = SaveSteps.Saved(7, 3);
            switch (storage)
            {
                case "restored": store.Memory.Content = saved; break;
                case "changed": store.Memory.Content = "別の壊れた記録"; break;
                case "missing": store.Memory.Content = null; break;
                case "unreadable": store.ReadFailure = "読めない"; break;
                case "locked": store.WriteFailure = "使用中"; break;
                case "throws": store.WriteThrows = true; break;
            }

            var before = store.Memory.Content;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, direction ? FlowKey.Up : FlowKey.Back);
            Press(flow, start + 0.601, FlowKey.Confirm, B);
            Skip(flow, start + 0.6);
            flow.Advance(start + 0.65);
            Assert.That(flow.Screen, Is.EqualTo(direction ? FlowScreen.RemakeConfirm : FlowScreen.Result));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, before)));
            Assert.That((flow.HasUnsaved, SaveSteps.Shown(flow)), Is.EqualTo((true, (1, 0))));
            if (!direction)
            {
                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Rest(flow);
            }

            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Down);
            var thrown = SaveSteps.Catch(() => Tap(flow, FlowKey.Confirm));
            Assert.That((thrown != null, flow.Screen), Is.EqualTo((storage == "throws", FlowScreen.Result)));
            if (storage is "unreadable" or "locked" or "throws")
            {
                // 書けていないので失わない。原因がなくなってから確かめ直すと、1 回だけ足す。
                Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((storage == "unreadable" ? 0 : 1, before)));
                Assert.That((flow.HasUnsaved, SaveSteps.Shown(flow)), Is.EqualTo((true, (1, 0))));
                (store.ReadFailure, store.WriteFailure, store.WriteThrows) = (null, null, false);
                if (storage == "unreadable")
                {
                    SaveSteps.Choose(flow, SaveSteps.Retry);
                    AssertUntouched(store);
                }

                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Rest(flow);
                Tap(flow, FlowKey.Down);
                Tap(flow, FlowKey.Confirm);
            }

            Assert.That((store.SuccessfulWrites, store.DeleteCalls, flow.HasUnsaved), Is.EqualTo((1, 0, false)));
            Assert.That(SaveSteps.Stored(store.Memory.Content), Is.EqualTo(storage == "restored" ? (8, 3) : (1, 0)));
        }

        /// <summary>
        /// 飛ばした区間で押した方向は、前から押していた方向のリピートを引き継がない。離して押し直した方向のリピートは働く。
        /// 片方の端末で離しても、もう片方で押したままの上下は残る。
        /// </summary>
        [Test]
        public void ASkippedDirectionDoesNotRepeat([Values] bool another)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store);
            Key(flow, SaveSteps.Now(flow), FlowKey.Down, true);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var start = flow.TimeOf(flow.Tick);
            Key(flow, start + 0.3, another ? FlowKey.Down : FlowKey.Up, true, B);
            Skip(flow, start + 0.6);
            flow.TakeEvents();
            var cursor = flow.Cursor;
            Wait(flow, 90);
            Assert.That((flow.Cursor, flow.TakeEvents().Count), Is.EqualTo((cursor, 0)));
            Key(flow, SaveSteps.Now(flow), FlowKey.Down, false);
            Key(flow, SaveSteps.Now(flow), another ? FlowKey.Down : FlowKey.Up, false, B);
            flow.StepOneTick();
            Key(flow, SaveSteps.Now(flow), FlowKey.Down, true, B);
            Wait(flow, 90);
            Assert.That(flow.TakeEvents().Count, Is.GreaterThan(1), "押し直した方向のリピート");
            AssertStillAsking(flow, store);
        }

        /// <summary>取消で確認が閉じても、通信の状態・送る物・試合と設定は、何も押さなかったときと変わらない。</summary>
        [Test]
        public void ASkippedCancelLeavesTheMatchAlone()
        {
            (RallyFlow Flow, RallyFlow Peer) Ready()
            {
                var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
                var peer = SaveSteps.NewFlow(new ProbeStore());
                SaveSteps.Begin(flow);
                SaveSteps.Begin(peer, MatchMode.Guest);
                SaveSteps.Play(flow, peer, true);
                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Rest(flow);
                flow.TakeOutgoing();
                return (flow, peer);
            }

            var (cancelled, first) = Ready();
            var (untouched, second) = Ready();
            var start = cancelled.TimeOf(cancelled.Tick);
            Assert.That(untouched.TimeOf(untouched.Tick), Is.EqualTo(start));
            Press(cancelled, start + 0.3, FlowKey.Back);
            Skip(cancelled, start + 0.6);
            Skip(untouched, start + 0.6);
            Assert.That((cancelled.Screen, untouched.Screen), Is.EqualTo((FlowScreen.Result, FlowScreen.RemakeConfirm)));
            for (var i = 0; i < 60; i++)
            {
                SaveSteps.Exchange(first, cancelled);
                SaveSteps.Exchange(second, untouched);
                var (left, right) = (cancelled.TakeOutgoing(), untouched.TakeOutgoing());
                Assert.That(left.Count, Is.EqualTo(right.Count));
                foreach (var (from, to, packets) in new[] { (cancelled, first, left), (untouched, second, right) })
                {
                    foreach (var packet in packets) { SaveSteps.Deliver(packet, from, to); }
                }

                foreach (var flow in new[] { cancelled, untouched, first, second }) { flow.StepOneTick(); }
                Assert.That((cancelled.UsesUdp, cancelled.Mode, cancelled.NetworkAttempt, cancelled.Session.Hash(), cancelled.Session.CurrentTick, cancelled.HashMismatch),
                    Is.EqualTo((untouched.UsesUdp, untouched.Mode, untouched.NetworkAttempt, untouched.Session.Hash(), untouched.Session.CurrentTick, untouched.HashMismatch)));
            }

            Assert.That((cancelled.HasUnsaved, SaveSteps.Shown(cancelled), SaveSteps.Link(cancelled)),
                Is.EqualTo((true, (1, 0), SaveSteps.Link(untouched))));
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
            [Values("same", "other")] string keys)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            var version = flow.MenuVersion;
            var end = start + 1;
            var no = enter switch { "beforeEnd" => end - 0.0005, "end" => end, "afterEnd" => end + 0.0005, _ => start + 1.03 };
            var down = pressed switch { "before" => start + 0.01, "sameTime" => no, "unseen" => no + 0.0005, _ => start + 1.2 };
            var up = start + (pressed == "fresh" || advance == "split" ? 1.25 : enter == "nextFrame" ? 1.05 : 1.0075);
            if (advance == "reversed") { flow.MenuClick(up, version, 1, down); }
            flow.Key(start + 0.5, FlowKey.Up, true, 8, 1);
            flow.Key(start + 0.5, FlowKey.Up, false, 8, 1);
            flow.Key(no, FlowKey.Confirm, true, 12, keys == "same" ? 1 : 2);
            flow.Key(no, FlowKey.Confirm, false, 12, keys == "same" ? 1 : 2);
            if (advance is "same" or "normal") { flow.MenuClick(up, version, 1, down); }
            if (advance != "normal")
            {
                var before = flow.Tick;
                flow.Advance(start + 1.008);
                Assert.That(flow.Tick - before, Is.EqualTo(8), "Tick を飛ばしている");
                if (advance == "split") { flow.MenuClick(up, version, 1, down); }
                flow.Advance(start + 1.1);
            }

            SaveSteps.Rest(flow);
            if (pressed == "fresh" && advance != "normal")
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, SaveSteps.NewFlow(store).IsProtected), Is.EqualTo((1, 0, false)));
                return;
            }

            if (flow.Screen == FlowScreen.RemakeConfirm) { SaveSteps.Tap(flow, FlowKey.Back); }
            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                Is.EqualTo((FlowScreen.Title, 0, 0, SaveSteps.Broken)));
        }

        /// <summary>保持と区別できない方向の通知の後も、決定と同じ時刻の押下まで同じ。「やめる」のクリックは、前から押していても取消になる。</summary>
        [Test]
        public void AnOlderClickDoesNotOutliveAnUncertainNotice([Values] bool sameTime)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, FlowKey.Down);
            var start = SaveSteps.Now(flow);
            var pressed = sameTime ? start + 0.002 : start;
            flow.UncertainDirection(start + 0.001);
            flow.Key(start + 0.002, FlowKey.Confirm, true, 12, 1);
            flow.Key(start + 0.002, FlowKey.Confirm, false, 12, 1);
            flow.StepOneTick();
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1, pressed);
            flow.StepOneTick();
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 0, pressed);
            flow.StepOneTick();
            SaveSteps.Rest(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                Is.EqualTo((FlowScreen.Title, 0, 0, SaveSteps.Broken)));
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
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = Ask(store, yes: true);
            var start = flow.TimeOf(flow.Tick);
            void Send(double time, FlowKey key, bool down, int device) => flow.Key(time, key, down, (int)key + 1, device);
            void Stroke(double time, FlowKey key, int device) { Send(time, key, true, device); Send(time, key, false, device); }
            var first = start + 1 + 0.003;
            var drawn = start + 1.1;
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
                    Is.EqualTo((FlowScreen.RemakeConfirm, 0, 0, SaveSteps.Broken)));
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

            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, 1, 0)));
        }
    }
}
