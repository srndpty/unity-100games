using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SystemicTests
    {
        private static SystemicWorld NewWorld() => new(new SystemicConfig());

        [Test]
        public void WoodBurnsMetalDoesNot()
        {
            var world = NewWorld();
            world.Add(0, Material.Wood, "木");
            world.Add(1, Material.Metal, "金属");
            world.Apply(0, Effect.Fire);
            world.Apply(1, Effect.Fire);
            Assert.That(world.Get(0).Burning, Is.True);
            Assert.That(world.Get(1).Burning, Is.False);
        }

        [Test]
        public void WaterExtinguishesAndWoodFloats()
        {
            var world = NewWorld();
            world.Add(0, Material.Wood, "木");
            world.Apply(0, Effect.Fire);
            world.Apply(0, Effect.Water);
            Assert.That(world.Get(0).Burning, Is.False);
            Assert.That(world.Get(0).Wet, Is.True);
            Assert.That(world.Get(0).Floating, Is.True);
            world.Apply(0, Effect.Fire);
            Assert.That(world.Get(0).Burning, Is.False, "濡れた木は燃えない");
        }

        [Test]
        public void ElectricConductsThroughMetalAndWaterNotWood()
        {
            var world = NewWorld();
            world.Add(0, Material.Metal, "金属A");
            world.Add(1, Material.Water, "水");
            world.Add(2, Material.Wood, "木");
            world.Add(3, Material.Metal, "金属B");
            world.Link(0, 1);
            world.Link(1, 2);
            world.Link(2, 3);
            world.Apply(0, Effect.Electric);
            Assert.That(world.Get(0).Electrified, Is.True);
            Assert.That(world.Get(1).Electrified, Is.True);
            Assert.That(world.Get(2).Electrified, Is.False, "木は絶縁");
            Assert.That(world.Get(3).Electrified, Is.False, "木の先へは伝わらない");
        }

        [Test]
        public void ChainDoesNotRunAwayInCycle()
        {
            var world = NewWorld();
            for (var i = 0; i < 20; i++)
            {
                world.Add(i, Material.Wood, $"木{i}");
                if (i > 0)
                {
                    world.Link(i - 1, i);
                }
            }

            world.Link(19, 0);
            world.Apply(0, Effect.Fire);
            Assert.That(world.LastChainEvents, Is.LessThanOrEqualTo(128));
            Assert.That(world.Get(8).Burning, Is.True, "深さ上限までは延焼");
            Assert.That(world.Get(10).Burning, Is.False, "深さ上限を超えた先は燃えない");
        }

        [Test]
        public void BurnedOutEntityIsGoneConsistently()
        {
            var world = new SystemicWorld(new SystemicConfig { BurnTicks = 3 });
            world.Add(0, Material.Wood, "木");
            world.Apply(0, Effect.Fire);
            world.Advance();
            world.Advance();
            Assert.That(world.Get(0).Gone, Is.False);
            world.Advance();
            Assert.That(world.Get(0).Gone, Is.True);
            Assert.That(world.Get(0).Burning, Is.False);
            world.Apply(0, Effect.Water);
            Assert.That(world.Get(0).Wet, Is.False, "消えた物には作用しない");
        }

        [Test]
        public void WindSpreadsFireAndMovesLightObjects()
        {
            var world = NewWorld();
            world.Add(0, Material.Wood, "燃える木");
            world.Add(1, Material.Wood, "板");
            world.Link(0, 1);
            world.Apply(0, Effect.Fire);
            Assert.That(world.Get(1).Burning, Is.True, "隣接へ延焼");
            var world2 = NewWorld();
            world2.Add(0, Material.Wood, "板");
            world2.Add(1, Material.Metal, "金属箱");
            world2.Apply(0, Effect.Wind);
            world2.Apply(1, Effect.Wind);
            Assert.That(world2.Get(0).MovedByWind, Is.True);
            Assert.That(world2.Get(1).MovedByWind, Is.False);
        }

        [Test]
        public void ShrineSolutionA_BridgeAndMetalContact()
        {
            var shrine = new Shrine(new SystemicConfig());
            shrine.World.Apply(Shrine.MetalBox, Effect.Electric);
            shrine.World.Apply(Shrine.Plank, Effect.Water);
            Assert.That(shrine.CanCross, Is.True, "橋が残っている");
            Assert.That(shrine.DoorPowered, Is.True, "金属箱から接点へ通電");
            Assert.That(shrine.CanReachAltar, Is.True);
        }

        [Test]
        public void ShrineSolutionB_BurnBridgeFloatPlankWaterConduct()
        {
            var shrine = new Shrine(new SystemicConfig { BurnTicks = 2 });
            shrine.World.Apply(Shrine.Bridge, Effect.Fire);
            shrine.World.Advance();
            shrine.World.Advance();
            Assert.That(shrine.World.Get(Shrine.Bridge).Gone, Is.True);
            shrine.World.Apply(Shrine.Plank, Effect.Water);
            shrine.World.Apply(Shrine.Channel, Effect.Electric);
            Assert.That(shrine.CanCross, Is.True, "浮いた板で渡れる");
            Assert.That(shrine.DoorPowered, Is.True, "水路から接点へ通電");
            Assert.That(shrine.CanReachAltar, Is.True);
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new SystemicWorld(new SystemicConfig { MaxChainDepth = 0 }));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new SystemicWorld(new SystemicConfig { MechanismCount = 4 }));
        }
    }
}
