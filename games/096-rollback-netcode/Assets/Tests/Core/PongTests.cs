using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class PongTests
    {
        private static int ScriptedInput(long tick, int player) =>
            (int)((tick / (17 + (player * 11))) % 3) - 1;

        [Test]
        public void SameInputsSameHash()
        {
            var config = new PongConfig();
            var a = new PongMatch(config, 42);
            var b = new PongMatch(config, 42);
            for (var tick = 0; tick < 3600; tick++)
            {
                a.Step(ScriptedInput(tick, 0), ScriptedInput(tick, 1));
                b.Step(ScriptedInput(tick, 0), ScriptedInput(tick, 1));
            }

            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            Assert.That(a.Hash(), Is.EqualTo(0xEFF36429u));
        }

        [Test]
        public void SnapshotRestoreReproducesFuture()
        {
            var config = new PongConfig();
            var match = new PongMatch(config, 7);
            for (var tick = 0; tick < 500; tick++)
            {
                match.Step(ScriptedInput(tick, 0), ScriptedInput(tick, 1));
            }

            var snapshot = match.State;
            for (var tick = 500; tick < 900; tick++)
            {
                match.Step(ScriptedInput(tick, 0), ScriptedInput(tick, 1));
            }

            var expected = match.Hash();
            match.Restore(snapshot);
            for (var tick = 500; tick < 900; tick++)
            {
                match.Step(ScriptedInput(tick, 0), ScriptedInput(tick, 1));
            }

            Assert.That(match.Hash(), Is.EqualTo(expected));
        }

        [Test]
        public void DelayedInputsConvergeToSameFinalState()
        {
            var config = new PongConfig();
            const int delay = 9;
            var host = new RollbackSession(config, 123, 0);
            var guest = new RollbackSession(config, 123, 1);
            for (var tick = 0; tick < 2400; tick++)
            {
                host.Advance(ScriptedInput(tick, 0));
                guest.Advance(ScriptedInput(tick, 1));
                if (tick >= delay)
                {
                    foreach (var (inputTick, input) in host.RecentLocalInputs(16))
                    {
                        if (inputTick <= tick - delay)
                        {
                            guest.ReceiveRemote(inputTick, input);
                        }
                    }

                    foreach (var (inputTick, input) in guest.RecentLocalInputs(16))
                    {
                        if (inputTick <= tick - delay)
                        {
                            host.ReceiveRemote(inputTick, input);
                        }
                    }
                }
            }

            // 残りの入力をすべて届ける。
            foreach (var (inputTick, input) in host.RecentLocalInputs(64))
            {
                guest.ReceiveRemote(inputTick, input);
            }

            foreach (var (inputTick, input) in guest.RecentLocalInputs(64))
            {
                host.ReceiveRemote(inputTick, input);
            }

            Assert.That(host.Hash(), Is.EqualTo(guest.Hash()));
            Assert.That(host.RollbackCount, Is.GreaterThan(0), "予測外れで巻き戻しが起きる");
        }

        [Test]
        public void LossAndReorderDoNotBreak()
        {
            var config = new PongConfig();
            var host = new RollbackSession(config, 99, 0);
            var guest = new RollbackSession(config, 99, 1);
            var pending = new System.Collections.Generic.List<(int DeliverAt, bool ToGuest, long Tick, int Input)>();
            for (var tick = 0; tick < 1800; tick++)
            {
                host.Advance(ScriptedInput(tick, 0));
                guest.Advance(ScriptedInput(tick, 1));
                if (tick % 7 is not (2 or 3))
                {
                    foreach (var (inputTick, input) in host.RecentLocalInputs(16))
                    {
                        pending.Add((tick + 1 + ((tick * 13) % 19), true, inputTick, input));
                    }
                }

                if (tick % 11 is not (4 or 5 or 6))
                {
                    foreach (var (inputTick, input) in guest.RecentLocalInputs(16))
                    {
                        pending.Add((tick + 1 + ((tick * 17) % 19), false, inputTick, input));
                    }
                }

                for (var i = pending.Count - 1; i >= 0; i--)
                {
                    if (pending[i].DeliverAt <= tick)
                    {
                        if (pending[i].ToGuest)
                        {
                            guest.ReceiveRemote(pending[i].Tick, pending[i].Input);
                        }
                        else
                        {
                            host.ReceiveRemote(pending[i].Tick, pending[i].Input);
                        }

                        pending.RemoveAt(i);
                    }
                }
            }

            foreach (var (_, toGuest, inputTick, input) in pending)
            {
                if (toGuest)
                {
                    guest.ReceiveRemote(inputTick, input);
                }
                else
                {
                    host.ReceiveRemote(inputTick, input);
                }
            }

            foreach (var (inputTick, input) in host.RecentLocalInputs(16))
            {
                guest.ReceiveRemote(inputTick, input);
            }

            foreach (var (inputTick, input) in guest.RecentLocalInputs(16))
            {
                host.ReceiveRemote(inputTick, input);
            }

            Assert.That(host.Hash(), Is.EqualTo(guest.Hash()));
        }

        [TestCase(128, 1, false)]
        [TestCase(129, 1, true)]
        [TestCase(129, 0, false)]
        public void LateInputIsConfirmedOnlyWhenApplied(int age, int input, bool fails)
        {
            var session = new RollbackSession(new PongConfig { InputDelayTicks = 0 }, 5, 0);
            for (var i = 0; i < age; i++)
            {
                session.Advance(0);
            }

            session.ReceiveRemote(0, input);
            Assert.That(session.FailedInputTick.HasValue, Is.EqualTo(fails));
            Assert.That(session.ContiguousConfirmedRemoteTick, Is.EqualTo(fails ? -1 : 0));
            Assert.That(session.RollbackCount, Is.EqualTo(age == 128 ? 1 : 0));
            if (fails)
            {
                for (var i = 0; i < age; i++)
                {
                    session.ReceiveRemote(i, 0);
                }

                Assert.That(session.ContiguousConfirmedRemoteTick, Is.EqualTo(-1));
                Assert.That(session.ConfirmedFinished, Is.False);
            }
        }

        [Test]
        public void LateInputCancelsThePredictedWinningPoint()
        {
            var config = new PongConfig { WinScore = 1, BallSpeed = 4096, InputDelayTicks = 0 };
            var session = new RollbackSession(config, 5, 1);
            session.ReceiveRemote(0, 1);
            for (var i = 0; i < 66; i++)
            {
                session.Advance(0);
            }

            Assert.That(session.State.Finished, Is.True);
            Assert.That(session.ConfirmedFinished, Is.False);
            for (var i = 1; i < 66; i++)
            {
                session.ReceiveRemote(i, 0);
            }

            Assert.That(session.State.Finished, Is.False);
            Assert.That(session.State.FinishTick, Is.Zero);
            Assert.That(session.ConfirmedStateTick, Is.EqualTo(66));
            Assert.That(session.RollbackCount, Is.Positive);
        }

        [Test]
        public void InputHistoryRemainsBoundedInALongMatch()
        {
            var config = new PongConfig();
            var session = new RollbackSession(config, 5, 0);
            for (var i = 0; i < 60000; i++)
            {
                session.ReceiveRemote(i + config.InputDelayTicks, ScriptedInput(i, 0));
                session.Advance(0);
            }

            Assert.That(session.RetainedInputCount, Is.LessThan(3 * (config.SnapshotCapacity + 5)));
        }

        [Test]
        public void PredictionMissResimulates()
        {
            var config = new PongConfig();
            var session = new RollbackSession(config, 3, 0);
            for (var tick = 0; tick < 120; tick++)
            {
                session.Advance(0);
            }

            var before = session.State.RightY;
            session.ReceiveRemote(60, 1);
            Assert.That(session.PredictionMisses, Is.EqualTo(1));
            Assert.That(session.RollbackCount, Is.EqualTo(1));
            Assert.That(session.MaxRollbackTicks, Is.EqualTo(60));
            Assert.That(session.State.RightY, Is.Not.EqualTo(before), "再シミュレーションで位置が変わる");
        }

        [Test]
        public void MatchFinishesAtWinScore()
        {
            var config = new PongConfig { WinScore = 2 };
            var match = new PongMatch(config, 11);
            var guard = 0;
            while (!match.State.Finished && guard++ < 60 * 600)
            {
                // 左だけボールを追い、右は動かない。
                var left = Math.Sign(match.State.BallY - match.State.LeftY);
                match.Step(left, 0);
            }

            Assert.That(match.State.Finished, Is.True);
            Assert.That(
                Math.Max(match.State.LeftScore, match.State.RightScore),
                Is.EqualTo(config.WinScore));
        }

        [TestCase(-1, true)]
        [TestCase(0, true)]
        [TestCase(1, false)]
        public void FastBallTestsPaddleEdgeAtTheCrossing(int edgeOffset, bool bounces)
        {
            var match = new PongMatch(new PongConfig { BallSpeed = 4096 }, 1);
            var state = match.State;
            state.ServeTimer = 0;
            state.BallX = PongMatch.PaddleX + PongMatch.BallRadius + 4096;
            state.BallVx = -8192;
            state.BallVy = 4096;
            state.BallY = state.LeftY + (PongMatch.PaddleHeight / 2) - 2048 + edgeOffset;
            match.Restore(state);
            match.Step(0, 0);

            Assert.That(match.State.BallVx > 0, Is.EqualTo(bounces));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new PongMatch(new PongConfig { WinScore = 0 }, 1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new RollbackSession(new PongConfig(), 1, 2));
        }
    }
}
