using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>乱数の操作列で 7 日を遊ぶ。素朴な参照実装・セーブの往復・再現性の照合に使う。</summary>
    internal static class Script
    {
        /// <summary>素朴なマスの記録（受け付けた操作と夜だけから数える）。</summary>
        public sealed class Cell
        {
            public bool Tilled;
            public bool Watered;
            public int Crop = -1;
            public int WateredNights;
            public int NightsSinceHarvest;
            public bool Harvested;
        }

        public static void Play(FarmState s, int scriptSeed, Action<FarmState>? onMorning = null, Dictionary<(int, int), Cell>? model = null, int stopAtDay = 0)
        {
            var r = new RandomSeries(scriptSeed);
            var cells = new List<(int x, int y)>(Lab.FieldCells());
            while (!s.Finished)
            {
                if (s.Day == stopAtDay) { return; }
                onMorning?.Invoke(s);
                int actions = r.Range(4, 13);
                for (int i = 0; i < actions; i++)
                {
                    var (x, y) = cells[r.Next(cells.Count)];
                    int kind = r.Next(7);
                    Outcome o;
                    switch (kind)
                    {
                        case 0:
                            o = Lab.Do(s, x, y, Tool.Hoe);
                            break;
                        case 1:
                        case 2:
                            int crop = r.Next(FarmConfig.CropCount);
                            if (s.SeedCount(crop) == 0) { s.Buy(crop, r.Range(1, 4)); }
                            o = Lab.Plant(s, x, y, crop);
                            break;
                        case 3:
                        case 4:
                            o = Lab.Do(s, x, y, Tool.Can);
                            break;
                        case 5:
                            o = Lab.Do(s, x, y, Tool.Seeds);
                            break;
                        default:
                            o = Lab.Ship(s);
                            break;
                    }

                    if (model != null && o.Accepted) { Record(model, s, x, y, o.Kind); }
                }

                Lab.Must(Lab.Sleep(s));
                if (model != null) { Night(model, s); }
            }
        }

        private static void Record(Dictionary<(int, int), Cell> model, FarmState s, int x, int y, EventKind kind)
        {
            if (!model.TryGetValue((x, y), out var c)) { model[(x, y)] = c = new Cell(); }
            switch (kind)
            {
                case EventKind.Tilled: c.Tilled = true; break;
                case EventKind.Watered: c.Watered = true; break;
                case EventKind.Planted:
                    c.Crop = s.PlotAt(x, y).Crop;
                    c.WateredNights = 0;
                    c.NightsSinceHarvest = 0;
                    c.Harvested = false;
                    break;
                case EventKind.Harvested:
                    if (s.Rules.Crop(c.Crop).Regrows)
                    {
                        c.Harvested = true;
                        c.NightsSinceHarvest = 0;
                    }
                    else
                    {
                        c.Crop = -1;
                    }

                    break;
            }
        }

        private static void Night(Dictionary<(int, int), Cell> model, FarmState s)
        {
            foreach (var c in model.Values)
            {
                if (c.Crop >= 0 && c.Watered)
                {
                    if (!c.Harvested) { c.WateredNights++; }
                    else { c.NightsSinceHarvest++; }
                }

                c.Watered = false;
            }

            bool rain = false;
            foreach (var e in s.Events)
            {
                if (e.Kind == EventKind.Rain) { rain = true; }
            }

            if (!rain) { return; }
            foreach (var c in model.Values)
            {
                if (c.Tilled) { c.Watered = true; }
            }
        }

        /// <summary>素朴な記録から期待する育った日数と再収穫の残り。</summary>
        public static (int growth, int regrow) Expect(Cell c, FarmRules rules)
        {
            if (c.Crop < 0) { return (0, 0); }
            var rule = rules.Crop(c.Crop);
            int growth = Math.Min(rule.GrowDays, c.WateredNights);
            if (!c.Harvested) { return (growth, 0); }

            // 最後の収穫から水が入った夜の数だけ減り、0 で止まる
            return (rule.GrowDays, Math.Max(0, rule.RegrowDays - c.NightsSinceHarvest));
        }
    }

    public sealed class ScriptTests
    {
        [Test]
        public void Scheduler_MatchesNaiveCounting_OnEveryMorning()
        {
            for (int seed = 1; seed <= 20; seed++)
            {
                var s = Lab.New(seed);
                var model = new Dictionary<(int, int), Script.Cell>();
                int mornings = 0;
                Script.Play(s, seed * 7919, st =>
                {
                    mornings++;
                    foreach (var (x, y) in Lab.FieldCells())
                    {
                        var p = st.PlotAt(x, y);
                        if (!model.TryGetValue((x, y), out var c))
                        {
                            Assert.That(p.Tilled, Is.False);
                            continue;
                        }

                        var (g, rg) = Script.Expect(c, st.Rules);
                        Assert.That(p.Tilled, Is.EqualTo(c.Tilled), $"seed {seed} day {st.Day} ({x}, {y})");
                        Assert.That(p.Watered, Is.EqualTo(c.Watered), $"seed {seed} day {st.Day} ({x}, {y})");
                        Assert.That(p.Crop, Is.EqualTo(c.Crop), $"seed {seed} day {st.Day} ({x}, {y})");
                        Assert.That(p.Growth, Is.EqualTo(g), $"seed {seed} day {st.Day} ({x}, {y})");
                        Assert.That(p.Regrow, Is.EqualTo(rg), $"seed {seed} day {st.Day} ({x}, {y})");
                    }
                }, model);
                Assert.That(mornings, Is.EqualTo(s.Rules.Days));
            }
        }

        [Test]
        public void SameSeedAndScript_GiveTheSameFinalHash_AndClonesDoNotShare()
        {
            var a = Lab.New(11);
            var b = Lab.New(11);
            FarmState? copy = null;
            uint copyHash = 0;
            Script.Play(a, 99, s =>
            {
                if (s.Day == 3)
                {
                    copy = s.Clone();
                    copyHash = copy.Hash();
                }
            });
            Script.Play(b, 99);
            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            Assert.That(copy!.Hash(), Is.EqualTo(copyHash), "複製は元の進行に影響されない");
            Assert.That(copy.Day, Is.EqualTo(3));
        }

        /// <summary>整数だけで書くので .NET と Mono で同じ値になる。規則・地図・操作列を変えたら更新する。</summary>
        [Test]
        public void FinalHash_IsPinned()
        {
            var s = Lab.New(2026);
            Script.Play(s, 1130);
            Assert.That(s.Finished, Is.True);
            Assert.That(s.Hash(), Is.EqualTo(0x8F26F568u), $"0x{s.Hash():X8} 所持金 {s.Money}");
        }

        [Test]
        public void Ledger_AddsUpToTheMoney()
        {
            for (int seed = 1; seed <= 10; seed++)
            {
                var s = Lab.New(seed);
                Script.Play(s, seed);
                Assert.That(s.Money, Is.EqualTo(s.Rules.StartMoney + s.TotalSales - s.TotalSeedCost), $"seed {seed}");
            }
        }
    }
}
