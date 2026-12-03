using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>介入（放つ・間引く・植える・焼く）の受付と当て方。</summary>
    public sealed class InterventionTests
    {
        private static EcoConfig Config()
        {
            var c = Lab.Quiet();
            c.MapRows = new[]
            {
                "........",
                ".#......",
                "........",
                "....~...",
                "........",
                "........",
            };
            c.InterventionUses = new[] { 2, 2, 2, 2, 2 };
            c.MaxAreaSide = 3;
            return c;
        }

        [Test]
        public void RefusalsHaveReasonsAndDoNotChangeState()
        {
            var eco = Lab.Empty(Config());
            eco.Put(Animal.Herbivore, new Vec2i(5, 5), 50, 0);
            var hash = eco.StateHash();
            void Refused(Intervention iv, Refusal reason)
            {
                Assert.That(eco.Enqueue(iv), Is.EqualTo(reason), iv.ToString());
                Assert.That(eco.StateHash(), Is.EqualTo(hash), "拒否で状態が変わった");
                Assert.That(eco.Pending, Is.Empty);
            }

            Refused(Intervention.Release(Animal.Herbivore, new Vec2i(-1, 0)), Refusal.OutOfMap);
            Refused(Intervention.Release(Animal.Herbivore, new Vec2i(8, 0)), Refusal.OutOfMap);
            Refused(Intervention.Plant(new Area(6, 4, 8, 5)), Refusal.OutOfMap);
            Refused(Intervention.Plant(new Area(3, 3, 2, 2)), Refusal.OutOfMap);
            Refused(Intervention.Plant(new Area(0, 0, 3, 0)), Refusal.TooLarge);
            Refused(new Intervention(InterventionKind.ReleaseHerbivore, new Area(0, 0, 1, 0)), Refusal.TooLarge);
            Refused(Intervention.Release(Animal.Herbivore, new Vec2i(1, 1)), Refusal.Blocked);
            Refused(Intervention.Release(Animal.Carnivore, new Vec2i(4, 3)), Refusal.Blocked);
            Refused(Intervention.Release(Animal.Herbivore, new Vec2i(5, 5)), Refusal.Occupied);
            Refused(Intervention.Cull(new Area(0, 0, 2, 2), Animal.Herbivore), Refusal.Nothing);
            Refused(Intervention.Cull(new Area(4, 4, 6, 5), Animal.Carnivore), Refusal.Nothing);
            Refused(Intervention.Burn(new Area(0, 0, 2, 2)), Refusal.Nothing);
            Refused(new Intervention((InterventionKind)9, Area.Cell(new Vec2i(0, 0))), Refusal.Unknown);
        }

        [Test]
        public void HerbivoreAndCarnivoreMayShareACell()
        {
            var eco = Lab.Empty(Config());
            eco.Put(Animal.Herbivore, new Vec2i(5, 5), 50, 0);
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Carnivore, new Vec2i(5, 5))), Is.EqualTo(Refusal.None));
        }

        [Test]
        public void PendingCountsAgainstOccupancyAndUses()
        {
            var eco = Lab.Empty(Config());
            var cell = new Vec2i(2, 2);
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, cell)), Is.EqualTo(Refusal.None));
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, cell)), Is.EqualTo(Refusal.Occupied), "同じ Tick に同じマスへ 2 回");
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, new Vec2i(3, 2))), Is.EqualTo(Refusal.None));
            Assert.That(eco.UsesAvailable(InterventionKind.ReleaseHerbivore), Is.Zero);
            Assert.That(eco.UsesLeft(InterventionKind.ReleaseHerbivore), Is.EqualTo(2), "当てるまでは減らない");
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, new Vec2i(4, 2))), Is.EqualTo(Refusal.NoUsesLeft));
            Assert.That(eco.HerbivoreCount, Is.Zero, "積んだだけでは放たれない（一時停止中も積める）");

            eco.Step();
            Assert.That(eco.HerbivoreCount, Is.EqualTo(2));
            Assert.That(eco.Tally.Released(Animal.Herbivore), Is.EqualTo(2));
            Assert.That(eco.UsesLeft(InterventionKind.ReleaseHerbivore), Is.Zero);
            Assert.That(eco.Pending, Is.Empty);
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, new Vec2i(4, 2))), Is.EqualTo(Refusal.NoUsesLeft));
        }

        [Test]
        public void ChangedSituationIsRefusedWhenApplied()
        {
            var eco = Lab.Empty(Config());
            eco.Put(Animal.Herbivore, new Vec2i(5, 5), 50, 0);
            var area = new Area(4, 4, 6, 5);
            Assert.That(eco.Enqueue(Intervention.Cull(area, Animal.Herbivore)), Is.EqualTo(Refusal.None));
            Assert.That(eco.Enqueue(Intervention.Cull(area, Animal.Herbivore)), Is.EqualTo(Refusal.None), "積む時点ではまだいる");
            eco.Step();
            Assert.That(eco.Tally.Culled(Animal.Herbivore), Is.EqualTo(1));
            Assert.That(eco.LateRefusals.Count, Is.EqualTo(1));
            Assert.That(eco.LateRefusals[0].Reason, Is.EqualTo(Refusal.Nothing));
            Assert.That(eco.UsesLeft(InterventionKind.Cull), Is.EqualTo(1), "拒否された分は回数を使わない");
            eco.Step();
            Assert.That(eco.LateRefusals, Is.Empty, "次の Tick には残らない");
        }

        [Test]
        public void PlantSetsGrassAndClearsBurn()
        {
            var config = Config();
            config.BurnTicks = 100;
            var eco = Lab.Empty(config);
            eco.SetGrass(new Vec2i(0, 0), 60);
            eco.Enqueue(Intervention.Burn(new Area(0, 0, 2, 2)));
            eco.Step();
            Assert.That(eco.GrassAt(new Vec2i(0, 0)), Is.Zero);
            Assert.That(eco.BurnLeft(0), Is.Positive);
            Assert.That(eco.GrassAt(new Vec2i(1, 1)), Is.Zero, "岩には草がない");

            Assert.That(eco.Enqueue(Intervention.Plant(new Area(0, 0, 2, 2))), Is.EqualTo(Refusal.None));
            eco.Step();
            Assert.That(eco.GrassAt(new Vec2i(0, 0)), Is.EqualTo(config.PlantAmount));
            Assert.That(eco.BurnLeft(0), Is.Zero);
            Assert.That(eco.GrassAt(new Vec2i(1, 1)), Is.Zero, "岩には植えない");
            Assert.That(eco.Tally.Planted, Is.EqualTo(1));
        }

        [Test]
        public void ReleasedCreatureIsAnAdult()
        {
            var config = Config();
            var eco = Lab.Empty(config);
            eco.Enqueue(Intervention.Release(Animal.Carnivore, new Vec2i(3, 4)));
            eco.Step();
            var c = eco.CarnivoreAt(new Vec2i(3, 4)) ?? eco.Creatures[0];
            Assert.That(c.Animal, Is.EqualTo(Animal.Carnivore));
            Assert.That(c.Age, Is.GreaterThanOrEqualTo(config.Carnivore.MatureTicks));
            Assert.That(c.Energy, Is.InRange(config.Carnivore.InitialEnergyMin - config.Carnivore.Metabolism, config.Carnivore.InitialEnergyMax));
        }
    }
}
