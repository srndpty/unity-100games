using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値と操縦役の閾値を決めるための測定（061 の型）。自動では流さない（<c>dotnet test --filter EcologyProbe</c>）。
    /// シードは用途で分ける：調整 1〜40（既定値と閾値はこれで決めた）、ビルド前の固定の回帰 1〜8（<see cref="Playability.Seeds"/>）、
    /// 独立の評価 1001〜1100（調整に使わない。これを見て調整し直したら、最終の評価には別のシードの組を使う）。
    /// 介入なしは Core を直接進めた試合と Flow を通した試合の両方を回し、統計の系列が一致することも数える。
    /// </summary>
    [Explicit]
    public sealed class EcologyProbe
    {
        [Test]
        public void Tuning() => TestContext.WriteLine(Report(new EcoConfig(), null, 1, 40));

        [Test]
        public void Holdout() => TestContext.WriteLine(Report(new EcoConfig(), null, 1001, 100));

        /// <summary>開始前の設定を変えた代表の組（独立の評価のシードの一部）。全ての組で勝てることは求めない（設定で難しさが変わる）。</summary>
        [Test]
        public void Settings()
        {
            var config = new EcoConfig();
            var sb = new StringBuilder();
            foreach (var (h, c, regrow) in new[] { (30, 6, 1), (120, 6, 1), (60, 3, 1), (60, 12, 1), (60, 6, 0), (60, 6, 2) })
            {
                sb.AppendLine($"== 草食 {h}・肉食 {c}・再生 {Texts.RegrowName(regrow)}");
                sb.Append(Report(config, seed => new EcoSetup(h, c, regrow, seed), 1001, 20, summaryOnly: true));
            }

            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        public void DailySeries()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 1));
            var sb = new StringBuilder();
            while (!eco.IsFinished)
            {
                eco.Step();
                if (eco.Tick % config.DayTicks == 0)
                {
                    var s = eco.Log.Last;
                    sb.AppendLine($"day {eco.Tick / config.DayTicks,3}: herb {s.Herbivores,4} carn {s.Carnivores,3} grass {s.GrassTotal,6} cells {s.GrassCells,4}");
                }
            }

            sb.AppendLine($"outcome {eco.Outcome} at {eco.FinishedAt}");
            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        public void Sweep()
        {
            var sb = new StringBuilder();
            foreach (var metab in new[] { 3, 4, 5 })
            {
                foreach (var hunt in new[] { 150, 200, 300 })
                {
                    var config = new EcoConfig { HuntPermille = hunt };
                    config.Carnivore.Metabolism = metab;
                    sb.AppendLine($"== 肉食の代謝 {metab}・狩りの成功 {hunt}‰");
                    sb.Append(Report(config, null, 1, 16, summaryOnly: true));
                }
            }

            TestContext.WriteLine(sb.ToString());
        }

        /// <summary>シード <paramref name="from"/> から <paramref name="count"/> 個を、介入なし（Core 直接と Flow）と操縦役で回した統計。</summary>
        internal static string Report(EcoConfig config, Func<int, EcoSetup>? setupOf, int from, int count, bool summaryOnly = false)
        {
            setupOf ??= seed => EcoSetup.Default(config, seed);
            var sb = new StringBuilder();
            var passiveWon = 0;
            var flowWon = 0;
            var seriesMismatch = 0;
            var rangerWon = 0;
            var rangerClean = 0;
            var swings = 0;
            var waves = 0;
            var lags = new List<int>();
            var extinctDays = new List<int>();
            var firstExtinct = new int[3];
            for (var seed = from; seed < from + count; seed++)
            {
                var setup = setupOf(seed);
                var eco = Ecosystem.Create(config, setup);
                while (!eco.IsFinished) { eco.Step(); }
                if (eco.Outcome == Outcome.Won) { passiveWon++; }
                else
                {
                    extinctDays.Add(eco.Day);
                    for (var sp = 0; sp < 3; sp++)
                    {
                        if (eco.ExtinctAt((Species)sp) == eco.FinishedAt) { firstExtinct[sp]++; }
                    }
                }

                if (Playability.Swings(eco, Species.Herbivore) && Playability.Swings(eco, Species.Carnivore)) { swings++; }
                var herbPeaks = Playability.PeakDays(eco, Species.Herbivore).Count;
                var carnPeaks = Playability.PeakDays(eco, Species.Carnivore).Count;
                if (herbPeaks >= 2 || carnPeaks >= 2) { waves++; }
                if (Playability.PredatorLag(eco) is { } lag) { lags.Add(lag); }

                var passive = new EcoFlow(config, 0);
                passive.StartNew(setup);
                Playability.RunToEnd(passive, new Ranger { Passive = true });
                if (passive.Eco!.Outcome == Outcome.Won) { flowWon++; }
                if (passive.Eco.SeriesHash() != eco.SeriesHash()) { seriesMismatch++; }

                var flow = new EcoFlow(config, 0);
                flow.StartNew(setup);
                var ranger = new Ranger();
                Playability.RunToEnd(flow, ranger);
                if (flow.Eco!.Outcome == Outcome.Won) { rangerWon++; }
                if (ranger.Clean) { rangerClean++; }
                if (!summaryOnly)
                {
                    sb.AppendLine($"seed {seed,4}: 介入なし {eco.Outcome} {eco.Day,2} 日 極大 草食 {herbPeaks}・肉食 {carnPeaks} 遅れ {Playability.PredatorLag(eco)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} ／ 操縦役 {flow.Eco.Outcome} 介入 {ranger.Accepted} {(ranger.Clean ? "" : string.Join(" / ", ranger.Failures))}");
                }
            }

            extinctDays.Sort();
            lags.Sort();
            sb.AppendLine($"シード {from}〜{from + count - 1}（{count}）：介入なしの勝ち {passiveWon}（Flow を通して {flowWon}、系列の不一致 {seriesMismatch}）・操縦役の勝ち {rangerWon}（介入が全て当たった {rangerClean}）");
            sb.AppendLine($"  波（両種が増えて半分以下に減る）{swings}・極大が 2 回以上 {waves}・肉食の極大の遅れ {Describe(lags)} 日（{lags.Count} シード、0 日より後 {lags.Count(l => l > 0)}）");
            sb.AppendLine($"  介入なしの決着の日 {Describe(extinctDays)}（{extinctDays.Count} シード）・最初に絶えた 草 {firstExtinct[0]}・草食 {firstExtinct[1]}・肉食 {firstExtinct[2]}");
            return sb.ToString();
        }

        private static string Describe(List<int> sorted) =>
            sorted.Count == 0 ? "-" : $"最小 {sorted[0]}・中央 {sorted[sorted.Count / 2]}・最大 {sorted[sorted.Count - 1]}";
    }
}
