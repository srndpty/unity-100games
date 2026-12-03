using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：素材不足レシピを拒否／クラフト失敗で素材消失なし／夜の危険を時間状態で適用。</summary>
    public class SubjectTests
    {
        /// <summary>前 (6,4) が空き、燃えている焚火 (5,3) が手の届く所にある位置に立たせる。</summary>
        private static SurvivalRun Workshop(SurvivalConfig? config = null)
        {
            var run = config == null ? Lab.Run() : Lab.Run(config);
            run.Stand(5, 4, Facing.Right);
            run.SetFire(Lab.Cell(run, 5, 3), FireKind.Campfire, 1000);
            return run;
        }

        // ---- 素材不足レシピを拒否 ----

        [Test]
        public void EveryRecipeAcceptsExactInputs()
        {
            for (var r = 0; r < SurvivalConfig.RecipeCount; r++)
            {
                var run = Workshop();
                var recipe = run.Rules.Recipes[r];
                foreach (var (item, count) in recipe.Inputs) { run.Give(item, count); }
                Assert.That(run.Apply(SurvivalCommand.Craft(r)), Is.EqualTo(Outcome.Ok), recipe.Name);
                foreach (var (item, _) in recipe.Inputs) { Assert.That(run.Inventory.Total(item), Is.EqualTo(0), recipe.Name); }
                if (recipe.Output == RecipeOutput.Item) { Assert.That(run.Inventory.Total(recipe.Item), Is.EqualTo(recipe.Count), recipe.Name); }
                Assert.That(run.Violations(), Is.Empty, recipe.Name);
            }
        }

        [Test]
        public void EveryRecipeRejectsEachInputOneShort()
        {
            for (var r = 0; r < SurvivalConfig.RecipeCount; r++)
            {
                var recipeCount = Workshop().Rules.Recipes[r].Inputs.Count;
                for (var shortIndex = 0; shortIndex < recipeCount; shortIndex++)
                {
                    var run = Workshop();
                    var recipe = run.Rules.Recipes[r];
                    for (var k = 0; k < recipe.Inputs.Count; k++)
                    {
                        var (item, count) = recipe.Inputs[k];
                        var give = k == shortIndex ? count - 1 : count;
                        if (give > 0) { run.Give(item, give); }
                    }

                    Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(r), Reject.MissingInput);
                }
            }
        }

        [Test]
        public void InputsSplitAcrossSlotsAreCountedTogether()
        {
            var config = Lab.Config();
            config.StackLimits[(int)ItemKind.Rope - 1] = 1;
            var run = Workshop(config);
            run.Give(ItemKind.Rope, 2);
            run.Give(ItemKind.Grass, 4);
            Assert.That(run.Inventory.ItemAt(0), Is.EqualTo(ItemKind.Rope));
            Assert.That(run.Inventory.ItemAt(1), Is.EqualTo(ItemKind.Rope));
            Assert.That(run.Apply(SurvivalCommand.Craft(9)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Inventory.Total(ItemKind.Rope), Is.EqualTo(0));
            Assert.That(run.HasBackpack, Is.True);
        }

        [Test]
        public void UnknownRecipeIsRejected()
        {
            var run = Workshop();
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(-1), Reject.UnknownRecipe);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(SurvivalConfig.RecipeCount), Reject.UnknownRecipe);
        }

        // ---- クラフト失敗で素材消失なし ----

        /// <summary>8 枠を埋める：枝 5・石 5・草・丸太・木の実・縄・たいまつ・焼き実。</summary>
        private static SurvivalRun FullBag(int twigs)
        {
            var run = Workshop();
            run.Give(ItemKind.Twig, twigs);
            run.Give(ItemKind.Stone, 5);
            run.Give(ItemKind.Grass, 1);
            run.Give(ItemKind.Log, 1);
            run.Give(ItemKind.Berry, 1);
            run.Give(ItemKind.Rope, 1);
            run.Give(ItemKind.Torch, 1);
            run.Give(ItemKind.RoastBerry, 1);
            Assert.That(run.Inventory.FreeSlots, Is.EqualTo(0));
            return run;
        }

        [Test]
        public void CraftIsRejectedWhenOutputDoesNotFitAfterRemovingInputs()
        {
            Lab.AssertRejectedUnchanged(FullBag(5), SurvivalCommand.Craft(0), Reject.NoSpace);
        }

        [Test]
        public void CraftIsAcceptedWhenRemovingInputsFreesASlot()
        {
            var run = FullBag(2);
            Assert.That(run.Apply(SurvivalCommand.Craft(0)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Inventory.ItemAt(0), Is.EqualTo(ItemKind.Axe));
            Assert.That(run.Inventory.Total(ItemKind.Twig), Is.EqualTo(0));
            Assert.That(run.Inventory.Total(ItemKind.Stone), Is.EqualTo(4));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void CraftNeedingFireIsRejectedAwayFromBurningFire()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Right);
            run.Give(ItemKind.Berry, 2);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(7), Reject.NeedsFire);

            // 燃え尽きた火は焼けない
            run.SetFire(Lab.Cell(run, 5, 3), FireKind.Campfire, 0);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(7), Reject.NeedsFire);

            // 手の届く距離ちょうどなら焼ける・1 外なら焼けない
            var fire = SurvivalRun.CellCenter(run.Rules.Map, Lab.Cell(run, 5, 3));
            run.SetFire(Lab.Cell(run, 5, 3), FireKind.Campfire, 100);
            run.PlaceCenter(new Vec2i(fire.X + run.Rules.FireReach + 1, fire.Y), Facing.Right);
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(7), Reject.NeedsFire);
            run.PlaceCenter(new Vec2i(fire.X + run.Rules.FireReach, fire.Y), Facing.Right);
            Assert.That(run.Apply(SurvivalCommand.Craft(7)), Is.EqualTo(Outcome.Ok));
        }

        [Test]
        public void PlacingFireIsRejectedWhenFrontIsBlocked()
        {
            void Blocked(System.Action<SurvivalRun> setup)
            {
                var run = Lab.Run();
                run.Give(ItemKind.Log, 2);
                run.Give(ItemKind.Twig, 3);
                setup(run);
                Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(4), Reject.FrontBlocked);
            }

            Blocked(r => r.Stand(10, 4, Facing.Right)); // 水
            Blocked(r => r.Stand(2, 4, Facing.Up)); // 枝の茂み
            Blocked(r => r.Stand(8, 4, Facing.Up)); // 木
            Blocked(r =>
            {
                r.Stand(5, 4, Facing.Right);
                r.SetFire(Lab.Cell(r, 6, 4), FireKind.Brazier, 10); // 火
            });
            Blocked(r =>
            {
                // 前のマスが自分の体と重なる
                var c = SurvivalRun.CellCenter(r.Rules.Map, Lab.Cell(r, 5, 4));
                r.PlaceCenter(new Vec2i(c.X + 100, c.Y), Facing.Right);
            });
        }

        [Test]
        public void PlacingFireConsumesInputsAndPutsFireInFront()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Right);
            run.Give(ItemKind.Log, 2);
            run.Give(ItemKind.Twig, 3);
            Assert.That(run.Apply(SurvivalCommand.Craft(4)), Is.EqualTo(Outcome.Ok));
            var cell = Lab.Cell(run, 6, 4);
            Assert.That(run.FireAt(cell), Is.EqualTo(FireKind.Campfire));
            Assert.That(run.FuelAt(cell), Is.EqualTo(run.Rules.FireStartFuel(FireKind.Campfire)));
            Assert.That(run.IsSolid(6, 4), Is.True);
            Assert.That(run.Inventory.FreeSlots, Is.EqualTo(run.Inventory.SlotCount));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void SecondBackpackIsRejected()
        {
            var run = Workshop();
            run.Give(ItemKind.Rope, 4);
            run.Give(ItemKind.Grass, 8);
            Assert.That(run.Apply(SurvivalCommand.Craft(9)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Inventory.SlotCount, Is.EqualTo(run.Rules.Slots + run.Rules.BackpackSlots));
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(9), Reject.AlreadyOwned);
        }

        [Test]
        public void FinishedRunRejectsCraftWithoutLoss()
        {
            var run = Workshop();
            run.Give(ItemKind.Twig, 2);
            run.Give(ItemKind.Stone, 1);
            run.SetBody(1, 0);
            run.SetTick(run.Rules.NightStart);
            while (!run.Finished) { run.Step(); }
            Assert.That(run.Result, Is.EqualTo(RunResult.Lost));
            Lab.AssertRejectedUnchanged(run, SurvivalCommand.Craft(0), Reject.Finished);
            Assert.That(run.Inventory.Total(ItemKind.Twig), Is.EqualTo(2));
        }

        /// <summary>乱択の命令列の長い通しで、毎 Tick 保存則と不変条件を確かめ、拒否は状態を変えない。</summary>
        [Test]
        public void RandomCommandsKeepConservationEveryTick([Values(1, 2, 3)] int seed)
        {
            var run = new SurvivalRun(SurvivalRules.Create(new SurvivalConfig()), seed);
            var rng = new RandomSeries(seed * 7919);
            run.Give(ItemKind.Twig, 10);
            run.Give(ItemKind.Stone, 8);
            run.Give(ItemKind.Grass, 10);
            run.Give(ItemKind.Log, 6);
            run.Give(ItemKind.Berry, 10);
            var accepted = 0;
            var rejected = 0;
            while (!run.Finished && run.Tick < 12000)
            {
                if (rng.Next(20) == 0) { run.SetMove(rng.Range(-1, 1), rng.Range(-1, 1)); }
                if (rng.Next(6) == 0)
                {
                    var command = rng.Next(4) switch
                    {
                        0 => SurvivalCommand.Gather(),
                        1 => SurvivalCommand.Craft(rng.Range(-1, SurvivalConfig.RecipeCount)),
                        2 => SurvivalCommand.Use(rng.Range(-1, run.Inventory.SlotCount)),
                        _ => SurvivalCommand.Discard(rng.Range(-1, run.Inventory.SlotCount)),
                    };
                    var before = run.StateHash();
                    var outcome = run.Apply(command);
                    if (outcome.Accepted) { accepted++; }
                    else
                    {
                        rejected++;
                        Assert.That(run.StateHash(), Is.EqualTo(before), command.ToString());
                    }
                }

                run.Step();
                var v = run.Violations();
                Assert.That(v, Is.Empty, $"Tick {run.Tick}");
            }

            Assert.That(accepted, Is.GreaterThan(50));
            Assert.That(rejected, Is.GreaterThan(50));
        }

        // ---- 夜の危険を時間状態で適用 ----

        [Test]
        public void DarknessCountsOnlyAtNight()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            var night = run.Rules.NightStart;

            // 昼と夕は数えない
            run.SetTick(0);
            Lab.Steps(run, 200);
            Assert.That(run.DarkTicks, Is.EqualTo(0));
            run.SetTick(run.Rules.DuskStart);
            Lab.Steps(run, 200);
            Assert.That(run.DarkTicks, Is.EqualTo(0));

            // 夜の始まりの 1 前は夕・ちょうどから夜
            run.SetTick(night - 1);
            Assert.That(run.Phase, Is.EqualTo(DayPhase.Dusk));
            run.Step();
            Assert.That(run.DarkTicks, Is.EqualTo(0));
            Assert.That(run.Phase, Is.EqualTo(DayPhase.Night));
            run.Step();
            Assert.That(run.DarkTicks, Is.EqualTo(1));

            // 夜の終わり：1 日の最後の Tick は夜、次の Tick は昼で数え直す
            run.SetTick(run.Rules.DayTicks - 1);
            run.Step();
            Assert.That(run.DarkTicks, Is.EqualTo(2));
            run.Step();
            Assert.That(run.Phase, Is.EqualTo(DayPhase.Day));
            Assert.That(run.DarkTicks, Is.EqualTo(0));
        }

        [Test]
        public void DarknessHurtsRightAfterGraceAndThenEveryInterval()
        {
            var run = Lab.Run();
            var config = run.Rules.CopyConfig();
            run.Stand(5, 4, Facing.Down);
            run.SetTick(run.Rules.NightStart);
            var health = run.Health;
            Lab.Steps(run, config.DarkGrace);
            Assert.That(run.DarkTicks, Is.EqualTo(config.DarkGrace));
            Assert.That(run.Health, Is.EqualTo(health), "猶予ちょうどまでは無事");
            run.Step();
            Assert.That(run.Health, Is.EqualTo(health - config.DarkDamage), "猶予を 1 超えたら被害");
            Lab.Steps(run, config.DarkInterval - 1);
            Assert.That(run.Health, Is.EqualTo(health - config.DarkDamage));
            run.Step();
            Assert.That(run.Health, Is.EqualTo(health - (2 * config.DarkDamage)));
            Assert.That(run.Ledger.DarkDamage, Is.EqualTo(2 * config.DarkDamage));
        }

        [Test]
        public void SamePositionAndBodyAreSafeAtDuskButHurtAtNight()
        {
            SurvivalRun At(long tick)
            {
                var r = Lab.Run();
                r.Stand(5, 4, Facing.Down);
                r.SetTick(tick);
                Lab.Steps(r, 300);
                return r;
            }

            var rules = Lab.Run().Rules;
            var dusk = At(rules.DuskStart);
            var night = At(rules.NightStart);
            Assert.That(dusk.Health, Is.EqualTo(rules.HealthMax));
            Assert.That(night.Health, Is.LessThan(rules.HealthMax));
        }

        [Test]
        public void FireRadiusBoundaryDecidesLight()
        {
            var run = Lab.Run();
            var cell = Lab.Cell(run, 2, 2);
            var center = SurvivalRun.CellCenter(run.Rules.Map, cell);
            var r = run.Rules.FireRadius(FireKind.Campfire, run.Rules.FireStartFuel(FireKind.Campfire));
            run.SetFire(cell, FireKind.Campfire, run.Rules.FireStartFuel(FireKind.Campfire));
            Assert.That(run.IsLit(new Vec2i(center.X + r, center.Y)), Is.True, "半径ちょうど");
            Assert.That(run.IsLit(new Vec2i(center.X + r + 1, center.Y)), Is.False, "半径の 1 外");

            // 燃料が少ないと明かりが小さい・0 なら明かりなし
            var low = run.Rules.CopyConfig().LowFuel;
            run.SetFire(cell, FireKind.Campfire, low);
            Assert.That(run.IsLit(new Vec2i(center.X + r, center.Y)), Is.True);
            run.SetFire(cell, FireKind.Campfire, low - 1);
            Assert.That(run.IsLit(new Vec2i(center.X + r, center.Y)), Is.False);
            Assert.That(run.IsLit(new Vec2i(center.X + run.Rules.FireRadius(FireKind.Campfire, low - 1), center.Y)), Is.True);
            run.SetFire(cell, FireKind.Campfire, 0);
            Assert.That(run.IsLit(center), Is.False);
        }

        [Test]
        public void StandingInFireLightAtNightIsSafeUntilFuelRunsOut()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            var fire = Lab.Cell(run, 5, 2);
            run.SetFire(fire, FireKind.Campfire, 200);
            run.SetTick(run.Rules.NightStart);
            Lab.Steps(run, 199);
            Assert.That(run.DarkTicks, Is.EqualTo(0));
            run.Step();
            Assert.That(run.FuelAt(fire), Is.EqualTo(0));
            Assert.That(run.Events, Has.Member(new SurvivalEvent(SurvivalEventKind.FireOut, fire, ItemKind.None, (int)FireKind.Campfire)));

            // 消えた Tick の体の段では、もう明かりがない
            Assert.That(run.DarkTicks, Is.EqualTo(1));
        }

        [Test]
        public void HeldTorchLightsThePlayerUntilItBurnsOut()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            run.Give(ItemKind.Torch, 1);
            run.SetTick(run.Rules.NightStart);
            Assert.That(run.Apply(SurvivalCommand.Use(0, ItemKind.Torch)), Is.EqualTo(Outcome.Ok));
            Assert.That(run.Inventory.Total(ItemKind.Torch), Is.EqualTo(0));
            Lab.Steps(run, run.Rules.TorchTicks - 1);
            Assert.That(run.DarkTicks, Is.EqualTo(0));
            run.Step();
            Assert.That(run.TorchFuel, Is.EqualTo(0));
            Assert.That(run.DarkTicks, Is.EqualTo(1));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void EnteringLightResetsDarkness()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            run.SetTick(run.Rules.NightStart);
            Lab.Steps(run, 50);
            Assert.That(run.DarkTicks, Is.EqualTo(50));
            run.SetFire(Lab.Cell(run, 5, 2), FireKind.Brazier, 1000);
            run.Step();
            Assert.That(run.DarkTicks, Is.EqualTo(0));
        }
    }
}
