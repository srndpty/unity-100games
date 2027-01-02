using NUnit.Framework;
using Case = Game.App.Tests.SkippedConfirmTests.Case;

namespace Game.App.Tests
{
    /// <summary>
    /// 失う物のある確認で、1 台目のキーボードが方向・Esc・Enter を押したままだと、2 台目の同じキーの取消が失われて次の決定が承認になる不具合（3E10-07）。
    /// 同じキーでも、端末の接続の番号が違えば別の押下として扱う。
    /// </summary>
    public sealed class DeviceConfirmTests
    {
        private const long A = 1;
        private const long B = 2;

        private static readonly string[] _kinds = { "NewValid", "OverValid", "OverBroken", "OverTitle", "Leave", "ResultLeave", "ResultRestart" };

        // 端末が違っても、割り当ての番号は同じ（Unity 層と同じ形）。
        private static void Key(ContraptionFlow flow, double time, FlowKey key, bool down, long device = A, int slot = 0) =>
            flow.Key(time, key, down, (2 * (int)key) + slot, device);

        private static void Press(ContraptionFlow flow, double time, FlowKey key, long device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static double Now(ContraptionFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Hold(ContraptionFlow flow, FlowKey key, bool down, long device = A)
        {
            Key(flow, Now(flow), key, down, device);
            flow.StepOneTick();
        }

        private static void Tap(ContraptionFlow flow, FlowKey key, long device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        private static Case Ask(string kind, bool yes = true)
        {
            var c = Case.Make(kind);
            c.Ask();
            if (yes)
            {
                Tap(c.Flow, FlowKey.Down);
                Assert.That(c.Flow.Cursor, Is.EqualTo(1));
            }

            return c;
        }

        /// <summary>1 台目が前の画面からキーを押したまま、確認を開く（押したままのキーは、押し直すまで効かない）。</summary>
        private static Case AskWhileHolding(string kind, FlowKey key)
        {
            var c = Case.Make(kind);
            var flow = c.Flow;
            if (key == FlowKey.Confirm)
            {
                // 1 度開いてやめ、同じ項目を 1 台目の Enter で開いて、離さない。
                c.Ask();
                Tap(flow, FlowKey.Back);
                for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
                Hold(flow, FlowKey.Confirm, true);
                for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
                c.AssertStillAsking();
                return c;
            }

            if (key == FlowKey.Back && flow.Screen == FlowScreen.Paused)
            {
                // 一時停止は、1 台目の Esc で開いたことにする。
                for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
                Tap(flow, FlowKey.Back);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
                for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
            }

            Hold(flow, key, true);
            c.Ask();
            return c;
        }

        /// <summary>1 台目が押したままでも、2 台目の「やめる」への方向・Esc は 1 回で効く。続く決定は承認にならない。</summary>
        [Test]
        public void AnotherKeyboardCancelsWhileTheFirstHolds(
            [ValueSource(nameof(_kinds))] string kind, [Values(FlowKey.Up, FlowKey.Down, FlowKey.Back)] FlowKey key, [Values] bool heldBefore)
        {
            // 前の画面から押したまま（押し直すまで効かない）と、確認で押したまま。確認での Esc は、それだけで取り消す。
            var c = heldBefore || key == FlowKey.Back ? AskWhileHolding(kind, key) : Ask(kind, yes: false);
            var flow = c.Flow;
            if (!heldBefore && key != FlowKey.Back) { Hold(flow, key, true); }

            if (flow.Cursor == 0) { Tap(flow, FlowKey.Down); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, key);
            if (key == FlowKey.Back)
            {
                c.AssertCancelled();
                return;
            }

            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "2 台目の方向が効く");
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>1 台目が Enter で確認を開いて押したままでも、2 台目の Enter は「やめる」を決める。選び直せば 1 回で承認する。</summary>
        [Test]
        public void AnotherKeyboardDecidesWhileTheFirstHoldsEnter([ValueSource(nameof(_kinds))] string kind, [Values] bool yes)
        {
            var c = AskWhileHolding(kind, FlowKey.Confirm);
            var flow = c.Flow;
            if (yes) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
            if (yes) { c.AssertApproved(); }
            else { c.AssertCancelled(); }
        }

        /// <summary>片方を離しても、もう片方の保持は残る。残った端末の同じ押下は二度効かず、離した端末は押し直せる。</summary>
        [Test]
        public void ReleasingOneKeyboardKeepsTheOther([ValueSource(nameof(_kinds))] string kind, [Values] bool releaseFirst)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Hold(flow, FlowKey.Down, true, A);
            Hold(flow, FlowKey.Down, true, B);
            Assert.That(flow.Cursor, Is.Zero, "それぞれ 1 回ずつ動く");
            var left = releaseFirst ? B : A;
            Hold(flow, FlowKey.Down, false, releaseFirst ? A : B);
            Hold(flow, FlowKey.Down, true, left);
            Assert.That(flow.Cursor, Is.Zero, "押したままの重複は効かない");
            Hold(flow, FlowKey.Down, true, releaseFirst ? A : B);
            Assert.That(flow.Cursor, Is.EqualTo(1), "離した端末は押し直せる");
            Tap(flow, FlowKey.Back, B);
            c.AssertCancelled();
        }

        /// <summary>同じ端末の別の物理キー（矢印と WASD）は独立し、同じ物理キーの重複は拒否する。</summary>
        [Test]
        public void KeysOfOneKeyboardStayIndependent([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Hold(flow, FlowKey.Down, true);
            Hold(flow, FlowKey.Down, true);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Key(flow, Now(flow), FlowKey.Down, true, slot: 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Confirm, A);
            c.AssertCancelled();
        }

        /// <summary>前の画面の版で押したままのキーも、画面が替わった後の解放で忘れ、次の押下が効く。</summary>
        [Test]
        public void AReleaseAcrossTheQuestionFreesTheKey([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            Hold(flow, FlowKey.Up, true);
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Back);
            c.Ask();
            Tap(flow, FlowKey.Down);
            // 前の確認から押したままの ↑ は動かさない。離して押し直すと動く。
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Hold(flow, FlowKey.Up, false);
            Hold(flow, FlowKey.Up, true);
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>
        /// 端末が採用しない古い方向は、登録の順ではなく起きた時刻の順に、決定より先に曖昧さを残す。
        /// 承認は止め、「やめる」へ戻す。その後に選び直した決定は 1 回で効く。
        /// </summary>
        [Test]
        public void AnUncertainDirectionStopsTheApproval([ValueSource(nameof(_kinds))] string kind, [Values] bool registeredLast, [Values] bool two)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var now = Now(flow);
            if (registeredLast) { Press(flow, now + 0.002, FlowKey.Confirm, B); }
            // 新しい方が先に届いても、古い方の印で時刻を戻さない。
            if (two) { flow.UncertainDirection(now + 0.001); }
            flow.UncertainDirection(now);
            if (!registeredLast) { Press(flow, now + 0.002, FlowKey.Confirm, B); }
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>新しい曖昧さを当てた後に、もっと古い曖昧さが届いても、その間の時刻の方向では選び直したことにならない。</summary>
        [Test]
        public void AnOlderDoubtDoesNotReplaceANewerOne([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var now = Now(flow);
            flow.UncertainDirection(now + 0.002);
            flow.StepOneTick();
            flow.UncertainDirection(now);
            Press(flow, now + 0.001, FlowKey.Down, B);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Press(flow, Now(flow), FlowKey.Confirm, B);
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
        }

        /// <summary>曖昧な方向より後に選び直していれば、遅れて届いた通知では止めない。同じ時刻は登録の順のまま。</summary>
        [Test]
        public void AFreshChoiceIsNotStoppedByAnOlderDoubt([ValueSource(nameof(_kinds))] string kind, [Values] bool sameTime)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var now = Now(flow);
            if (sameTime) { flow.UncertainDirection(now); }
            Press(flow, now, FlowKey.Down, B);
            if (!sameTime)
            {
                flow.StepOneTick();
                flow.UncertainDirection(now - 0.0005);
            }

            Press(flow, now + 0.002, FlowKey.Confirm, B);
            flow.StepOneTick();
            c.AssertApproved();
        }

        /// <summary>未適用の曖昧さは、処理落ち・フォーカスの喪失・入力の初期化で消えない。取消と明示的なクリックは止めない。</summary>
        [Test]
        public void TheDoubtSurvives(
            [ValueSource(nameof(_kinds))] string kind, [Values("stall", "focus", "reset")] string how, [Values("decision", "escape", "click")] string answer)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            if (how == "stall")
            {
                flow.UncertainDirection(start + 0.3);
                flow.Advance(start + 0.6);
            }
            else
            {
                flow.UncertainDirection(start + 0.001);
                if (how == "focus")
                {
                    flow.FocusLost();
                    flow.DropPendingClicks();
                }
                else { flow.ResetInput(); }
            }

            if (answer == "escape")
            {
                Tap(flow, FlowKey.Back);
                c.AssertCancelled();
                return;
            }

            if (answer == "click")
            {
                flow.MenuClick(Now(flow), 1);
                flow.StepOneTick();
                c.AssertApproved();
                return;
            }

            // 印より前の時刻の方向では、選び直したことにならない。
            if (flow.Cursor == 0) { Press(flow, start + 0.0005, FlowKey.Down, B); }
            Press(flow, Now(flow) + 0.002, FlowKey.Confirm, B);
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Back);
            c.AssertCancelled();
        }

        /// <summary>入力を初期化すると、押しているキーを端末ごと忘れる。確認の画面・選択・守る物は変えない。</summary>
        [Test]
        public void ResettingTheInputForgetsEveryKeyboard([ValueSource(nameof(_kinds))] string kind)
        {
            var c = AskWhileHolding(kind, FlowKey.Up);
            var flow = c.Flow;
            Hold(flow, FlowKey.Up, true, B);
            Press(flow, Now(flow), FlowKey.Confirm, B);
            var cursor = flow.Cursor;
            flow.ResetInput();
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.EqualTo(cursor));
            Tap(flow, FlowKey.Up, A);
            Tap(flow, FlowKey.Up, B);
            Assert.That(flow.Cursor, Is.EqualTo(cursor), "2 台とも押し直せる");
            Tap(flow, FlowKey.Back, A);
            c.AssertCancelled();
        }

        /// <summary>前の画面から押したままのキーも、入力の初期化で無効の印ごと忘れる。押し直して保つと、続けて動く。</summary>
        [Test]
        public void AResetAlsoForgetsThatAKeyWasIgnored([ValueSource(nameof(_kinds))] string kind)
        {
            var c = AskWhileHolding(kind, FlowKey.Down);
            var flow = c.Flow;
            flow.ResetInput();
            Hold(flow, FlowKey.Down, true);
            var cursor = flow.Cursor;
            var moves = 0;
            for (var tick = 0; tick < 90; tick++)
            {
                flow.StepOneTick();
                if (flow.Cursor != cursor) { moves++; }
                cursor = flow.Cursor;
            }

            Assert.That(moves, Is.GreaterThan(1), "押したままのリピート");
            c.AssertStillAsking();
        }

        /// <summary>処理落ちで飛ばした区間でも、1 台目の保持で 2 台目の取消を落とさない。</summary>
        [Test]
        public void AStallKeepsTheOtherKeyboardsCancel([ValueSource(nameof(_kinds))] string kind, [Values(FlowKey.Up, FlowKey.Back)] FlowKey key)
        {
            var c = AskWhileHolding(kind, key);
            var flow = c.Flow;
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, key, B);
            Press(flow, start + 0.58, FlowKey.Confirm, B);
            flow.Advance(start + 0.6);
            c.AssertNotApproved();
        }

