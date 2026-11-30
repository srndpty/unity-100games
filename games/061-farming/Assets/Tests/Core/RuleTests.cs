using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class MapTests
    {
        [Test]
        public void Layout_HasOneFieldOf8x5_AndReachableFixtures()
        {
            Assert.That(FarmMap.FieldCellCount, Is.EqualTo(40));
            foreach (var (x, y) in Lab.FieldCells()) { Assert.That(FarmMap.At(x, y), Is.EqualTo(Ground.Field)); }
            Assert.That(FarmMap.Walkable(FarmMap.StartX, FarmMap.StartY), Is.True);
            Assert.That(FarmMap.Walkable(DayScheduler.Wake.X, DayScheduler.Wake.Y), Is.True);
            Assert.That(FarmMap.At(DayScheduler.Wake.X, DayScheduler.Wake.Y - 1), Is.EqualTo(Ground.Bed));
            var (sx, sy) = Lab.Find(Ground.Shop);
            Assert.That(FarmMap.Walkable(sx - 1, sy), Is.True);
            var (bx, by) = Lab.Find(Ground.ShipBox);
            Assert.That(FarmMap.Walkable(bx - 1, by), Is.True);
            Assert.That(FarmMap.At(-1, 0), Is.EqualTo(Ground.Wall));
            Assert.That(FarmMap.At(FarmMap.Width, 0), Is.EqualTo(Ground.Wall));
        }
    }

    public sealed class ConfigTests
    {
        [Test]
        public void Defaults_AreValid()
        {
            Assert.That(new FarmConfig().Validate(), Is.Empty);
        }

        private static void Rejects(Action<FarmConfig> change, string why)
        {
            var c = new FarmConfig();
            change(c);
            Assert.That(c.Validate(), Is.Not.Empty, why);
            Assert.Throws<ArgumentException>(() => FarmRules.Create(c), why);
        }

        private static void Accepts(Action<FarmConfig> change, string why)
        {
            var c = new FarmConfig();
            change(c);
            Assert.That(c.Validate(), Is.Empty, why);
        }

        [Test]
        public void Boundaries()
        {
            Accepts(c => c.Crops[4].GrowDays = 6, "6 日なら 1 日目にまいて 7 日目に収穫できる");
            Rejects(c => c.Crops[4].GrowDays = 7, "7 日では最後の日に実らない");
            Rejects(c => c.Crops[0].GrowDays = 0, "0 日");
            Accepts(c => c.Crops[3].RegrowDays = 6, "再収穫 6");
            Rejects(c => c.Crops[3].RegrowDays = 7, "再収穫 7");
            Rejects(c => c.Crops[3].RegrowDays = -1, "再収穫 -1");
            Rejects(c => c.GoalMoney = c.StartMoney, "目標が初期の所持金以下");
            Accepts(c => c.GoalMoney = c.StartMoney + 1, "目標が初期の所持金 + 1");
            Rejects(c => c.Days = 0, "0 日");
            Rejects(c => c.Days = FarmConfig.MaxDays + 1, "日数の上限");
            Rejects(c => c.RainPercent = 101, "雨 101 %");
            Rejects(c => c.RainPercent = -1, "雨 -1 %");
            Rejects(c => c.StepTicks = 0, "歩き 0 Tick");
            Rejects(c => c.TurnTicks = 0, "向き 0 Tick");
            Rejects(c => c.TurnTicks = 1, "向き 1 Tick（短く押して向くだけができない）");
            Rejects(c => c.MaxEnergy = 0, "体力 0");
            Rejects(c => c.TillCost = -1, "負の消費");
            Rejects(c => c.Crops[0].SeedPrice = 0, "種 0 円");
            Rejects(c => c.Crops[0].SellPrice = 0, "売値 0 円");
            Rejects(c => c.Crops[1].Name = c.Crops[0].Name, "名前の重複");
            Rejects(c => c.Crops[1].Name = " ", "名前が空");
            Rejects(c => c.Crops = new CropConfig[4], "4 種");
            Rejects(c => c.Crops[2] = null!, "作物がない");
        }

        [Test]
        public void NightSettlementOverflow_IsRejected_InLong()
        {
            // 各 99,999 円 × 999 個 × 5 種 = 約 5 億（上限 10 億未満）は通り、売値の上限を超えると拒否
            Accepts(c => { foreach (var x in c.Crops) { x.SellPrice = 99_999; } }, "上限の売値");
            Rejects(c => c.Crops[0].SellPrice = int.MaxValue, "桁あふれする売値");
        }

        [Test]
        public void Rules_AreACopy_AndFingerprintFollowsEveryValue()
        {
            var c = new FarmConfig();
            var rules = FarmRules.Create(c);
            c.Crops[0].SellPrice = 1;
            c.GoalMoney = 999;
            Assert.That(rules.Crop(0).SellPrice, Is.EqualTo(new FarmConfig().Crops[0].SellPrice), "作った後の書き換えは効かない");
            Assert.That(rules.GoalMoney, Is.EqualTo(new FarmConfig().GoalMoney));
            Assert.That(rules.Fingerprint, Is.EqualTo(FarmRules.Default.Fingerprint));
            Assert.That(FarmRules.Create(rules.ToConfig()).Fingerprint, Is.EqualTo(rules.Fingerprint));

            var changes = new List<Action<FarmConfig>>
            {
                x => x.Crops[0].Name = "別",
                x => x.Crops[1].SeedPrice++,
                x => x.Crops[2].GrowDays--,
                x => x.Crops[3].RegrowDays++,
                x => x.Crops[4].SellPrice++,
                x => x.Days++,
                x => x.StartMoney++,
                x => x.GoalMoney++,
                x => x.MaxEnergy++,
                x => x.TillCost++,
                x => x.WaterCost++,
                x => x.PlantCost++,
                x => x.RainPercent++,
                x => x.StepTicks++,
                x => x.TurnTicks++,
            };
            var seen = new HashSet<uint> { rules.Fingerprint };
            foreach (var change in changes)
            {
                var x = new FarmConfig();
                change(x);
                Assert.That(seen.Add(FarmRules.Create(x).Fingerprint), Is.True);
            }
        }

        [Test]
        public void Weather_DependsOnlyOnSeedAndDay_AndVaries()
        {
            var rules = FarmRules.Default;
            var patterns = new HashSet<string>();
            for (int seed = 0; seed < 50; seed++)
            {
                var chars = new char[rules.Days];
                for (int d = 1; d <= rules.Days; d++)
                {
                    bool rain = Weather.IsRain(seed, d, rules);
                    Assert.That(Weather.IsRain(seed, d, rules), Is.EqualTo(rain));
                    chars[d - 1] = rain ? 'R' : '-';
                }

                Assert.That(chars[0], Is.EqualTo('-'), "1 日目は晴れ");
                patterns.Add(new string(chars));
            }

            Assert.That(patterns.Count, Is.GreaterThan(10), "シードで雨の並びが変わる");
            var never = FarmRules.Create(new FarmConfig { RainPercent = 0 });
            var always = FarmRules.Create(new FarmConfig { RainPercent = 100 });
            for (int d = 2; d <= 7; d++)
            {
                Assert.That(Weather.IsRain(3, d, never), Is.False);
                Assert.That(Weather.IsRain(3, d, always), Is.True);
            }
        }
    }

    public sealed class WalkTests
    {
        [Test]
        public void ShortPress_OnlyTurns()
        {
            var s = Lab.New();
            Assert.That(s.Farmer.Facing, Is.EqualTo(Dir.Down));
            int x = s.Farmer.X;
            for (int i = 0; i < s.Rules.TurnTicks - 1; i++) { s.Step((int)Dir.Right); }
            s.Step(Farmer.NoDir);
            Lab.Idle(s, 20);
            Assert.That(s.Farmer.Facing, Is.EqualTo(Dir.Right));
            Assert.That(s.Farmer.X, Is.EqualTo(x));
        }

        [Test]
        public void HoldingTurnTicks_StartsWalking_AndOneStepTakesStepTicks()
        {
            var s = Lab.New();
            int x = s.Farmer.X;
            for (int i = 0; i < s.Rules.TurnTicks - 1; i++) { s.Step((int)Dir.Right); }
            Assert.That(s.Farmer.StepLeft, Is.Zero);
            s.Step((int)Dir.Right);
            Assert.That(s.Farmer.X, Is.EqualTo(x + 1));
            Assert.That(s.Farmer.StepLeft, Is.EqualTo(s.Rules.StepTicks));
            s.Step(Farmer.NoDir);
            for (int i = 1; i < s.Rules.StepTicks; i++) { s.Step(Farmer.NoDir); }
            Assert.That(s.Farmer.StepLeft, Is.Zero);
            Assert.That(s.Farmer.X, Is.EqualTo(x + 1), "離したら 1 歩で止まる");
        }

        [Test]
        public void PressingTheFacingDirection_WalksAtOnce_AndKeepsWalking()
        {
            var s = Lab.New();
            int y = s.Farmer.Y;
            s.Step((int)Dir.Down);
            Assert.That(s.Farmer.Y, Is.EqualTo(y + 1));
            for (int i = 0; i < s.Rules.StepTicks; i++) { s.Step((int)Dir.Down); }
            Assert.That(s.Farmer.Y, Is.EqualTo(y + 2), "押し続けると止まらずに次の 1 歩");
        }

        [Test]
        public void TurningWhileWalking_DoesNotPause()
        {
            var s = Lab.New();
            s.Step((int)Dir.Down);
            for (int i = 0; i < s.Rules.StepTicks - 1; i++) { s.Step((int)Dir.Down); }
            int x = s.Farmer.X;
            s.Step((int)Dir.Right);
            Assert.That(s.Farmer.X, Is.EqualTo(x + 1), "歩いている途中から押した方向へはすぐ曲がる");
            Assert.That(s.Farmer.Facing, Is.EqualTo(Dir.Right));
        }

        [Test]
        public void Walls_Stop()
        {
            var s = Lab.New();
            Lab.GoFace(s, 1, 5, Dir.Left);
            for (int i = 0; i < 30; i++) { s.Step((int)Dir.Left); }
            Assert.That(s.Farmer.X, Is.EqualTo(1));
            Assert.That(s.Farmer.StepLeft, Is.Zero);
        }

        [Test]
        public void UseWhileWalking_IsQueued_AndUsedOnceOnArrival()
        {
            var s = Lab.New();
            var r = s.Rules;
            Lab.GoFace(s, 9, 8, Dir.Up);
            Lab.Select(s, Tool.Hoe);
            s.Step((int)Dir.Up);
            Assert.That(s.Farmer.Y, Is.EqualTo(7));
            Assert.That(s.Farmer.StepLeft, Is.EqualTo(r.StepTicks));
            var o = s.Check(FarmCommand.Use);
            Assert.That(o.Accepted && o.Kind == EventKind.UseQueued, Is.True, "歩いている途中の「使う」は先行入力");

            s.Step(Farmer.NoDir, new[] { FarmCommand.Use });
            Assert.That(s.Farmer.UseQueued, Is.True);
            Assert.That(s.Events, Has.Some.Matches<FarmEvent>(e => e.Kind == EventKind.UseQueued));
            for (int i = 0; i < r.StepTicks - 2; i++) { s.Step(Farmer.NoDir); }
            Assert.That(s.Farmer.StepLeft, Is.EqualTo(1));
            Assert.That(s.PlotAt(9, 6).Tilled, Is.False, "着くまでは使わない");
            Assert.That(s.Energy, Is.EqualTo(r.MaxEnergy));

            s.Step(Farmer.NoDir);
            Assert.That(s.Farmer.StepLeft, Is.Zero);
            Assert.That(s.Farmer.UseQueued, Is.False);
            Assert.That(s.PlotAt(9, 6).Tilled, Is.True, "着いた Tick に向いているマスを耕す");
            Assert.That(s.Events, Has.Some.Matches<FarmEvent>(e => e.Kind == EventKind.Tilled));
            Lab.Idle(s, 30);
            Assert.That(s.Energy, Is.EqualTo(r.MaxEnergy - r.TillCost), "1 回だけ使う");
        }

        [Test]
        public void QueuedUse_HappensBeforeTheNextStep_WhenHoldingOn()
        {
            var s = Lab.New();
            Lab.GoFace(s, 9, 8, Dir.Up);
            Lab.Select(s, Tool.Hoe);
            s.Step((int)Dir.Up);
            s.Step((int)Dir.Up, new[] { FarmCommand.Use });
            for (int i = 0; i < s.Rules.StepTicks - 1; i++) { s.Step((int)Dir.Up); }
            Assert.That(s.PlotAt(9, 6).Tilled, Is.True, "(9, 7) に着いた時点で上のマスを耕す");
            Assert.That(s.Farmer.Y, Is.EqualTo(6), "押し続けているので止まらずに耕したマスへ進む");
            Assert.That(s.Farmer.UseQueued, Is.False);
        }

        [Test]
        public void QueuedUse_RejectedOnArrival_ReportsReason_AndChangesNothingElse()
        {
            var s = Lab.New();
            Lab.GoFace(s, 2, 8, Dir.Right);
            s.Step((int)Dir.Right);
            s.Step(Farmer.NoDir, new[] { FarmCommand.Use });
            int energy = s.Energy;
            for (int i = 0; i < s.Rules.StepTicks - 2; i++) { s.Step(Farmer.NoDir); }
            s.Step(Farmer.NoDir);
            Assert.That(s.Farmer.X, Is.EqualTo(3));
            Assert.That(s.Events, Has.Some.Matches<FarmEvent>(e => e.Kind == EventKind.Rejected && e.Reason == Reject.Nothing));
            Assert.That(s.Farmer.UseQueued, Is.False);
            Assert.That(s.Energy, Is.EqualTo(energy));
        }

        [Test]
        public void QueuedUse_ChangesHash_AndIsCloned()
        {
            var a = Lab.New();
            Lab.GoFace(a, 9, 8, Dir.Up);
            a.Step((int)Dir.Up);
            var b = a.Clone();
            a.Step(Farmer.NoDir, new[] { FarmCommand.Use });
            b.Step(Farmer.NoDir);
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()), "今は同じ位置でも、着いた後が分かれる");
            var c = a.Clone();
            Lab.Settle(a);
            Lab.Settle(c);
            Assert.That(c.Hash(), Is.EqualTo(a.Hash()));
            Assert.That(c.PlotAt(9, 6).Tilled, Is.True);
        }

        [Test]
        public void BadHeldValue_Throws()
        {
            var s = Lab.New();
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Step(4));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Step(-2));
        }
    }

    public sealed class ActionTests
    {
        [Test]
        public void TillPlantWater_SpendEnergy()
        {
            var s = Lab.New();
            var r = s.Rules;
            Lab.Sow(s, 8, 2, 0);
            Assert.That(s.Energy, Is.EqualTo(r.MaxEnergy - r.TillCost - r.PlantCost - r.WaterCost));
            Assert.That(s.SeedCount(0), Is.Zero);
            Assert.That(s.Money, Is.EqualTo(r.StartMoney - r.Crop(0).SeedPrice));
            Assert.That(s.SeedCostOn(1), Is.EqualTo(r.Crop(0).SeedPrice));
            var p = s.PlotAt(8, 2);
            Assert.That(p.Tilled && p.Watered && p.Crop == 0 && p.Growth == 0, Is.True);
        }

        [Test]
        public void RejectedCommands_ChangeNothingButTheTick()
        {
            var s = Lab.New();
            Lab.Must(Lab.Do(s, 8, 2, Tool.Hoe));
            void Same(Reject expected)
            {
                var idle = s.Clone();
                idle.Step(Farmer.NoDir);
                var o = Lab.Use(s);
                Assert.That(o.Reason, Is.EqualTo(expected));
                Assert.That(s.Hash(), Is.EqualTo(idle.Hash()), expected.ToString());
            }

            Lab.FacePlot(s, 8, 2);
            Same(Reject.AlreadyTilled);
            Lab.Select(s, Tool.Seeds);
            Same(Reject.NoSeed);
            Lab.Select(s, Tool.Can);
            Lab.Must(Lab.Use(s));
            Same(Reject.AlreadyWatered);
            Lab.GoFace(s, 2, 5, Dir.Down);
            Same(Reject.Nothing);
            Lab.Ship(s);
            Same(Reject.NoProduce);
            Lab.GoFace(s, 1, 5, Dir.Left);
            Same(Reject.Nothing);
        }

        [Test]
        public void Energy_RunsOut_ButHarvestShipAndSleepStillWork()
        {
            var c = new FarmConfig { MaxEnergy = 10, RainPercent = 0, TillCost = 4, WaterCost = 2, PlantCost = 1 };
            var s = Lab.New(1, c);
            Lab.Must(s.Buy(0, 2));
            Lab.Must(Lab.Do(s, 8, 2, Tool.Hoe));
            Lab.Must(Lab.Do(s, 9, 2, Tool.Hoe));
            Assert.That(s.Energy, Is.EqualTo(2));
            Assert.That(Lab.Do(s, 10, 2, Tool.Hoe).Reason, Is.EqualTo(Reject.NoEnergy));
            Lab.Must(Lab.Plant(s, 8, 2, 0));
            Lab.Must(Lab.Plant(s, 9, 2, 0));
            Assert.That(s.Energy, Is.Zero);
            Assert.That(Lab.Do(s, 8, 2, Tool.Can).Reason, Is.EqualTo(Reject.NoEnergy));
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.Energy, Is.EqualTo(10));
        }

        [Test]
        public void Buy_ChecksMoneyStackAndArguments_WithoutChangingState()
        {
            var s = Lab.New();
            void No(int crop, int count, Reject why)
            {
                var h = s.Hash();
                Assert.That(s.Buy(crop, count).Reason, Is.EqualTo(why), $"{crop} × {count}");
                Assert.That(s.Hash(), Is.EqualTo(h));
            }

            No(-1, 1, Reject.BadArgument);
            No(5, 1, Reject.BadArgument);
            No(0, 0, Reject.BadArgument);
            No(0, FarmConfig.MaxStack + 1, Reject.BadArgument);
            int melon = s.Rules.Crop(4).SeedPrice, radish = s.Rules.Crop(0).SeedPrice;
            No(4, (int)(s.Money / melon) + 1, Reject.NoMoney);
            Lab.Must(s.Buy(4, 1));
            Assert.That(s.Money, Is.EqualTo(s.Rules.StartMoney - melon));
            Assert.That(s.Money % radish, Is.Zero, "残りでちょうどハツカダイコンが買える既定値");
            Lab.Must(s.Buy(0, (int)(s.Money / radish)));
            Assert.That(s.Money, Is.Zero);
            No(0, 1, Reject.NoMoney);

            var rich = Lab.New(1, new FarmConfig { StartMoney = 100_000, GoalMoney = 200_000 });
            Lab.Must(rich.Buy(0, FarmConfig.MaxStack));
            Assert.That(rich.Buy(0, 1).Reason, Is.EqualTo(Reject.StackFull));
        }

        [Test]
        public void Shop_OpensFromTheCounter()
        {
            var s = Lab.New();
            var o = Lab.OpenShop(s);
            Assert.That(o.Kind, Is.EqualTo(EventKind.OpenShop));
            Assert.That(s.Events, Has.Some.Matches<FarmEvent>(e => e.Kind == EventKind.OpenShop));
        }

        [Test]
        public void SelectAndCycle_ValidateArguments()
        {
            var s = Lab.New();
            Assert.That(s.Check(new FarmCommand(CommandKind.SelectTool, 3)).Reason, Is.EqualTo(Reject.BadArgument));
            Assert.That(s.Check(new FarmCommand(CommandKind.CycleSeed, 2)).Reason, Is.EqualTo(Reject.BadArgument));
            s.Step(Farmer.NoDir, new[] { FarmCommand.Cycle(-1) });
            Assert.That(s.SeedChoice, Is.EqualTo(4));
            s.Step(Farmer.NoDir, new[] { FarmCommand.Cycle(1) });
            Assert.That(s.SeedChoice, Is.Zero);
        }
    }

    public sealed class EndTests
    {
        [Test]
        public void AfterTheLastNight_EverythingIsRejected_AndTheResultIsDecided()
        {
            var s = Lab.New(1, Lab.Dry());
            for (int d = 1; d <= s.Rules.Days; d++)
            {
                Assert.That(s.Finished, Is.False);
                Assert.That(s.Day, Is.EqualTo(d));
                Lab.Must(Lab.Sleep(s));
            }

            Assert.That(s.Finished, Is.True);
            Assert.That(s.Day, Is.EqualTo(s.Rules.Days));
            Assert.That(s.Succeeded, Is.False);
            var h = s.Hash();
            s.Step((int)Dir.Up, new[] { FarmCommand.Use, FarmCommand.Select(Tool.Can) });
            Assert.That(s.Buy(0, 1).Reason, Is.EqualTo(Reject.Finished));
            Assert.That(DayScheduler.EndDay(s, s.Day).Reason, Is.EqualTo(Reject.Finished));
            Assert.That(s.Check(FarmCommand.Use).Reason, Is.EqualTo(Reject.Finished));
            Assert.That(s.Hash(), Is.EqualTo(h));
        }

        [Test]
        public void LastNight_SettlesBeforeTheResult()
        {
            var c = new FarmConfig { Days = 4, RainPercent = 0, GoalMoney = 201 };
            foreach (var crop in c.Crops)
            {
                crop.GrowDays = Math.Min(crop.GrowDays, 3);
                crop.RegrowDays = Math.Min(crop.RegrowDays, 3);
            }

            c.Crops[0].GrowDays = 3;

            var s = Lab.New(1, c);
            Lab.Sow(s, 8, 2, 0);
            for (int n = 0; n < 3; n++)
            {
                Lab.Must(Lab.Sleep(s));
                if (n < 2) { Lab.Must(Lab.Do(s, 8, 2, Tool.Can)); }
            }

            Lab.Must(Lab.Do(s, 8, 2, Tool.Hoe));
            Lab.Must(Lab.Ship(s));
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.Finished, Is.True);
            Assert.That(s.Money, Is.EqualTo(200 - s.Rules.Crop(0).SeedPrice + s.Rules.Crop(0).SellPrice));
            Assert.That(s.Succeeded, Is.True);
            Assert.That(s.SalesOn(4), Is.EqualTo(s.Rules.Crop(0).SellPrice));
        }
    }
}
