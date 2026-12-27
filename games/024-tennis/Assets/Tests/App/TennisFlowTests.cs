using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class TennisFlowTests
    {
        private const double Start = 1.0;
        private const double Tick = 1.0 / Units.TickRate;

        private static TennisFlow Create(int seed = 1) => new(new TennisConfig(), seed);

        private static TennisFlow Playing(int seed = 1)
        {
            var flow = Create(seed);
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            flow.TakeEvents();
            return flow;
        }

        /// <summary>時刻 <paramref name="from"/> から <paramref name="ticks"/> Tick ぶん、1 Tick ずつ時計を進める（Tick の区間の途中で止める）。</summary>
        private static FlowEvents Walk(TennisFlow flow, double from, int ticks)
        {
            var events = FlowEvents.None;
            for (var i = 1; i <= ticks; i++)
            {
                flow.Advance(from + ((i + 0.5) * Tick));
                events |= flow.TakeEvents();
            }

            return events;
        }

        private static void PlayToResult(TennisFlow flow, int limit = 400000)
        {
            for (var i = 0; i < limit && flow.Screen == AppScreen.Playing; i++)
            {
                flow.StepTick();
                flow.EndFrame();
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [Test]
        public void StartsAtTitle_TimeDoesNothing()
        {
            var flow = Create();
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            flow.Advance(100);
            flow.StepTick();
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void Title_Play_Result_Rematch_WithANewSeed()
        {
            var flow = Create(seed: 7);
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            Assert.That(flow.TakeEvents(), Is.EqualTo(FlowEvents.Started));
            Assert.That(flow.Match!.Seed, Is.EqualTo(7));
            flow.Pilot = new Autopilot();
            PlayToResult(flow);
            Assert.That(flow.TakeEvents() & FlowEvents.MatchWon, Is.EqualTo(FlowEvents.MatchWon));
            Assert.That(flow.Match.IsFinished, Is.True);

            var hash = flow.Match.Hash();
            flow.StepTick();
            flow.Advance(Start + 10000);
            flow.Apply(Intent.Down(Control.Stroke, Start + 10001));
            Assert.That(flow.Match.Hash(), Is.EqualTo(hash), "結果の画面では試合が進まない");

            flow.Apply(Intent.Of(IntentKind.Submit, Start + 10002));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match.Seed, Is.EqualTo(8), "再戦は新しいシード");
            Assert.That(flow.Match.Tick, Is.Zero);
        }

        [Test]
        public void ResultCanGoBackToTitleOrRestart()
        {
            var flow = Playing();
            flow.Pilot = new Autopilot();
            PlayToResult(flow);
            flow.Apply(Intent.Of(IntentKind.Restart, Start + 5000));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match!.Tick, Is.Zero);
            flow.Apply(Intent.Of(IntentKind.BackToTitle, Start + 5001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing), "プレイ中は一時停止してからでないとタイトルへ戻れない");
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + 5002));
            flow.Apply(Intent.Of(IntentKind.BackToTitle, Start + 5003));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void Ticks_FollowTheClock_FromTheStartTime()
        {
            var flow = Playing();
            flow.Advance(Start + (0.5 * Tick));
            Assert.That(flow.Match!.Tick, Is.Zero, "1 Tick ぶんの時間が経つまで進まない");
            flow.Advance(Start + (3.5 * Tick));
            Assert.That(flow.Match.Tick, Is.EqualTo(3));
            flow.Advance(Start + (2 * Tick));
            Assert.That(flow.Match.Tick, Is.EqualTo(3), "時刻が戻っても進まない");
        }

        [Test]
        public void Input_AppliesFromTheTickContainingItsTimestamp()
        {
            var flow = Playing();
            flow.Apply(Intent.Down(Control.Stroke, Start + (2.5 * Tick)));
            Assert.That(flow.Match!.Tick, Is.EqualTo(2), "押下より前の 2 Tick を先に進めた");
            Assert.That(flow.Match.Rally.Phase, Is.EqualTo(RallyPhase.Ready));
            flow.Advance(Start + (3.5 * Tick));
            Assert.That(flow.Match.Rally.Phase, Is.EqualTo(RallyPhase.Toss), "3 Tick 目にトスを上げる");
            Assert.That(flow.TakeEvents() & FlowEvents.Toss, Is.EqualTo(FlowEvents.Toss));
        }

        [Test]
        public void ShortTapStillPresses()
        {
            var flow = Playing();
            flow.Apply(Intent.Down(Control.Stroke, Start + (2.2 * Tick)));
            flow.Apply(Intent.Up(Control.Stroke, Start + (2.4 * Tick)));
            flow.Advance(Start + (3.5 * Tick));
            Assert.That(flow.Match!.Rally.Phase, Is.EqualTo(RallyPhase.Toss), "同じ Tick の中で押して離してもトスを上げる");
        }

        [Test]
        public void Hitch_SharesTheBudget_AndCountsPlayedTime()
        {
            var flow = Playing();
            flow.Apply(Intent.Down(Control.Left, 2.0));
            flow.Apply(Intent.Up(Control.Left, 3.0));
            flow.Advance(Start + 10);
            Assert.That(flow.Match!.Tick, Is.EqualTo(TennisFlow.MaxTicksPerFrame), "入力と時計で合わせて上限まで");
            Assert.That(flow.PlayedTicks, Is.EqualTo(600), "遊んだ時間は実際に経った 10 秒");
        }

        [Test]
        public void Pause_StopsTime_AndKeysAreNotCarried()
        {
            var flow = Playing();
            Walk(flow, Start, 10);
            flow.Apply(Intent.Down(Control.Left, Start + (10.6 * Tick)));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + (10.7 * Tick)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            var tick = flow.Match!.Tick;
            flow.Advance(Start + 50);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick), "一時停止中は進まない");

            flow.Apply(Intent.Of(IntentKind.Submit, Start + 60));
            Walk(flow, Start + 60, 20);
            Assert.That(flow.Match.Near.Position, Is.EqualTo(Positions.Serve(Side.Near, ServeCourt.Deuce, flow.Config)), "サーバーは動かない（押したままの左は持ち越さない）");
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 20));
        }

        [Test]
        public void HeldKeyIsNotCarriedAcrossPause()
        {
            // サーブを返す側：手前の選手がレシーバーになる 2 ポイント目から始める代わりに、場面を作る。
            var flow = Playing();
            var match = flow.Match!;
            var from = new Vec3(0, 100000, 10000);
            match.StageRally(Side.Far, from, ShotSolver.Solve(from, 0, -90000, 2500, 30000, flow.Config.Gravity), new Vec3(0, -110000, 0), from.WithZ(0));
            flow.Apply(Intent.Down(Control.Left, Start + (0.5 * Tick)));
            Walk(flow, Start, 5);
            var x = match.Near.Position.X;
            Assert.That(x, Is.LessThan(0));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + (5.7 * Tick)));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + 10));
            Walk(flow, Start + 10, 5);
            Assert.That(match.Near.Position.X, Is.EqualTo(x), "再開後は押し直すまで動かない");
        }

        [Test]
        public void FocusLossPauses_AndInputWhileUnfocusedIsIgnored()
        {
            var flow = Playing();
            Walk(flow, Start, 3);
            flow.SetFocus(false, Start);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "フォーカスがない間の入力は捨てる");
            flow.SetFocus(true, Start + 2);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "戻っても自動では再開しない");
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void SameKeysGiveTheSameMatchAtAnyFrameRate()
        {
            var expected = PlayScript(60, irregular: false);
            foreach (var fps in new[] { 30, 144, 240 })
            {
                Assert.That(PlayScript(fps, irregular: false), Is.EqualTo(expected), $"{fps}fps");
            }

            Assert.That(PlayScript(60, irregular: true), Is.EqualTo(expected), "不規則な間隔");
        }

        [Test]
        public void AutopilotForgetsTheAbandonedMatch()
        {
            // 途中でやめた試合の後に始めた試合は、その試合のシードから単独で始めた試合と同じ結果になる。
            var pilot = new Autopilot();
            var a = Create(seed: 10);
            a.Pilot = pilot;
            a.Apply(Intent.Of(IntentKind.Submit, Start));
            for (var i = 0; i < 700; i++) { a.StepTick(); }
            a.Apply(Intent.Of(IntentKind.TogglePause, Start));
            a.Apply(Intent.Of(IntentKind.Restart, Start));
            PlayToResult(a);

            var b = Create(seed: 11);
            b.Pilot = new Autopilot();
            b.Apply(Intent.Of(IntentKind.Submit, Start));
            PlayToResult(b);
            Assert.That(a.Match!.Hash(), Is.EqualTo(b.Match!.Hash()));
        }

        [Test]
        public void UndefinedOrNonFiniteIntentsAreRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Intent.Of((IntentKind)99, 0));
            Assert.Throws<ArgumentException>(() => Intent.Of(IntentKind.ControlDown, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Intent.Down((Control)99, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Intent.Of(IntentKind.Submit, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => Intent.Up(Control.Lob, double.PositiveInfinity));
        }

        [Test]
        public void DuplicateSubmitDoesNotStartTwoMatches()
        {
            var flow = Create(seed: 3);
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            Assert.That(flow.Match!.Seed, Is.EqualTo(3), "プレイ中の決定は何もしない");
        }

        /// <summary>
        /// 同じキー操作（時刻つき）を、指定のフレームレートで届けたときの 4 秒後の状態のハッシュ。
        /// 操作：トスを上げ、頂点で打ち、右へ動いてから左へ。
        /// </summary>
        private static uint PlayScript(int fps, bool irregular)
        {
            var flow = Playing(seed: 4);
            var apex = flow.Config.TossApexTick;
            var script = new List<Intent>
            {
                Intent.Down(Control.Stroke, Start + (3.3 * Tick)),
                Intent.Up(Control.Stroke, Start + (5.1 * Tick)),
                Intent.Down(Control.Stroke, Start + ((5 + apex - 0.4) * Tick)),
                Intent.Up(Control.Stroke, Start + ((5 + apex + 2.2) * Tick)),
                Intent.Down(Control.Right, Start + (50.7 * Tick)),
                Intent.Up(Control.Right, Start + (80.2 * Tick)),
                Intent.Down(Control.Left, Start + (90.9 * Tick)),
                Intent.Down(Control.Up, Start + (91.3 * Tick)),
                Intent.Up(Control.Left, Start + (120.5 * Tick)),
                Intent.Up(Control.Up, Start + (150.5 * Tick)),
            };
            var random = new SeededRandom(fps);
            var now = Start;
            var next = 0;
            while (now < Start + 4)
            {
                var step = 1.0 / fps;
                if (irregular) { step *= 0.3 + (random.Next(100) / 40.0); }
                now = Math.Min(now + step, Start + 4);
                while (next < script.Count && script[next].Time <= now) { flow.Apply(script[next++]); }
                flow.Advance(now);
            }

            Assert.That(flow.Match!.Tick, Is.EqualTo(240));
            return flow.Match.Hash();
        }

        [Test]
        public void LateSubmitCannotResume()
        {
            var flow = Playing();
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + Tick));
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [Test]
        public void DuplicateDirectionCannotStealPriority()
        {
            HeldControls held = new();
            held.Press(Control.Right);
            held.Press(Control.Left);
            held.Press(Control.Right);
            Assert.That(held.Horizontal, Is.EqualTo(-1));
        }

        [Test]
        public void SubmitAdvancingThroughLastTickCannotReplay(
            [Values(false, true)] bool split, [Values(false, true)] bool resume, [Values(0, 1)] int after)
        {
            var flow = Playing();
            flow.Pilot = new Autopilot();
            var ticks = 0;
            while (flow.Screen == AppScreen.Playing && ticks < 400000)
            {
                flow.StepTick();
                ticks++;
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow = Playing();
            flow.Pilot = new Autopilot();
            // StepTick は決着までの手数を測るだけ。照合する試合の時計はすべて Advance で進める。
            var origin = Start;
            if (resume)
            {
                flow.Advance(Start + (2.5 * Tick));
                flow.Apply(Intent.Of(IntentKind.TogglePause, Start + (2.5 * Tick)));
                origin = Start + 300;
                flow.Apply(Intent.Of(IntentKind.Submit, origin));
                ticks -= 2;
            }

            Assert.That(ticks, Is.GreaterThan(30));
            for (var i = 1; i < ticks; i++) { flow.Advance(origin + ((i + .5) * Tick)); }
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var received = flow.ScreenVersion;
            var boundary = origin + ((double)ticks / Units.TickRate);
            var time = boundary + (.5 * Tick);
            if (split) { flow.Advance(time); }
            flow.ApplyReceived(Intent.Of(IntentKind.Submit, time), received);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(Intent.Of(IntentKind.Submit, boundary - 0.000001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(Intent.Of(IntentKind.Submit, boundary + (after * 0.000001)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void AlternateDoesNotChangePriority([Values(0, 1)] int first, [Values(0, 1)] int release)
        {
            HeldControls held = new();
            held.Press(Control.Right, first);
            held.Press(Control.Left);
            held.Press(Control.Right, 1 - first);
            held.Press(Control.Right, first);
            Assert.That(held.Horizontal, Is.EqualTo(-1));
            held.Release(Control.Right, release);
            held.Release(Control.Right, release);
            held.Release(Control.Left);
            Assert.That(held.Horizontal, Is.EqualTo(1));
            held.Release(Control.Right, 1 - release);
            Assert.That(held.Horizontal, Is.Zero);
            held.Press(Control.Right);
            held.Clear();
            held.Press(Control.Right);
            Assert.That(held.Horizontal, Is.Zero);
            held.Press(Control.Right, 1);
            held.Release(Control.Right);
            Assert.That(held.Horizontal, Is.EqualTo(1));
            held.Clear(lostFocus: true);
            held.Press(Control.Right, 1);
            Assert.That(held.Horizontal, Is.EqualTo(1));
        }

        [Test]
        public void AllBindingOrders([Values(Control.Stroke, Control.Lob)] Control control)
        {
            for (var first = 0; first < 2; first++)
            {
                for (var next = 0; next < 2; next++)
                {
                    if (first == next) { continue; }
                    foreach (var release in new[] { first, next })
                    {
                        HeldControls held = new();
                        held.Press(control, first);
                        var down = held.TakeTickCommand();
                        Assert.That(down, Is.Not.EqualTo(AthleteCommand.Idle));
                        held.Press(control, next);
                        held.Release(control, release);
                        Assert.That(held.TakeTickCommand(), Is.EqualTo(down));
                        held.Release(control, first + next - release);
                        Assert.That(held.TakeTickCommand(), Is.EqualTo(AthleteCommand.Idle));

                        held.Press(control, first);
                        held.TakeTickCommand();
                        held.Press(control, next);
                        held.Release(control, first);
                        held.Release(control, next);
                        Assert.That(held.TakeTickCommand(), Is.EqualTo(AthleteCommand.Idle), "追加押下で再予約しない");
                        held.Press(control, next);
                        held.Release(control, next);
                        Assert.That(held.TakeTickCommand(), Is.EqualTo(down), "短押しは次の Tick だけ残る");
                        Assert.That(held.TakeTickCommand(), Is.EqualTo(AthleteCommand.Idle));
                    }
                }
            }
        }

        [Test]
        public void OldScreenReleaseAndOldFocusReleaseAreDifferent()
        {
            var flow = Playing();
            var old = flow.ScreenVersion;
            flow.Apply(Intent.Down(Control.Right, Start));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start));
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            flow.ApplyReceived(Intent.Of(IntentKind.TogglePause, Start), old);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.ApplyReceived(Intent.Up(Control.Right, Start), old);
            flow.ApplyReceived(Intent.Down(Control.Left, Start), old);
            flow.Apply(Intent.Down(Control.Right, Start));
            flow.Apply(Intent.Down(Control.Left, Start));
            var before = flow.Match!.Near.Position.X;
            flow.StepTick();
            Assert.That(flow.Match!.Near.Position.X, Is.GreaterThan(before));
            flow.SetFocus(false, Start);
            flow.SetFocus(true, Start + 1);
            flow.Apply(Intent.Of(IntentKind.Submit, Start + .5));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 1));
            flow.Apply(Intent.Down(Control.Right, Start + 1));
            flow.SetFocus(true, Start + 2);
            flow.Apply(Intent.Up(Control.Right, Start));
            before = flow.Match!.Near.Position.X;
            flow.StepTick();
            Assert.That(flow.Match!.Near.Position.X, Is.GreaterThan(before));
        }

        [Test]
        public void AimBelongsToFirstPress([Values(Control.Stroke, Control.Lob)] Control shot)
        {
            var other = shot == Control.Stroke ? Control.Lob : Control.Stroke;
            HeldControls held = new();
            held.Press(shot);
            held.Press(Control.Left);
            var command = held.TakeTickCommand();
            Assert.That(command.MoveX, Is.EqualTo(-1));
            Assert.That(command.AimX, Is.Zero);
            held.Release(shot);
            held.Press(shot);
            held.Release(Control.Left);
            command = held.TakeTickCommand();
            Assert.That(command.MoveX, Is.Zero);
            Assert.That(command.AimX, Is.EqualTo(-1));
            held.Release(shot);
            held.Press(Control.Left);
            held.Press(shot);
            held.Press(Control.Right);
            held.Press(shot, 1);
            held.Press(Control.Left, 1);
            held.Press(other);
            command = held.TakeTickCommand();
            Assert.That(command, Is.EqualTo(new AthleteCommand(1, 0, true, true, -1)));
            Athlete athlete = new(Side.Near, Vec3.Zero);
            Assert.That(athlete.TakePress(command), Is.EqualTo(ShotKind.Stroke));

            held.Release(shot);
            held.Release(shot, 1);
            held.Release(other);
            held.Press(shot);
            held.Release(shot);
            held.Release(Control.Right);
            held.Press(shot);
            command = held.TakeTickCommand();
            Assert.That(command.MoveX, Is.EqualTo(-1));
            Assert.That(command.AimX, Is.EqualTo(1));
        }

        [Test]
        public void AlternateDoesNotServeTheToss([Values(Control.Stroke, Control.Lob)] Control shot)
        {
            var flow = Playing();
            flow.StepTick();
            flow.Apply(Intent.Down(shot, Start));
            flow.StepTick();
            var match = flow.Match!;
            Assert.That(match.Rally.Phase, Is.EqualTo(RallyPhase.Toss));
            flow.Apply(Intent.Down(shot, Start, 1));
            flow.Apply(Intent.Up(shot, Start));
            flow.StepTick();
            Assert.That(match.Rally.TossSwung, Is.False);
            flow.Apply(Intent.Up(shot, Start, 1));
            flow.StepTick();
            for (var i = 0; i < 100 && match.Rally.TossTick < match.Config.TossApexTick; i++) { flow.StepTick(); }
            flow.Apply(Intent.Down(shot, Start, 1));
            flow.StepTick();
            Assert.That(flow.TakeEvents() & FlowEvents.Serve, Is.EqualTo(FlowEvents.Serve));
            Assert.That(Intent.Down(shot, Start), Is.Not.EqualTo(Intent.Down(shot, Start, 1)));
        }

        [Test]
        public void ReversedFocusTimesCannotReopenAnEarlierScreen()
        {
            var flow = Create();
            flow.Apply(Intent.Of(IntentKind.Submit, 10));
            flow.SetFocus(false, 8);
            flow.SetFocus(true, 9);
            flow.Apply(Intent.Of(IntentKind.Submit, 9));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, 10));
            Assert.That(flow.ScreenVersion, Is.EqualTo(3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void InvalidFocusTimeDoesNotPartiallyPause()
        {
            var flow = Create();
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.SetFocus(false, double.NaN));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [Test]
        public void OnlyTheFreshBindingMovesAfterResume()
        {
            var flow = Create();
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            var old = flow.ScreenVersion;
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            flow.ApplyReceived(Intent.Down(Control.Right, 1), old);
            flow.Apply(Intent.Down(Control.Right, 1));
            var x = flow.Match!.Near.Position.X;
            flow.StepTick();
            Assert.That(flow.Match!.Near.Position.X, Is.EqualTo(x));
            flow.Apply(Intent.Down(Control.Right, 1, 1));
            flow.StepTick();
            Assert.That(flow.Match!.Near.Position.X, Is.GreaterThan(x));
            Assert.That(flow.ScreenVersion, Is.EqualTo(old + 2));
        }

        [Test]
        public void EarlierSecondRestoreDoesNotLowerTheFirst()
        {
            var flow = Create();
            flow.SetFocus(false, 1);
            flow.SetFocus(true, 3);
            flow.SetFocus(false, 1);
            flow.SetFocus(true, 2);
            Assert.That(flow.ScreenVersion, Is.Zero);
            flow.Apply(Intent.Of(IntentKind.Submit, 2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            flow.Apply(Intent.Of(IntentKind.Submit, 3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void EarlierRestoreCannotAdmitOldPhysicalEvents([Values(false, true)] bool release)
        {
            var flow = Create();
            flow.SetFocus(false, 1);
            flow.SetFocus(true, 3);
            flow.SetFocus(false, 1);
            flow.SetFocus(true, 2);
            flow.Apply(Intent.Of(IntentKind.Submit, 3));
            if (!release) { flow.Apply(Intent.Down(Control.Right, 2.5)); }
            flow.Apply(Intent.Down(Control.Right, 3.1));
            if (release) { flow.Apply(Intent.Up(Control.Right, 2.5)); }
            var x = flow.Match!.Near.Position.X;
            flow.StepTick();
            Assert.That(flow.Match!.Near.Position.X, Is.GreaterThan(x));
        }
    }
}
