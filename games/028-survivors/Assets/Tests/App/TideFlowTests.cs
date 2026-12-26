using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>画面遷移・時刻付きの入力・レベルアップの 3 択の経路。</summary>
    public sealed class TideFlowTests
    {
        private const double Tick = 1.0 / Units.TickRate;

        /// <summary>敵が出ない設定。</summary>
        private static TideConfig Quiet(Action<TideConfig>? edit = null)
        {
            var config = new TideConfig();
            foreach (var stage in config.Stages) { stage.TargetAlive = 0; }
            edit?.Invoke(config);
            return config;
        }

        private static TideFlow Started(TideConfig? config = null, int seed = 1)
        {
            var flow = new TideFlow(config ?? Quiet(), seed);
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            return flow;
        }

        /// <summary>Tick n の区間の中ほどの時刻。</summary>
        private static double During(int tick) => (tick - 0.5) * Tick;

        /// <summary>1 フレーム 1 Tick ずつ、Tick <paramref name="tick"/> の区間まで進める（フレームの Tick 上限に当たらない）。</summary>
        private static void PlayUntil(TideFlow flow, int tick)
        {
            for (var t = 1; t <= tick; t++) { flow.Advance(During(t)); }
        }

        /// <summary>次の Tick でレベルが上がるよう、自機の上に宝石を置いて 3 択を出す。出た時刻を返す。</summary>
        private static double RaiseLevel(TideFlow flow, int tick, int levels = 1)
        {
            var run = flow.Run!;
            var amount = 0;
            for (var k = 0; k < levels; k++) { amount += run.Config.ExperienceToNext(run.Level + k); }
            run.PlaceGem(run.Player, amount);
            flow.Advance(During(tick));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            return flow.ChoiceShownAt;
        }

        [Test]
        public void Title_SubmitStartsRun()
        {
            var flow = new TideFlow(Quiet(), 1);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Run, Is.Null);
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.TakeEvents() & FlowEvents.Started, Is.EqualTo(FlowEvents.Started));
        }

        [Test]
        public void Ticks_FollowTheClock_AndKeysMoveThePlayer()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Apply(Intent.Down(Control.Right, During(1)));
            flow.Advance(During(4));
            Assert.That(run.Elapsed, Is.EqualTo(3), "Tick 4 の区間に入った時点では 3 Tick 進んでいる");
            Assert.That(run.Player.X, Is.EqualTo(run.Config.PlayerSpeed * 3));
        }

        [Test]
        public void OppositeKeys_UseLatestPressed()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Apply(Intent.Down(Control.Left, During(1)));
            flow.Apply(Intent.Down(Control.Right, During(1)));
            flow.Advance(During(2));
            Assert.That(run.Player.X, Is.EqualTo(run.Config.PlayerSpeed));
            flow.Apply(Intent.Up(Control.Right, During(2)));
            flow.Advance(During(3));
            Assert.That(run.Player.X, Is.Zero, "離すと、まだ押しているほうに戻る");
        }

        [Test]
        public void LevelUp_StopsTicksUntilChosen_AndTheClockRestartsFromTheChoice()
        {
            var flow = Started();
            var run = flow.Run!;
            var shown = RaiseLevel(flow, 2);
            Assert.That(run.Elapsed, Is.EqualTo(1));
            Assert.That(shown, Is.EqualTo(Tick).Within(1e-9), "3 択を出した Tick の終わりの時刻");
            Assert.That(flow.TakeEvents() & FlowEvents.LevelUp, Is.EqualTo(FlowEvents.LevelUp));

            flow.Advance(5);
            Assert.That(run.Elapsed, Is.EqualTo(1), "3 択の間は進まない");

            flow.Apply(Intent.Pick(1, 5));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(run.IsChoosing, Is.False);
            Assert.That(flow.TakeEvents() & FlowEvents.Chose, Is.EqualTo(FlowEvents.Chose));
            flow.Advance(5 + During(3));
            Assert.That(run.Elapsed, Is.EqualTo(3), "選んだ時刻から数え直す");
        }

        [Test]
        public void ChoiceRightAfterItAppears_IsIgnored()
        {
            var flow = Started();
            var run = flow.Run!;
            var shown = RaiseLevel(flow, 2);
            flow.Apply(Intent.Pick(0, shown + TideFlow.ChoiceGuardSeconds - 0.01));
            flow.Apply(Intent.Of(IntentKind.Submit, shown + TideFlow.ChoiceGuardSeconds - 0.001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp), "出たばかりの 3 択は選ばない");
            Assert.That(run.IsChoosing, Is.True);
            flow.Apply(Intent.Pick(0, shown + TideFlow.ChoiceGuardSeconds));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void SeveralLevels_ShowOneChoiceAfterAnother_AndADoubledPressDoesNotSkipOne()
        {
            var flow = Started();
            var run = flow.Run!;
            var shown = RaiseLevel(flow, 2, 2);
            Assert.That(run.PendingLevelUps, Is.EqualTo(2));
            var at = shown + 1;
            flow.Apply(Intent.Pick(0, at));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp), "2 つ目の 3 択");
            flow.Apply(Intent.Pick(0, at + 0.01));
            Assert.That(run.PendingLevelUps, Is.EqualTo(1), "連打の 2 回目は次の 3 択を選ばない");
            flow.Apply(Intent.Of(IntentKind.Submit, at + 1));
            Assert.That(run.PendingLevelUps, Is.Zero);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void ArrowKeys_MoveTheHighlight_AndKeepTheHeldMovement()
        {
            var flow = Started();
            var run = flow.Run!;
            var shown = RaiseLevel(flow, 2);
            flow.Apply(Intent.Down(Control.Right, shown + 0.1));
            Assert.That(flow.Highlight, Is.EqualTo(1));
            flow.Apply(Intent.Down(Control.Up, shown + 0.2));
            flow.Apply(Intent.Up(Control.Up, shown + 0.25));
            Assert.That(flow.Highlight, Is.Zero);
            flow.Apply(Intent.Down(Control.Left, shown + 0.3));
            flow.Apply(Intent.Up(Control.Left, shown + 0.35));
            Assert.That(flow.Highlight, Is.EqualTo(run.ChoiceCount - 1), "端から回り込む");

            var expected = run.ChoiceAt(flow.Highlight);
            flow.Apply(Intent.Of(IntentKind.Submit, shown + 1));
            Assert.That(run.WeaponLevelOf(expected.Weapon), Is.EqualTo(expected.Level));

            // 3 択の間に押したままの右キーは、選んだ後も効く。
            var x = run.Player.X;
            flow.Advance(shown + 1 + During(2));
            Assert.That(run.Player.X, Is.EqualTo(x + run.Config.PlayerSpeed));
        }

        [Test]
        public void ChooseOutsideLevelUp_IsIgnored()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Apply(Intent.Pick(0, During(1)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(run.WeaponLevelOf(1), Is.Zero);
            Assert.That(() => Intent.Pick(3, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => Intent.Of(IntentKind.Choose, 0), Throws.ArgumentException);
        }

        [Test]
        public void PauseDuringLevelUp_ReturnsToTheSameChoice()
        {
            var flow = Started();
            var run = flow.Run!;
            RaiseLevel(flow, 2);
            var first = run.ChoiceAt(0);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            Assert.That(run.ChoiceAt(0), Is.EqualTo(first));
        }

        [Test]
        public void Pause_StopsTicks_AndDropsHeldKeys()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Apply(Intent.Down(Control.Right, During(1)));
            flow.Apply(Intent.Of(IntentKind.TogglePause, During(3)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            var position = run.Player;
            flow.Advance(During(100));
            Assert.That(run.Elapsed, Is.EqualTo(2));

            flow.Apply(Intent.Of(IntentKind.TogglePause, 10));
            flow.Advance(10 + During(5));
            Assert.That(run.Elapsed, Is.EqualTo(6));
            Assert.That(run.Player, Is.EqualTo(position), "一時停止の前に押したキーは持ち越さない");
        }

        [Test]
        public void FocusLoss_PausesAndIgnoresInputUntilBack()
        {
            var flow = Started();
            flow.Apply(Intent.Down(Control.Right, During(1)));
            flow.SetFocus(false, 0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "フォーカスのない間の入力は捨てる");

            flow.SetFocus(true, 0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "戻っても自動では再開しない");
            var position = flow.Run!.Player;
            flow.Apply(Intent.Of(IntentKind.Submit, 2));
            flow.Advance(2 + During(10));
            Assert.That(flow.Run.Player, Is.EqualTo(position), "フォーカスを失う前の押下は消えている");
        }

        [Test]
        public void FocusLossDuringLevelUp_KeepsTheChoice_AndDropsKeys()
        {
            var flow = Started();
            var shown = RaiseLevel(flow, 2);
            flow.Apply(Intent.Down(Control.Right, shown + 0.1));
            flow.SetFocus(false, 0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            flow.Apply(Intent.Pick(0, shown + 1));
            Assert.That(flow.Run!.IsChoosing, Is.True, "フォーカスのない間の選択は捨てる");
            flow.SetFocus(true, 0);
            flow.Apply(Intent.Pick(0, shown + 2));
            var x = flow.Run.Player.X;
            flow.Advance(shown + 2 + During(5));
            Assert.That(flow.Run.Player.X, Is.EqualTo(x));
        }

        [Test]
        public void FrameTickBudget_SkipsLongGaps()
        {
            var flow = Started();
            flow.Advance(10);
            Assert.That(flow.Run!.Elapsed, Is.EqualTo(TideFlow.MaxTicksPerFrame));
        }

        [Test]
        public void EndOfRun_ShowsResult_AndRestartUsesNewSeed()
        {
            var flow = Started(Quiet(c =>
            {
                c.DurationTicks = 10;
                c.BossTimeLimitTicks = 20;
                c.Enemies[3].ContactDamage = 0;
            }));
            var first = flow.Run!;
            PlayUntil(flow, 31);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(first.End, Is.EqualTo(RunEnd.TimeUp));
            Assert.That(flow.TakeEvents() & FlowEvents.Lost, Is.EqualTo(FlowEvents.Lost));

            // 結果の画面でのキーと時間は、終わった試合を変えない。
            var hash = first.Hash();
            flow.Apply(Intent.Down(Control.Right, 2));
            flow.Advance(5);
            Assert.That(first.Hash(), Is.EqualTo(hash));

            flow.Apply(Intent.Of(IntentKind.Submit, 6));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Seed, Is.EqualTo(first.Seed + 1));
        }

        [Test]
        public void BackToTitle_ClearsRun_AndIsIgnoredWhilePlaying()
        {
            var flow = Started();
            flow.Apply(Intent.Of(IntentKind.BackToTitle, During(1)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing), "プレイ中は効かない");
            flow.Apply(Intent.Of(IntentKind.TogglePause, During(2)));
            flow.Apply(Intent.Of(IntentKind.BackToTitle, During(3)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void Restart_FromPause_StartsFreshRun()
        {
            var flow = Started();
            var first = flow.Run!;
            flow.Apply(Intent.Of(IntentKind.TogglePause, During(5)));
            flow.Apply(Intent.Of(IntentKind.Restart, 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Elapsed, Is.Zero);
        }

        [Test]
        public void InvalidIntents_AreRejected()
        {
            Assert.That(() => Intent.Of(IntentKind.ControlDown, 0), Throws.ArgumentException);
            Assert.That(() => Intent.Of((IntentKind)99, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => Intent.Down((Control)99, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => Intent.Of(IntentKind.Submit, double.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new TideFlow(new TideConfig { PlayerSpeed = 0 }, 1), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void Pilot_ReplacesKeys_AndChoosesWithoutTheLevelUpScreen()
        {
            var flow = Started(new TideConfig());
            flow.Pilot = new Autopilot();
            var leveled = false;
            for (var i = 1; i <= 1800; i++)
            {
                flow.StepTick();
                flow.EndFrame();
                Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
                leveled |= (flow.TakeEvents() & FlowEvents.Chose) != 0;
            }

            Assert.That(flow.Run!.Elapsed, Is.EqualTo(1800));
            Assert.That(flow.Run.Kills, Is.GreaterThan(0));
            Assert.That(leveled, Is.True, "操縦役が 3 択を選ぶ");
            Assert.That(flow.Run.Player, Is.Not.EqualTo(Vec2i.Zero), "操縦役が動かす");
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
            var flow = Started();
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1.01));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
        }

        [Test]
        public void TransitionDuringInput([Values(false, true)] bool resume, [Values(0, 30)] int skipped,
            [Values(-1, 0, 1)] int microseconds, [Values(false, true)] bool split)
        {
            var ticks = 45;
            var flow = Started();
            var origin = 0.0;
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
            var run = flow.Run!;
            run.PlaceGem(run.Player, (int)run.ExperienceToNext);
            var boundary = origin + ((double)(ticks + skipped) / Units.TickRate);
            var input = Intent.Of(IntentKind.TogglePause, boundary + (0.5 * Tick));
            var receivedOn = flow.ScreenVersion;
            if (split) { flow.Advance(input.Time); }
            flow.ApplyReceived(input, receivedOn);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            flow.Apply(Intent.Of(IntentKind.TogglePause, boundary + (microseconds * 0.000001)));
            Assert.That(flow.Screen, Is.EqualTo(microseconds < 0 ? AppScreen.LevelUp : AppScreen.Paused));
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
            var flow = Started();
            var old = flow.ScreenVersion;
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1));
            flow.Apply(Intent.Down(Control.Right, 1, 1));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            flow.ApplyReceived(Intent.Of(IntentKind.TogglePause, 1), old);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var x = flow.Run!.Player.X;
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.Apply(Intent.Down(Control.Right, 1, 1));
            flow.StepTick();
            Assert.That(flow.Run!.Player.X, Is.EqualTo(x));
            flow.ApplyReceived(Intent.Up(Control.Right, 1), old);
            flow.Apply(Intent.Down(Control.Right, 1));
            flow.StepTick();
            Assert.That(flow.Run!.Player.X, Is.GreaterThan(x));
            flow.SetFocus(false, 2);
            flow.SetFocus(true, 3);
            flow.Apply(Intent.Of(IntentKind.Submit, 2.9));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.SetFocus(true, 4);
            flow.Apply(Intent.Of(IntentKind.Submit, 3));
            flow.Apply(Intent.Down(Control.Right, 3));
            flow.Apply(Intent.Up(Control.Right, 2.9));
            flow.Apply(Intent.Down(Control.Left, 2.9));
            x = flow.Run!.Player.X;
            flow.StepTick();
            Assert.That(flow.Run!.Player.X, Is.GreaterThan(x));
        }

        [Test]
        public void ContinuousChoicesKeepMovementButNotDecisions([Values(0, 1)] int first,
            [Values(-1, 0, 1)] int microseconds, [Values(false, true)] bool number)
        {
            var flow = Started();
            flow.Apply(Intent.Down(Control.Right, 0));
            var shown = RaiseLevel(flow, 2, 2);
            var version = flow.ScreenVersion;
            flow.Apply(Intent.Down(Control.Right, shown, 1));
            Assert.That(flow.Highlight, Is.Zero);
            flow.Apply(Intent.Up(Control.Right, shown, first));
            flow.Apply(Intent.Down(Control.Up, shown));
            Assert.That(flow.Highlight, Is.EqualTo(flow.Run!.ChoiceCount - 1));
            flow.Apply(Intent.Up(Control.Up, shown));
            var pick = shown + TideFlow.ChoiceGuardSeconds;
            Intent Decide(double at) => number ? Intent.Pick(0, at) : Intent.Of(IntentKind.Submit, at);
            flow.Apply(Decide(pick - 0.000001));
            Assert.That(flow.Run.PendingLevelUps, Is.EqualTo(2));
            flow.Apply(Decide(pick));
            Assert.That(flow.Run.PendingLevelUps, Is.EqualTo(1));
            var next = pick + TideFlow.ChoiceGuardSeconds;
            flow.ApplyReceived(Decide(next), version);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            flow.Apply(Decide(next + (microseconds * 0.000001)));
            Assert.That(flow.Screen, Is.EqualTo(microseconds < 0 ? AppScreen.LevelUp : AppScreen.Playing));
            if (microseconds < 0) { flow.Apply(Decide(next)); }
            var x = flow.Run.Player.X;
            flow.StepTick();
            Assert.That(flow.Run.Player.X, Is.GreaterThan(x));
            flow.ApplyReceived(Intent.Up(Control.Right, next, 1 - first), version);
            x = flow.Run.Player.X;
            flow.StepTick();
            Assert.That(flow.Run.Player.X, Is.EqualTo(x));
        }

        [Test]
        public void PauseDuringSecondChoiceRestartsOnlyItsGuard()
        {
            var flow = Started();
            RaiseLevel(flow, 2, 2);
            flow.Apply(Intent.Pick(0, 1));
            flow.Apply(Intent.Down(Control.Right, 1));
            var old = flow.ScreenVersion;
            flow.Apply(Intent.Of(IntentKind.TogglePause, 1));
            flow.Apply(Intent.Of(IntentKind.Submit, 2));
            var deadline = 2 + TideFlow.ChoiceGuardSeconds;
            flow.Apply(Intent.Pick(0, deadline - 0.000001));
            flow.ApplyReceived(Intent.Pick(0, deadline), old);
            Assert.That(flow.Highlight, Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.LevelUp));
            flow.Apply(Intent.Pick(0, deadline));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var at = flow.Run!.Player;
            flow.StepTick();
            Assert.That(flow.Run.Player, Is.EqualTo(at));
        }

        [Test]
        public void SubmitCrossingDeathDoesNotRestart([Values(-1, 0, 1)] int microseconds)
        {
            var flow = Started(Quiet(c => c.PlayerHealth = 1));
            PlayUntil(flow, 41);
            var run = flow.Run!;
            run.Place(2, run.Player);
            flow.Apply(Intent.Of(IntentKind.Submit, During(42)));
            Assert.That(run.End, Is.EqualTo(RunEnd.Died));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(Intent.Of(IntentKind.Submit, (41.0 / Units.TickRate) + (microseconds * 0.000001)));
            Assert.That(flow.Screen, Is.EqualTo(microseconds < 0 ? AppScreen.Result : AppScreen.Playing));
        }
    }
}
