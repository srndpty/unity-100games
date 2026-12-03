using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定設定の統計の回帰（レビュー P2-3）。確率的なシミュレーションなので全シードに周期を求めず、独立の評価のシードの一部（調整に使っていない
    /// 1001〜1024）で集団の傾向を確かめる：大きな増減が大半で起きる、極大が 2 回以上のシードがある、肉食の極大が草食の極大より遅れる、
    /// 介入なしは大半が絶滅で決着し決着の日がばらつく、操縦役の介入で共存が大きく増える。
    /// 閾値は 100 シードの測定（README）より緩くしてある。
    /// </summary>
    public sealed class EcologyStatsTests
    {
        private const int From = 1001;
        private const int Count = 24;

        [Test]
        public void DefaultSettingsShowLaggedWavesAndExtinctionsThatInterventionsPrevent()
        {
            var config = new EcoConfig();
            var swings = 0;
            var waves = 0;
            var lagged = 0;
            var lags = 0;
            var passiveWon = 0;
            var rangerWon = 0;
            var days = new List<int>();
            for (var seed = From; seed < From + Count; seed++)
            {
                var eco = Ecosystem.Create(config, EcoSetup.Default(config, seed));
                while (!eco.IsFinished) { eco.Step(); }
                if (Playability.Swings(eco, Species.Herbivore) && Playability.Swings(eco, Species.Carnivore)) { swings++; }
                if (Playability.PeakDays(eco, Species.Herbivore).Count >= 2 || Playability.PeakDays(eco, Species.Carnivore).Count >= 2) { waves++; }
                if (Playability.PredatorLag(eco) is { } lag)
                {
                    lags++;
                    if (lag > 0) { lagged++; }
                }

                if (eco.Outcome == Outcome.Won) { passiveWon++; }
                else { days.Add(eco.Day); }

                var flow = Drive.Start(seed, config);
                var ranger = new Ranger();
                Drive.ToEnd(flow, ranger);
                Assert.That(ranger.Clean, Is.True, $"シード {seed}：{string.Join(" / ", ranger.Failures)}");
                if (flow.Eco!.Outcome == Outcome.Won) { rangerWon++; }
            }

            days.Sort();
            var summary = $"波 {swings}・極大 2 回以上 {waves}・遅れ {lagged}/{lags}・介入なしの勝ち {passiveWon}・操縦役の勝ち {rangerWon}・決着の日 {string.Join(",", days)}";
            Assert.That(swings, Is.GreaterThanOrEqualTo(Count * 3 / 4), summary);
            Assert.That(waves, Is.GreaterThanOrEqualTo(Count / 4), summary);
            Assert.That(lags, Is.GreaterThanOrEqualTo(Count * 3 / 4), summary);
            Assert.That(lagged, Is.EqualTo(lags), "肉食の極大は草食の極大の後に来る：" + summary);
            Assert.That(passiveWon, Is.LessThanOrEqualTo(Count / 2), summary);
            Assert.That(days[days.Count - 1] - days[0], Is.GreaterThanOrEqualTo(5), "決着の日がばらつく：" + summary);
            Assert.That(rangerWon - passiveWon, Is.GreaterThanOrEqualTo(Count / 3), "介入で共存が増える：" + summary);
        }

        [Test]
        public void PeakDaysFindsTheFirstBoomAndLagIsMeasuredFromIt()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 1));
            Assert.That(Playability.PeakDays(eco, Species.Herbivore), Is.Empty, "開始の 1 点だけでは極大はない");
            Assert.That(Playability.PredatorLag(eco), Is.Null);
            while (!eco.IsFinished) { eco.Step(); }
            var herb = Playability.PeakDays(eco, Species.Herbivore);
            Assert.That(herb, Is.Not.Empty);
            Assert.That(Playability.PredatorLag(eco), Is.Positive);
        }
    }
}