        /// <summary>次の Tick まで、描画の 1 フレームとして進める。</summary>
        private static void Frame(ContraptionFlow flow) => flow.Advance(flow.TimeOf(flow.Tick + 1) + 0.0001);

        /// <summary>
        /// 「やめる」を選んでいる間の、遅れて届いた決定は取消にする。捨てると、続く「下 → 決定」やクリックが承認になる（3E10-11）。
        /// 届いた順ではなく、押した時刻の順に効かせる。
        /// </summary>
        [Test]
        public void ALateDecisionOnNoCancels(
            [ValueSource(nameof(_kinds))] string kind, [Values("keys", "click", "stall")] string next, [Values] bool registeredLast)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var now = Now(flow) + (next == "stall" ? 0.2 : 0);
            if (!registeredLast) { flow.LateConfirm(now); }
            if (next == "click") { flow.MenuClick(now + 0.001, 1); }
            else
            {
                Press(flow, now + 0.001, FlowKey.Down, B);
                Press(flow, now + 0.002, FlowKey.Confirm, B);
            }

            if (registeredLast) { flow.LateConfirm(now); }
            if (next == "stall") { flow.Advance(now + 0.6); }
            else { Frame(flow); }
            c.AssertCancelled();
        }

        /// <summary>「はい」を選んでいる間の、遅れて届いた決定は、何度届いても承認にも取消にもしない。今の決定・クリックは 1 回で承認する。</summary>
        [Test]
        public void ALateDecisionOnYesDoesNothing([ValueSource(nameof(_kinds))] string kind, [Values] bool click)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            for (var i = 0; i < 3; i++)
            {
                flow.LateConfirm(Now(flow));
                Frame(flow);
                c.AssertStillAsking();
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (click)
            {
                flow.MenuClick(Now(flow), 1);
                Frame(flow);
            }
            else { Tap(flow, FlowKey.Confirm); }

            c.AssertApproved();
        }

