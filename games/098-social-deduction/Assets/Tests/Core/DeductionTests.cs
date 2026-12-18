using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class DeductionTests
    {
        private static DeductionSession New(int seed = 2026) =>
            new(new DeductionConfig(), seed);

        private static int ImpostorOf(DeductionSession session)
        {
            for (var i = 0; i < 4; i++)
            {
                if (session.ViewFor(i).IAmImpostor)
                {
                    return i;
                }
            }

            return -1;
        }

        [Test]
        public void OnlyOwnRoleIsInView()
        {
            var session = New();
            var impostor = ImpostorOf(session);
            Assert.That(impostor, Is.InRange(0, 3));
            for (var i = 0; i < 4; i++)
            {
                var view = session.ViewFor(i);
                Assert.That(view.IAmImpostor, Is.EqualTo(i == impostor));
                Assert.That(view.ImpostorId, Is.EqualTo(-1), "決着前に妨害者は分からない");
            }
        }

        [Test]
        public void DuplicateVoteRejected()
        {
            var session = New();
            var seq = 0L;
            Assert.That(session.Apply(new PlayerAction(0, ++seq, ActionKind.Emergency, 0)), Is.True);
            for (var i = 0; i < 60 * 30; i++)
            {
                session.Advance();
            }

            Assert.That(session.Phase, Is.EqualTo(Phase.Voting));
            Assert.That(session.Apply(new PlayerAction(0, ++seq, ActionKind.Vote, 1)), Is.True);
            Assert.That(
                session.Apply(new PlayerAction(0, ++seq, ActionKind.Vote, 2)),
                Is.False, "二重投票は拒否");
        }

        [Test]
        public void TieVoteEjectsNobody()
        {
            var session = New();
            var seq = 0L;
            session.Apply(new PlayerAction(0, ++seq, ActionKind.Emergency, 0));
            for (var i = 0; i < 60 * 30; i++)
            {
                session.Advance();
            }

            session.Apply(new PlayerAction(0, ++seq, ActionKind.Vote, 1));
            session.Apply(new PlayerAction(1, ++seq, ActionKind.Vote, 0));
            session.Apply(new PlayerAction(2, ++seq, ActionKind.Vote, 3));
            session.Apply(new PlayerAction(3, ++seq, ActionKind.Vote, 2));
            Assert.That(session.Phase, Is.EqualTo(Phase.Action));
            foreach (var player in session.ViewFor(0).Players)
            {
                Assert.That(player.Alive, Is.True, "同点では誰も追放されない");
            }
        }

        [Test]
        public void EjectingImpostorWinsForCrew()
        {
            var session = New();
            var impostor = ImpostorOf(session);
            var seq = 0L;
            session.Apply(new PlayerAction(0, ++seq, ActionKind.Emergency, 0));
            for (var i = 0; i < 60 * 30; i++)
            {
                session.Advance();
            }

            for (var i = 0; i < 4; i++)
            {
                session.Apply(new PlayerAction(
                    i, ++seq, ActionKind.Vote, i == impostor ? (impostor + 1) % 4 : impostor));
            }

            Assert.That(session.Finished, Is.True);
            Assert.That(session.CrewWon, Is.True);
            Assert.That(session.ViewFor(0).ImpostorId, Is.EqualTo(impostor));
        }

        [Test]
        public void CrewTaskCompletionWins()
        {
            var session = New();
            var impostor = ImpostorOf(session);
            var seq = 0L;
            for (var guard = 0; guard < 500 && !session.Finished; guard++)
            {
                for (var player = 0; player < 4; player++)
                {
                    if (player == impostor)
                    {
                        continue;
                    }

                    foreach (var task in session.ViewFor(player).MyTasks)
                    {
                        if (!task.Done)
                        {
                            session.Apply(new PlayerAction(player, ++seq, ActionKind.Move, task.Room));
                            for (var i = 0; i < task.Required; i++)
                            {
                                session.Apply(new PlayerAction(player, ++seq, ActionKind.DoTask, 0));
                            }
                        }
                    }
                }
            }

            Assert.That(session.Finished, Is.True);
            Assert.That(session.CrewWon, Is.True);
        }

        [Test]
        public void ImpostorKillNeedsSameRoomAndCooldown()
        {
            var session = New();
            var impostor = ImpostorOf(session);
            var target = (impostor + 1) % 4;
            var seq = 0L;
            Assert.That(
                session.Apply(new PlayerAction(impostor, ++seq, ActionKind.Kill, target)),
                Is.False, "クールダウン中はキルできない");
            for (var i = 0; i < 60 * 20; i++)
            {
                session.Advance();
            }

            session.Apply(new PlayerAction(target, ++seq, ActionKind.Move, 5));
            Assert.That(
                session.Apply(new PlayerAction(impostor, ++seq, ActionKind.Kill, target)),
                Is.False, "別室はキルできない");
            session.Apply(new PlayerAction(impostor, ++seq, ActionKind.Move, 5));
            Assert.That(
                session.Apply(new PlayerAction(impostor, ++seq, ActionKind.Kill, target)),
                Is.True);
            Assert.That(session.ViewFor(0).Players[target].Alive, Is.False);
        }

        [Test]
        public void ReportStartsMeeting()
        {
            var session = New();
            var impostor = ImpostorOf(session);
            var target = (impostor + 1) % 4;
            var reporter = (impostor + 2) % 4;
            var seq = 0L;
            for (var i = 0; i < 60 * 20; i++)
            {
                session.Advance();
            }

            session.Apply(new PlayerAction(impostor, ++seq, ActionKind.Kill, target));
            session.Apply(new PlayerAction(reporter, ++seq, ActionKind.Report, 0));
            Assert.That(session.Phase, Is.EqualTo(Phase.Meeting));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new DeductionSession(new DeductionConfig { PlayerCount = 5 }, 1));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new DeductionSession(new DeductionConfig { MeetingTicks = 1 }, 1));
        }
    }
}
