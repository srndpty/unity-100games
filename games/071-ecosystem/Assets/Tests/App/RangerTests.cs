using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と遊べるかの検証。</summary>
    public sealed class RangerTests
    {
        [Test]
        public void DefaultConfigIsPlayable()
        {
            var errors = Playability.Check(new EcoConfig());
            Assert.That(errors, Is.Empty, string.Join(" / ", errors));
        }

        [Test]
        public void UnplayableConfigIsRejected()
        {
            // 肉食がすぐ飢える設定：操縦役でも共存させられない
            var config = new EcoConfig();
            config.Carnivore.Metabolism = 40;
            var errors = Playability.Check(config);
            Assert.That(errors, Is.Not.Empty);
        }

        // 調整のシード 1〜40 のうち、操縦役が勝つと測ったもの（2・8・21・37 は負ける。EcologyProbe）
        [TestCase(1)]
        [TestCase(3)]
        [TestCase(4)]
        public void RangerKeepsAllThreeAliveWithCleanInterventions(int seed)
        {
            var flow = Drive.Start(seed);
            var ranger = new Ranger();
            Drive.ToEnd(flow, ranger);
            Assert.That(ranger.Clean, Is.True, string.Join(" / ", ranger.Failures));
            Assert.That(ranger.Resumed, Is.True);
            Assert.That(ranger.Accepted, Is.Positive);
            Assert.That(flow.Eco!.Outcome, Is.EqualTo(Outcome.Won));
            Assert.That(flow.Executed, Is.EqualTo(ranger.Accepted), "送った介入は全て受理され、記録の数と一致する");
        }

        [Test]
        public void RangerResetsOnANewMatch()
        {
            var flow = Drive.Start(1);
            var ranger = new Ranger();
            for (var i = 0; i < 300; i++)
            {
                ranger.Act(flow);
                flow.FlushIntents();
                flow.StepTicks(1);
            }

            Assert.That(ranger.Accepted, Is.Positive);
            flow.StartNew(EcoSetup.Default(new EcoConfig(), 2));
            ranger.Act(flow);
            Assert.That(ranger.Accepted, Is.Zero);
            Assert.That(ranger.Resumed, Is.False);

            // 途中でやめた試合の後でも、同じシードなら同じ結果（023）
            Drive.ToEnd(flow, ranger);
            var fresh = Drive.Start(2);
            Drive.ToEnd(fresh, new Ranger());
            Assert.That(flow.Eco!.SeriesHash(), Is.EqualTo(fresh.Eco!.SeriesHash()));
        }

        [Test]
        public void PassiveRangerOnlyResumes()
        {
            var flow = Drive.Start(1);
            Drive.ToEnd(flow, new Ranger { Passive = true });
            Assert.That(flow.Executed, Is.Zero);
            Assert.That(flow.Eco!.Tick, Is.Positive);
        }

        [Test]
        public void SwingsNeedARiseAndAFall()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 1));
            Assert.That(Playability.Swings(eco, Species.Herbivore), Is.False, "開始の 1 点だけでは波はない");
            while (!eco.IsFinished) { eco.Step(); }
            Assert.That(Playability.Swings(eco, Species.Herbivore), Is.True);
        }

        // ---- 最後の Tick の介入と、当てる時点の拒否の照合（レビュー P1-1・P1-2、069 の再発） ----

        /// <summary>絶滅しても終わらない試合を、時間を動かしてから最後の Tick の手前まで進める。</summary>
        private static (EcoFlow Flow, Ranger Ranger) AtLastTick()
        {
            var config = new EcoConfig();
            var flow = new EcoFlow(config, 1);
            var d = EcoSetup.Default(config, 1);
            flow.StartNew(new EcoSetup(d.Herbivores, d.Carnivores, d.RegrowLevel, d.Seed, sandbox: true));
            var ranger = new Ranger { Passive = true };
            ranger.Act(flow);
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.Not.EqualTo(GameSpeed.Stopped));
            var eco = flow.Eco!;
            flow.StepTicks((int)(eco.EndTick - 1 - eco.Tick));
            Assert.That((flow.Screen, eco.Tick), Is.EqualTo((FlowScreen.Playing, eco.EndTick - 1)));
            return (flow, ranger);
        }

        private static Vec2i FreeMeadow(Ecosystem eco, Animal animal)
        {
            for (var i = 0; i < eco.Map.CellCount; i++)
            {
                var p = eco.Map.PointOf(i);
                if (eco.Check(Intervention.Release(animal, p)) == Refusal.None) { return p; }
            }

            Assert.Fail("放てるマスがない");
            return default;
        }

        private static Vec2i Water(EcoMap map)
        {
            for (var i = 0; i < map.CellCount; i++)
            {
                if (map.GroundAt(i) == Ground.Water) { return map.PointOf(i); }
            }

            Assert.Fail("水がない");
            return default;
        }

        [Test]
        public void LastTickInterventionIsVerifiedOnTheResultScreen()
        {
            var (flow, ranger) = AtLastTick();
            var p = FreeMeadow(flow.Eco!, Animal.Herbivore);
            ranger.SendForTests(flow, ToolKind.ReleaseHerbivore, p, p);
            flow.FlushIntents();
            Assert.That(ranger.Clean, Is.False, "照合が終わるまでは Clean にしない");
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            ranger.Act(flow);
            Assert.That((ranger.Accepted, ranger.Waiting, ranger.Clean), Is.EqualTo((1, false, true)));
        }

        [Test]
        public void LastTickRefusalIsCountedAfterTheMatch()
        {
            // 修正前は結果の画面で Act が照合せずに戻り、拒否された最後の介入があっても Clean だった
            var (flow, ranger) = AtLastTick();
            var water = Water(flow.Map);
            ranger.SendForTests(flow, ToolKind.ReleaseHerbivore, water, water);
            flow.FlushIntents();
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            ranger.Act(flow);
            Assert.That(ranger.Rejected, Is.EqualTo(1));
            Assert.That(ranger.Clean, Is.False);
        }

        [Test]
        public void LateRefusalAtApplyTimeIsAFailure()
        {
            // 同じ範囲の草食を先に人が間引く予定にすると、操縦役の間引きは積めても当てる時点で「何も変わらない」
            var flow = Drive.Start(1);
            var ranger = new Ranger { Passive = true };
            ranger.Act(flow);
            flow.FlushIntents();
            flow.StepTicks(60);
            var eco = flow.Eco!;
            Ranger.DensestForTests(eco, Animal.Herbivore, eco.MaxAreaSide, out var from);
            var to = from + new Vec2i(eco.MaxAreaSide - 1, eco.MaxAreaSide - 1);
            Assert.That(eco.Enqueue(Intervention.Cull(Area.FromCorners(from, to), Animal.Herbivore)), Is.EqualTo(Refusal.None));
            ranger.SendForTests(flow, ToolKind.CullHerbivore, from, to);
            flow.FlushIntents();
            ranger.Act(flow);
            Assert.That((ranger.Rejected, ranger.Waiting), Is.EqualTo((0, true)), "予定には積めて、当たるのを待つ");
            flow.StepTicks(1);
            ranger.Act(flow);
            Assert.That(ranger.LateRejected, Is.EqualTo(1));
            Assert.That(ranger.Accepted, Is.Zero);
            Assert.That(ranger.Clean, Is.False);
            Assert.That(ranger.Failures[0], Does.Contain(Refusal.Nothing.ToString()));
        }

        [Test]
        public void FinishCountsWhatCouldNotBeVerified()
        {
            // 積んだが当たる前に打ち切った → 未照合
            var (flow, ranger) = AtLastTick();
            var p = FreeMeadow(flow.Eco!, Animal.Herbivore);
            ranger.SendForTests(flow, ToolKind.ReleaseHerbivore, p, p);
            flow.FlushIntents();
            ranger.Finish(flow);
            Assert.That((ranger.Unresolved, ranger.Waiting, ranger.Clean), Is.EqualTo((1, false, false)));

            // 入力が捨てられて記録に届かなかった → 届かず
            var (flow2, ranger2) = AtLastTick();
            ranger2.SendForTests(flow2, ToolKind.ReleaseHerbivore, p, p);
            flow2.OnFocusChanged(false);
            ranger2.Finish(flow2);
            Assert.That((ranger2.Lost, ranger2.Clean), Is.EqualTo((1, false)));
        }
    }
}
