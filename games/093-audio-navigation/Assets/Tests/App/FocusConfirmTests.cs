using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 失う物のある確認で、フォーカスを失うと未適用の取消・方向が消え、復帰後の決定だけが承認になる不具合（3E9-03）。
    /// フォーカスを失ったら選択を「やめる」へ戻し、承認には復帰後の選び直しを求める。確認の画面・相手・進行はそのまま残す。
    /// </summary>
    public sealed class FocusConfirmTests
    {
        private const int A = 1;
        private const int B = 2;

        private static readonly string[] _kinds = { "NewValid", "OverValid", "OverBroken", "OverTitle", "Leave", "ResultLeave", "ResultRestart" };

        /// <summary>確認ごとの、開き方・守る物・承認の結果。</summary>
        internal sealed class Case
        {
            public ProbeStore Store { get; private set; } = new();
            public EchoFlow Flow = null!;
            private string _kind = string.Empty;
            private string _item = string.Empty;
            private string? _original;
            private string _world = string.Empty;
            private FlowScreen _from;
            private int _writes;
            private int _deletes;

            public static Case Make(string kind)
            {
                var c = new Case { _kind = kind };
                if (kind.StartsWith("Result", StringComparison.Ordinal))
                {
                    c.Store = new ProbeStore(SaveSteps.AlmostClear(2)) { WriteFailure = SaveSteps.Locked };
                    c.Flow = SaveSteps.Continue(c.Store);
                    SaveSteps.StepIntoTheGoal(c.Flow);
                    SaveSteps.ToClearScreen(c.Flow);
                    c.Store.WriteFailure = null;
                    c._item = kind == "ResultLeave" ? Texts.ToTitle : Texts.PlayAgain;
                }
                else
                {
                    c.Store = new ProbeStore(kind == "OverBroken" ? SaveSteps.Broken : SaveSteps.Fresh(7))
                    {
                        ReadFailure = kind is "OverValid" or "OverTitle" or "Leave" ? SaveSteps.Locked : null,
                    };
                    c.Flow = SaveSteps.NewFlow(c.Store);
                    c._item = Texts.NewRun;
                    if (kind != "NewValid")
                    {
                        SaveSteps.StartNew(c.Flow);
                        c.Store.ReadFailure = null;
                        SaveSteps.Wait(c.Flow);
                        SaveSteps.Tap(c.Flow, FlowKey.Back);
                        Assert.That(c.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                        c._item = kind switch { "OverTitle" => Texts.SaveAndTitle, "Leave" => Texts.LeaveWithoutSaving, _ => Texts.Save };
                    }
                }

                return c;
            }

            public void Ask(bool rest = true)
            {
                _from = Flow.Screen;
                _world = World();
                SaveSteps.Pick(Flow, _item);
                SaveSteps.AssertAsking(Flow);
                _original = Store.Memory.Content;
                _writes = Store.WriteCalls;
                _deletes = Store.DeleteCalls;
                if (rest) { SaveSteps.Wait(Flow); }
            }

            private string World() => Flow.Run == null ? string.Empty : SaveSteps.Encode(Flow.Run);

            private int Writes => Store.WriteCalls - _writes;

            private void AssertUntouched()
            {
                Assert.That((Writes, Store.DeleteCalls - _deletes, Store.Memory.Content), Is.EqualTo((0, 0, _original)));
                Assert.That(World(), Is.EqualTo(_world));
            }

            public void AssertStillAsking()
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                AssertUntouched();
            }

            /// <summary>元の画面へ戻り、守った進行から続けられて、保存もできる。</summary>
            public void AssertCancelled()
            {
                Assert.That((Flow.Screen, Flow.Confirming), Is.EqualTo((_from, ConfirmKind.None)));
                AssertUntouched();
                if (_kind == "NewValid")
                {
                    Assert.That(Flow.SaveNow(), Is.False);
                    SaveSteps.Pick(Flow, Texts.Continue);
                    Assert.That((Flow.Screen, Flow.Run!.Seed), Is.EqualTo((FlowScreen.Play, 7)));
                    AssertUntouchedSave();
                    return;
                }

                if (!_kind.StartsWith("Result", StringComparison.Ordinal))
                {
                    // 元のセーブは、確かめるまで自動保存でも置き換えない。
                    Assert.That(Flow.SaveNow(), Is.False);
                    AssertUntouchedSave();
                }

                SaveSteps.Pick(Flow, _from == FlowScreen.Result ? Texts.RetrySave : Texts.Save);
                if (Flow.Screen == FlowScreen.Confirm) { SaveSteps.Yes(Flow); }
                Assert.That((Flow.Screen, Writes, Store.Memory.Content), Is.EqualTo((_from, 1, _world)));
            }

            private void AssertUntouchedSave() =>
                Assert.That((Writes, Store.DeleteCalls - _deletes, Store.Memory.Content), Is.EqualTo((0, 0, _original)));

            /// <summary>承認していない。確認が残っていれば、やめて続ける。</summary>
            public void AssertNotApproved()
            {
                if (Flow.Screen == FlowScreen.Confirm)
                {
                    AssertStillAsking();
                    Tap(Flow, FlowKey.Back);
                }

                AssertCancelled();
            }

            public void AssertApproved()
            {
                Assert.That(Store.DeleteCalls, Is.EqualTo(_deletes));
                switch (_kind)
                {
                    case "NewValid":
                        // 始めただけでは書かない。次の自動保存で 1 回だけ置き換える。
                        Assert.That((Flow.Screen, Flow.Run!.Seed), Is.EqualTo((FlowScreen.Play, 42)));
                        AssertUntouchedSave();
                        Assert.That(Flow.SaveNow(), Is.True);
                        Assert.That((Writes, Store.Memory.Content), Is.EqualTo((1, World())));
                        break;
                    case "ResultRestart":
                        Assert.That((Flow.Screen, Flow.Run!.Stage, Flow.Run.Finished), Is.EqualTo((FlowScreen.Play, 0, false)));
                        AssertUntouchedSave();
                        break;
                    case "Leave":
                    case "ResultLeave":
                        Assert.That((Flow.Screen, Flow.Run == null), Is.EqualTo((FlowScreen.Title, true)));
                        AssertUntouchedSave();
                        break;
                    default:
                        Assert.That(Flow.Screen, Is.EqualTo(_kind == "OverTitle" ? FlowScreen.Title : FlowScreen.Paused));
                        Assert.That((Writes, Store.Memory.Content), Is.EqualTo((1, _world)));
                        break;
                }
            }
        }

        private static void Key(EchoFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + 1, device);

        private static void Press(EchoFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static void Click(EchoFlow flow, double time, int version, int item, double pressed)
        {
            flow.MenuClick(time, version, item, pressed);
        }

        private static double Now(EchoFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Tap(EchoFlow flow, FlowKey key, int device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        private static void Wait(EchoFlow flow, int ticks)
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

        private static void LoseAndRegain(EchoFlow flow)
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
            if (click) { Click(flow, drawn + 0.02, flow.ScreenVersion, 1, drawn); }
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
            Wait(flow, EchoFlow.GuardTicks - 1 - remaining);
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

        /// <summary>音声の作り直しも未適用の操作を捨てるので、確認ではフォーカス喪失と同じく「やめる」へ戻す。</summary>
        [Test]
        public void AnAudioResetAlsoReturnsToNo([ValueSource(nameof(_kinds))] string kind, [Values] bool escape)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            Press(flow, Now(flow), escape ? FlowKey.Back : FlowKey.Up);
            flow.AudioReset();
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }
    }
}
