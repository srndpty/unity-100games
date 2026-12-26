using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    public sealed class WardFlowTests
    {
        private const double Start = 1.0;
        private const double Tick = 1.0 / Units.TickRate;

        /// <summary>何もいない部屋。</summary>
        private static readonly string[] _empty = { "##########", "#........#", "#E......O#", "##########" };

        /// <summary>入口の目の前に、こちらを向いた見張りがいる部屋（立っていれば捕まる）。</summary>
        private static readonly string[] _guarded = { "##########", "#........#", "#E......O#", "##########" };

        /// <summary>入口の 2 マス右に目的物がある部屋。</summary>
        private static readonly string[] _short = { "######", "#E.O.#", "######" };

        private static Facility Empty() => new(FacilityMap.Parse(_empty));

        private static Facility Guarded() => new(FacilityMap.Parse(_guarded), new GuardPlan("S", Trig.Left, new Waypoint(new Cell(4, 1), 600, Trig.Left)));

        private static Facility Short() => new(FacilityMap.Parse(_short));

        private static WardFlow Create(Func<Facility>? facility = null, int seed = 1) => new(new WardConfig(), seed, facility ?? Empty);

        private static WardFlow Playing(Func<Facility>? facility = null)
        {
            var flow = Create(facility);
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            flow.TakeEvents();
            return flow;
        }

        /// <summary>時刻 <paramref name="from"/> から <paramref name="ticks"/> Tick ぶん、1 Tick ずつ時計を進める（Tick の区間の途中で止める）。</summary>
        private static FlowEvents Walk(WardFlow flow, double from, int ticks)
        {
            var events = FlowEvents.None;
            for (var i = 1; i <= ticks; i++)
            {
                flow.Advance(from + ((i + 0.5) * Tick));
                events |= flow.TakeEvents();
            }

            return events;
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
        public void Title_Play_Caught_RetryWithANewSeed()
        {
            var flow = Create(Guarded);
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            Assert.That(flow.TakeEvents(), Is.EqualTo(FlowEvents.Started));
            var firstSeed = flow.Match!.Seed;
            var events = Walk(flow, Start, 600);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Caught));
            Assert.That(events & (FlowEvents.Suspicious | FlowEvents.Discovered | FlowEvents.Caught), Is.EqualTo(FlowEvents.Suspicious | FlowEvents.Discovered | FlowEvents.Caught));
            var hash = flow.Match.Hash();
            flow.Advance(Start + 100);
            flow.StepTick();
            flow.Apply(Intent.Down(Control.Right, Start + 101));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + 101));
            Assert.That(flow.Match.Hash(), Is.EqualTo(hash), "結果の画面では試合が進まない");
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Caught), "結果の画面で一時停止はしない");

            flow.Apply(Intent.Of(IntentKind.Submit, Start + 102));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match.Ticks, Is.Zero, "新しい試合");
            Assert.That(flow.Match.Seed, Is.EqualTo(firstSeed + 1), "再挑戦は新しいシード");
        }

        [Test]
        public void Escape_EndsTheMatch_AndSubmitStartsANewOne()
        {
            var flow = Playing(Short);
            flow.Apply(Intent.Down(Control.Right, Start + (0.5 * Tick)));
            Walk(flow, Start, 30);
            Assert.That(flow.Match!.HasObjective, Is.True);
            flow.Apply(Intent.Up(Control.Right, Start + (30.6 * Tick)));
            flow.Apply(Intent.Down(Control.Left, Start + (30.7 * Tick)));
            var events = Walk(flow, Start + (30 * Tick), 60);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Escaped));
            Assert.That(events & (FlowEvents.ObjectiveTaken | FlowEvents.Escaped), Is.EqualTo(FlowEvents.Escaped));
            var played = flow.PlayedTicks;
            Assert.That(played, Is.EqualTo(flow.Match.Ticks));
            flow.StepTick();
            Assert.That(flow.TakeEvents(), Is.EqualTo(FlowEvents.None), "2 回目の脱出は起きない");
            Assert.That(flow.PlayedTicks, Is.EqualTo(played));

            flow.Apply(Intent.Of(IntentKind.Submit, Start + 10));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match.HasObjective, Is.False);
        }

        [Test]
        public void Ticks_FollowTheClock_FromTheStartTime()
        {
            var flow = Playing();
            flow.Advance(Start + (0.5 * Tick));
            Assert.That(flow.Match!.Ticks, Is.Zero, "1 Tick ぶんの時間が経つまで進まない");
            flow.Advance(Start + (3.5 * Tick));
            Assert.That(flow.Match.Ticks, Is.EqualTo(3));
            flow.Advance(Start + (2 * Tick));
            Assert.That(flow.Match.Ticks, Is.EqualTo(3), "時刻が戻っても進まない");
        }

        [Test]
        public void Hitch_SharesTheBudget_AndCountsPlayedTime()
        {
            var flow = Playing();
            var x = flow.Match!.Intruder.Body.X;
            flow.Apply(Intent.Down(Control.Right, 2.0));
            flow.Apply(Intent.Up(Control.Right, 3.0));
            flow.Advance(Start + 10);
            Assert.That(flow.Match.Ticks, Is.EqualTo(WardFlow.MaxTicksPerFrame), "入力と時計で合わせて上限まで");
            Assert.That(flow.PlayedTicks, Is.EqualTo(600), "遊んだ時間は実際に経った 10 秒");
            var after = flow.Match.Intruder.Body.X;
            Walk(flow, Start + 10, 30);
            Assert.That(flow.Match.Intruder.Body.X, Is.EqualTo(after), "飛ばした区間で離したキーは離したまま");
            Assert.That(after, Is.EqualTo(x), "押していた区間はすべて飛ばした");
        }

        [Test]
        public void Input_AppliesFromTheTickContainingItsTimestamp()
        {
            var flow = Playing();
            var x = flow.Match!.Intruder.Body.X;
            flow.Apply(Intent.Down(Control.Right, Start + (2.5 * Tick)));
            Assert.That(flow.Match.Ticks, Is.EqualTo(2), "押下より前の 2 Tick を先に進めた");
            Assert.That(flow.Match.Intruder.Body.X, Is.EqualTo(x));
            flow.Advance(Start + (3.5 * Tick));
            Assert.That(flow.Match.Intruder.Body.X, Is.EqualTo(x + new WardConfig().WalkSpeed), "3 Tick 目から右へ歩く");
        }

        [Test]
        public void RunAndSneakKeysChangeTheGait()
        {
            var flow = Playing();
            flow.Apply(Intent.Down(Control.Right, Start + (0.5 * Tick)));
            flow.Apply(Intent.Down(Control.Run, Start + (0.5 * Tick)));
            Walk(flow, Start, 1);
            Assert.That(flow.Match!.Intruder.Gait, Is.EqualTo(Gait.Run));
            flow.Apply(Intent.Down(Control.Sneak, Start + (1.6 * Tick)));
            Walk(flow, Start + Tick, 1);
            Assert.That(flow.Match.Intruder.Gait, Is.EqualTo(Gait.Sneak), "両方押したら忍び足");
            flow.Apply(Intent.Up(Control.Sneak, Start + (2.6 * Tick)));
            flow.Apply(Intent.Up(Control.Run, Start + (2.6 * Tick)));
            Walk(flow, Start + (2 * Tick), 1);
            Assert.That(flow.Match.Intruder.Gait, Is.EqualTo(Gait.Walk));
        }

        [Test]
        public void Pause_StopsTime_AndKeysAreNotCarried()
        {
            var flow = Playing();
            Walk(flow, Start, 10);
            flow.Apply(Intent.Down(Control.Right, Start + (10.6 * Tick)));
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + (10.7 * Tick)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Advance(Start + 50);
            flow.StepTick();
            Assert.That(flow.Match!.Ticks, Is.EqualTo(10));
            Assert.That(flow.PlayedTicks, Is.EqualTo(10), "一時停止の間は数えない");
            var x = flow.Match.Intruder.Body.X;
            flow.Apply(Intent.Down(Control.Left, Start + 50));
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 50));
            Walk(flow, Start + 50, 30);
            Assert.That(flow.Match.Ticks, Is.EqualTo(40), "停止していた時間を取り戻さない");
            Assert.That(flow.Match.Intruder.Body.X, Is.EqualTo(x), "停止の前後に押したキーは押し直すまで効かない");
        }

        [Test]
        public void RestartAndBackToTitle_OnlyFromPauseOrResults()
        {
            var flow = Playing();
            Walk(flow, Start, 20);
            flow.Apply(Intent.Of(IntentKind.Restart, Start + (20.5 * Tick)));
            flow.Apply(Intent.Of(IntentKind.BackToTitle, Start + (20.5 * Tick)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing), "プレイ中は無視する");
            Assert.That(flow.Match!.Ticks, Is.EqualTo(20));

            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + 1));
            flow.Apply(Intent.Of(IntentKind.Restart, Start + 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match.Ticks, Is.Zero, "最初から");

            flow.Apply(Intent.Of(IntentKind.TogglePause, Start + 2));
            flow.Apply(Intent.Of(IntentKind.BackToTitle, Start + 2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Match, Is.Null);
            flow.Apply(Intent.Of(IntentKind.Quit, Start + 3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title), "終了は Unity 層が行う");
        }

        [Test]
        public void DebugDisplayTogglesOnAnyScreenAndSurvivesMatches()
        {
            var flow = Create();
            Assert.That(flow.ShowDebug, Is.False);
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, Start));
            Assert.That(flow.ShowDebug, Is.True);
            Assert.That(flow.TakeEvents(), Is.EqualTo(FlowEvents.DebugToggled));
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            Assert.That(flow.ShowDebug, Is.True, "試合を始めても保つ");
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, Start + 1));
            Assert.That(flow.ShowDebug, Is.False);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing), "画面は変わらない");
        }

        [Test]
        public void FocusLoss_PausesAndIgnoresInputUntilRefocusedAndResumed([Values(true, false)] bool keyBeforeFocusLoss)
        {
            var flow = Playing();
            var x = flow.Match!.Intruder.Body.X;
            if (keyBeforeFocusLoss) { flow.Apply(Intent.Down(Control.Right, Start)); }
            flow.SetFocus(false, 0);
            if (!keyBeforeFocusLoss) { flow.Apply(Intent.Down(Control.Right, Start)); }
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 1));
            flow.Advance(Start + 2);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "フォーカスがない間の操作は受け付けない");

            flow.SetFocus(true, 0);
            flow.Advance(Start + 3);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "戻っても自動では再開しない");
            flow.Apply(Intent.Of(IntentKind.Submit, Start + 3));
            Walk(flow, Start + 3, 30);
            Assert.That(flow.Match.Ticks, Is.EqualTo(30));
            Assert.That(flow.Match.Intruder.Body.X, Is.EqualTo(x), "フォーカスを失う前後のキーは持ち越さない");
        }

        [Test]
        public void RejectsUndefinedIntents()
        {
            Assert.That(() => Intent.Down((Control)99, Start), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => Intent.Of((IntentKind)99, Start), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => Intent.Of(IntentKind.ControlDown, Start), Throws.ArgumentException);
            Assert.That(() => Intent.Of(IntentKind.Submit, double.NaN), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => new WardFlow(new WardConfig { RunSpeed = 0 }, 1), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void Pilot_PlaysTheWholeGameThroughTheFlow()
        {
            var flow = new WardFlow(new WardConfig(), 1) { Pilot = new StealthPilot() };
            flow.Apply(Intent.Of(IntentKind.Submit, Start));
            var events = FlowEvents.None;
            for (var i = 0; i < 20000 && flow.Screen == AppScreen.Playing; i++)
            {
                flow.StepTick();
                events |= flow.TakeEvents();
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Escaped));
            Assert.That(flow.PlayedTicks, Is.EqualTo(flow.Match!.Ticks), "StepTick で直接進めた Tick は 1 Tick ぶんの時間として数える");
            Assert.That(events & (FlowEvents.ObjectiveTaken | FlowEvents.Escaped | FlowEvents.Step), Is.EqualTo(FlowEvents.ObjectiveTaken | FlowEvents.Escaped | FlowEvents.Step));
            Assert.That(events & (FlowEvents.Suspicious | FlowEvents.Discovered), Is.EqualTo(FlowEvents.None));
        }

        [Test]
        public void DuplicateRightDoesNotStealPriority()
        {
            var held = new HeldControls();
            held.Press(Control.Right);
            held.Press(Control.Left);
            held.Press(Control.Right);
            Assert.That(held.Horizontal, Is.EqualTo(-1));
        }

        [Test]
        public void DelayedSubmitCannotResume()
        {
            var flow = Playing(Guarded);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1.01));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [Test]
        public void TransitionDuringInput([Values(false, true)] bool resume, [Values(0, 30)] int skipped,
            [Values(-1, 0, 1)] int microseconds, [Values(false, true)] bool split)
        {
            var probe = Playing(Guarded);
            var ticks = 0;
            while (probe.Screen == AppScreen.Playing && ticks < 10000)
            {
                probe.StepTick();
                ticks++;
            }

            var flow = Playing(Guarded);
            var origin = 1.0;
            if (resume)
            {
                flow.Advance(origin + (2.5 * Tick));
                flow.Apply(Intent.Of(IntentKind.TogglePause, origin + (2.5 * Tick)));
                origin += 300;
                flow.Apply(Intent.Of(IntentKind.Submit, origin));
                ticks -= 2;
            }

            Assert.That(ticks, Is.GreaterThan(5));
            // 長いフレームでも最初に実行するのは 5 Tick。飛ばした分だけ時計が先行する。
            for (var i = 5; i < ticks; i++) { flow.Advance(origin + ((i + skipped + 0.5) * Tick)); }
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var boundary = origin + ((double)(ticks + skipped) / Units.TickRate);
            var input = Intent.Of(IntentKind.Submit, boundary + (0.5 * Tick));
            var receivedOn = flow.ScreenVersion;
            if (split) { flow.Advance(input.Time); }
            flow.ApplyReceived(input, receivedOn);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Caught));
            flow.Apply(Intent.Of(IntentKind.Submit, boundary + (microseconds * 0.000001)));
            Assert.That(flow.Screen, Is.EqualTo(microseconds < 0 ? AppScreen.Caught : AppScreen.Playing));
        }

        [Test]
        public void BothReleaseOrdersPreservePriority([Values(0, 1)] int first)
        {
            var held = new HeldControls();
            held.Press(Control.Right);
            held.Press(Control.Up);
            held.Press(Control.Left);
            held.Press(Control.Down);
            held.Press(Control.Right, 1);
            held.Press(Control.Up, 1);
            Assert.That((held.Horizontal, held.Vertical), Is.EqualTo((-1, -1)));
            held.Release(Control.Right, first);
            held.Release(Control.Up, first);
            held.Release(Control.Left);
            held.Release(Control.Down);
            Assert.That((held.Horizontal, held.Vertical), Is.EqualTo((1, 1)));
            held.Release(Control.Right, 1 - first);
            held.Release(Control.Up, 1 - first);
            Assert.That((held.Horizontal, held.Vertical), Is.EqualTo((0, 0)));
        }

        [Test]
        public void InactivePressNeedsReleaseButFocusLossForgetsIt()
        {
            var flow = Playing();
            var old = flow.ScreenVersion;
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1));
            flow.Apply(Intent.Down(Control.Right, 1, 1));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            flow.ApplyReceived(Intent.Of(IntentKind.TogglePause, 1), old);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var x = flow.Match!.Intruder.Center.X;
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.Apply(Intent.Down(Control.Right, 1, 1));
            flow.StepTick();
            Assert.That(flow.Match!.Intruder.Center.X, Is.EqualTo(x));
            flow.ApplyReceived(Intent.Up(Control.Right, 1), old);
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.StepTick();
            Assert.That(flow.Match!.Intruder.Center.X, Is.GreaterThan(x));
            flow.SetFocus(false, 2);
            flow.SetFocus(true, 3);
            flow.Apply(Intent.Of(IntentKind.Submit, 2.9));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.SetFocus(true, 4);
            flow.Apply(Intent.Of(IntentKind.Submit, 3));
            flow.Apply(Intent.Down(Control.Right, 3));
            flow.Apply(Intent.Up(Control.Right, 2.9));
            flow.Apply(Intent.Down(Control.Left, 2.9));
            x = flow.Match!.Intruder.Center.X;
            flow.StepTick();
            Assert.That(flow.Match!.Intruder.Center.X, Is.GreaterThan(x));
        }

        [Test]
        public void SneakWinsInEitherOrder([Values(false, true)] bool runFirst, [Values(0, 1)] int first,
            [Values(Control.Run, Control.Sneak)] Control released)
        {
            var held = new HeldControls();
            held.Press(runFirst ? Control.Run : Control.Sneak);
            held.Press(runFirst ? Control.Sneak : Control.Run);
            held.Press(Control.Sneak, 1);
            held.Press(Control.Run, 1);
            held.Release(Control.Sneak, first);
            held.Release(Control.Run, first);
            Assert.That(held.TickInput().Gait, Is.EqualTo(Gait.Sneak));
            held.Release(released, 1 - first);
            Assert.That(held.TickInput().Gait, Is.EqualTo(released == Control.Run ? Gait.Sneak : Gait.Run));
        }

        [Test]
        public void GlobalDebugSurvivesScreenChangeOnly()
        {
            var flow = Playing();
            var version = flow.ScreenVersion;
            var hash = flow.Match!.Hash();
            flow.Apply(Intent.Of(IntentKind.TogglePause, Start));
            flow.ApplyReceived(Intent.Of(IntentKind.ToggleDebug, Start), version);
            Assert.That(flow.ShowDebug, Is.True);
            flow.SetFocus(false, 2);
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, 2));
            flow.SetFocus(true, 3);
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, 2));
            Assert.That(flow.ShowDebug, Is.True);
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, 3));
            Assert.That(flow.ShowDebug, Is.False);
            Assert.That(flow.Match.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void DebugOnBothResultsDoesNotChangeSimulation([Values(false, true)] bool escape)
        {
            var flow = Playing(escape ? Short : Guarded);
            if (escape)
            {
                flow.Apply(Intent.Down(Control.Right, Start));
                Walk(flow, Start, 30);
                flow.Apply(Intent.Up(Control.Right, Start + (30.6 * Tick)));
                flow.Apply(Intent.Down(Control.Left, Start + (30.7 * Tick)));
            }

            for (var i = 0; i < 600 && flow.Screen == AppScreen.Playing; i++) { flow.StepTick(); }
            Assert.That(flow.Screen, Is.EqualTo(escape ? AppScreen.Escaped : AppScreen.Caught));
            var hash = flow.Match!.Hash();
            flow.Apply(Intent.Of(IntentKind.ToggleDebug, 10));
            Assert.That(flow.ShowDebug, Is.True);
            Assert.That(flow.Match.Hash(), Is.EqualTo(hash));
        }
    }
}
