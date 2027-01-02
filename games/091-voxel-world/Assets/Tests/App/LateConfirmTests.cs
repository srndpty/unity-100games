using System;
using System.Collections.Generic;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 確認の画面で、遅れて届いた決定が黙って捨てられ、「やめる」のつもりの決定の後の操作が承認になる不具合（3E10-11）。
    /// 遅れた決定は承認には使わない。押した時に「やめる」だったと分かれば取消にし、分からなければ「やめる」へ戻して、
    /// 描き直した後の選び直しを求める。描き直す前に押した方向では、選び直したことにしない（3E10-13）。
    /// </summary>
    public sealed class LateConfirmTests
    {
        private const int A = 1;
        private const int B = 2;

        private static readonly string[] _kinds = { "NewValid", "OverValid", "OverBroken", "OverTitle", "Leave", "ResultNew", "ResultLeave" };

        private static double Now(VoxelFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Key(VoxelFlow flow, double time, FlowKey key, bool down, int device) =>
            flow.Key(time, key, down, (int)key + 1, device);

        private static void Press(VoxelFlow flow, double time, FlowKey key, int device = B)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        /// <summary>1 フレーム（1 Tick）進めて描く。返すのは描いた時刻。</summary>
        private static double Frame(VoxelFlow flow)
        {
            var drawn = flow.TimeOf(flow.Tick + 1) + 0.0001;
            flow.Advance(drawn);
            return drawn;
        }

        private static void Tap(VoxelFlow flow, FlowKey key)
        {
            Press(flow, Now(flow), key);
            Frame(flow);
        }

        private static void ClickYes(VoxelFlow flow, double completed, double pressed) =>
            flow.Click(completed, flow.ScreenVersion, 1, pressed);

        private static FocusConfirmTests.Case Ask(string kind, bool yes, bool rest = true)
        {
            var c = FocusConfirmTests.Case.Make(kind);
            c.Ask(rest);
            Frame(c.Flow);
            if (yes)
            {
                Tap(c.Flow, FlowKey.Down);
                Assert.That(c.Flow.Cursor, Is.EqualTo(1));
            }

            return c;
        }

        /// <summary>確認が残り、「やめる」へ戻っている。続く答えは、描き直した後に選び直した承認だけが 1 回で効く。</summary>
        private static void AssertAsksAgain(FocusConfirmTests.Case c, string then, double oldPress)
        {
            var flow = c.Flow;
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            switch (then)
            {
                case "enter":
                    Tap(flow, FlowKey.Confirm);
                    c.AssertNotApproved();
                    return;
                case "escape":
                    Tap(flow, FlowKey.Back);
                    c.AssertCancelled();
                    return;
                case "oldClick":
                    ClickYes(flow, Now(flow), oldPress);
                    Frame(flow);
                    c.AssertStillAsking();
                    return;
                case "click":
                    ClickYes(flow, Now(flow), Now(flow));
                    Frame(flow);
                    break;
                default:
                    Tap(flow, FlowKey.Down);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Confirm);
                    break;
            }

            c.AssertApproved();
        }

        /// <summary>「やめる」を選んでいる間の、遅れて届いた決定は取消。届いた順ではなく、押した時刻の順に効かせる。</summary>
        [Test]
        public void ALateDecisionOnNoCancels(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("keys", "sameTime", "directionSplit", "click", "aroundPress", "stall", "twice")] string next,
            [Values] bool registeredLast)
        {
            if (next == "sameTime" && registeredLast) { Assert.Pass("同じ時刻は登録した順なので、別に確かめる"); }
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var now = Now(flow) + (next == "stall" ? 0.2 : 0);
            if (!registeredLast) { flow.LateConfirm(now); }
            switch (next)
            {
                case "sameTime":
                    Press(flow, now, FlowKey.Down);
                    Press(flow, now, FlowKey.Confirm);
                    break;
                case "directionSplit":
                    Press(flow, now + 0.001, FlowKey.Down);
                    break;
                case "click":
                    ClickYes(flow, now + 0.002, now + 0.001);
                    break;
                case "aroundPress":
                    ClickYes(flow, now + 0.002, now - 0.0005);
                    break;
                case "twice":
                    flow.LateConfirm(now);
                    break;
                default:
                    Press(flow, now + 0.001, FlowKey.Down);
                    Press(flow, now + 0.002, FlowKey.Confirm);
                    break;
            }

            if (registeredLast) { flow.LateConfirm(now); }
            if (next == "stall") { flow.Advance(now + 0.6); }
            else { Frame(flow); }
            if (next == "directionSplit") { Tap(flow, FlowKey.Confirm); }
            c.AssertCancelled();
        }

        /// <summary>「はい」を選んでいる間の、遅れて届いた決定は、何度届いても何も起こさない。今の決定・クリックは 1 回で承認する。</summary>
        [Test]
        public void ALateDecisionOnYesDoesNothing(
            [ValueSource(nameof(_kinds))] string kind, [Values(1, 3)] int times, [Values("none", "keys", "click")] string answer)
        {
            var c = Ask(kind, yes: true);
            var flow = c.Flow;
            for (var i = 0; i < times; i++)
            {
                flow.LateConfirm(Now(flow));
                Frame(flow);
                c.AssertStillAsking();
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (answer == "none")
            {
                Tap(flow, FlowKey.Back);
                c.AssertCancelled();
                return;
            }

            if (answer == "click")
            {
                ClickYes(flow, Now(flow), Now(flow));
                Frame(flow);
            }
            else { Tap(flow, FlowKey.Confirm); }
            c.AssertApproved();
        }

        /// <summary>押した時に何を選んでいたか分からない決定は、取消だったかもしれないので、確認を残して選び直しを求める。</summary>
        [Test]
        public void ADecisionWithAnUnknownChoiceAsksAgain(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("doubt", "doubtSameTime", "doubtSameTimeReversed", "doubtOnNo", "many", "directionFirst", "directionSameTime",
                "doubtLater", "directionLater", "directionLaterSameTime", "doubtBetween", "olderOnTime", "olderInStall", "stall")] string how,
            [Values("enter", "escape", "oldClick", "click", "keys")] string then)
        {
            var c = Ask(kind, yes: how is not ("doubtOnNo" or "directionFirst" or "directionSameTime" or "olderOnTime" or "olderInStall"));
            var flow = c.Flow;
            var now = Now(flow);
            switch (how)
            {
                case "doubtSameTime":
                    flow.UncertainDirection(now);
                    flow.LateConfirm(now);
                    break;
                case "doubtSameTimeReversed":
                    flow.LateConfirm(now);
                    flow.UncertainDirection(now);
                    break;
                case "many":
                    flow.UncertainDirection(now);
                    flow.LateConfirm(now + 0.001);
                    flow.UncertainDirection(now + 0.002);
                    flow.LateConfirm(now + 0.003);
                    flow.LateConfirm(now + 0.0005);
                    break;
                case "directionFirst":
                case "directionSameTime":
                    Press(flow, now + 0.001, FlowKey.Down);
                    Frame(flow);
                    flow.LateConfirm(how == "directionFirst" ? now : now + 0.001);
                    break;
                case "doubtLater":
                case "directionLater":
                    flow.LateConfirm(now + 0.002);
                    Frame(flow);
                    if (how == "doubtLater") { flow.UncertainDirection(now); }
                    else { Press(flow, now, FlowKey.Up); }
                    break;
                case "directionLaterSameTime":
                    flow.LateConfirm(now + 0.002);
                    Frame(flow);
                    Press(flow, now + 0.002, FlowKey.Up);
                    break;
                case "doubtBetween":
                    // 遅れた決定どうしも前後して届く。方向は、新しい方の決定より前ならよい。
                    flow.LateConfirm(now + 0.003);
                    Frame(flow);
                    flow.LateConfirm(now + 0.001);
                    Frame(flow);
                    flow.UncertainDirection(now + 0.002);
                    break;
                case "olderOnTime":
                case "olderInStall":
                    // 別の端末の決定が、後から押した方向より遅れて届く。端末ごとには古くないので、ふつうの決定として届く。
                    Press(flow, now + 0.001, FlowKey.Down, A);
                    Frame(flow);
                    Press(flow, now, FlowKey.Confirm, B);
                    break;
                case "stall":
                    Press(flow, now + 0.2, FlowKey.Up, A);
                    flow.LateConfirm(now + 0.25);
                    break;
                default:
                    flow.UncertainDirection(now);
                    flow.LateConfirm(now + 0.001);
                    break;
            }

            var press = Now(flow);
            if (how is "stall" or "olderInStall")
            {
                // 飛ばした後の Tick の端数をそろえ、次の操作を必ず描いた後の時刻にする。
                flow.Advance(now + 0.8);
                Frame(flow);
            }
            else { Frame(flow); }
            if (how == "stall" && then is "enter" or "keys") { for (var i = 0; i < 31; i++) { Frame(flow); } }
            AssertAsksAgain(c, then, press);
        }

        /// <summary>そのまま決定だけを押す組は全ての確認で、ほかの締めくくりは上書きと破棄の 2 つで確かめる。</summary>
        private static IEnumerable<object[]> RedrawCases()
        {
            foreach (var kind in _kinds)
            {
                foreach (var doubt in new[] { "direction", "decision", "older", "reset" })
                {
                    foreach (var early in new[] { "down", "up", "downTwice", "downHeld", "downEnter", "enter", "enterTwice", "click" })
                    {
                        foreach (var then in kind is "OverValid" or "Leave" ? new[] { "enter", "enterTwice", "no", "keys", "click", "escape" } : new[] { "enter" })
                        {
                            yield return new object[] { kind, doubt, early, false, then };
                            yield return new object[] { kind, doubt, early, true, then };
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 選択が曖昧になった結果を描く前に押した方向・決定・クリックは、いつ届いても選び直しにならない（3E10-13）。
        /// 途中で選択を直さずに、捨てた直後の選択と、そのまま決定だけを押した結果の両方を確かめる。
        /// </summary>
        [TestCaseSource(nameof(RedrawCases))]
        public void NothingPressedBeforeTheRedrawChoosesYes(string kind, string doubt, string early, bool deliveredAfter, string then)
        {
            var c = Ask(kind, yes: true);
            var flow = c.Flow;
            var now = Now(flow);
            if (doubt == "older")
            {
                flow.LateConfirm(now);
                Frame(flow);
                flow.UncertainDirection(now - 0.0001);
                now = Now(flow);
            }
            else
            {
                flow.UncertainDirection(now);
                if (doubt == "decision") { flow.LateConfirm(now + 0.0005); }
            }

            if (doubt == "reset") { flow.ResetInput(); }
            void Early()
            {
                var key = early == "up" ? FlowKey.Up : FlowKey.Down;
                if (early == "click") { ClickYes(flow, now + 0.003, now + 0.002); }
                else if (early.StartsWith("enter", StringComparison.Ordinal))
                {
                    Press(flow, now + 0.002, FlowKey.Confirm);
                    if (early == "enterTwice") { Press(flow, now + 0.003, FlowKey.Confirm); }
                }
                else
                {
                    Key(flow, now + 0.002, key, true, B);
                    if (early != "downHeld") { Key(flow, now + 0.002, key, false, B); }
                    if (early == "downTwice") { Press(flow, now + 0.003, key); }
                    if (early == "downEnter") { Press(flow, now + 0.003, FlowKey.Confirm); }
                }
            }

            if (!deliveredAfter) { Early(); }
            Frame(flow);
            if (deliveredAfter)
            {
                Early();
                Frame(flow);
            }

            // 曖昧な方向だけなら、明示的なクリックは描く前でも効く（これまでと同じ）。
            if (early == "click" && (doubt is "direction" or "reset"))
            {
                c.AssertApproved();
                return;
            }

            c.AssertStillAsking();
            var kept = doubt is "direction" or "reset" && !early.EndsWith("nter", StringComparison.Ordinal) && early != "enterTwice";
            Assert.That(flow.Cursor, Is.EqualTo(kept ? 1 : 0), "描く前の操作では選択が動かない");
            if (early == "downHeld") { Key(flow, Now(flow), FlowKey.Down, false, B); Frame(flow); }
            switch (then)
            {
                case "enter":
                    Tap(flow, FlowKey.Confirm);
                    c.AssertNotApproved();
                    return;
                case "enterTwice":
                    // 断るのは 1 回だけ。描いた「やめる」を見て押した決定は取消になる。
                    Tap(flow, FlowKey.Confirm);
                    if (flow.Screen == FlowScreen.Confirm) { Tap(flow, FlowKey.Confirm); }
                    c.AssertCancelled();
                    return;
                case "no":
                    // 描いた後に「やめる」を選び直した決定は、1 回で取消になる。
                    if (!kept) { Tap(flow, FlowKey.Down); }
                    Tap(flow, FlowKey.Up);
                    Assert.That(flow.Cursor, Is.Zero);
                    Tap(flow, FlowKey.Confirm);
                    c.AssertCancelled();
                    return;
                case "escape":
                    Tap(flow, FlowKey.Back);
                    c.AssertCancelled();
                    return;
                case "click":
                    ClickYes(flow, Now(flow), Now(flow));
                    Frame(flow);
                    break;
                default:
                    // 残した「はい」からは、見えているとおりに動く。一度「やめる」へ動かしてから選ぶ。
                    if (kept) { Tap(flow, FlowKey.Up); }
                    Assert.That(flow.Cursor, Is.Zero);
                    Tap(flow, FlowKey.Down);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Confirm);
                    break;
            }

            c.AssertApproved();
        }

        /// <summary>端で止まった方向は選択を動かしていない。それより前に押した遅れた決定も、選んでいたとおりに扱う。</summary>
        [Test]
        public void ADirectionStoppedAtTheEndIsNotAMove([ValueSource(nameof(_kinds))] string kind, [Values] bool yes)
        {
            var c = Ask(kind, yes);
            var flow = c.Flow;
            var press = Now(flow);
            Press(flow, press + 0.001, yes ? FlowKey.Down : FlowKey.Up);
            Frame(flow);
            flow.LateConfirm(press);
            Frame(flow);
            if (!yes)
            {
                c.AssertCancelled();
                return;
            }

            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>端で止まって選択が動かなかった方向の後でも、描き直す前に押した決定は取消に数えない。</summary>
        [Test]
        public void ADecisionFromBeforeTheRedrawStaysUnknown([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: true);
            var flow = c.Flow;
            flow.UncertainDirection(Now(flow));
            flow.LateConfirm(Now(flow) + 0.001);
            var before = Now(flow) + 0.002;
            Frame(flow);
            Tap(flow, FlowKey.Up);
            Assert.That(flow.Cursor, Is.Zero);
            flow.LateConfirm(before);
            Frame(flow);
            c.AssertStillAsking();
        }

        /// <summary>
        /// 091 の確認は端で止まるので、リピートだけでは「はい」へ戻らない。別の端末が押したままの「上」のリピートで
        /// 「やめる」へ動いた後、動く前（「はい」）に押した決定が遅れて届いたら、取消とは言えないので選び直しを求める。
        /// </summary>
        [Test]
        public void ALateDecisionAcrossARepeat(
            [ValueSource(nameof(_kinds))] string kind, [Values("before", "atNo", "onNo", "chosenAgain")] string when,
            [Values("enter", "escape", "oldClick", "click", "keys")] string then)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Up, true, A);
            Frame(flow);
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            while (flow.Cursor == 1) { Frame(flow); }
            var no = flow.TimeOf(flow.Tick);
            if (when == "chosenAgain")
            {
                Tap(flow, FlowKey.Down);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            var press = Now(flow);
            flow.LateConfirm(when switch { "before" => no - 0.002, "atNo" => no, _ => no + 0.0005 });
            Frame(flow);
            if (when == "onNo")
            {
                c.AssertCancelled();
                return;
            }

            Key(flow, Now(flow), FlowKey.Up, false, A);
            Frame(flow);
            AssertAsksAgain(c, then, press);
        }

        /// <summary>リピートで選択が動いても、選び直したことにしない。曖昧なままの決定は承認にならない。</summary>
        [Test]
        public void ARepeatIsNotAnExplicitChoice([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Down, true, A);
            Frame(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.UncertainDirection(Now(flow));
            var start = flow.Tick;
            do { Frame(flow); } while (flow.Tick < start + 14 || flow.Cursor == 0);
            Assert.That(flow.Tick, Is.LessThan(start + 40));
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero);
            Key(flow, Now(flow), FlowKey.Down, false, A);
            Frame(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>同じ時刻の操作は登録した順。方向と今の決定がそろった後の、同じ時刻の遅れた決定は、成立した承認を変えない。</summary>
        [Test]
        public void OperationsAtTheSameTimeKeepTheirOrder([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var now = Now(c.Flow);
            Press(c.Flow, now, FlowKey.Down);
            Press(c.Flow, now, FlowKey.Confirm);
            c.Flow.LateConfirm(now);
            Frame(c.Flow);
            c.AssertApproved();
        }

        /// <summary>「やめる」へ戻した後は、押したままの方向のリピートで「はい」へ動かない。</summary>
        [Test]
        public void AHeldDirectionDoesNotUndoTheReset([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Down, true, A);
            Frame(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.UncertainDirection(Now(flow));
            flow.LateConfirm(Now(flow) + 0.001);
            for (var i = 0; i < 60; i++)
            {
                Frame(flow);
                Assert.That(flow.Cursor, Is.Zero);
            }

            Tap(flow, FlowKey.Confirm);
            c.AssertNotApproved();
        }

        /// <summary>答えと同じ Tick に届いた決定が、答えの後の画面を選ばない。</summary>
        [Test]
        public void ALateDecisionDoesNotReachTheNextScreen([ValueSource(nameof(_kinds))] string kind, [Values] bool approve)
        {
            (FlowScreen, int, int) Answer(bool late)
            {
                var c = Ask(kind, yes: approve);
                var flow = c.Flow;
                var now = Now(flow);
                Press(flow, now, approve ? FlowKey.Confirm : FlowKey.Back);
                if (late) { flow.LateConfirm(now + 0.001); }
                Frame(flow);
                var result = (flow.Screen, flow.Cursor, flow.ScreenVersion);
                if (approve) { c.AssertApproved(); }
                else { c.AssertCancelled(); }
                return result;
            }

            Assert.That(Answer(late: true), Is.EqualTo(Answer(late: false)));
        }

        /// <summary>確認の外では、遅れた決定を受けない。</summary>
        [Test]
        public void ALateDecisionOutsideAQuestionIsIgnored([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Tap(flow, FlowKey.Back);
            for (var i = 0; i < 40; i++) { Frame(flow); }
            for (var i = 0; i < 9 && flow.Cursor != 0; i++) { Tap(flow, FlowKey.Up); }
            Assert.That(flow.Cursor, Is.Zero);
            var before = (flow.Screen, flow.ScreenVersion);
            flow.LateConfirm(Now(flow));
            Frame(flow);
            Assert.That((flow.Screen, flow.ScreenVersion), Is.EqualTo(before));
        }

        /// <summary>前の確認の決定と、確認を開く前に押した決定は、今の確認に効かせない。</summary>
        [Test]
        public void ALateDecisionBelongsToItsOwnQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: true);
            var flow = c.Flow;
            flow.LateConfirm(Now(flow));
            Frame(flow);
            Tap(flow, FlowKey.Back);
            for (var i = 0; i < 31; i++) { Frame(flow); }
            var before = Now(flow);
            Frame(flow);
            c.Ask();
            flow.LateConfirm(before);
            flow.LateConfirm(double.NaN);
            Frame(flow);
            c.AssertStillAsking();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>受付待ちの間の遅れた決定は、今の決定と同じに捨てて待ちを延ばす。待ちの後に届いても効かない。</summary>
        [Test]
        public void ALateDecisionDuringTheGuardExtendsIt([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false, rest: false);
            var flow = c.Flow;
            for (var i = 0; i < 20; i++) { Frame(flow); }
            flow.LateConfirm(Now(flow));
            for (var i = 0; i < 20; i++) { Frame(flow); }
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            var during = Now(flow);
            for (var i = 0; i < 31; i++) { Frame(flow); }
            flow.LateConfirm(during);
            Frame(flow);
            c.AssertStillAsking();
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>解禁の前の遅れた決定は効かず、解禁の時刻からは取消になる。</summary>
        [Test]
        public void TheGuardEndsAtItsOwnTime([ValueSource(nameof(_kinds))] string kind, [Values(-0.0005, 0, 0.0005)] double offset)
        {
            var c = FocusConfirmTests.Case.Make(kind);
            var flow = c.Flow;
            c.Ask(rest: false);
            for (var i = 0; i < VoxelFlow.GuardTicks - 1; i++) { flow.StepOneTick(); }
            var open = flow.TimeOf(flow.Tick);
            flow.LateConfirm(open + offset);
            Frame(flow);
            if (offset < 0)
            {
                c.AssertStillAsking();
                return;
            }

            c.AssertCancelled();
        }

        /// <summary>確認を開く前に押した、遅れて届いた決定は、受付待ちを延ばさない。待ちが明けた後の決定は 1 回で効く。</summary>
        [Test]
        public void ALateDecisionFromBeforeTheQuestionKeepsTheGuard([ValueSource(nameof(_kinds))] string kind)
        {
            var c = FocusConfirmTests.Case.Make(kind);
            var flow = c.Flow;
            var before = Now(flow);
            Frame(flow);
            c.Ask(rest: false);
            for (var i = 0; i < 20; i++) { Frame(flow); }
            flow.LateConfirm(before);
            for (var i = 0; i < 20; i++) { Frame(flow); }
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>飛ばした区間の方向の後に遅れた決定が届いても、処理落ちの後の選び直しを止める期限を縮めない。</summary>
        [Test]
        public void ALateDecisionInASkipKeepsTheWait([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Down);
            flow.LateConfirm(start + 0.35);
            flow.Advance(start + 0.6);
            Frame(flow);
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>飛ばした区間でも、「はい」への遅れた決定を覚え、それより前の方向が後から届いたら選び直しを求める。</summary>
        [Test]
        public void AnOlderDirectionInASkipReopensTheDoubt([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: true);
            var flow = c.Flow;
            var start = Now(flow);
            flow.LateConfirm(start + 0.002);
            Frame(flow);
            var press = Now(flow);
            Press(flow, start, FlowKey.Up);
            flow.Advance(start + 0.6);
            AssertAsksAgain(c, "oldClick", press);
        }

        /// <summary>確認の間にセーブが替わっていても、遅れた決定は取消にだけ使い、読みも書きもしない。</summary>
        [Test]
        public void AReplacedSaveSurvivesALateDecision(
            [Values("NewValid", "OverValid", "OverTitle")] string kind, [Values("other", "broken", "gone", "locked")] string change, [Values] bool yes)
        {
            var c = Ask(kind, yes);
            var flow = c.Flow;
            var content = change switch { "gone" => null, "broken" => SaveSteps.Broken, _ => "別の内容" };
            c.Store.Memory.Content = content;
            if (change == "locked") { c.Store.ReadFailure = SaveSteps.Locked; }
            var calls = (c.Store.ReadCalls, c.Store.WriteCalls, c.Store.DeleteCalls);
            flow.LateConfirm(Now(flow));
            Press(flow, Now(flow) + 0.001, FlowKey.Back);
            Frame(flow);
            Assert.That((flow.Screen != FlowScreen.Confirm, flow.Confirming), Is.EqualTo((true, ConfirmKind.None)));
            Assert.That((c.Store.ReadCalls, c.Store.WriteCalls, c.Store.DeleteCalls), Is.EqualTo(calls));
            Assert.That(c.Store.Memory.Content, Is.EqualTo(content));
        }
    }
}
