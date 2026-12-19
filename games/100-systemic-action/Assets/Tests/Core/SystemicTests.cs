using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SystemicTests
    {
        [Test]
        public void ImpactsReportNoChangeAndActualChainSource()
        {
            var shrine = new Shrine(new SystemicConfig());
            var impacts = new System.Collections.Generic.List<Impact>();
            shrine.World.Apply(Shrine.MetalBox, Effect.Fire, impacts.Add);
            Assert.That(impacts.Count, Is.EqualTo(1));
            Assert.That(impacts[0].Change, Is.EqualTo(Change.None));
            Assert.That(impacts[0].Reason, Does.Contain("燃えない"));
            impacts.Clear();

            shrine.World.Apply(Shrine.MetalBox, Effect.Electric, impacts.Add);
            Assert.That(impacts.Count, Is.EqualTo(1));
            Assert.That(shrine.DoorPowered, Is.False);
            impacts.Clear();
            shrine.ApplyEffect(Shrine.Contact, Effect.Electric, impacts.Add);
            var door = impacts.Find(impact => impact.Target == Shrine.AltarDoor);
            Assert.That(door.Source, Is.EqualTo(Shrine.Contact));
            Assert.That(door.Depth, Is.EqualTo(1));
            Assert.That(door.Change, Is.EqualTo(Change.Powered));
        }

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
                world.Add(i, Material.Metal, $"金属{i}");
                if (i > 0)
                {
                    world.Link(i - 1, i);
                }
            }

            world.Link(19, 0);
            world.Apply(0, Effect.Electric);
            Assert.That(world.LastChainEvents, Is.LessThanOrEqualTo(128));
            Assert.That(world.Get(8).Electrified, Is.True, "深さ上限までは通電する");
            Assert.That(world.Get(10).Electrified, Is.False, "深さ上限を超えた先には通電しない");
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
            world.Apply(0, Effect.Wind);
            Assert.That(world.Get(1).Burning, Is.False, "火元が必要");
            world.Apply(0, Effect.Fire);
            Assert.That(world.Get(1).Burning, Is.False, "着火だけでは延焼しない");
            world.Apply(0, Effect.Wind);
            Assert.That(world.Get(1).Burning, Is.True, "風で隣接へ延焼");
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
            shrine.ApplyEffect(Shrine.Contact, Effect.Electric);
            Assert.That(shrine.World.Get(Shrine.Contact).Electrified, Is.False, "電源が必要");
            shrine.World.Apply(Shrine.MetalBox, Effect.Electric);
            Assert.That(shrine.DoorPowered, Is.False, "箱だけを通電しても扉は閉まったまま");
            Assert.That(shrine.World.Get(Shrine.Channel).Electrified, Is.False);
            Assert.That(shrine.World.Get(Shrine.Reflector).Electrified, Is.False);
            shrine.ApplyEffect(Shrine.Contact, Effect.Electric);
            shrine.World.Apply(Shrine.Plank, Effect.Water);
            Assert.That(shrine.CanCross, Is.True, "橋が残っている");
            Assert.That(shrine.DoorPowered, Is.True, "金属箱から接点へ通電");
            Assert.That(shrine.AltarReady, Is.True);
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
            shrine.ApplyEffect(Shrine.Contact, Effect.Electric);
            Assert.That(shrine.CanCross, Is.True, "浮いた板で渡れる");
            Assert.That(shrine.DoorPowered, Is.True, "水路から接点へ通電");
            Assert.That(shrine.AltarReady, Is.True);
        }

        [Test]
        public void DousedPlankSurvivesButBurnedOutPlankLosesItsLift()
        {
            var shrine = new Shrine(new SystemicConfig { BurnTicks = 1 });
            shrine.ApplyEffect(Shrine.Plank, Effect.Wind);
            shrine.ApplyEffect(Shrine.Plank, Effect.Fire);
            shrine.World.Advance();
            Assert.That(shrine.World.Get(Shrine.Plank).MovedByWind, Is.False);
            Assert.That(shrine.LiftReady, Is.False);
            shrine.ApplyEffect(Shrine.Bridge, Effect.Fire);
            shrine.World.Advance();
            Assert.That(shrine.CrossingLost, Is.True);
            Assert.That(shrine.CanCross, Is.False);

            var saved = new Shrine(new SystemicConfig { BurnTicks = 1 });
            saved.ApplyEffect(Shrine.Plank, Effect.Fire);
            saved.ApplyEffect(Shrine.Plank, Effect.Water);
            saved.ApplyEffect(Shrine.Bridge, Effect.Fire);
            saved.World.Advance();
            Assert.That(saved.LiftReady && saved.CanCross, Is.True);
        }

        [Test]
        public void WetBridgeResistsFireFromTorchInWind()
        {
            var shrine = new Shrine(new SystemicConfig());
            shrine.ApplyEffect(Shrine.Bridge, Effect.Water);
            shrine.ApplyEffect(Shrine.Torch, Effect.Fire);
            shrine.ApplyEffect(Shrine.Torch, Effect.Wind);
            Assert.That(shrine.SignalLit, Is.True);
            Assert.That(shrine.World.Get(Shrine.Bridge).Burning, Is.False);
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
