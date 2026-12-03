using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>採集・使う・捨てる。</summary>
    public class GatherTests
    {
        private static void Finish(SurvivalRun run)
        {
            var cell = run.GatherCell;
            Assert.That(cell, Is.GreaterThanOrEqualTo(0));
            Lab.Steps(run, run.GatherTotal);
        }

        [Test]
        public void GatherTakesFrontNodeAfterItsTicks()
        {
            var run = Lab.Run();
            run.Stand(4, 4, Facing.Up);
            var cell = Lab.Cell(run, 4, 5);
            Assert.That(run.GatherTarget, Is.EqualTo(cell));
            Assert.That(run.Apply(SurvivalCommand.Gather()), Is.EqualTo(Outcome.Ok));
            var ticks = run.GatherTotal;
            Lab.Steps(run, ticks - 1);
            Assert.That(run.Inventory.Total(ItemKind.Grass), Is.EqualTo(0));
            run.Step();
            Assert.That(run.Inventory.Total(ItemKind.Grass), Is.EqualTo(run.Rules.GatherYield(NodeKind.GrassTuft)));
            Assert.That(run.NodeReady(cell), Is.False);
            Assert.That(run.GatherCell, Is.EqualTo(-1));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void GatherFallsBackToOwnCell()
        {
            var run = Lab.Run();
            run.Stand(2, 5, Facing.Down); // 枝の茂みの上（通れる）
            Assert.That(run.GatherTarget, Is.EqualTo(Lab.Cell(run, 2, 5)));
            run.Stand(5, 4, Facing.Down);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Gather(), Reject.NothingHere);
        }

        [Test]
        public void TreeAndBoulderNeedTools()
        {
            var run = Lab.Run();
            run.Stand(8, 4, Facing.Up);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Gather(), Reject.NeedsTool);
            run.Give(ItemKind.Axe, 1);
            Assert.That(run.Apply(SurvivalCommand.Gather()), Is.EqualTo(Outcome.Ok));
            Finish(run);
            var tree = Lab.Cell(run, 8, 5);
            Assert.That(run.Inventory.Total(ItemKind.Log), Is.EqualTo(run.Rules.GatherYield(NodeKind.Tree)));
            Assert.That(run.NodeAt(tree), Is.EqualTo(NodeKind.None));
            Assert.That(run.Stump(tree), Is.True);
            Assert.That(run.IsSolid(8, 5), Is.False, "切り株は通れる");

            run.Stand(2, 4, Facing.Down);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Gather(), Reject.NeedsTool);
            run.Give(ItemKind.Pickaxe, 1);
            Assert.That(run.Apply(SurvivalCommand.Gather()), Is.EqualTo(Outcome.Ok));
            Finish(run);
            Assert.That(run.Inventory.Total(ItemKind.Stone), Is.EqualTo(run.Rules.GatherYield(NodeKind.Boulder)));
        }

        [Test]
        public void GatherIsRejectedWhenYieldDoesNotFitAndNodeStays()
        {
            var run = Lab.Run();
            run.Stand(4, 4, Facing.Up);
            foreach (var item in new[] { ItemKind.Twig, ItemKind.Stone, ItemKind.Log, ItemKind.Berry, ItemKind.Axe, ItemKind.Pickaxe, ItemKind.Rope, ItemKind.Torch })
            {
                run.Give(item, 1);
            }

            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Gather(), Reject.NoSpace);
            Assert.That(run.NodeReady(Lab.Cell(run, 4, 5)), Is.True);

            // 同じ品目の枠に空きがあれば入る
            var full = Lab.Run();
            full.Stand(4, 4, Facing.Up);
            full.Give(ItemKind.Grass, full.Rules.StackLimit(ItemKind.Grass) - 1);
            Assert.That(full.Apply(SurvivalCommand.Gather()), Is.EqualTo(Outcome.Ok));
            Finish(full);
            Assert.That(full.Inventory.Total(ItemKind.Grass), Is.EqualTo(full.Rules.StackLimit(ItemKind.Grass) - 1 + full.Rules.GatherYield(NodeKind.GrassTuft)));
        }

        [Test]
        public void MovingOrAnotherCommandStopsGatheringAndDropsProgress()
        {
            var run = Lab.Run();
            run.Stand(4, 4, Facing.Up);
            run.Apply(SurvivalCommand.Gather());
            Lab.Steps(run, 5);
            run.SetMove(1, 0);
            run.Step();
            Assert.That(run.GatherCell, Is.EqualTo(-1));
            Assert.That(run.GatherProgress, Is.EqualTo(0));
            Assert.That(run.Events.Any(e => e.Kind == SurvivalEventKind.GatherStopped), Is.True);

            var run2 = Lab.Run();
            run2.Stand(4, 4, Facing.Up);
            run2.Give(ItemKind.Berry, 1);
            run2.SetBody(run2.Rules.HealthMax, 100);
            run2.Apply(SurvivalCommand.Gather());
            Lab.Steps(run2, 5);
            Assert.That(run2.Apply(SurvivalCommand.Use(0, ItemKind.Berry)), Is.EqualTo(Outcome.Ok));
            Assert.That(run2.GatherCell, Is.EqualTo(-1));
        }

        [Test]
        public void GatheringSameNodeAgainIsRejected()
        {
            var run = Lab.Run();
            run.Stand(4, 4, Facing.Up);
            run.Apply(SurvivalCommand.Gather());
            run.Step();
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Gather(), Reject.AlreadyGathering);
        }

        [Test]
        public void BushesRegrowAtTheirTickAndPebblesDoNot()
        {
            var run = Lab.Run();
            run.Stand(2, 4, Facing.Up);
            run.Apply(SurvivalCommand.Gather());
            Finish(run);
            var bush = Lab.Cell(run, 2, 5);
            var at = run.RegrowAt(bush);
            Assert.That(at, Is.EqualTo(run.Tick - 1 + run.Rules.RegrowTicks(NodeKind.TwigBush)));
            while (run.Tick < at) { run.Step(); }
            Assert.That(run.NodeReady(bush), Is.False);
            run.Step();
            Assert.That(run.NodeReady(bush), Is.True);

            run.Stand(6, 4, Facing.Up);
            run.Apply(SurvivalCommand.Gather());
            Finish(run);
            var pebble = Lab.Cell(run, 6, 5);
            Assert.That(run.NodeAt(pebble), Is.EqualTo(NodeKind.None));
            Assert.That(run.RegrowAt(pebble), Is.EqualTo(-1));
        }

        [Test]
        public void BerryAmountsFollowTheSeedAndStayInRange()
        {
            var config = new SurvivalConfig();
            var rules = SurvivalRules.Create(config);
            var seen = new System.Collections.Generic.HashSet<string>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var a = new SurvivalRun(rules, seed);
                var b = new SurvivalRun(rules, seed);
                var key = new System.Text.StringBuilder();
                for (var c = 0; c < rules.Map.CellCount; c++)
                {
                    if (a.NodeAt(c) != NodeKind.BerryBush) { continue; }
                    Assert.That(a.BerriesAt(c), Is.InRange(config.BerryMin, config.BerryMax));
                    Assert.That(b.BerriesAt(c), Is.EqualTo(a.BerriesAt(c)));
                    key.Append(a.BerriesAt(c));
                }

                seen.Add(key.ToString());
            }

            Assert.That(seen.Count, Is.GreaterThan(10), "シードで実り方が変わる");
        }

        [Test]
        public void EatingRestoresHungerUpToMaxAndRejectsWhenFull()
        {
            var run = Lab.Run();
            run.Give(ItemKind.Skewer, 2);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(0, ItemKind.Skewer), Reject.NotHungry);
            run.SetBody(run.Rules.HealthMax, run.Rules.HungerMax - 10);
            Assert.That(run.Apply(SurvivalCommand.Use(0, ItemKind.Skewer)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Hunger, Is.EqualTo(run.Rules.HungerMax));
            Assert.That(run.Inventory.Total(ItemKind.Skewer), Is.EqualTo(1));
            Assert.That(run.Ledger.Meals, Is.EqualTo(1));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void UseChecksSlotAndItemKind()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            run.Give(ItemKind.Axe, 1);
            run.Give(ItemKind.Twig, 1);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(0), Reject.NotUsable);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(1), Reject.NoFireNearby);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(2), Reject.EmptySlot);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(-1), Reject.BadCommand);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(run.Inventory.SlotCount), Reject.BadCommand);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(1, ItemKind.Berry), Reject.SlotChanged);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Discard(1, ItemKind.Axe), Reject.SlotChanged);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Discard(3), Reject.EmptySlot);
            Assert.That(run.Apply(SurvivalCommand.Discard(0, ItemKind.Axe)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Inventory.Total(ItemKind.Axe), Is.EqualTo(0));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void FeedingAddsFuelUpToMaxRelightsAndRejectsWhenFull()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            var fire = Lab.Cell(run, 5, 3);
            var max = run.Rules.FireMaxFuel(FireKind.Campfire);
            run.SetFire(fire, FireKind.Campfire, 0);
            run.Give(ItemKind.Log, 5);
            Assert.That(run.Apply(SurvivalCommand.Use(0, ItemKind.Log)), Is.EqualTo(Outcome.Ok), "消えた火にもくべられる");
            Assert.That(run.FuelAt(fire), Is.EqualTo(run.Rules.FuelValue(ItemKind.Log)));
            run.SetFire(fire, FireKind.Campfire, max - 1);
            Assert.That(run.Apply(SurvivalCommand.Use(0, ItemKind.Log)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.FuelAt(fire), Is.EqualTo(max), "上限で止まる");
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(0, ItemKind.Log), Reject.FireFull);
            Assert.That(run.Ledger.Feeds, Is.EqualTo(2));
            Assert.That(run.Violations(), Is.Empty);
        }

        /// <summary>くべる先は手の届く火のうち燃料が上限でない一番近い火。上限の火が一番近くても、届く別の火にくべられる（レビュー P2-4）。</summary>
        [Test]
        public void FeedingSkipsAFullFireForAnotherWithinReach()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            var near = Lab.Cell(run, 5, 3);
            var other = Lab.Cell(run, 7, 4);
            var far = Lab.Cell(run, 5, 1);
            var max = run.Rules.FireMaxFuel(FireKind.Campfire);
            run.SetFire(near, FireKind.Campfire, max);
            run.SetFire(far, FireKind.Campfire, 0);
            run.Give(ItemKind.Twig, 5);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Use(0, ItemKind.Twig), Reject.FireFull);

            run.SetFire(other, FireKind.Campfire, 10);
            Assert.That(run.FeedTarget(), Is.EqualTo(other));
            Assert.That(run.Apply(SurvivalCommand.Use(0, ItemKind.Twig)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.FuelAt(other), Is.EqualTo(10 + run.Rules.FuelValue(ItemKind.Twig)));
            Assert.That(run.FuelAt(near), Is.EqualTo(max));
            Assert.That(run.FuelAt(far), Is.Zero, "手の届かない火にはくべない");

            run.SetFire(near, FireKind.Campfire, max - 1);
            Assert.That(run.FeedTarget(), Is.EqualTo(near), "上限でなくなれば一番近い火");
            Assert.That(run.Violations(), Is.Empty);
        }

        /// <summary>明かりを変える命令（火を置く・くべる・たいまつを灯す）は Tick を進めずに明かりの版を進め、他の命令と拒否は進めない（レビュー P1-1）。</summary>
        [Test]
        public void LightingVersionMovesWithCommandsThatChangeTheLight()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            run.Give(ItemKind.Log, 4);
            run.Give(ItemKind.Twig, 9);
            run.Give(ItemKind.Grass, 4);
            run.Give(ItemKind.Berry, 2);
            run.SetBody(run.Health, 100);
            var tick = run.Tick;
            var v = run.LightingVersion;

            Assert.That(run.Apply(SurvivalCommand.Craft(4)), Is.EqualTo(Outcome.Ok), "焚火");
            Assert.That(run.LightingVersion, Is.EqualTo(++v));
            Assert.That(run.IsLit(run.PlayerCenter), Is.True);

            Assert.That(run.Apply(SurvivalCommand.Use(Lab.SlotOf(run, ItemKind.Twig), ItemKind.Twig)), Is.EqualTo(Outcome.Ok), "くべる");
            Assert.That(run.LightingVersion, Is.EqualTo(++v));

            Assert.That(run.Apply(SurvivalCommand.Craft(3)), Is.EqualTo(Outcome.Ok), "たいまつを作るだけでは明かりは変わらない");
            Assert.That(run.LightingVersion, Is.EqualTo(v));
            Assert.That(run.Apply(SurvivalCommand.Use(Lab.SlotOf(run, ItemKind.Torch), ItemKind.Torch)), Is.EqualTo(Outcome.Ok), "灯す");
            Assert.That(run.LightingVersion, Is.EqualTo(++v));

            Assert.That(run.Apply(SurvivalCommand.Use(Lab.SlotOf(run, ItemKind.Berry), ItemKind.Berry)), Is.EqualTo(Outcome.Ok), "食べる");
            Assert.That(run.LightingVersion, Is.EqualTo(v));
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(4), Reject.FrontBlocked);
            Assert.That(run.LightingVersion, Is.EqualTo(v));
            Assert.That(run.Clone().LightingVersion, Is.EqualTo(v));
            Assert.That(run.Tick, Is.EqualTo(tick), "どれも Tick を進めない");
        }

        [Test]
        public void NearestFireIsChosenAndTiesGoToFirstPlaced()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            var a = Lab.Cell(run, 7, 4);
            var b = Lab.Cell(run, 3, 4);
            var near = Lab.Cell(run, 5, 3);
            run.SetFire(a, FireKind.Campfire, 10);
            run.SetFire(b, FireKind.Campfire, 10);
            Assert.That(run.NearestFire(true), Is.EqualTo(a));
            run.SetFire(near, FireKind.Campfire, 0);
            Assert.That(run.NearestFire(true), Is.EqualTo(a), "消えた火は焼くには使わない");
            Assert.That(run.NearestFire(false), Is.EqualTo(near));
        }

        [Test]
        public void WalkingIsBlockedBySolidsAndDiagonalIsSlower()
        {
            var run = Lab.Run();
            run.Stand(7, 4, Facing.Down);
            run.SetFire(Lab.Cell(run, 8, 4), FireKind.Campfire, 100);
            run.SetMove(1, 0);
            Lab.Steps(run, 30);
            Assert.That(run.Player.Right, Is.EqualTo(8 * 256), "火の手前で止まる");
            Assert.That(run.Facing, Is.EqualTo(Facing.Right));

            var straight = Lab.Run();
            straight.SetMove(0, 1);
            straight.Step();
            var diagonal = Lab.Run();
            diagonal.SetMove(1, 1);
            diagonal.Step();
            var speed = straight.Player.Y - Lab.Run().Player.Y;
            Assert.That(diagonal.Player.Y - Lab.Run().Player.Y, Is.EqualTo(speed * 181 / 256));
            Assert.That(diagonal.Facing, Is.EqualTo(Facing.Right));
        }

        [Test]
        public void FacingKeepsCurrentAxisOnDiagonal()
        {
            Assert.That(SurvivalRun.FaceFor(1, 1, Facing.Up), Is.EqualTo(Facing.Up));
            Assert.That(SurvivalRun.FaceFor(1, 1, Facing.Down), Is.EqualTo(Facing.Right));
            Assert.That(SurvivalRun.FaceFor(-1, -1, Facing.Down), Is.EqualTo(Facing.Down));
            Assert.That(SurvivalRun.FaceFor(0, -1, Facing.Left), Is.EqualTo(Facing.Down));
        }

        [Test]
        public void SetMoveRejectsOutOfRange()
        {
            var run = Lab.Run();
            Assert.That(run.SetMove(2, 0), Is.False);
            Assert.That(run.SetMove(0, -2), Is.False);
            Assert.That(run.MoveX, Is.EqualTo(0));
        }
    }
}
