using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と遊べるかの検証。</summary>
    public class WayfarerTests
    {
        /// <summary>素直な操縦役の通しの最終ハッシュ（.NET と Mono で同じ。設定・規則・操縦役を変えたら測り直す）。</summary>
        private const uint StraightSeed1Hash = 0xDF7B2559u;

        [Test]
        public void StraightPilotSurvivesWithEveryCommandConfirmed()
        {
            var r = Playability.Play(new SurvivalConfig(), 1, WayfarerPolicy.Straight);
            Assert.That(r.Result, Is.EqualTo(RunResult.Won), r.ToString());
            Assert.That(r.Failures, Is.Empty);
            Assert.That(r.CommandsAccepted, Is.EqualTo(r.CommandsSent));
            Assert.That(r.PilotCommands, Is.EqualTo(r.CommandsSent), "操縦役の命令だけが Core に届いた");
            Assert.That(r.CommandsConfirmed, Is.EqualTo(r.PilotCommands), "全ての命令の事後条件まで確かめた");
            Assert.That(r.CommandsUnresolved, Is.Zero);
            Assert.That(r.FiresPlaced, Is.EqualTo(1));
            Assert.That(r.Feeds, Is.GreaterThan(0));
            Assert.That(r.Meals, Is.GreaterThan(0));
            Assert.That(r.Hash, Is.EqualTo(StraightSeed1Hash), $"0x{r.Hash:X8}");
        }

        /// <summary>既定の設定の回帰契約：素直な操縦役は全てのシードで星 3・闇の被害 0、火にくべて焼いた物を食べ、全ての命令を確かめる（レビュー P2-5）。</summary>
        [Test]
        public void DefaultConfigKeepsTheStraightContractOnEverySeed()
        {
            for (var seed = 1; seed <= Playability.Seeds; seed++)
            {
                var r = Playability.Play(new SurvivalConfig(), seed, WayfarerPolicy.Straight);
                Assert.That(r.Stars, Is.EqualTo(3), r.ToString());
                Assert.That(r.DarkDamage, Is.Zero, r.ToString());
                Assert.That(r.Feeds, Is.GreaterThan(0), r.ToString());
                Assert.That(r.Cooked, Is.GreaterThan(0), r.ToString());
                Assert.That(r.Failures, Is.Empty, r.ToString());
                Assert.That(r.CommandsConfirmed, Is.EqualTo(r.PilotCommands), r.ToString());
                Assert.That(r.CommandsUnresolved, Is.Zero, r.ToString());
            }
        }

        /// <summary>最後の Tick に送った命令も、試合が終わった後に照合する。結果が起きる前に終わった採集は失敗ではなく未確認に数える（レビュー P2-1）。</summary>
        [Test]
        public void CommandSentAtTheLastTickIsSettledAfterTheRunEnds()
        {
            var (flow, run, pilot) = LastTick(WayfarerPolicy.NoFire, run => { });
            Assert.That(run.Result, Is.EqualTo(RunResult.Won));
            Assert.That(pilot.Commands, Is.EqualTo(1));
            Assert.That(run.Ledger.Gathers, Is.Zero, "採り始めたが採り終える前に夜が明けた");
            Assert.That(pilot.Confirmed, Is.Zero);
            Assert.That(pilot.Unresolved, Is.EqualTo(1));
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(flow.Log[flow.Log.Count - 1].Command, Is.EqualTo(SurvivalCommand.Gather()));

            var (_, ate, eater) = LastTick(WayfarerPolicy.NoFire, r =>
            {
                r.SetBody(r.Rules.HealthMax, 1000);
                r.Give(ItemKind.Berry, 1);
            });
            Assert.That(ate.Ledger.Meals, Is.EqualTo(1));
            Assert.That(eater.Commands, Is.EqualTo(1));
            Assert.That(eater.Confirmed, Is.EqualTo(1), "最後の Tick の食事も確かめる");
            Assert.That(eater.Unresolved, Is.Zero);
            Assert.That(eater.Failures, Is.Empty);
        }

        /// <summary>試合の最後の Tick に、枝の茂みの隣で 1 回だけ判断させて試合を終える。</summary>
        private static (SurvivalFlow Flow, SurvivalRun Run, Wayfarer Pilot) LastTick(WayfarerPolicy policy, System.Action<SurvivalRun> setup)
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 99);
            flow.StartWithSeed(1);
            var run = flow.Run!;
            run.Stand(11, 8, Facing.Left);
            run.SetTick(run.Rules.TotalTicks - 1);
            run.SetBody(run.Rules.HealthMax, run.Rules.HungerMax);
            setup(run);
            var pilot = new Wayfarer(policy);
            pilot.Drive(flow);
            flow.StepTicks(1);
            Assert.That(run.Finished, Is.True);
            pilot.Drive(flow);
            return (flow, run, pilot);
        }

        /// <summary>
        /// 送った命令が届かず、代わりに人の別の命令（同じく食べる）が当たったら、数が合っても確かめたことにしない（レビュー P2-2）。
        /// </summary>
        [Test]
        public void AnotherCommandInPlaceOfTheLostOneIsNotConfirmed()
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 99);
            flow.StartWithSeed(1);
            var run = flow.Run!;
            run.SetBody(run.Rules.HealthMax, 1000);
            run.Give(ItemKind.Berry, 2);
            run.Give(ItemKind.RoastBerry, 1);
            var pilot = new Wayfarer(WayfarerPolicy.Straight);
            pilot.Drive(flow);
            Assert.That(pilot.Commands, Is.EqualTo(1), "焼き実を食べる命令を送った");

            // 操縦役の意図はフォーカスの喪失で捨てられ、戻って再開した後に人が木の実を食べる
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            flow.Enqueue(Intent.Slot(0, ItemKind.Berry, false));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.CommandsSent, Is.EqualTo(1));
            Assert.That(flow.CommandsAccepted, Is.EqualTo(1));
            Assert.That(run.Ledger.Meals, Is.EqualTo(1), "数だけなら操縦役の食事に見える");

            pilot.Drive(flow);
            Assert.That(pilot.Confirmed, Is.Zero);
            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
            Assert.That(pilot.Failures[0], Does.Contain("届かなかった"));
        }

        /// <summary>動けなくなった採集の（採集物, 立つマス）の組は、避ける間は選び直さない（レビュー P2-3）。</summary>
        [Test]
        public void StuckGatherGoalIsNotChosenAgainWhileAvoided()
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 99);
            flow.StartWithSeed(1);
            var pilot = new Wayfarer(WayfarerPolicy.Straight);

            // Tick を進めずに判断だけ繰り返すと、キーを押しても位置が変わらない（動けない）
            pilot.Drive(flow);
            var first = pilot.GatherGoal;
            Assert.That(first.Node, Is.GreaterThanOrEqualTo(0));
            for (var i = 0; i < Wayfarer.StuckLimit * 2 && pilot.Failures.Count == 0; i++)
            {
                pilot.Drive(flow);
                Assert.That(pilot.GatherGoal, Is.EqualTo(first));
            }

            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
            Assert.That(pilot.Failures[0], Does.Contain("動けなくなった"));
            for (var i = 0; i < Wayfarer.StuckLimit; i++)
            {
                pilot.Drive(flow);
                Assert.That(pilot.GatherGoal, Is.Not.EqualTo(first), "避けている組を選び直さない");
                Assert.That(pilot.GatherGoal.Node, Is.GreaterThanOrEqualTo(0));
            }
        }

        [Test]
        public void NoFireAndIdleFallToDarkness()
        {
            var noFire = Playability.Play(new SurvivalConfig(), 2, WayfarerPolicy.NoFire);
            Assert.That(noFire.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(noFire.Cause, Is.EqualTo(LossCause.Darkness));
            Assert.That(noFire.Gathers, Is.GreaterThan(5), "昼は同じように集めている");
            Assert.That(noFire.Failures, Is.Empty);
            var idle = Playability.Play(new SurvivalConfig(), 2, WayfarerPolicy.Idle);
            Assert.That(idle.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(idle.CommandsSent, Is.EqualTo(0));
        }

        /// <summary>途中でやめた試合の後でも、同じシードの試合は同じ最終ハッシュ（操縦役が前の試合の判断を持ち越さない、023）。</summary>
        [Test]
        public void PilotForgetsTheAbandonedRun()
        {
            var config = new SurvivalConfig();
            var fresh = Playability.Play(config, 4, WayfarerPolicy.Straight);

            var flow = new SurvivalFlow(config, 99);
            var pilot = new Wayfarer(WayfarerPolicy.Straight);
            flow.StartWithSeed(4);
            for (var i = 0; i < 1500; i++)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            flow.StartWithSeed(4);
            while (!flow.Run!.Finished)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            Assert.That(flow.Run.StateHash(), Is.EqualTo(fresh.Hash));
        }

        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new SurvivalConfig(), 5), Is.Empty);
        }

        [Test]
        public void ConfigWithUnreachableCampfireIsNotPlayable()
        {
            var config = new SurvivalConfig();
            config.Recipes[4].InputCounts[0] = 19; // 焚火に丸太 19：操縦役は 6 本しか集めない
            var errors = Playability.Check(config, 1);
            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors[0], Does.StartWith("素直な操縦役が負けた"));
        }
    }
}
