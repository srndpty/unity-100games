using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：水やり・成熟・夜の二重適用。</summary>
    public sealed class GrowthTests
    {
        private const int X = 8;
        private const int Y = 2;

        [Test]
        public void WateringUnseededSoil_NeverYieldsProduce()
        {
            // 雨の日も含めて毎日水をやる（既定の設定、シードを変えて雨の並びを変える）
            for (int seed = 1; seed <= 5; seed++)
            {
                var s = Lab.New(seed);
                Lab.Must(Lab.Do(s, X, Y, Tool.Hoe));
                while (!s.Finished)
                {
                    var p = s.PlotAt(X, Y);
                    if (!p.Watered) { Lab.Must(Lab.Do(s, X, Y, Tool.Can)); }
                    Assert.That(s.PlotAt(X, Y).HasCrop, Is.False);
                    foreach (var tool in new[] { Tool.Hoe, Tool.Can, Tool.Seeds })
                    {
                        var o = Lab.Do(s, X, Y, tool);
                        Assert.That(o.Accepted, Is.False, $"day {s.Day} {tool}");
                        Assert.That(o.Kind, Is.Not.EqualTo(EventKind.Harvested));
                    }

                    for (int c = 0; c < FarmConfig.CropCount; c++) { Assert.That(s.ProduceCount(c), Is.Zero); }
                    Lab.Must(Lab.Sleep(s));
                }

                Assert.That(s.TotalSales, Is.Zero);
                Assert.That(s.Money, Is.EqualTo(s.Rules.StartMoney));
            }
        }

        [Test]
        public void WateringUntilledGround_IsRejected_LikeAnIdleTick()
        {
            var s = Lab.New();
            Lab.FacePlot(s, X, Y);
            Lab.Select(s, Tool.Can);
            var idle = s.Clone();
            idle.Step(Farmer.NoDir);
            var o = Lab.Use(s);
            Assert.That(o.Reason, Is.EqualTo(Reject.NotTilled));
            Assert.That(s.PlotAt(X, Y).Watered, Is.False);
            Assert.That(s.Hash(), Is.EqualTo(idle.Hash()), "拒否した Tick は何もしない Tick と同じ");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void HarvestBeforeMature_IsRejected_ThenAcceptedOnTheMatureMorning(int crop)
        {
            var s = Lab.New(3, Lab.Dry());
            var rule = s.Rules.Crop(crop);
            Lab.Must(s.Buy(crop, 1));
            Lab.Sow(s, X, Y, crop);
            for (int night = 1; night < rule.GrowDays; night++)
            {
                Lab.Must(Lab.Sleep(s));
                Lab.Must(Lab.Do(s, X, Y, Tool.Can));
                foreach (var tool in new[] { Tool.Hoe, Tool.Seeds })
                {
                    Lab.FacePlot(s, X, Y);
                    Lab.Select(s, tool);
                    var h = s.Hash();
                    var check = s.Check(FarmCommand.Use);
                    Assert.That(check.Reason, Is.EqualTo(Reject.NotMature), $"{rule.Name} night {night}");
                    Assert.That(s.Hash(), Is.EqualTo(h), "Check は状態を変えない");
                    Lab.Use(s);
                    Assert.That(s.ProduceCount(crop), Is.Zero);
                    Assert.That(s.PlotAt(X, Y).Growth, Is.EqualTo(night));
                }
            }

            Lab.Must(Lab.Sleep(s));
            Assert.That(s.PlotAt(X, Y).IsMature(s.Rules), Is.True);
            var o = Lab.Do(s, X, Y, Tool.Hoe);
            Assert.That(o.Kind, Is.EqualTo(EventKind.Harvested));
            Assert.That(s.ProduceCount(crop), Is.EqualTo(1));
            Assert.That(s.PlotAt(X, Y).HasCrop, Is.EqualTo(rule.Regrows));
        }

        [Test]
        public void UnwateredNights_DoNotCount()
        {
            var c = Lab.Dry();
            c.Crops[0].GrowDays = 3;
            var s = Lab.New(3, c);
            Lab.Sow(s, X, Y, 0);
            Lab.Must(Lab.Sleep(s)); // 1 夜目（水あり）
            Lab.Must(Lab.Sleep(s)); // 2 夜目（水なし）
            Assert.That(s.PlotAt(X, Y).Growth, Is.EqualTo(1));
            Lab.Must(Lab.Do(s, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(s));
            Lab.Must(Lab.Do(s, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.PlotAt(X, Y).IsMature(s.Rules), Is.True, "水が入った夜が 3 回で実る");
        }

        [Test]
        public void Regrow_CountsWateredNightsAfterHarvest()
        {
            var config = new FarmConfig { RainPercent = 0, Days = 10 };
            config.Crops[3].RegrowDays = 2;
            var s = Lab.New(3, config);
            const int tomato = 3;
            var rule = s.Rules.Crop(tomato);
            Lab.Sow(s, X, Y, tomato);
            for (int n = 0; n < rule.GrowDays; n++)
            {
                Lab.Must(Lab.Sleep(s));
                if (n < rule.GrowDays - 1) { Lab.Must(Lab.Do(s, X, Y, Tool.Can)); }
            }

            Assert.That(Lab.Do(s, X, Y, Tool.Can).Kind, Is.EqualTo(EventKind.Harvested), "実ったら道具に依らず収穫");
            Assert.That(s.PlotAt(X, Y).Regrow, Is.EqualTo(rule.RegrowDays));
            Lab.Must(Lab.Do(s, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(s));
            Assert.That(Lab.Do(s, X, Y, Tool.Hoe).Reason, Is.EqualTo(Reject.NotMature));
            Lab.Must(Lab.Do(s, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(s));
            Assert.That(Lab.Do(s, X, Y, Tool.Hoe).Kind, Is.EqualTo(EventKind.Harvested));
            Assert.That(s.ProduceCount(tomato), Is.EqualTo(2));
        }

        [Test]
        public void EndDay_Twice_AppliesGrowthOnce()
        {
            var s = Lab.New(3, Lab.Dry());
            Lab.Sow(s, X, Y, 0);
            int day = s.Day;
            Lab.Must(DayScheduler.EndDay(s, day));
            var after = s.Hash();
            var again = DayScheduler.EndDay(s, day);
            Assert.That(again.Reason, Is.EqualTo(Reject.WrongDay));
            Assert.That(s.Hash(), Is.EqualTo(after));
            Assert.That(s.PlotAt(X, Y).Growth, Is.EqualTo(1));
            Assert.That(s.Day, Is.EqualTo(day + 1));
        }

        [Test]
        public void TwoSleepCommandsInOneTick_RunOneNight()
        {
            var s = Lab.New(3, Lab.Dry());
            Lab.Sow(s, X, Y, 0);
            Lab.GoFace(s, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            s.Step(Farmer.NoDir, new[] { FarmCommand.Use, FarmCommand.Use });
            Assert.That(s.Day, Is.EqualTo(2));
            Assert.That(s.PlotAt(X, Y).Growth, Is.EqualTo(1));
            int slept = 0;
            foreach (var e in s.Events)
            {
                if (e.Kind == EventKind.Slept) { slept++; }
            }

            Assert.That(slept, Is.EqualTo(1), "朝は寝床の前に立って下を向くので、2 つ目の使うは寝床に届かない");
        }

        [Test]
        public void SaveLoadAndSleepAgain_GrowsOncePerNight()
        {
            var s = Lab.New(3, Lab.Dry());
            Lab.Sow(s, X, Y, 4);
            Lab.Must(Lab.Sleep(s));
            var morning = FarmSaveCodec.Encode(s);
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, morning, out var a, out var e1), Is.True, e1?.ToString());
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, morning, out var b, out var e2), Is.True, e2?.ToString());
            Lab.Must(Lab.Do(a!, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(a!));
            Lab.Must(Lab.Do(b!, X, Y, Tool.Can));
            Lab.Must(Lab.Sleep(b!));
            Assert.That(a!.PlotAt(X, Y).Growth, Is.EqualTo(2));
            Assert.That(b!.PlotAt(X, Y).Growth, Is.EqualTo(2));
            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));

            // 読み込んだ状態は元を共有しない
            Assert.That(s.PlotAt(X, Y).Growth, Is.EqualTo(1));
        }

        [Test]
        public void ShippingSettles_OncePerNight()
        {
            var config = Lab.Dry();
            config.Crops[0].GrowDays = 3;
            var s = Lab.New(3, config);
            Lab.Sow(s, X, Y, 0);
            for (int n = 0; n < 3; n++)
            {
                Lab.Must(Lab.Sleep(s));
                if (n < 2) { Lab.Must(Lab.Do(s, X, Y, Tool.Can)); }
            }

            Lab.Must(Lab.Do(s, X, Y, Tool.Hoe));
            Lab.Must(Lab.Ship(s));
            Assert.That(s.BinCount(0), Is.EqualTo(1));
            long before = s.Money;
            int day = s.Day;
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.Money - before, Is.EqualTo(s.Rules.Crop(0).SellPrice));
            Assert.That(s.SalesOn(day), Is.EqualTo(s.Rules.Crop(0).SellPrice));
            Assert.That(s.BinCount(0), Is.Zero);
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.SalesOn(day + 1), Is.Zero);
            Assert.That(s.Money - before, Is.EqualTo(s.Rules.Crop(0).SellPrice));
        }

        [Test]
        public void Rain_WatersEveryTilledCell_AndOnlyTilled()
        {
            var c = new FarmConfig { RainPercent = 100 };
            var s = Lab.New(5, c);
            Assert.That(s.IsRainToday, Is.False, "1 日目は晴れ");
            Lab.Must(Lab.Do(s, X, Y, Tool.Hoe));
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.IsRainToday, Is.True);
            Assert.That(s.PlotAt(X, Y).Watered, Is.True);
            Assert.That(s.PlotAt(X + 1, Y).Watered, Is.False);
            bool rained = false;
            foreach (var e in s.Events)
            {
                if (e.Kind == EventKind.Rain) { rained = true; }
            }

            Assert.That(rained, Is.True);
        }
    }
}