        /// <summary>
        /// 押した時に何を選んでいたか分からない決定は、取消だったかもしれない。確認を残して「やめる」へ戻し、描き直す前のクリックと決定を止める。
        /// 描き直した後に選び直した承認は 1 回で効く。
        /// </summary>
        [Test]
        public void ALateDecisionWithAnUnknownChoiceStopsTheApproval(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("doubt", "doubtOnNo", "olderThanDirection", "doubtLater", "directionLater")] string how,
            [Values("click", "keys")] string answer)
        {
            var c = Ask(kind, yes: how is "doubt" or "doubtLater" or "directionLater");
            var flow = c.Flow;
            var now = Now(flow);
            switch (how)
            {
                case "olderThanDirection":
                    // 下を先に当てた後で、それより前に押した決定が届く。
                    Press(flow, now + 0.001, FlowKey.Down, B);
                    Frame(flow);
                    flow.LateConfirm(now);
                    break;
                case "doubtLater":
                case "directionLater":
                    // 「はい」への決定とみなした後で、それより前の方向が届く。
                    flow.LateConfirm(now + 0.002);
                    Frame(flow);
                    if (how == "doubtLater") { flow.UncertainDirection(now); }
                    else { Press(flow, now, FlowKey.Up, B); }
                    break;
                default:
                    flow.UncertainDirection(now);
                    flow.LateConfirm(now + 0.001);
                    break;
            }

            var at = Now(flow) + 0.003;
            if (answer == "click") { flow.MenuClick(at, 1); }
            else
            {
                Press(flow, at, FlowKey.Down, B);
                Press(flow, at + 0.001, FlowKey.Confirm, B);
            }

            Frame(flow);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>飛ばした区間の方向の後に、遅れた決定が届いても、処理落ちの後の選び直しを止める期限を縮めない。</summary>
        [Test]
        public void ALateDecisionInASkipKeepsTheWait([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Down, B);
            flow.LateConfirm(start + 0.35);
            flow.Advance(start + 0.6);
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>遅れて届いた決定が同じフレームに 2 つあっても、取消は 1 回だけ。2 つ目を、戻った画面のメニューの決定にしない。</summary>
        [Test]
        public void ALateDecisionCancelsOnlyOnce([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            flow.LateConfirm(Now(flow));
            flow.LateConfirm(Now(flow));
            Frame(flow);
            c.AssertCancelled();
        }

        /// <summary>前の確認の決定と、確認を開く前に押した決定は、今の確認に効かせない。</summary>
        [Test]
        public void ALateDecisionBelongsToItsOwnQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            flow.LateConfirm(Now(flow));
            Frame(flow);
            Tap(flow, FlowKey.Back);
            for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
            var before = Now(flow);
            flow.StepOneTick();
            c.Ask();
            flow.LateConfirm(before);
            flow.LateConfirm(double.NaN);
            Frame(flow);
            c.AssertStillAsking();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>確認を開いた直後の受付待ちの間は、遅れて届いた決定も今の決定と同じに捨て、待ちを延ばす。</summary>
        [Test]
        public void ALateDecisionDuringTheGuardExtendsIt([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Case.Make(kind);
            var flow = c.Flow;
            c.Ask(rest: false);
            for (var i = 0; i < 20; i++) { flow.StepOneTick(); }
            flow.LateConfirm(Now(flow));
            for (var i = 0; i < 20; i++) { flow.StepOneTick(); }
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            var during = Now(flow);
            for (var i = 0; i < 31; i++) { flow.StepOneTick(); }
            // 待ちの間に押した決定は、待ちの後に届いても効かない。
            flow.LateConfirm(during);
            Frame(flow);
            c.AssertStillAsking();
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>確認を開く前に押した、遅れて届いた決定は、受付待ちを延ばさない。待ちが明けた後の決定は 1 回で効く。</summary>
        [Test]
        public void ALateDecisionFromBeforeTheQuestionKeepsTheGuard([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Case.Make(kind);
            var flow = c.Flow;
            var before = Now(flow);
            flow.StepOneTick();
            c.Ask(rest: false);
            for (var i = 0; i < 20; i++) { flow.StepOneTick(); }
            flow.LateConfirm(before);
            for (var i = 0; i < 20; i++) { flow.StepOneTick(); }
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }
    }
}
