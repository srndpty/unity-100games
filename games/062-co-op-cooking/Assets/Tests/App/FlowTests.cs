using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れと入力。</summary>
    public sealed class FlowTests
    {
        private static CookFlow Flow(FlowSettings? settings = null) => new(new ShiftConfig(), 1234, settings ?? new FlowSettings());

        private static void Tap(CookFlow f, int player, InputButton b)
        {
            f.Press(player, b);
            f.Release(player, b);
            f.FlushIntents();
        }

        /// <summary>タイトルから始めて、よーいを抜けたキッチン。</summary>
        private static CookFlow InKitchen(TeamMode mode = TeamMode.Duo)
        {
            var f = Flow();
            if (mode == TeamMode.Solo) { Tap(f, 0, InputButton.Down); }
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Ready));
            f.StepTicks(new FlowSettings().ReadyTicks);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            return f;
        }

        [Test]
        public void TitleStartsAMatchWithAReadyPhase()
        {
            var f = Flow();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(f, 1, InputButton.Grab);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Ready), "2P の持つキーでも決定");
            Assert.That(f.Mode, Is.EqualTo(TeamMode.Duo));
            var s = f.Shift!;
            f.Press(0, InputButton.Right);
            f.StepTicks(10);
            Assert.That(s.Tick, Is.Zero, "よーいの間は試合が進まない");
            f.StepTicks(new FlowSettings().ReadyTicks - 10);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            var x = s.Chefs[0].Body.X;
            f.StepTicks(1);
            Assert.That(s.Chefs[0].Body.X, Is.GreaterThan(x), "よーいの間に押していた移動キーは始まってから効く");
        }

        [Test]
        public void TwoPlayersMoveIndependently()
        {
            var f = InKitchen();
            var s = f.Shift!;
            var a = s.Chefs[0].Body;
            var b = s.Chefs[1].Body;
            f.Press(0, InputButton.Up);
            f.Press(1, InputButton.Left);
            f.StepTicks(5);
            Assert.That(s.Chefs[0].Body.Y, Is.GreaterThan(a.Y));
            Assert.That(s.Chefs[0].Body.X, Is.EqualTo(a.X));
            Assert.That(s.Chefs[1].Body.X, Is.LessThan(b.X));
            Assert.That(s.Chefs[1].Body.Y, Is.EqualTo(b.Y));
            f.Release(0, InputButton.Up);
            f.StepTicks(1);
            var y = s.Chefs[0].Body.Y;
            f.StepTicks(3);
            Assert.That(s.Chefs[0].Body.Y, Is.EqualTo(y), "離したら止まる");
            Assert.That(s.Chefs[1].Body.X, Is.LessThan(b.X - (5 * s.ChefSpeed)), "2P は押したまま");
        }

        [Test]
        public void DiagonalWithTwoKeysAndOppositeKeysLastWins()
        {
            var f = InKitchen();
            var s = f.Shift!;
            f.Press(0, InputButton.Up);
            f.Press(0, InputButton.Right);
            f.StepTicks(1);
            Assert.That(s.Chefs[0].FaceX, Is.EqualTo(1));
            Assert.That(s.Chefs[0].FaceY, Is.EqualTo(1));
            f.Press(0, InputButton.Left);
            f.StepTicks(1);
            Assert.That(s.Chefs[0].FaceX, Is.EqualTo(-1), "後に押した左が効く");
        }

        /// <summary>1P を米の箱の前まで歩かせる。</summary>
        private static void WalkToCrate(CookFlow f, string node)
        {
            var s = f.Shift!;
            var crate = -1;
            for (var i = 0; i < s.Stations.Count; i++)
            {
                if (s.Stations[i].Kind == StationKind.Crate && s.Stations[i].Spot.CrateNode == s.Book.Node(node)) { crate = i; }
            }

            var pilot = new KeyPilot(0);
            for (var i = 0; i < 900; i++)
            {
                var input = Steering.Toward(s, 0, crate, out var facing);
                if (facing) { break; }
                foreach (var it in pilot.Diff(input)) { f.Enqueue(it); }
                f.StepTicks(1);
            }

            foreach (var it in pilot.ReleaseAll()) { f.Enqueue(it); }
            f.StepTicks(1);
            Assert.That(s.TargetStation(0), Is.EqualTo(crate));
        }

        [Test]
        public void GrabPressedAndReleasedWithinATickStillCountsOnce()
        {
            var f = InKitchen();
            var s = f.Shift!;
            WalkToCrate(f, DefaultMenu.Rice);
            f.Press(0, InputButton.Grab);
            f.Release(0, InputButton.Grab);
            f.StepTicks(1);
            Assert.That(s.Chefs[0].Hand.IsFood, Is.True);
            f.StepTicks(5);
            Assert.That(s.FoodsTaken, Is.EqualTo(1), "押下 1 回は 1 回だけ効く");
        }

        [Test]
        public void HoldingGrabDoesNotRepeat()
        {
            var f = InKitchen();
            var s = f.Shift!;
            WalkToCrate(f, DefaultMenu.Rice);
            f.Press(0, InputButton.Grab);
            f.StepTicks(30);
            Assert.That(s.FoodsTaken, Is.EqualTo(1));
            Assert.That(s.Chefs[0].Hand.IsFood, Is.True, "押したままで置き直さない");
        }

        [Test]
        public void TwoQuickPressesInOneTickAreBothApplied()
        {
            var f = InKitchen();
            var s = f.Shift!;
            WalkToCrate(f, DefaultMenu.Rice);
            for (var i = 0; i < 2; i++)
            {
                f.Press(0, InputButton.Grab);
                f.Release(0, InputButton.Grab);
            }

            f.StepTicks(1);
            Assert.That(s.Chefs[0].Hand.IsFood, Is.True, "1 回目は取る");
            f.StepTicks(1);
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.Refused && e.Refusal == Refusal.NotAccepted), "2 回目は次の Tick に持ち越す（箱には戻せない）");
        }

        [Test]
        public void PauseStopsTheClockAndForgetsHeldKeys()
        {
            var f = InKitchen();
            var s = f.Shift!;
            f.Press(0, InputButton.Right);
            f.StepTicks(2);
            var tick = s.Tick;
            Tap(f, 1, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            f.StepTicks(50);
            Assert.That(s.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            Tap(f, 0, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            var x = s.Chefs[0].Body.X;
            f.StepTicks(3);
            Assert.That(s.Chefs[0].Body.X, Is.EqualTo(x), "一時停止の前に押していた移動は忘れる");
        }

        [Test]
        public void PauseDuringReadyResumesTheCountdown()
        {
            var f = Flow();
            Tap(f, 0, InputButton.Confirm);
            f.StepTicks(100);
            Tap(f, 0, InputButton.Cancel);
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Ready));
            Assert.That(f.PhaseTicksLeft, Is.EqualTo(new FlowSettings().ReadyTicks - 100));
        }

        [Test]
        public void FocusLossPausesAndDropsInputsUntilManualResume()
        {
            var f = InKitchen();
            var s = f.Shift!;
            f.Press(0, InputButton.Up);
            f.OnFocusChanged(false);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            f.Press(0, InputButton.Cancel);
            f.FlushIntents();
            f.OnFocusChanged(true);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused), "喪失中の入力は戻った後にも当てない");
            Tap(f, 0, InputButton.Grab);
            var tick = s.Tick;
            f.StepTicks(5);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            Assert.That(s.Tick, Is.EqualTo(tick + 5));
            Assert.That(s.Chefs[0].Body.Y, Is.EqualTo(Shift.Create(new ShiftConfig(), 1).Chefs[0].Body.Y), "喪失前の移動キーは忘れる");
        }

        [Test]
        public void SoloModeIgnoresSecondPlayerKeysAndMovesTheBot()
        {
            var f = InKitchen(TeamMode.Solo);
            Assert.That(f.Mode, Is.EqualTo(TeamMode.Solo));
            var s = f.Shift!;
            f.Press(1, InputButton.Left);
            f.StepTicks(300);
            Assert.That(f.Bot.Presses, Is.GreaterThan(0), "2P は操縦役が動かす");
            Assert.That(s.FoodsTaken + s.History.Count, Is.GreaterThan(0));
        }

        [Test]
        public void FinishThenResultThenReplayWithANewSeed()
        {
            var settings = new FlowSettings { ReadyTicks = 0, FinishTicks = 30 };
            var f = new CookFlow(new ShiftConfig { DurationTicks = 120 }, 77, settings);
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            var first = f.Shift!;
            f.StepTicks(120);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Finish));
            Assert.That(first.IsOver, Is.True);
            var hash = first.StateHash();
            f.Press(0, InputButton.Right);
            f.Press(0, InputButton.Grab);
            f.StepTicks(10);
            Assert.That(first.StateHash(), Is.EqualTo(hash), "そこまでの後の操作は試合を変えない");
            f.StepTicks(20);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(f.Cues.Failure, Is.EqualTo(1));
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            Assert.That(f.Shift, Is.Not.SameAs(first));
            Assert.That(f.Shift!.Seed, Is.Not.EqualTo(first.Seed), "再プレイは新しいシード");
            Assert.That(f.Serial, Is.EqualTo(2));
            f.StepTicks(120);
            f.StepTicks(30);
            Tap(f, 0, InputButton.Down);
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.Shift, Is.Null);
        }

        [Test]
        public void TitleMenuHowToAndQuit()
        {
            var f = Flow();
            Tap(f, 0, InputButton.Up);
            Assert.That(f.MenuCursor, Is.EqualTo(CookFlow.TitleQuit));
            Tap(f, 0, InputButton.Up);
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HowTo));
            Tap(f, 1, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(f, 0, InputButton.Up);
            Tap(f, 0, InputButton.Confirm);
            Assert.That(f.QuitRequested, Is.True);
        }

        [Test]
        public void RefusalShowsANoticeAboveThatPlayer()
        {
            var f = InKitchen();
            Tap(f, 1, InputButton.Grab);
            f.StepTicks(1);
            Assert.That(f.Notice(1), Is.EqualTo(CookFlow.RefusalText(Refusal.NoStation)));
            Assert.That(f.Notice(0), Is.Empty);
            f.StepTicks(new FlowSettings().NoticeTicks);
            Assert.That(f.Notice(1), Is.Empty);
        }

        [Test]
        public void SameTimedInputsGiveTheSameResultAtAnyFrameRate()
        {
            uint Run(double frame)
            {
                var f = new CookFlow(new ShiftConfig(), 9, new FlowSettings { ReadyTicks = 0 });
                f.Press(0, InputButton.Confirm, 0, 0.0);
                f.Advance(0.0);
                var events = new List<(double T, Intent I)>
                {
                    (0.10, Intent.Press(0, InputButton.Up, 0, 0.10)),
                    (0.20, Intent.Press(1, InputButton.Left, 0, 0.20)),
                    (0.41, Intent.Press(0, InputButton.Right, 0, 0.41)),
                    (0.55, Intent.Release(0, InputButton.Up, 0, 0.55)),
                    (0.73, Intent.Release(1, InputButton.Left, 0, 0.73)),
                    (0.74, Intent.Press(1, InputButton.Grab, 0, 0.74)),
                    (0.745, Intent.Release(1, InputButton.Grab, 0, 0.745)),
                    (0.90, Intent.Release(0, InputButton.Right, 0, 0.90)),
                };
                var next = 0;
                for (var t = frame; t < 1.5; t += frame)
                {
                    while (next < events.Count && events[next].T <= t)
                    {
                        f.Enqueue(events[next].I);
                        next++;
                    }

                    f.Advance(t);
                }

                f.Advance(1.5);
                return f.Shift!.StateHash();
            }

            var expected = Run(1.0 / 60);
            Assert.That(Run(1.0 / 30), Is.EqualTo(expected));
            Assert.That(Run(1.0 / 144), Is.EqualTo(expected));
            Assert.That(Run(1.0 / 240), Is.EqualTo(expected));
        }

        /// <summary>試合を始めた時刻 0 から、<paramref name="frame"/> 秒ごとに <paramref name="until"/> 秒まで進める。</summary>
        private static CookFlow Clocked(FlowSettings settings, ShiftConfig? config = null)
        {
            var f = new CookFlow(config ?? new ShiftConfig(), 9, settings);
            f.Press(0, InputButton.Confirm, 0, 0.0);
            f.Advance(0.0);
            Assert.That(f.Screen, Is.EqualTo(settings.ReadyTicks > 0 ? FlowScreen.Ready : FlowScreen.Kitchen));
            return f;
        }

        [Test]
        public void ReadyHandsOverToTheKitchenWithoutCountingTimeTwice()
        {
            var settings = new FlowSettings { ReadyTicks = 120 };
            foreach (var frame in new[] { 1.0 / 30, 1.0 / 60, 1.0 / 144, 1.0 / 240 })
            {
                var f = Clocked(settings);
                var target = (120 + 30 + 0.5) / 60.0;
                for (var t = frame; t < target; t += frame) { f.Advance(t); }
                f.Advance(target);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
                Assert.That(f.Shift!.Tick, Is.EqualTo(30), $"よーい 120 Tick の後の 30 Tick だけ進む（{1 / frame:0} fps）");
            }
        }

        [Test]
        public void OneFrameNeverRunsMoreTicksThanTheLimitAcrossScreens()
        {
            var settings = new FlowSettings { ReadyTicks = 120, FinishTicks = 30, MaxTicksPerFrame = 8 };
            var f = Clocked(settings, new ShiftConfig { DurationTicks = 120 });
            var s = f.Shift!;
            var shown = 0L;
            for (var t = 0.25; t < 20; t += 0.25)
            {
                var before = s.Tick + f.PhaseTicksLeft;
                var screen = f.Screen;
                f.Advance(t);
                if (screen == FlowScreen.Kitchen && f.Screen == FlowScreen.Kitchen) { Assert.That(s.Tick - (before - f.PhaseTicksLeft), Is.LessThanOrEqualTo(8)); }
                shown = s.Tick;
            }

            Assert.That(shown, Is.EqualTo(120));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void ScreenChangesHappenAtTheSameTimeAtAnyFrameRate()
        {
            var settings = new FlowSettings { ReadyTicks = 120, FinishTicks = 60 };
            var config = new ShiftConfig { DurationTicks = 180 };
            string Run(double frame)
            {
                var f = Clocked(settings, config);
                var log = new System.Text.StringBuilder();
                var sample = 0.25;
                f.Enqueue(Intent.Press(0, InputButton.Up, 0, 2.05));
                f.Enqueue(Intent.Release(0, InputButton.Up, 0, 2.6));
                for (var t = frame; t < 7; t += frame)
                {
                    f.Advance(t);
                    while (sample <= t)
                    {
                        log.Append($"{sample:0.00}:{f.Screen}:{f.Shift?.Tick}:{f.PhaseTicksLeft};");
                        sample += 0.25;
                    }
                }

                log.Append(f.Shift!.StateHash());
                return log.ToString();
            }

            // 時刻の標本は、フレームの区切りがその時刻を越えた最初のフレームで取るので、細かいフレームどうしで比べる
            var expected = Run(1.0 / 240);
            Assert.That(Run(1.0 / 480), Is.EqualTo(expected));
            Assert.That(Run(1.0 / 960), Is.EqualTo(expected));
        }

        [Test]
        public void KeyPressedRightAfterReadyEndsInTheSameFrameIsKept()
        {
            var f = Clocked(new FlowSettings { ReadyTicks = 120 });
            for (var k = 1; k <= 119; k++) { f.Advance((k + 0.5) / 60); }
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Ready));
            var y = f.Shift!.Chefs[0].Body.Y;
            f.Enqueue(Intent.Press(0, InputButton.Up, 0, 121.5 / 60));
            f.Advance(125.5 / 60);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Kitchen));
            Assert.That(f.Shift!.Chefs[0].Body.Y, Is.GreaterThan(y), "よーいが終わった直後に押した移動が効く");
        }

        [Test]
        public void QueuedGrabsAreDroppedWhenTheShiftEnds()
        {
            var f = new CookFlow(new ShiftConfig { DurationTicks = 120 }, 3, new FlowSettings { ReadyTicks = 0, FinishTicks = 30 });
            Tap(f, 0, InputButton.Confirm);
            f.StepTicks(119);
            for (var i = 0; i < 2; i++)
            {
                f.Press(0, InputButton.Grab);
                f.Release(0, InputButton.Grab);
            }

            f.StepTicks(1);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Finish));
            Assert.That(f.HumanInput(0).Grab, Is.False, "終わったら持ち越した押下を捨てる");
            var hash = f.Shift!.StateHash();
            f.StepTicks(30);
            Assert.That(f.Shift!.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void TwoBotsThroughTheKeyPathReachTheTarget()
        {
            var f = new CookFlow(new ShiftConfig(), 42, new FlowSettings { ReadyTicks = 0, FinishTicks = 1 });
            Tap(f, 0, InputButton.Confirm);
            var s = f.Shift!;
            var brigade = new Brigade();
            var bots = new[] { new ChefBot(0, brigade), new ChefBot(1, brigade) };
            var pilots = new[] { new KeyPilot(0), new KeyPilot(1) };
            var served = new int[3];
            while (f.Screen == FlowScreen.Kitchen)
            {
                for (var p = 0; p < 2; p++)
                {
                    foreach (var it in pilots[p].Diff(bots[p].Next(s))) { f.Enqueue(it); }
                }

                f.StepTicks(1);
                foreach (var e in s.Events)
                {
                    if (e.Kind == ShiftEventKind.Served) { served[s.History[e.Order].Recipe]++; }
                }
            }

            Assert.That(s.Succeeded, Is.True, $"得点 {s.Score}");
            Assert.That(served, Is.All.GreaterThanOrEqualTo(1));
            Assert.That(bots[0].Failures, Is.Empty, string.Join(" / ", bots[0].Failures));
            Assert.That(bots[1].Failures, Is.Empty, string.Join(" / ", bots[1].Failures));
        }
    }
}
