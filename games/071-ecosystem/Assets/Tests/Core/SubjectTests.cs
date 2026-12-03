using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有のテスト：捕食者ゼロで捕食が起きない／資源不足で増殖が抑制／個体数が負数にならない。</summary>
    public sealed class SubjectTests
    {
        private static readonly int[] _noRates = { 0, 0, 0 };
        private static readonly int[] _richRates = { 3, 3, 3 };

        [Test]
        public void NoPredatorsMeansNoPredation()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, new EcoSetup(80, 0, 1, 7, sandbox: true));
            for (var i = 0; i < 600; i++)
            {
                eco.Step();
                Assert.That(eco.Tally.Predations, Is.Zero);
                Assert.That(eco.Tally.Misses, Is.Zero);
                Assert.That(Lab.Violation(eco, 80, 0), Is.Null);
            }

            // 草食が減ったのは、飢え・老い・間引きだけ（収支は Violation で照合済み）
            Assert.That(eco.Tally.Births(Animal.Herbivore), Is.Positive);
        }

        [Test]
        public void CullingAllPredatorsStopsPredationFromTheNextTick()
        {
            var config = new EcoConfig { MaxAreaSide = 40 };
            config.InterventionUses[(int)InterventionKind.Cull] = 10;
            var eco = Ecosystem.Create(config, new EcoSetup(80, 20, 1, 3, sandbox: true));
            Lab.Run(eco, 60);
            Assert.That(eco.Tally.Predations + eco.Tally.Misses, Is.Positive, "前提：肉食が狩りをしている");

            Assert.That(eco.Enqueue(Intervention.Cull(new Area(0, 0, 39, 23), Animal.Carnivore)), Is.EqualTo(Refusal.None));
            var before = eco.Tally.Predations + eco.Tally.Misses;
            for (var i = 0; i < 300; i++)
            {
                eco.Step();
                Assert.That(eco.CarnivoreCount, Is.Zero);
                Assert.That(eco.Tally.Predations + eco.Tally.Misses, Is.EqualTo(before));
            }
        }

        [Test]
        public void CarnivoreHuntsOnlyAdjacentHerbivores()
        {
            var config = Lab.Quiet();
            config.HuntPermille = 1000;
            config.SenseRadius = 0;
            config.HerbivoreStayGrass = 0; // 草のないマスでも留まる（先に動く草食が隣から離れないように）
            config.FleePermille = 0;
            var eco = Lab.Empty(config);
            eco.Put(Animal.Carnivore, new Vec2i(1, 1), 100, 0);
            var far = eco.Put(Animal.Herbivore, new Vec2i(3, 1), 100, 0);
            eco.Step();
            Assert.That(eco.Tally.Predations + eco.Tally.Misses, Is.Zero, "2 マス離れた草食は襲わない");
            Assert.That(far.Gone, Is.False);

            var eco2 = Lab.Empty(config);
            eco2.Put(Animal.Carnivore, new Vec2i(1, 1), 100, 0);
            var near = eco2.Put(Animal.Herbivore, new Vec2i(2, 1), 100, 0);
            eco2.Step();
            Assert.That(eco2.Tally.Predations, Is.EqualTo(1));
            Assert.That(near.Gone, Is.True);
            Assert.That(eco2.HerbivoreCount, Is.Zero);
        }

        [Test]
        public void SameHerbivoreIsNotEatenTwice()
        {
            var config = Lab.Quiet();
            config.HuntPermille = 1000;
            config.HerbivoreStayGrass = 0;
            config.FleePermille = 0;
            var eco = Lab.Empty(config);
            eco.Put(Animal.Carnivore, new Vec2i(1, 1), 100, 0);
            eco.Put(Animal.Carnivore, new Vec2i(3, 1), 100, 0);
            eco.Put(Animal.Herbivore, new Vec2i(2, 1), 100, 0);
            eco.Step();
            Assert.That(eco.Tally.Predations, Is.EqualTo(1));
            Assert.That(eco.HerbivoreCount, Is.Zero);
        }

        [Test]
        public void HerbivoreFleesAwayFromAnAdjacentCarnivore()
        {
            var config = Lab.Quiet();
            config.FleePermille = 1000;
            config.HuntPermille = 1000;
            var eco = Lab.Empty(config);
            eco.Put(Animal.Carnivore, new Vec2i(2, 2), 100, 0);
            var herb = eco.Put(Animal.Herbivore, new Vec2i(3, 2), 100, 0);
            eco.Step();
            Assert.That(herb.Position, Is.EqualTo(new Vec2i(4, 2)), "肉食から一番遠い隣へ");
            Assert.That(eco.Tally.Predations, Is.Zero, "逃げた後は隣にいない");
        }

        [Test]
        public void GrazingLeavesTheRoots()
        {
            var config = Lab.Quiet();
            config.HerbivoreBite = 10;
            var eco = Lab.Empty(config);
            eco.SetGrass(new Vec2i(2, 2), 5);
            var herb = eco.Put(Animal.Herbivore, new Vec2i(2, 2), 50, 0);
            eco.Step();
            Assert.That(eco.GrassAt(new Vec2i(2, 2)), Is.EqualTo(1), "草は 1 残る");
            Assert.That(herb.Energy, Is.EqualTo(50 - config.Herbivore.Metabolism + 4));
        }

        [Test]
        public void ResourceShortageSuppressesBreeding()
        {
            // 草が再生しない・芽吹かない・開始時の草が少ない：草食はエネルギーが繁殖の閾値に届かず増えない
            var poor = new EcoConfig { SproutPermille = 0, WaterBonus = 0, InitialGrassMin = 0, InitialGrassMax = 2 };
            poor.RegrowRates = _noRates;
            poor.Herbivore.InitialEnergyMax = poor.Herbivore.BreedEnergy - 1;
            poor.Herbivore.InitialEnergyMin = poor.Herbivore.BreedEnergy / 2;
            var starved = Ecosystem.Create(poor, new EcoSetup(80, 0, 0, 11, sandbox: true));
            var last = starved.HerbivoreCount;
            for (var i = 0; i < 200; i++)
            {
                starved.Step();
                Assert.That(starved.HerbivoreCount, Is.LessThanOrEqualTo(last), $"Tick {starved.Tick} で増えた");
                last = starved.HerbivoreCount;
            }

            Assert.That(starved.Tally.Births(Animal.Herbivore), Is.Zero);

            // 同じシード・同じ個体の初期値で草だけを豊かにすると生まれる
            var rich = poor.Copy();
            rich.RegrowRates = _richRates;
            rich.InitialGrassMin = 40;
            rich.InitialGrassMax = 60;
            var fed = Ecosystem.Create(rich, new EcoSetup(80, 0, 0, 11, sandbox: true));
            Lab.Run(fed, 200);
            Assert.That(fed.Tally.Births(Animal.Herbivore), Is.Positive);
        }

        [Test]
        public void PreyShortageSuppressesPredatorBreeding()
        {
            var config = new EcoConfig();
            config.Carnivore.InitialEnergyMax = config.Carnivore.BreedEnergy - 1;
            var eco = Ecosystem.Create(config, new EcoSetup(0, 30, 1, 5, sandbox: true));
            Lab.Run(eco, 300);
            Assert.That(eco.Tally.Births(Animal.Carnivore), Is.Zero);
            Assert.That(eco.CarnivoreCount, Is.Zero, "獲物がいなければ飢えて絶える");
            Assert.That(eco.ExtinctAt(Species.Carnivore), Is.Positive);
        }

        [Test]
        public void BurnedMeadowDoesNotRegrowUntilTheTimerEnds()
        {
            var config = Lab.Quiet();
            config.RegrowRates = new[] { 2, 2, 2 };
            config.SproutPermille = 1000;
            config.BurnTicks = 5;
            var eco = Lab.Empty(config);
            eco.SetGrass(new Vec2i(2, 2), 10);
            eco.SetGrass(new Vec2i(3, 2), 10);
            Assert.That(eco.Enqueue(Intervention.Burn(Area.Cell(new Vec2i(2, 2)))), Is.EqualTo(Refusal.None));
            eco.Step();
            Assert.That(eco.GrassAt(new Vec2i(2, 2)), Is.Zero);
            for (var i = 0; i < 4; i++)
            {
                eco.Step();
                Assert.That(eco.GrassAt(new Vec2i(2, 2)), Is.Zero, "焼けている間は芽吹かない");
            }

            eco.Step();
            Assert.That(eco.GrassAt(new Vec2i(2, 2)), Is.EqualTo(config.SproutAmount), "焼けた期間の後は隣から芽吹く");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void PopulationsNeverGoNegativeUnderRandomInterventions(int seed)
        {
            var config = new EcoConfig { MaxAreaSide = 12 };
            for (var k = 0; k < Interventions.KindCount; k++) { config.InterventionUses[k] = 200; }
            var rng = new RandomSeries(seed * 977);
            var herb = rng.Range(1, 120);
            var carn = rng.Range(1, 40);
            var eco = Ecosystem.Create(config, new EcoSetup(herb, carn, rng.Range(0, 2), seed, sandbox: true));
            for (var i = 0; i < 1500; i++)
            {
                var n = rng.Range(0, 3);
                for (var j = 0; j < n; j++)
                {
                    var kind = (InterventionKind)rng.Range(0, Interventions.KindCount - 1);
                    var a = new Vec2i(rng.Range(-2, 41), rng.Range(-2, 25));
                    var b = a + new Vec2i(rng.Range(0, 13), rng.Range(0, 13));
                    var area = kind is InterventionKind.ReleaseHerbivore or InterventionKind.ReleaseCarnivore ? Area.Cell(a) : Area.FromCorners(a, b);
                    var iv = new Intervention(kind, area, rng.Chance(50) ? Animal.Herbivore : Animal.Carnivore);
                    var hash = eco.StateHash();
                    if (eco.Enqueue(iv) != Refusal.None) { Assert.That(eco.StateHash(), Is.EqualTo(hash), "拒否で状態が変わった"); }
                }

                eco.Step();
                var v = Lab.Violation(eco, herb, carn);
                Assert.That(v, Is.Null, $"Tick {eco.Tick}: {v}");
            }
        }

        /// <summary>獲物へ近づく隣が全て岩などで塞がれていても、空いた隣へ歩いて回り込む（止まり続けない、レビュー P2-1）。</summary>
        [Test]
        public void BlockedCarnivoreWalksAroundInsteadOfStanding()
        {
            var config = Lab.Quiet(5, 4);
            config.MapRows = new[] { ".#...", "..#..", ".....", "....." };
            config.HerbivoreStayGrass = 0;
            config.FleePermille = 0;
            for (var seed = 1; seed <= 8; seed++)
            {
                var eco = Lab.Empty(config, seed);
                var carnivore = eco.Put(Animal.Carnivore, new Vec2i(1, 1), 100, 0);
                eco.Put(Animal.Herbivore, new Vec2i(3, 1), 100, 0);
                eco.Step();
                var p = carnivore.Position;
                Assert.That(p == new Vec2i(0, 1) || p == new Vec2i(1, 2), Is.True, $"シード {seed}：{p}（上と右は岩、左と下は遠ざかるが空いている）");
            }
        }
    }
}
