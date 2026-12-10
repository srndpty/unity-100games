using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    [TestFixture]
    public sealed class TacticalAppTests
    {
        [Test]
        public void FlowStateTransitionsAndFocusPauseWork()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(flow.CurrentMatch, Is.Null);

            Assert.That(flow.OpenHowToPlay().Result.Accepted, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.HowToPlay));

            Assert.That(flow.ReturnToTitle().Result.Accepted, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));

            Assert.That(flow.StartNewMatch(8101).Result.Accepted, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow.MatchId, Is.EqualTo(1));

            // フォーカス喪失で自動一時停止
            flow.OnFocusLost();
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Paused));

            // 一時停止中は Advance が進まない
            var ticksWhilePaused = flow.Advance(0.5, TickInput.None);
            Assert.That(ticksWhilePaused, Is.EqualTo(0));

            // 再開
            Assert.That(flow.TogglePause().Result.Accepted, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));

            // 撮影モード時はフォーカス喪失で止まらない
            flow.CaptureMode = true;
            flow.OnFocusLost();
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
        }

        [Test]
        public void AdvanceRejectsNonFiniteOrNegativeDeltaAndCapsTicksPerFrame()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);

            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(double.NaN, TickInput.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(double.PositiveInfinity, TickInput.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(-0.01, TickInput.None));

            var ran = flow.Advance(10.0, TickInput.None);
            Assert.That(ran, Is.EqualTo(TacticalFlow.MaxTicksPerFrame));
        }

        [Test]
        public void MultiTickAdvanceBuffersShotEventsWithoutLoss()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);
            flow.FinishBuyPhase();

            // 3 Tick 分を一括進行し、最初の Tick で撃ったイベントが Drain で取り出せる
            var ran = flow.Advance(3.0 / 60.0, new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
            Assert.That(ran, Is.EqualTo(3));

            var shots = flow.DrainShotEvents();
            Assert.That(shots.Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(shots[0].FromPlayer, Is.True);
            Assert.That(flow.DrainShotEvents().Length, Is.EqualTo(0));
        }

        [Test]
        public void PilotCompletesMultiRoundMatchDeterministically()
        {
            var config = TacticalConfig.CreateDefault();
            var flowA = new TacticalFlow(config, initialSeed: 8101);
            var flowB = new TacticalFlow(config, initialSeed: 8101);

            flowA.StartNewMatch(8101);
            flowB.StartNewMatch(8101);

            var pilotA = new TacticalPilot(flowA);
            var pilotB = new TacticalPilot(flowB);

            Assert.That(pilotA.RunMatchToCompletion(), Is.True);
            Assert.That(pilotB.RunMatchToCompletion(), Is.True);

            Assert.That(flowA.Screen, Is.EqualTo(ScreenState.MatchEnd));
            Assert.That(flowA.CurrentMatch!.RoundNumber, Is.GreaterThanOrEqualTo(config.RoundsToWin));
            Assert.That(flowA.CurrentMatch.ComputeStateHash(), Is.EqualTo(flowB.CurrentMatch!.ComputeStateHash()));
            // .NET と Mono の両ランタイムで固定期待ハッシュと完全一致することを確認
            Assert.That(flowA.CurrentMatch.ComputeStateHash(), Is.EqualTo(0x3FC21EA7u));
            Assert.That(pilotA.CommandsIssued, Is.GreaterThanOrEqualTo(2));
            Assert.That(pilotA.CommandsVerified, Is.EqualTo(pilotA.CommandsIssued));
        }

        [Test]
        public void PlayabilityPassesForDefaultConfig()
        {
            Assert.DoesNotThrow(() => Playability.VerifyDefaultConfig(TacticalConfig.CreateDefault()));
        }

        [Test]
        public void RestartMatchIncrementsMatchIdAndResetsState()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);
            flow.FinishBuyPhase();
            flow.StepOneTick(new(0, 0, false, 0, 0, true, true));
            Assert.That(flow.CurrentMatch!.TotalShotsFired, Is.EqualTo(1));

            flow.StartNewMatch(8102);
            Assert.That(flow.MatchId, Is.EqualTo(2));
            Assert.That(flow.CurrentMatch!.TotalShotsFired, Is.EqualTo(0));
            Assert.That(flow.CurrentMatch.RoundNumber, Is.EqualTo(1));
            Assert.That(flow.CurrentMatch.Phase, Is.EqualTo(RoundPhase.BuyPhase));
        }

        [Test]
        public void SubTickAdvanceAccumulatesLookDeltaAndFirePressedWithoutLoss()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);
            flow.FinishBuyPhase();

            var startYaw = flow.CurrentMatch!.PlayerYaw;
            var startPitch = flow.CurrentMatch.PlayerPitch;

            // 240fps 相当（1/240秒）で 3 フレーム連続して視点回転・単発クリックを送る（まだ 1 Tick 未満）
            Assert.That(flow.Advance(1.0 / 240.0, new(0, 0, false, 400, 150, false, true)), Is.EqualTo(0));
            Assert.That(flow.Advance(1.0 / 240.0, new(0, 0, false, 400, 150, false, false)), Is.EqualTo(0));
            Assert.That(flow.Advance(1.0 / 240.0, new(0, 0, false, 400, 150, false, false)), Is.EqualTo(0));

            // 4 フレーム目で 1 Tick 進み、蓄積した視点回転合計 (1200, 450) と単発射撃がすべて適用される
            Assert.That(flow.Advance(1.0 / 240.0, TickInput.None), Is.EqualTo(1));
            Assert.That(flow.CurrentMatch.PlayerYaw, Is.EqualTo(IntGeometry.Trig.Normalize(startYaw + 1200)));
            Assert.That(flow.CurrentMatch.PlayerPitch, Is.EqualTo(startPitch + 450));
            Assert.That(flow.CurrentMatch.TotalShotsFired, Is.EqualTo(1));
        }

        [Test]
        public void FlowRulesAreImmutableAgainstExternalConfigMutation()
        {
            var config = TacticalConfig.CreateDefault();
            var flow = new TacticalFlow(config, initialSeed: 8101);
            flow.StartNewMatch(8101);

            // 元の DTO を書き換えても Flow と進行中の試合のルールは一切変わらない
            config.TicksPerSecond = 120;
            config.RiflePrice = 100;
            config.RoundsToWin = 5;

            Assert.That(flow.Rules.TicksPerSecond, Is.EqualTo(60));
            Assert.That(flow.Rules.GetWeapon(WeaponId.Rifle).Price, Is.EqualTo(2200));
            Assert.That(flow.Rules.RoundsToWin, Is.EqualTo(2));
            Assert.That(flow.CurrentMatch!.Rules.Fingerprint, Is.EqualTo(flow.Rules.Fingerprint));
        }

        [Test]
        public void PilotCommandAssertionRejectsFailedCommandRecord()
        {
            var rejected = new CommandRecord(
                sequence: 5,
                CommandKind.BuyWeapon,
                WeaponId.Rifle,
                ActionResult.Reject(ActionRejectReason.InsufficientCredits));

            Assert.Throws<InvalidOperationException>(() => TacticalPilot.AssertCommandAccepted(rejected, previousSequence: 4));

            var accepted = new CommandRecord(sequence: 5, CommandKind.FinishBuyPhase, WeaponId.Pistol, ActionResult.Ok);
            Assert.DoesNotThrow(() => TacticalPilot.AssertCommandAccepted(accepted, previousSequence: 4));
            Assert.Throws<InvalidOperationException>(() => TacticalPilot.AssertCommandAccepted(accepted, previousSequence: 5));
        }

        [Test]
        public void PilotResetsStateAcrossMatchIdChangeAndTracksActualShots()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);
            var pilot = new TacticalPilot(flow);

            // 試合 1 の BuyPhase で出撃する
            var input1 = pilot.StepDecision();
            flow.StepOneTick(input1);
            pilot.ObserveTickOutcome();
            Assert.That(flow.CurrentMatch!.Phase, Is.EqualTo(RoundPhase.Combat));
            Assert.That(pilot.UsedPistol, Is.False);

            // 実際に 1 発撃った後の ObserveTickOutcome で初めて UsedPistol が true になる
            flow.StepOneTick(new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
            pilot.ObserveTickOutcome();
            Assert.That(pilot.UsedPistol, Is.True);

            // 新しい試合（MatchId=2）を始めたとき、同じ Pilot インスタンスでも正しくリセットされ BuyPhase から出撃する
            flow.StartNewMatch(8102);
            var input2 = pilot.StepDecision();
            flow.StepOneTick(input2);
            pilot.ObserveTickOutcome();
            Assert.That(flow.CurrentMatch!.Phase, Is.EqualTo(RoundPhase.Combat));
            Assert.That(pilot.UsedPistol, Is.False);
            Assert.That(pilot.CommandsIssued, Is.EqualTo(1));
            Assert.That(pilot.CommandsVerified, Is.EqualTo(1));
        }

        [Test]
        public void SemiAutoPressReleaseRepressWorksAcrossTicks()
        {
            var flow = new TacticalFlow(TacticalConfig.CreateDefault(), initialSeed: 8101);
            flow.StartNewMatch(8101);
            flow.FinishBuyPhase();

            // 1 発目：サブ Tick で押下→解放
            Assert.That(flow.Advance(1.0 / 240.0, new(0, 0, false, 0, 0, fireHeld: true, firePressed: true)), Is.EqualTo(0));
            Assert.That(flow.Advance(3.0 / 240.0, new(0, 0, false, 0, 0, fireHeld: false, firePressed: false)), Is.EqualTo(1));
            Assert.That(flow.CurrentMatch!.TotalShotsFired, Is.EqualTo(1));

            // ピストル連射間隔（14 Tick）経過後に再押下で 2 発目が撃てる
            for (var i = 0; i < 14; i++)
            {
                flow.StepOneTick(TickInput.None);
            }

            Assert.That(flow.Advance(1.0 / 60.0, new(0, 0, false, 0, 0, fireHeld: true, firePressed: true)), Is.EqualTo(1));
            Assert.That(flow.CurrentMatch.TotalShotsFired, Is.EqualTo(2));
        }
    }
}
