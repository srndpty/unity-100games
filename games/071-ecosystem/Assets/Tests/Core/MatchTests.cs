using System;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証・勝敗・再現性。</summary>
    public sealed class MatchTests
    {
        private static readonly int[] _twoRates = { 1, 2 };
        private static readonly int[] _oneUse = { 1 };
        private static readonly string[] _splitMap = { "....", "....", "####", "...." };
        private static readonly string[] _raggedMap = { "....", "...", "....", "...." };
        private static readonly string[] _unknownMap = { "....", "..x.", "....", "...." };

        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new EcoConfig().Validate(), Is.Empty);
        }

        [Test]
        public void ConfigErrorsAreReported()
        {
            HasError(Errors(c => c.DayTicks = 0), nameof(EcoConfig.DayTicks));
            HasError(Errors(c => c.GrassMax = 0), nameof(EcoConfig.GrassMax));
            HasError(Errors(c => c.RegrowRates = _twoRates), nameof(EcoConfig.RegrowRates));
            HasError(Errors(c => c.InitialGrassMax = c.InitialGrassMin - 1), nameof(EcoConfig.InitialGrassMax));
            HasError(Errors(c => c.Herbivore.Metabolism = 0), "草食の Metabolism");
            HasError(Errors(c => c.Carnivore.Lifespan = c.Carnivore.LifespanJitter), "肉食の Lifespan");
            HasError(Errors(c => c.InterventionUses = _oneUse), nameof(EcoConfig.InterventionUses));
            HasError(Errors(c => c.HuntPermille = 1001), nameof(EcoConfig.HuntPermille));
            HasError(Errors(c => c.MapRows = _splitMap), "つながって");
            HasError(Errors(c => c.MapRows = _raggedMap), "幅");
            HasError(Errors(c => c.MapRows = _unknownMap), "不明");
            HasError(Errors(c => c.DefaultCarnivores = c.MaxInitialCarnivores + 1), nameof(EcoConfig.DefaultCarnivores));
        }

        [Test]
        public void TotalTicksAreCheckedWithLong()
        {
            // int で掛けると折り返して範囲に入る値（043）
            var errors = Errors(c =>
            {
                c.DayTicks = 10_000;
                c.Days = 1000;
            });
            HasError(errors, "総 Tick");
        }

        [Test]
        public void CreateRejectsInvalidConfigAndSetup()
        {
            var bad = new EcoConfig { GrassMax = -1 };
            Assert.Throws<ArgumentException>(() => Ecosystem.Create(bad, EcoSetup.Default(new EcoConfig(), 1)));
            var config = new EcoConfig();
            Assert.Throws<ArgumentException>(() => Ecosystem.Create(config, new EcoSetup(0, 5, 1, 1)), "製品の開始は 1 頭以上");
            Assert.Throws<ArgumentException>(() => Ecosystem.Create(config, new EcoSetup(5, config.MaxInitialCarnivores + 1, 1, 1)));
            Assert.Throws<ArgumentException>(() => Ecosystem.Create(config, new EcoSetup(5, 5, 3, 1)));
            Assert.DoesNotThrow(() => Ecosystem.Create(config, new EcoSetup(0, 0, 0, 1, sandbox: true)));
        }

        [Test]
        public void ConfigCopyIsDeep()
        {
            var eco = Lab.Default();
            var copy = eco.Config;
            copy.Herbivore.Metabolism = 99;
            copy.RegrowRates[0] = 50;
            Assert.That(eco.Config.Herbivore.Metabolism, Is.Not.EqualTo(99));
            Assert.That(eco.Config.RegrowRates[0], Is.Not.EqualTo(50));
        }

        [Test]
        public void InitialPopulationMatchesSetup()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, new EcoSetup(37, 9, 2, 13));
            Assert.That(eco.HerbivoreCount, Is.EqualTo(37));
            Assert.That(eco.CarnivoreCount, Is.EqualTo(9));
            Assert.That(eco.Log.Samples.Count, Is.EqualTo(1));
            Assert.That(eco.Log.Last.Tick, Is.Zero);
            Assert.That(Lab.Violation(eco, 37, 9), Is.Null);
        }

        [Test]
        public void ExtinctionLosesAndRecordsTheTick()
        {
            var config = new EcoConfig();
            config.Carnivore.Metabolism = config.Carnivore.EnergyMax;
            var eco = Ecosystem.Create(config, new EcoSetup(20, 3, 1, 2));
            Assert.That(eco.Step(), Is.True);
            Assert.That(eco.Outcome, Is.EqualTo(Outcome.Lost));
            Assert.That(eco.FinishedAt, Is.EqualTo(1));
            Assert.That(eco.ExtinctAt(Species.Carnivore), Is.EqualTo(1));
            Assert.That(eco.ExtinctAt(Species.Herbivore), Is.EqualTo(-1));

            var hash = eco.StateHash();
            Assert.That(eco.Step(), Is.False, "終わった試合は進まない");
            Assert.That(eco.Enqueue(Intervention.Plant(new Area(0, 0, 1, 1))), Is.EqualTo(Refusal.Finished));
            Assert.That(eco.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void SurvivingUntilTheEndWins()
        {
            var config = new EcoConfig { Days = 2, DayTicks = 5 };
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 3));
            eco.Enqueue(Intervention.Plant(new Area(0, 0, 2, 2)));
            Lab.Run(eco, 9);
            Assert.That(eco.Outcome, Is.EqualTo(Outcome.Running));
            Assert.That(eco.Day, Is.EqualTo(2));
            eco.Step();
            Assert.That(eco.Outcome, Is.EqualTo(Outcome.Won));
            Assert.That(eco.FinishedAt, Is.EqualTo(10));
            Assert.That(eco.Log.Samples.Count, Is.EqualTo(11));
        }

        [Test]
        public void FinishingClearsPending()
        {
            var config = new EcoConfig { Days = 1, DayTicks = 1 };
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 3));
            eco.Step();
            Assert.That(eco.IsFinished, Is.True);
            Assert.That(eco.Pending, Is.Empty);
        }

        [Test]
        public void SameSeedReproducesTheSeries()
        {
            static Ecosystem Play(int seed)
            {
                var config = new EcoConfig();
                var eco = Ecosystem.Create(config, new EcoSetup(50, 8, 1, seed, sandbox: true));
                for (var i = 0; i < 500; i++)
                {
                    if (i == 100) { eco.Enqueue(Intervention.Burn(new Area(10, 10, 16, 16))); }
                    if (i == 150) { eco.Enqueue(Intervention.Release(Animal.Carnivore, new Vec2i(5, 5))); }
                    if (i == 200) { eco.Enqueue(Intervention.Cull(new Area(0, 0, 6, 6), Animal.Herbivore)); }
                    eco.Step();
                }

                return eco;
            }

            var a = Play(42);
            var b = Play(42);
            Assert.That(b.SeriesHash(), Is.EqualTo(a.SeriesHash()));
            Assert.That(b.StateHash(), Is.EqualTo(a.StateHash()));
            for (var i = 0; i < a.Log.Samples.Count; i++)
            {
                Assert.That((b.Log.Samples[i].Herbivores, b.Log.Samples[i].Carnivores, b.Log.Samples[i].GrassTotal), Is.EqualTo((a.Log.Samples[i].Herbivores, a.Log.Samples[i].Carnivores, a.Log.Samples[i].GrassTotal)));
            }

            Assert.That(Play(43).SeriesHash(), Is.Not.EqualTo(a.SeriesHash()), "別のシードでは系列が変わる");
        }

        /// <summary>整数だけの規則なので、Mono と .NET で同じ固定値になる（013）。規則を変えたらこの値を更新する。</summary>
        [Test]
        public void FixedSeriesHashOnBothRuntimes()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, new EcoSetup(60, 10, 1, 2026, sandbox: true));
            Lab.Run(eco, 400);
            Assert.That((eco.SeriesHash(), eco.StateHash()), Is.EqualTo((3134040882u, 541114916u)));
        }

        [Test]
        public void CloneContinuesIdentically()
        {
            var eco = Lab.Default(8);
            Lab.Run(eco, 50);
            eco.Enqueue(Intervention.Plant(new Area(0, 0, 3, 3)));
            var copy = eco.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(eco.StateHash()));
            Lab.Run(eco, 100);
            Lab.Run(copy, 100);
            Assert.That(copy.StateHash(), Is.EqualTo(eco.StateHash()));
            Assert.That(copy.SeriesHash(), Is.EqualTo(eco.SeriesHash()));
        }

        [Test]
        public void HashSeesSandboxAndPending()
        {
            var config = new EcoConfig();
            var a = Ecosystem.Create(config, new EcoSetup(10, 2, 1, 1));
            var b = Ecosystem.Create(config, new EcoSetup(10, 2, 1, 1, sandbox: true));
            Assert.That(b.StateHash(), Is.Not.EqualTo(a.StateHash()));
            var c = Ecosystem.Create(config, new EcoSetup(10, 2, 1, 1));
            c.Enqueue(Intervention.Plant(new Area(0, 0, 1, 1)));
            Assert.That(c.StateHash(), Is.Not.EqualTo(a.StateHash()));
        }

        /// <summary>かなを含む部分文字列は序数で比べる（032：.NET の Does.Contain はカルチャ依存）。</summary>
        private static void HasError(System.Collections.Generic.IReadOnlyList<string> errors, string text)
        {
            foreach (var e in errors)
            {
                if (e.Contains(text, StringComparison.Ordinal)) { return; }
            }

            Assert.Fail($"「{text}」を含む誤りがない：{string.Join(" / ", errors)}");
        }

        private static System.Collections.Generic.IReadOnlyList<string> Errors(Action<EcoConfig> change)
        {
            var c = new EcoConfig();
            change(c);
            return c.Validate();
        }
    }
}
