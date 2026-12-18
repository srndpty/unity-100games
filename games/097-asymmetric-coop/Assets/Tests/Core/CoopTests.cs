using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class CoopTests
    {
        private static long _sequence;

        private static Rpc Guest(RpcKind kind, int arg = 0, int delta = 0) =>
            new(Role.Operator, ++_sequence, kind, arg, delta);

        private static Rpc Host(RpcKind kind, int arg = 0, int delta = 0) =>
            new(Role.Librarian, ++_sequence, kind, arg, delta);

        [Test]
        public void OperatorViewDoesNotLeakAnswers()
        {
            var session = new CoopSession(new CoopConfig(), 42);
            var guest = session.ViewFor(Role.Operator);
            Assert.That(guest.SymbolOrder, Is.Empty, "記号の順序は実行係に見えない");
            Assert.That(guest.DialTarget, Is.EqualTo(new[] { -1, -1, -1 }), "ダイヤル目標は見えない");
            var host = session.ViewFor(Role.Librarian);
            Assert.That(host.SymbolOrder.Length, Is.EqualTo(4));
            Assert.That(host.DialTarget, Has.All.InRange(0, 9));
            // スイッチは自分の順序だけ。
            Assert.That(guest.MySwitchOrder.Length, Is.EqualTo(4));
            Assert.That(host.MySwitchOrder.Length, Is.EqualTo(4));
        }

        [Test]
        public void ThreePuzzlesOpenDoorsAndWin()
        {
            var session = new CoopSession(new CoopConfig(), 7);
            var hostView = session.ViewFor(Role.Librarian);
            foreach (var symbol in hostView.SymbolOrder)
            {
                Assert.That(session.Apply(Guest(RpcKind.PressSymbol, symbol)), Is.True);
            }

            Assert.That(session.Puzzle, Is.EqualTo(1));
            Assert.That(session.DoorsOpen[0], Is.True);

            for (var dial = 0; dial < 3; dial++)
            {
                var target = session.ViewFor(Role.Librarian).DialTarget[dial];
                for (var i = 0; i < target; i++)
                {
                    session.Apply(Guest(RpcKind.TurnDial, dial, 1));
                }
            }

            session.Apply(Host(RpcKind.Confirm));
            session.Apply(Guest(RpcKind.Confirm));
            Assert.That(session.Puzzle, Is.EqualTo(2));

            foreach (var role in new[] { Role.Librarian, Role.Operator })
            {
                foreach (var sw in session.ViewFor(role).MySwitchOrder)
                {
                    var rpc = role == Role.Librarian
                        ? Host(RpcKind.PressSwitch, sw)
                        : Guest(RpcKind.PressSwitch, sw);
                    Assert.That(session.Apply(rpc), Is.True);
                }
            }

            Assert.That(session.Finished, Is.True);
            Assert.That(session.Won, Is.True);
        }

        [Test]
        public void WrongSymbolResetsProgress()
        {
            var session = new CoopSession(new CoopConfig(), 3);
            var order = session.ViewFor(Role.Librarian).SymbolOrder;
            session.Apply(Guest(RpcKind.PressSymbol, order[0]));
            Assert.That(session.SymbolProgress, Is.EqualTo(1));
            var wrong = (order[1] + 1) % 4;
            if (wrong == order[1])
            {
                wrong = (wrong + 1) % 4;
            }

            session.Apply(Guest(RpcKind.PressSymbol, wrong));
            Assert.That(session.SymbolProgress, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateRpcIsIgnored()
        {
            var session = new CoopSession(new CoopConfig(), 3);
            var order = session.ViewFor(Role.Librarian).SymbolOrder;
            var rpc = Guest(RpcKind.PressSymbol, order[0]);
            Assert.That(session.Apply(rpc), Is.True);
            Assert.That(session.Apply(rpc), Is.False, "同じ連番は二重に効かない");
            Assert.That(session.SymbolProgress, Is.EqualTo(1));
        }

        [Test]
        public void SimultaneousConfirmResolvesOnce()
        {
            var session = new CoopSession(new CoopConfig(), 9);
            foreach (var symbol in session.ViewFor(Role.Librarian).SymbolOrder)
            {
                session.Apply(Guest(RpcKind.PressSymbol, symbol));
            }

            // ダイヤルが合わないまま両者確定 → 扉は開かず、確定はリセットされる。
            session.Apply(Host(RpcKind.Confirm));
            session.Apply(Guest(RpcKind.Confirm));
            Assert.That(session.Puzzle, Is.EqualTo(1));
            Assert.That(session.ViewFor(Role.Librarian).MyConfirm, Is.False);
            Assert.That(session.ViewFor(Role.Operator).MyConfirm, Is.False);
        }

        [Test]
        public void DisconnectPausesTimerAndReconnectRestores()
        {
            var config = new CoopConfig { DisconnectTicks = 60 };
            var session = new CoopSession(config, 5);
            session.Apply(Guest(RpcKind.Heartbeat));
            for (var i = 0; i < 30; i++)
            {
                session.Advance();
            }

            var remaining = session.RemainingTicks;
            for (var i = 0; i < 120; i++)
            {
                session.Advance();
            }

            Assert.That(session.GuestConnected, Is.False);
            Assert.That(session.RemainingTicks, Is.LessThan(remaining));
            var frozenAt = session.RemainingTicks;
            for (var i = 0; i < 60; i++)
            {
                session.Advance();
            }

            Assert.That(session.RemainingTicks, Is.EqualTo(frozenAt), "切断中は時間が止まる");
            session.ConfirmGuestConnection();
            var view = session.ViewFor(Role.Operator);
            Assert.That(session.GuestConnected, Is.True);
            Assert.That(view.Puzzle, Is.EqualTo(session.Puzzle));
        }

        [Test]
        public void LibrarianCannotPressSymbols()
        {
            var session = new CoopSession(new CoopConfig(), 3);
            var order = session.ViewFor(Role.Librarian).SymbolOrder;
            Assert.That(session.Apply(Host(RpcKind.PressSymbol, order[0])), Is.False);
            Assert.That(session.SymbolProgress, Is.EqualTo(0));
        }

        [Test]
        public void HashDistinguishesPuzzleSecretsAndPendingConfirmation()
        {
            var config = new CoopConfig();
            var first = new CoopSession(config, 42);
            var second = new CoopSession(config, 42);
            Assert.That(first.Hash(), Is.Not.EqualTo(new CoopSession(config, 43).Hash()));
            foreach (var session in new[] { first, second })
            {
                var view = session.ViewFor(Role.Librarian);
                long sequence = 0;
                foreach (var symbol in view.SymbolOrder)
                {
                    session.Apply(new Rpc(Role.Operator, ++sequence, RpcKind.PressSymbol, symbol, 0));
                }

                for (var dial = 0; dial < view.DialTarget.Length; dial++)
                {
                    for (var turn = 0; turn < view.DialTarget[dial]; turn++)
                    {
                        session.Apply(new Rpc(Role.Operator, ++sequence, RpcKind.TurnDial, dial, 1));
                    }
                }
            }

            Assert.That(first.Hash(), Is.EqualTo(second.Hash()));
            first.Apply(Host(RpcKind.Confirm));
            Assert.That(first.Hash(), Is.Not.EqualTo(second.Hash()));
            var confirm = new Rpc(Role.Operator, 100, RpcKind.Confirm, 0, 0);
            first.Apply(confirm);
            second.Apply(confirm);
            Assert.That(first.Puzzle, Is.EqualTo(2));
            Assert.That(second.Puzzle, Is.EqualTo(1));
        }

        [Test]
        public void HashUsesGuestSequenceMembershipAndConnectionAge()
        {
            var config = new CoopConfig();
            var first = new CoopSession(config, 42);
            var second = new CoopSession(config, 42);
            var a = new Rpc(Role.Operator, 1, RpcKind.PressSymbol, -1, 0);
            var b = new Rpc(Role.Operator, 2, RpcKind.PressSymbol, -1, 0);
            first.Apply(a);
            first.Apply(b);
            second.Apply(b);
            Assert.That(first.Hash(), Is.Not.EqualTo(second.Hash()));
            second.Apply(a);
            Assert.That(first.Hash(), Is.EqualTo(second.Hash()));
            first.ConfirmGuestConnection();
            Assert.That(first.Hash(), Is.Not.EqualTo(second.Hash()));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new CoopSession(new CoopConfig { PuzzleCount = 2 }, 1));
        }
    }
}
