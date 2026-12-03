using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>乱数と個体 ID の分離（この作品の重点）。</summary>
    public sealed class SeparationTests
    {
        [Test]
        public void SeriesDependsOnlyOnSeedTickNodeAndPurpose()
        {
            uint First(int seed, long tick, int node, Purpose p) => Rng.For(seed, tick, node, p).NextUInt();
            Assert.That(First(1, 10, 5, Purpose.Move), Is.EqualTo(First(1, 10, 5, Purpose.Move)));
            var values = new HashSet<uint>
            {
                First(1, 10, 5, Purpose.Move),
                First(2, 10, 5, Purpose.Move),
                First(1, 11, 5, Purpose.Move),
                First(1, 10, 6, Purpose.Move),
                First(1, 10, 5, Purpose.Breed),
            };
            Assert.That(values.Count, Is.EqualTo(5), "どの要素を変えても系列が変わる");
        }

        /// <summary>
        /// ある草食を間引いても、影響の届かない個体のその Tick の判断（位置・エネルギー・待ち）は変わらない。
        /// 1 本の乱数列を順に使う作りでは、間引いた個体の分だけ後ろの個体の乱数がずれて結果が変わる。
        /// </summary>
        [TestCase(2)]
        [TestCase(9)]
        [TestCase(21)]
        public void CullingOneCreatureDoesNotChangeDistantCreatures(int seed)
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, seed));
            Lab.Run(eco, 30);

            var victim = eco.Creatures.First(c => c.Animal == Animal.Herbivore);
            var culled = eco.Clone();
            Assert.That(culled.Enqueue(Intervention.Cull(Area.Cell(victim.Position), Animal.Herbivore)), Is.EqualTo(Refusal.None));
            var existing = eco.NextId;
            var reach = config.SenseRadius + 3;
            var compared = 0;
            eco.Step();
            culled.Step();

            var byId = culled.Creatures.ToDictionary(c => c.Id);
            foreach (var c in eco.Creatures)
            {
                if (c.Id >= existing || c.Id == victim.Id) { continue; }
                var d = c.Position - victim.Position;
                if (System.Math.Max(System.Math.Abs(d.X), System.Math.Abs(d.Y)) <= reach) { continue; }
                Assert.That(byId.ContainsKey(c.Id), Is.True, $"個体 {c.Id} が消えた");
                var o = byId[c.Id];
                Assert.That((o.Position, o.Energy, o.Age, o.Cooldown), Is.EqualTo((c.Position, c.Energy, c.Age, c.Cooldown)), $"個体 {c.Id}");
                compared++;
            }

            Assert.That(compared, Is.GreaterThan(20), "前提：遠くの個体が十分にいる");
        }

        /// <summary>同じ番号の個体を、処理の順（一覧の位置）を変えた試合でも同じ判断になる：一覧の先頭に別の個体を足しても、番号ごとの乱数は同じ。</summary>
        [Test]
        public void DecisionUsesIdNotProcessingOrder()
        {
            var config = Lab.Quiet(30, 6);
            config.HerbivoreStayGrass = config.GrassMax + 1;
            var a = Lab.Empty(config, 5);
            var b = Lab.Empty(config, 5);
            b.Put(Animal.Herbivore, new Vec2i(29, 5), 100, 0);
            a.NextId = b.NextId;
            var first = a.Put(Animal.Herbivore, new Vec2i(2, 2), 100, 0);
            var second = b.Put(Animal.Herbivore, new Vec2i(2, 2), 100, 0);
            Assert.That(first.Id, Is.EqualTo(second.Id));
            for (var i = 0; i < 10; i++)
            {
                a.Step();
                b.Step();
                Assert.That(first.Position, Is.EqualTo(second.Position), $"Tick {a.Tick}");
            }
        }

        [Test]
        public void IdsIncreaseAndAreNeverReused()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 4));
            var maxSeen = eco.Creatures.Max(c => c.Id);
            var dead = new HashSet<int>();
            var alive = new HashSet<int>(eco.Creatures.Select(c => c.Id));
            for (var i = 0; i < 400; i++)
            {
                eco.Step();
                var now = new HashSet<int>(eco.Creatures.Select(c => c.Id));
                foreach (var id in alive)
                {
                    if (!now.Contains(id)) { dead.Add(id); }
                }

                foreach (var id in now)
                {
                    Assert.That(dead.Contains(id), Is.False, $"番号 {id} が再利用された");
                    if (!alive.Contains(id)) { Assert.That(id, Is.GreaterThan(maxSeen), "新しい番号は今までより大きい"); }
                }

                maxSeen = System.Math.Max(maxSeen, now.Count == 0 ? 0 : now.Max());
                alive = now;
            }

            Assert.That(dead.Count, Is.Positive);
        }

        [Test]
        public void ReleaseStopsAtTheLastId()
        {
            var config = Lab.Quiet();
            config.InterventionUses = new[] { 10, 10, 10, 10, 10 };
            var eco = Lab.Empty(config);
            eco.NextId = Ecosystem.MaxId;
            Assert.That(eco.Enqueue(Intervention.Release(Animal.Herbivore, new Vec2i(1, 1))), Is.EqualTo(Refusal.None), "上限ちょうどの番号は使える");
            Assert.That(eco.Check(Intervention.Release(Animal.Carnivore, new Vec2i(2, 1))), Is.EqualTo(Refusal.NoMoreIds), "予定の分で上限を超える");
            eco.Step();
            Assert.That(eco.Creatures.Single().Id, Is.EqualTo(int.MaxValue));
            Assert.That(eco.Check(Intervention.Release(Animal.Carnivore, new Vec2i(2, 1))), Is.EqualTo(Refusal.NoMoreIds));
        }

        [Test]
        public void BreedingStopsAtTheLastId()
        {
            var config = Lab.Quiet();
            config.Herbivore.BreedPermille = 1000;
            config.Herbivore.BreedCooldown = 0;
            config.Herbivore.MatureTicks = 0;
            var eco = Lab.Empty(config);
            eco.NextId = Ecosystem.MaxId - 1;
            eco.Put(Animal.Herbivore, new Vec2i(3, 3), config.Herbivore.EnergyMax, 0);
            Lab.Run(eco, 5);
            Assert.That(eco.Tally.Births(Animal.Herbivore), Is.EqualTo(1), "残り 1 つの番号で 1 頭だけ生まれる");
            Assert.That(eco.NextId, Is.EqualTo(Ecosystem.MaxId + 1));
        }
    }
}
