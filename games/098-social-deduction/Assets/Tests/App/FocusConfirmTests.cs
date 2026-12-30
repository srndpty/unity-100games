using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 「読めない記録をつくりなおす」の確認で、フォーカスを失うと未適用の取消・方向が消え、復帰後の決定だけが承認になる不具合（3E9-04）。
    /// フォーカスを失ったら選択を「やめる」へ戻し、承認には復帰後の選び直しを求める。確認の画面・戻り先・未保存の陣営ごとの勝敗はそのまま残す。
    /// </summary>
    public sealed class FocusConfirmTests
    {
        private const int A = 1;
        private const int B = 2;
        private const string Broken = SaveSteps.Broken;

        private static readonly string[] _kinds = { "TitleBroken", "TitleVanished", "TitleUnsaved", "ResultUnsaved", "ResultTwice" };

        /// <summary>この起動で受理した記録の数ごとの、新しく作った記録の中身。</summary>
        private static readonly string[] _totals = { "(0, 0)", "(1, 0)", "(1, 1)", "(1, 2)" };

        /// <summary>同じく、読めるようになった元の記録と合わせた中身。</summary>
        private static readonly string[] _merged = { "(7, 3)", "(8, 3)", "(8, 4)" };

        /// <summary>確認の開き方・守る物・承認の結果。</summary>
        private sealed class Case
        {
            public ProbeStore Store { get; } = new(Broken);
            public DeductionFlow Flow = null!;
            public int Records;
            private string? _original;
            private string _world = string.Empty;
            private FlowScreen _from;
            private int _writes;
            private int _deletes;

            public static Case Make(string kind)
            {
                var c = new Case();
                if (kind == "TitleVanished")
                {
                    c.Store.Content = SaveSteps.Saved(7, 3);
                    c.Store.ReadFailure = "ロック中";
                }

                var flow = c.Flow = SaveSteps.NewFlow(c.Store);
                c.Records = kind switch { "TitleUnsaved" or "ResultUnsaved" => 1, "ResultTwice" => 2, _ => 0 };
                for (var i = 0; i < c.Records; i++) { Record(flow, i); }
                if (kind == "TitleUnsaved") { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
                if (kind == "TitleVanished")
                {
                    c.Store.Content = null;
                    c.Store.ReadFailure = null;
                    SaveSteps.Choose(flow, SaveSteps.Reread);
                }

                return c;
            }

            public void Ask(bool rest = true)
            {
                _from = Flow.Screen;
                SaveSteps.Choose(Flow, SaveSteps.Remake);
                Assert.That((Flow.Screen, Flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
                _world = World();
                _original = Store.Content;
                _writes = Store.WriteCalls;
                _deletes = Store.DeleteCalls;
                if (rest) { Wait(Flow, 31); }
            }

            private string World()
            {
                var flow = Flow;
                return $"{SaveSteps.Shown(flow)}/{flow.HasUnsaved}/{flow.IsProtected}/" + $"{flow.Session.Hash()}";
            }

            public int Writes => Store.WriteCalls - _writes;

            private static string Stored(ProbeStore store) =>
                SaveSteps.Stored(store.Content).ToString();

            public void AssertUntouched()
            {
                Assert.That((Writes, Store.DeleteCalls - _deletes, Store.Content), Is.EqualTo((0, 0, _original)));
                Assert.That(World(), Is.EqualTo(_world));
            }

            public void AssertStillAsking()
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                Assert.That(Flow.CurrentItems, Is.EqualTo(Texts.RemakeItems));
                AssertUntouched();
            }

            /// <summary>元の画面へ戻り、未保存の記録も残る。つくりなおすと 1 回だけ書き、1 件ずつ数える。</summary>
            public void AssertCancelled()
            {
                Assert.That(Flow.Screen, Is.EqualTo(_from));
                AssertUntouched();
                Ask();
                Tap(Flow, FlowKey.Down);
                Tap(Flow, FlowKey.Confirm);
                AssertApproved();
            }

            /// <summary>承認していない。確認が残っていれば、やめて続ける。</summary>
            public void AssertNotApproved()
            {
                if (Flow.Screen == FlowScreen.RemakeConfirm)
                {
                    AssertStillAsking();
                    Tap(Flow, FlowKey.Back);
                }

                AssertCancelled();
            }

            public void AssertApproved(int writes = 1, bool merged = false)
            {
                Leave();
                Assert.That((Writes, Store.DeleteCalls - _deletes, Stored(Store)), Is.EqualTo((writes, 0, (merged ? _merged : _totals)[Records])));
                Assert.That((Flow.HasUnsaved, Flow.IsProtected), Is.EqualTo((false, false)));
                if (merged || Records > 2) { return; }

                // 次の 1 件は、続きの 1 回として書く。
                Record(Flow, Records);
                Assert.That((Writes, Stored(Store)), Is.EqualTo((writes + 1, _totals[Records + 1])));
            }

            /// <summary>元の記録が戻り、足す物もなかった。1 バイトも書かない。</summary>
            public void AssertRestoredWithoutWriting()
            {
                Leave();
                Assert.That((Writes, Store.DeleteCalls - _deletes, Store.Content, Stored(Store)), Is.EqualTo((0, 0, SaveSteps.Saved(7, 3), _merged[0])));
            }

            private void Leave()
            {
                Assert.That(Flow.Screen, Is.EqualTo(_from));
            }
        }

        private static void Record(DeductionFlow flow, int index)
        {
            SaveSteps.Win(flow, crew: index == 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        private static void Key(DeductionFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + 1, device);

        private static void Press(DeductionFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        private static double Now(DeductionFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Tap(DeductionFlow flow, FlowKey key, int device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        private static void Wait(DeductionFlow flow, int ticks)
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

        private static void LoseAndRegain(DeductionFlow flow)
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
            var version = flow.MenuVersion;
            var now = Now(flow);
            switch (pending)
            {
                case "escape": Press(flow, now, FlowKey.Back); break;
                case "direction": Press(flow, now, FlowKey.Up); break;
                case "directionNo": Press(flow, now, FlowKey.Up); Press(flow, now, FlowKey.Confirm); break;
                case "decision": Press(flow, now, FlowKey.Confirm); break;
                case "noClick": flow.MenuClick(now, version, 0, now); break;
                case "yesClick": flow.MenuClick(now, version, 1, now); break;
                case "heldDirection": Key(flow, now, FlowKey.Up, true); break;
                case "heldDecision": Key(flow, now, FlowKey.Confirm, true); break;
            }

            for (var i = 0; i < losses; i++) { LoseAndRegain(flow); }
            Wait(flow, wait);
            c.AssertStillAsking();
            Assert.That((flow.Cursor, flow.MenuVersion), Is.EqualTo((0, version)), "選択だけを戻し、画面は作り直さない");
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
                flow.MenuClick(Now(flow), flow.MenuVersion, 1, Now(flow));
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

        /// <summary>未適用の「どちらか分からない方向」は、フォーカスを失っても忘れない。それより前に押した方向が遅れて届いても、選び直しにしない。</summary>
        [Test]
        public void AnUnappliedDoubtSurvivesTheLoss([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var doubt = Now(flow) + 0.02;
            flow.UncertainDirection(doubt);
            LoseAndRegain(flow);
            Press(flow, doubt - 0.005, FlowKey.Down);
            Press(flow, doubt + 0.005, FlowKey.Confirm);
            Wait(flow, 3);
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
            if (click) { flow.MenuClick(drawn + 0.02, flow.MenuVersion, 1, drawn); }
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

        /// <summary>受付待ちの間に失っても、待ちは縮みも延びもしない。待ちの後の決定も「やめる」になる。</summary>
        [Test]
        public void TheGuardIsUnchangedByTheLoss([ValueSource(nameof(_kinds))] string kind, [Values(20, 1, 0)] int remaining, [Values] bool afterGuard)
        {
            var c = Ask(kind, yes: false, rest: false);
            var flow = c.Flow;
            Press(flow, Now(flow), FlowKey.Down);
            Wait(flow, DeductionFlow.GuardTicks - 1 - remaining);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            LoseAndRegain(flow);
            Assert.That(flow.Cursor, Is.Zero);
            if (!afterGuard)
            {
                Tap(flow, FlowKey.Down);
                Tap(flow, FlowKey.Confirm);
                if (remaining <= 1) { c.AssertApproved(); return; }
                c.AssertStillAsking();
                Tap(flow, FlowKey.Up);
            }

            Wait(flow, 31);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>受付待ちの間でも、復帰後の Esc はすぐ取り消す。</summary>
        [Test]
        public void EscapeWorksDuringTheGuardAfterTheReturn([ValueSource(nameof(_kinds))] string kind, [Values(0, 10)] int waited)
        {
            var c = Ask(kind, yes: false, rest: false);
            Wait(c.Flow, waited);
            LoseAndRegain(c.Flow);
            Tap(c.Flow, FlowKey.Back);
            c.AssertCancelled();
        }

        /// <summary>開き直した確認には、失う前の確認で押したクリックが効かない。</summary>
        [Test]
        public void AnOldClickDoesNotAnswerTheReopenedQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var (version, pressed) = (flow.MenuVersion, Now(flow));
            LoseAndRegain(flow);
            Tap(flow, FlowKey.Back);
            c.Ask();
            flow.MenuClick(Now(flow), version, 1, pressed);
            flow.StepOneTick();
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>離れている間に元の記録が読めるようになったら、選び直した承認でも捨てずに合わせる。足す物がなければ書かない。</summary>
        [Test]
        public void ARecordRestoredWhileAwayIsKept([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            flow.FocusLost();
            c.Store.Content = SaveSteps.Saved(7, 3);
            flow.DropPendingClicks();
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.Screen == FlowScreen.RemakeConfirm, c.Writes), Is.EqualTo((false, 0)), "選び直さない決定は取り消すだけ");
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Wait(flow, 31);
            LoseAndRegain(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            if (c.Records == 0) { c.AssertRestoredWithoutWriting(); }
            else { c.AssertApproved(merged: true); }
        }

        /// <summary>離れている間に読めなくなった記録は、選び直した承認でも置き換えない。読めるようになれば作り直せる。</summary>
        [Test]
        public void ARecordLockedWhileAwayIsNotReplaced([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            LoseAndRegain(flow);
            c.Store.ReadFailure = "ロック中";
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            var original = c.Store.Content;
            Assert.That((c.Writes, c.Store.Content), Is.EqualTo((0, original)));
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), "読めない間は置き換える項目を出さない");
            Assert.That((flow.HasUnsaved, flow.IsProtected), Is.EqualTo((c.Records > 0, true)));
        }

        /// <summary>書けなかった・例外になった承認の後も、離れて戻った後のやり直しで 1 件ずつ数える。</summary>
        [Test]
        public void AFailedRemakeCanBeRetriedAfterAnotherLoss([ValueSource(nameof(_kinds))] string kind, [Values] bool throws)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            LoseAndRegain(flow);
            if (throws) { c.Store.WriteThrows = true; }
            else { c.Store.WriteFailure = "書き込み不可"; }
            Tap(flow, FlowKey.Down);
            Press(flow, Now(flow), FlowKey.Confirm, B);
            if (throws) { Assert.Throws<NotSupportedException>(flow.StepOneTick); }
            else { flow.StepOneTick(); }
            Assert.That(c.Writes, Is.EqualTo(1));
            c.Store.WriteThrows = false;
            c.Store.WriteFailure = null;
            c.Ask();
            Tap(flow, FlowKey.Down);
            LoseAndRegain(flow);
            Tap(flow, FlowKey.Confirm);
            c.AssertCancelled();
        }

        /// <summary>何度離れても、取り消して画面を行き来しても、未保存の記録は減らず二重にもならない。</summary>
        [Test]
        public void RepeatedLossesKeepTheUnsavedRecordsOnce([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            for (var i = 0; i < 3; i++)
            {
                LoseAndRegain(flow);
                c.AssertStillAsking();
                Tap(flow, FlowKey.Confirm);
                c.AssertUntouched();
                if (flow.Screen == FlowScreen.Result) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                LoseAndRegain(flow);
                c.Ask();
                Tap(flow, FlowKey.Down);
            }

            LoseAndRegain(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>確認以外の画面では、フォーカスを失っても選んでいる行を変えない。</summary>
        [Test]
        public void OtherMenusKeepTheirRow([Values("title", "paused", "result")] string screen)
        {
            var flow = Case.Make(screen == "result" ? "ResultUnsaved" : "TitleBroken").Flow;
            if (screen == "paused")
            {
                while (flow.Cursor != 0) { Tap(flow, FlowKey.Up); }
                Wait(flow, 40);
                Tap(flow, FlowKey.Confirm);
                Tap(flow, FlowKey.Back);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            }

            while (flow.Cursor > 0) { Tap(flow, FlowKey.Up); }
            Tap(flow, FlowKey.Down);
            var (from, version) = (flow.Screen, flow.MenuVersion);
            LoseAndRegain(flow);
            Assert.That((flow.Screen, flow.Cursor, flow.MenuVersion), Is.EqualTo((from, 1, version)));
        }

        /// <summary>ホストが結果の画面で確認を開いたまま離れても、通信は同じ間隔で続き、参加側は勝敗を二重に数えない。</summary>
        [Test]
        public void TheConnectionGoesOnWhileAway()
        {
            var (host, guest, store, guestStore) = StoreExceptionTests.Connected();
            store.Content = Broken;
            store.WriteFailure = "書き込み不可";
            SaveSteps.Settle(host.Session, crew: true);
            Both(host, guest);
            for (var i = 0; i < 60; i++) { Both(host, guest); }
            Assert.That((host.Screen, guest.Screen, guestStore.WriteCalls), Is.EqualTo((FlowScreen.Result, FlowScreen.Result, 1)));
            var (hostTotal, guestTotal) = (SaveSteps.Shown(host), SaveSteps.Shown(guest));
            Tap(host, FlowKey.Down);
            var row = host.Cursor;
            var before = Count(host, guest);
            host.FocusLost();
            var away = Count(host, guest);
            host.DropPendingClicks();
            Assert.That(before, Is.Positive);
            Assert.That((away, Count(host, guest), host.UsesUdp, host.Cursor), Is.EqualTo((before, before, true, row)));
            Assert.That((SaveSteps.Shown(host), SaveSteps.Shown(guest), guestStore.WriteCalls), Is.EqualTo((hostTotal, guestTotal, 1)));
        }

        /// <summary>参加側が確認を開いたまま離れていても、届いた勝敗は 1 回だけ数え、作り直しにも入る。確認は閉じない。</summary>
        [Test]
        public void WinsReceivedWhileAwayAreCountedOnce([Values] bool sameMatch)
        {
            var store = new ProbeStore(Broken);
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            guest.StepOneTick();
            var host = FakeHost.Of(guest);
            Assert.That(guest.ReceivePacket(host.Next()), Is.True);
            Assert.That(guest.ReceivePacket(host.Finish(crew: true)), Is.True);
            SaveSteps.Choose(guest, SaveSteps.Remake);
            Wait(guest, 31);
            Tap(guest, FlowKey.Down);
            Assert.That((guest.Screen, guest.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 1)));
            guest.FocusLost();
            var packet = sameMatch ? host.Next(winner: true) : null;
            if (packet == null)
            {
                host.NextMatch();
                packet = host.Finish(crew: false);
            }

            for (var i = 0; i < 3; i++) { guest.ReceivePacket(packet); guest.StepOneTick(); }
            guest.DropPendingClicks();
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((1, sameMatch ? 0 : 1)));
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((0, Broken)));
            if (guest.Screen != FlowScreen.RemakeConfirm) { SaveSteps.Choose(guest, SaveSteps.Remake); Wait(guest, 31); }
            Assert.That(guest.Cursor, Is.Zero);
            Tap(guest, FlowKey.Down);
            Tap(guest, FlowKey.Confirm);
            Assert.That((store.WriteCalls, SaveSteps.Stored(store.Content)), Is.EqualTo((1, (1, sameMatch ? 0 : 1))));
        }

        private static int Count(DeductionFlow host, DeductionFlow guest)
        {
            var sent = 0;
            for (var i = 0; i < 60; i++) { sent += Both(host, guest); }
            return sent;
        }

        private static int Both(DeductionFlow host, DeductionFlow guest)
        {
            host.StepOneTick();
            guest.StepOneTick();
            var packets = host.TakeOutgoing();
            foreach (var packet in packets) { guest.ReceivePacket(packet); }
            foreach (var packet in guest.TakeOutgoing()) { host.ReceivePacket(packet); }
            return packets.Count;
        }
    }
}
