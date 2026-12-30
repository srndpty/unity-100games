using Game.Core;
using NUnit.Framework;
using Case = Game.App.Tests.SkippedConfirmTests.Case;

namespace Game.App.Tests
{
    /// <summary>
    /// 失う物のある確認で、フォーカスを失うと未適用の取消・方向が消え、復帰後の決定だけが承認になる不具合（3E10-05）。
    /// フォーカスを失ったら選択を「やめる」へ戻し、承認には復帰後の選び直しを求める。確認の画面・相手・進行はそのまま残す。
    /// </summary>
    public sealed class FocusConfirmTests
    {
        private const int A = 1;
        private const int B = 2;

        private static readonly string[] _kinds = { "NewValid", "OverValid", "OverBroken", "OverTitle", "Leave", "ResultLeave", "ResultRestart" };

        private static void Key(ContraptionFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + (100 * device));

        private static void Press(ContraptionFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static void Click(ContraptionFlow flow, double time, int version, int item, double pressed)
        {
            if (version == flow.ScreenVersion) { flow.MenuClick(pressed, item); }
        }

        private static double Now(ContraptionFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Tap(ContraptionFlow flow, FlowKey key, int device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        private static void Wait(ContraptionFlow flow, int ticks)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        private static Case Ask(string kind, bool yes = true, bool rest = true)
        {
            var c = Case.Make(kind);
            c.Ask(rest);
            if (yes)
            {
                Tap(c.Flow, FlowKey.Down);
                Assert.That(c.Flow.Cursor, Is.EqualTo(1));
            }

            return c;
        }

        private static void LoseAndRegain(ContraptionFlow flow)
        {
            flow.FocusLost();
            flow.DropPendingClicks();
        }

        /// <summary>まだ当てていない操作が何であっても、何もなくても、復帰後の決定だけでは承認にならない。</summary>
        [Test]
        public void AnAnswerWithoutChoosingAgainDoesNotApprove(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("nothing", "escape", "direction", "directionNo", "decision", "noClick", "yesClick", "heldDirection", "heldDecision")] string pending,
            [Values(0, 40)] int wait, [Values(1, 2)] int losses)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var version = flow.ScreenVersion;
            var now = Now(flow);
            switch (pending)
            {
                case "escape": Press(flow, now, FlowKey.Back); break;
                case "direction": Press(flow, now, FlowKey.Up); break;
                case "directionNo": Press(flow, now, FlowKey.Up); Press(flow, now, FlowKey.Confirm); break;
                case "decision": Press(flow, now, FlowKey.Confirm); break;
                case "noClick": Click(flow, now, version, 0, now); break;
                case "yesClick": Click(flow, now, version, 1, now); break;
                case "heldDirection": Key(flow, now, FlowKey.Up, true); break;
                case "heldDecision": Key(flow, now, FlowKey.Confirm, true); break;
            }

            for (var i = 0; i < losses; i++) { LoseAndRegain(flow); }
            Wait(flow, wait);
            c.AssertStillAsking();
            Assert.That((flow.Cursor, flow.ScreenVersion), Is.EqualTo((0, version)), "選択だけを戻し、画面は作り直さない");
            if (pending == "heldDirection") { Key(flow, Now(flow), FlowKey.Up, false); }
            if (pending == "heldDecision") { Key(flow, Now(flow), FlowKey.Confirm, false); }
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>復帰後に選び直した決定・新しいクリックは 1 回で承認し、Esc は取り消す。</summary>
        [Test]
        public void AFreshAnswerAfterTheReturnWorks(
            [ValueSource(nameof(_kinds))] string kind, [Values("decision", "click", "escape")] string answer, [Values] bool cancelWasPending)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            if (cancelWasPending) { Press(flow, Now(flow), FlowKey.Back); }
            LoseAndRegain(flow);
            if (answer == "escape")
            {
                Tap(flow, FlowKey.Back);
                c.AssertCancelled();
                return;
            }

            if (answer == "click")
            {
                Click(flow, Now(flow), flow.ScreenVersion, 1, Now(flow));
                flow.StepOneTick();
            }
            else
            {
                Tap(flow, FlowKey.Down);
                Assert.That(flow.Cursor, Is.EqualTo(1));
                Tap(flow, FlowKey.Confirm);
            }

            c.AssertApproved();
        }

        /// <summary>処理落ちで飛ばした方向の曖昧さは、フォーカスを失っても消えない。復帰直後の選び直しは一度止め、描き直した後は効く。</summary>
        [Test]
        public void TheDoubtFromASkippedDirectionSurvivesTheLoss([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Up);
            flow.Advance(start + 0.6);
            LoseAndRegain(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>曖昧な決定を止めた結果を描く前に押した方向・クリックは、間にフォーカスを失っても選び直しにしない。</summary>
        [Test]
        public void TheRedrawLimitSurvivesTheLoss([ValueSource(nameof(_kinds))] string kind, [Values] bool click)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var drawn = start + 1.008;
            Press(flow, start + 0.3, FlowKey.Up);
            Press(flow, start + 0.95, FlowKey.Confirm);
            flow.Advance(drawn);
            LoseAndRegain(flow);
            if (click) { Click(flow, drawn, flow.ScreenVersion, 1, drawn); }
            else
            {
                Press(flow, drawn, FlowKey.Down);
                Press(flow, drawn + 0.02, FlowKey.Confirm);
            }

            flow.Advance(start + 1.1);
            c.AssertNotApproved();
        }

        /// <summary>押したままの方向は、復帰後に動かし続けない。離して押し直せば効く。</summary>
        [Test]
        public void AHeldDirectionDoesNotMoveAfterTheReturn([ValueSource(nameof(_kinds))] string kind, [Values] bool released)
        {
            var c = Ask(kind, yes: false);
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Down, true);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            LoseAndRegain(flow);
            Wait(flow, 90);
            Assert.That(flow.Cursor, Is.Zero, "保持していた方向のリピート");
            if (released) { Key(flow, Now(flow), FlowKey.Down, false); flow.StepOneTick(); }
            Press(flow, Now(flow), FlowKey.Down);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>受付待ちの間に失っても、待ちは短くならない。待ちの後の決定も「やめる」になる。</summary>
        [Test]
        public void TheGuardOutlivesTheLoss([ValueSource(nameof(_kinds))] string kind, [Values(20, 1, 0)] int remaining, [Values] bool afterGuard)
        {
            var c = Ask(kind, yes: false, rest: false);
            var flow = c.Flow;
            Press(flow, Now(flow), FlowKey.Down);
            Wait(flow, ContraptionFlow.GuardTicks - 1 - remaining);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            LoseAndRegain(flow);
            Assert.That(flow.Cursor, Is.Zero);
            if (!afterGuard)
            {
                Tap(flow, FlowKey.Down);
                Tap(flow, FlowKey.Confirm);
                if (remaining == 0) { c.AssertApproved(); return; }
                if (remaining > 1) { c.AssertStillAsking(); }
                if (flow.Cursor == 1 && flow.Screen == FlowScreen.Confirm) { Tap(flow, FlowKey.Up); }
            }

            if (flow.Screen == FlowScreen.Confirm)
            {
                Wait(flow, 31);
                Tap(flow, FlowKey.Confirm);
                c.AssertCancelled();
            }
        }

        /// <summary>開き直した確認には、失う前の確認で押したクリックが効かない。</summary>
        [Test]
        public void AnOldClickDoesNotAnswerTheReopenedQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var (version, pressed) = (flow.ScreenVersion, Now(flow));
            LoseAndRegain(flow);
            Tap(flow, FlowKey.Back);
            c.Ask();
            Click(flow, Now(flow), version, 1, pressed);
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>見ていない間にセーブが替わったら、選び直した承認でも書かずに残す。</summary>
        [Test]
        public void AReplacedSaveIsNotOverwrittenAfterTheReturn([Values("NewValid", "OverValid")] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            flow.FocusLost();
            const string other = "別の内容";
            c.Store.Memory.Content = other;
            flow.DropPendingClicks();
            var writes = c.Store.WriteCalls;
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That((c.Store.WriteCalls, c.Store.DeleteCalls, c.Store.Memory.Content), Is.EqualTo((writes, 0, other)));
        }

        /// <summary>確認以外の画面では、フォーカスを失っても選んでいる行を変えない。</summary>
        [Test]
        public void OtherMenusKeepTheirRow([Values("title", "paused")] string screen)
        {
            var flow = Case.Make(screen == "title" ? "NewValid" : "OverValid").Flow;
            while (flow.Cursor > 0) { Tap(flow, FlowKey.Up); }
            Tap(flow, FlowKey.Down);
            var version = flow.ScreenVersion;
            LoseAndRegain(flow);
            Assert.That((flow.Cursor, flow.ScreenVersion), Is.EqualTo((1, version)));
        }
    }
}
