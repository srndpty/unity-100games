using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class RaceFlowTests
    {
        private const double Tick = 1.0 / RaceFlow.TickRate;

        [Test]
        public void TitleStartsARaceAndTheResultCanBeReplayed()
        {
            var config = new KartConfig { MaxRaceTicks = 40, StartDelayTicks = 2 };
            var flow = new RaceFlow(config, Track.Parse(TestKit.DataText("Track.txt"), config));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Frames(flow, 0, 1.0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            var first = flow.Race.Hash();
            flow.Apply(new Intent(IntentKind.Submit, 1.0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Race.Tick, Is.EqualTo(0));
            Assert.That(flow.Race.Hash(), Is.Not.EqualTo(first));
        }

        [Test]
        public void InputAfterTheResultDoesNotChangeTheRace()
        {
            var config = new KartConfig { MaxRaceTicks = 20, StartDelayTicks = 0 };
            var flow = new RaceFlow(config, Track.Parse(TestKit.DataText("Track.txt"), config));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            Frames(flow, 0, 1.0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            var hash = flow.Race.Hash();
            flow.Apply(new Intent(IntentKind.AccelDown, 1.0));
            flow.Advance(2.0);
            Assert.That(flow.Race.Hash(), Is.EqualTo(hash));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [Test]
        public void TheResultOpensOnTheTickThePlayerFinishesWithoutWaitingForCpus()
        {
            var flow = TestKit.Flow();
            flow.Pilot = new Autopilot();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.TakeEvents();
            var guard = 0;
            while (!flow.Race.KartAt(0).Finished && guard < new KartConfig().MaxRaceTicks + 5)
            {
                Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
                flow.StepTick();
                guard++;
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result), "完走した Tick に結果へ移る");
            Assert.That(flow.TakeEvents() & FlowEvents.Result, Is.EqualTo(FlowEvents.Result));
            Assert.That(flow.Race.Tick, Is.EqualTo(flow.Race.KartAt(0).FinishTick));
            Assert.That(flow.Won, Is.True, $"順位 {flow.Race.PlaceOf(0)}");
            var running = 0;
            for (var i = 1; i <= 3; i++) { if (!flow.Race.KartAt(i).Finished) { running++; } }
            Assert.That(running, Is.GreaterThan(0), "CPU の完走を待っていない");

            var tick = flow.Race.Tick;
            flow.StepTick();
            Assert.That(flow.Race.Tick, Is.EqualTo(tick), "結果の後は CPU も進めない");
        }

        [Test]
        public void NoInputStillReachesTheResultWithThePlayerLast()
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            var guard = 0;
            while (flow.Screen == AppScreen.Playing && guard < new KartConfig().MaxRaceTicks + 5)
            {
                flow.StepTick();
                guard++;
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.Won, Is.False);
            Assert.That(flow.Race.PlaceOf(0), Is.EqualTo(4));
        }

        [Test]
        public void SameKeysGiveTheSameStateAtAnyFrameRate()
        {
            var keys = new List<Intent>
            {
                new(IntentKind.AccelDown, 0.20),
                new(IntentKind.SteerLeftDown, 0.50),
                new(IntentKind.DriftDown, 0.70),
                new(IntentKind.DriftUp, 0.90),
                new(IntentKind.SteerLeftUp, 1.05),
                new(IntentKind.AccelUp, 1.40),
            };

            uint? expected = null;
            foreach (var frame in new[] { 1.0 / 30, 1.0 / 60, 1.0 / 144, 1.0 / 240, -1.0 })
            {
                var flow = TestKit.Flow();
                flow.Apply(new Intent(IntentKind.Submit, 0));
                var random = new Random(5);
                var next = 0;
                for (var now = 0.0; now < 2.0;)
                {
                    now = Math.Min(2.0, now + (frame > 0 ? frame : 0.002 + (random.NextDouble() * 0.04)));
                    while (next < keys.Count && keys[next].Time <= now) { flow.Apply(keys[next++]); }
                    flow.Advance(now);
                }

                Assert.That(flow.Race.Tick, Is.EqualTo(2 * RaceFlow.TickRate), $"frame {frame}");
                var hash = flow.Race.Hash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected), $"frame {frame}");
            }
        }

        [Test]
        public void FocusLossDropsTheDriftWithoutABoost([Values(true, false)] bool keyUpFirst)
        {
            var config = new KartConfig { StartDelayTicks = 0, TurnAtLow = 30, TurnAtHigh = 20, DriftTurn = 10 };
            var flow = new RaceFlow(config, Track.Parse(WideText(), config));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, 0));
            Frames(flow, 0, 40 * Tick);
            flow.Apply(new Intent(IntentKind.SteerLeftDown, 40 * Tick));
            flow.Apply(new Intent(IntentKind.DriftDown, 40 * Tick));
            Frames(flow, 40 * Tick, 50 * Tick);
            Assert.That(flow.Race.KartAt(0).DriftTicks, Is.GreaterThan(0));

            var up = new Intent(IntentKind.DriftUp, 50 * Tick);
            if (keyUpFirst) { flow.Apply(up); }
            flow.SetFocus(false);
            if (!keyUpFirst) { flow.Apply(up); }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            Assert.That(flow.Race.KartAt(0).DriftTicks, Is.EqualTo(0));
            Assert.That(flow.Race.KartAt(0).BoostLeft, Is.EqualTo(0));
            var tick = flow.Race.Tick;
            flow.Advance(2.0);
            Assert.That(flow.Race.Tick, Is.EqualTo(tick));
            flow.SetFocus(true);
            flow.Apply(new Intent(IntentKind.Cancel, 2.0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void AfterResumeANewlyPressedSecondKeyWorksWhileTheHeldKeyStaysOff()
        {
            // W（4）と A（0）を押したまま一時停止 → 再開。押したままのキーは効かず、↑（5）・←（1）を新しく押すとすぐ効く。
            var config = new KartConfig { StartDelayTicks = 0 };
            var flow = new RaceFlow(config, Track.Parse(WideText(), config));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, 0, 4));
            flow.Apply(new Intent(IntentKind.SteerLeftDown, 0, 0));
            Assert.That(flow.Held.Accelerate, Is.True);
            flow.Apply(new Intent(IntentKind.Cancel, Tick));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(new Intent(IntentKind.Submit, 2 * Tick));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Held.Accelerate, Is.False, "押したままの W は効かない");
            Assert.That(flow.Held.Steer, Is.EqualTo(0));

            flow.Apply(new Intent(IntentKind.AccelDown, 3 * Tick, 5));
            flow.Apply(new Intent(IntentKind.SteerLeftDown, 3 * Tick, 1));
            Assert.That(flow.Held.Accelerate, Is.True, "新しく押した ↑ は効く");
            Assert.That(flow.Held.Steer, Is.EqualTo(1));

            flow.Apply(new Intent(IntentKind.AccelUp, 4 * Tick, 5));
            flow.Apply(new Intent(IntentKind.SteerLeftUp, 4 * Tick, 1));
            Assert.That(flow.Held.Accelerate, Is.False, "↑ を離すと止まる");
            Assert.That(flow.Held.Steer, Is.EqualTo(0));
        }

        [Test]
        public void ACleanReleaseStillGrantsTheBoost()
        {
            var config = new KartConfig { StartDelayTicks = 0, TurnAtLow = 30, TurnAtHigh = 20, DriftTurn = 10 };
            var flow = new RaceFlow(config, Track.Parse(WideText(), config));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, 0));
            Frames(flow, 0, 40 * Tick);
            flow.Apply(new Intent(IntentKind.SteerLeftDown, 40 * Tick));
            flow.Apply(new Intent(IntentKind.DriftDown, 40 * Tick));
            var releaseAt = (40 + config.MiniTurboTicks + 2) * Tick;
            Frames(flow, 40 * Tick, releaseAt);
            flow.Apply(new Intent(IntentKind.DriftUp, releaseAt));
            flow.Advance(releaseAt + Tick);
            Assert.That(flow.Race.KartAt(0).BoostLeft, Is.GreaterThan(0));
        }

        private static void Frames(RaceFlow flow, double from, double to)
        {
            for (var now = from; now < to - 1e-9; now += Tick) { flow.Advance(Math.Min(to, now + Tick)); }
        }

        private static string WideText()
        {
            var text = new System.Text.StringBuilder();
            void Station(int x, int y) => text.Append("station ").Append(x).Append(' ').Append(y).Append(" 4000\n");
            for (var x = 28000; x <= 60000; x += 4000) { Station(x, 0); }
            for (var y = 4000; y <= 40000; y += 4000) { Station(60000, y); }
            for (var x = 56000; x >= 0; x -= 4000) { Station(x, 40000); }
            for (var y = 36000; y >= 4000; y -= 4000) { Station(0, y); }
            for (var x = 0; x <= 24000; x += 4000) { Station(x, 0); }
            text.Append("runoff 0\ncheckpoint 0\ncheckpoint 15\ncheckpoint 25\ncheckpoint 40\n");
            return text.ToString();
        }

        private static RaceFlow FinalRun(bool alternate)
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            if (!alternate) { flow.Pilot = new Autopilot(); }
            return flow;
        }

        // 別試合で決着までの長さを測り、最後の 30 Tick を時計で進める。
        private static RaceFlow BeforeResult(bool alternate = false, int fps = 60)
        {
            var reference = FinalRun(alternate);
            int ticks = 0;
            while (reference.Screen == AppScreen.Playing && ticks < 200000)
            {
                reference.StepTick();
                ticks++;
            }

            Assert.That(reference.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(reference.Race.KartAt(0).Finished, Is.EqualTo(!alternate));
            var flow = FinalRun(alternate);
            for (int i = 30; i < ticks; i++) { flow.StepTick(); }
            int rate = fps == 0 ? 60 : fps;
            for (int i = 1; i < rate / 2; i++) { flow.Advance((i + .1) / rate); }
            Assert.That(flow.Screen, Is.Not.EqualTo(AppScreen.Result));
            return flow;
        }

        [TestCase(IntentKind.Submit, .5, false)]
        [TestCase(IntentKind.Submit, .5, true)]
        [TestCase(IntentKind.Submit, .5001, false)]
        [TestCase(IntentKind.Submit, .5001, true)]
        [TestCase(IntentKind.Cancel, .5, false)]
        [TestCase(IntentKind.Cancel, .5, true)]
        [TestCase(IntentKind.Back, .5, false)]
        [TestCase(IntentKind.Retry, .5, false)]
        public void FinalTickInputCannotLeaveResult(IntentKind kind, double time, bool alternate)
        {
            var flow = BeforeResult(alternate);
            flow.Apply(new Intent(kind, time));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [Test]
        public void LateSubmitAndExactResultTime()
        {
            var flow = BeforeResult();
            flow.Advance(.504);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(new Intent(IntentKind.Submit, .4999));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(new Intent(IntentKind.Submit, .5));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(0)]
        public void PendingInputsGiveSameResultAcrossFrames(int fps)
        {
            var grouped = BeforeResult(fps: fps);
            var split = BeforeResult(fps: fps);
            double end = fps == 0 ? 10 : .4999 + (1.0 / fps);
            foreach (var flow in new[] { grouped, split })
            {
                int received = flow.ScreenVersion;
                flow.ApplyReceived(new Intent(IntentKind.Submit, .4999), received);
                Assert.That(flow.Screen, Is.Not.EqualTo(AppScreen.Result));
                if (flow == split) { flow.Advance(end); }
                flow.ApplyReceived(new Intent(IntentKind.Submit, end), received);
                flow.ApplyReceived(new Intent(IntentKind.Cancel, end), received);
                flow.Advance(end);
                Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            }

            Assert.That(grouped.Race.Hash(), Is.EqualTo(split.Race.Hash()));
        }

        [Test]
        public void FocusAndReturnToSameScreenInvalidateOldDecisions()
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            int previous = flow.ScreenVersion;
            flow.SetFocus(false, 1);
            flow.SetFocus(true, 100);
            flow.SetFocus(true, 101);
            Assert.That(flow.ScreenVersion, Is.EqualTo(previous + 1));
            flow.Apply(new Intent(IntentKind.Submit, 99));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(new Intent(IntentKind.Submit, 100));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.ApplyReceived(new Intent(IntentKind.Cancel, 100), previous);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.Advance(100.01);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OldPressIsIgnoredAndOldReleaseStillClears(bool press)
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            int previous = flow.ScreenVersion;
            flow.Apply(new Intent(IntentKind.Cancel, 0));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            var down = new Intent(IntentKind.AccelDown, 0);
            if (press) { flow.ApplyReceived(down, previous); }
            else
            {
                flow.Apply(down);
                flow.ApplyReceived(new Intent(IntentKind.AccelUp, 0), previous);
            }

            Assert.That(flow.Held.Accelerate, Is.False);
        }

        [Test]
        public void StartingGridAndRetryKeepIndependentKeys()
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, 0, 4));
            flow.Apply(new Intent(IntentKind.AccelDown, 0, 5));
            flow.Apply(new Intent(IntentKind.AccelUp, 0, 4));
            flow.Apply(new Intent(IntentKind.BrakeDown, 0));
            flow.Apply(new Intent(IntentKind.DriftDown, 0));
            flow.Apply(new Intent(IntentKind.SteerLeftDown, 0));
            Assert.That(flow.Held, Is.EqualTo(new Drive(true, true, 1, true)));
            flow.Apply(new Intent(IntentKind.Cancel, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, 0, 4));
            flow.Apply(new Intent(IntentKind.Retry, 0));
            Assert.That(flow.Held, Is.EqualTo(Drive.None));
            flow.Apply(new Intent(IntentKind.AccelDown, 0, 4));
            Assert.That(flow.Held.Accelerate, Is.True);
        }

        [TestCase(0)]
        [TestCase(300)]
        public void LongFrameEndsOnFirstOfFiveRemainingTicks(double origin)
        {
            // あと 1 Tick。10 秒分の 600 Tick のうち実行するのは 596〜600。
            double boundary = origin + (596.0 / 60);
            foreach (double time in new[] { boundary - .0001, boundary, boundary + .0001, origin + 9.95 })
            {
                var flow = BeforeResult();
                if (origin > 0)
                {
                    flow.Apply(new Intent(IntentKind.Cancel, .4999));
                    Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
                    flow.Apply(new Intent(IntentKind.Submit, origin));
                }

                flow.Advance(origin + 10);
                Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
                flow.Apply(new Intent(IntentKind.Submit, time));
                Assert.That(flow.Screen, Is.EqualTo(time < boundary ? AppScreen.Result : AppScreen.Playing));
            }
        }

        [Test]
        public void UntimedFocusLossDoesNotReuseTheLastPressTime()
        {
            var flow = TestKit.Flow();
            var submit = new Intent(IntentKind.Submit, .001);
            flow.Apply(submit);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.Apply(new Intent(IntentKind.Submit, .01));
            Assert.That(flow.ScreenVersion, Is.EqualTo(1));
            flow.SetFocus(false);
            flow.SetFocus(true);
            Assert.That(flow.ScreenVersion, Is.EqualTo(2));
            flow.Apply(new Intent(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(submit);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.ScreenVersion, Is.EqualTo(3));
        }

        [Test]
        public void InputAndAdvanceShareFiveTicks()
        {
            var flow = TestKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.AccelDown, .051));
            Assert.That(flow.Race.Tick, Is.EqualTo(3));
            flow.Advance(10);
            Assert.That(flow.Race.Tick, Is.EqualTo(5));
        }
    }
}
