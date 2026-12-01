using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役：クリックの照合・方針の差・固定ハッシュ・設定の遊べる検証。</summary>
    public sealed class MerchantTests
    {
        [Test]
        public void FairMerchantReachesTheGoalWithAllClicksVerified([Values(1, 2, 3, 4, 5)] int seed)
        {
            var r = Playability.Play(new ShopConfig(), seed, Strategy.Fair(), f =>
            {
                if (f.Run != null) { Assert.That(f.Run.Ledger.Totals(f.Rules.StartFunds).Funds, Is.EqualTo(f.Run.Funds)); }
            });
            Assert.That(r.Failures, Is.Empty, string.Join("\n", r.Failures.Take(5)));
            Assert.That(r.Merchant.Pending, Is.False);
            Assert.That(r.Merchant.Verified, Is.EqualTo(r.Merchant.Sent));
            Assert.That(r.Run.Succeeded, Is.True, $"利益 {r.Run.Profit}");
        }

        [Test]
        public void GreedyAndCheapFallShort()
        {
            foreach (var seed in Playability.Seeds)
            {
                var fair = Playability.Play(new ShopConfig(), seed, Strategy.Fair()).Run.Profit;
                var greedy = Playability.Play(new ShopConfig(), seed, Strategy.Greedy()).Run.Profit;
                var cheap = Playability.Play(new ShopConfig(), seed, Strategy.Cheap()).Run.Profit;
                Assert.That(greedy, Is.LessThan(cheap), $"シード {seed}");
                Assert.That(cheap, Is.LessThan(fair), $"シード {seed}");
                Assert.That(cheap, Is.LessThan(new ShopConfig().GoalProfit));
            }
        }

        [Test]
        public void MerchantRunHashIsFixed()
        {
            var r = Playability.Play(new ShopConfig(), 2026, Strategy.Fair());
            TestContext.WriteLine($"0x{r.Run.StateHash():X8} 利益 {r.Run.Profit}");
            Assert.That(r.Run.StateHash(), Is.EqualTo(ExpectedApp.MerchantHash));
        }

        [Test]
        public void MerchantDoesNotCarryPlansAcrossRuns()
        {
            // 途中でやめた試合の後に同じ操縦役で始めても、新しい操縦役と同じ結果（023）
            var config = new ShopConfig();
            var merchant = new Merchant();
            var flow = new ShopFlow(config, new SaveText.MemorySaveStore(), 2026, new FlowSettings { EnterTicks = 1, LeaveTicks = 1 });
            flow.StartNew();
            for (int t = 0; t < 300; t++)
            {
                foreach (var i in merchant.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            var fresh = Playability.Play(config, 2026, Strategy.Fair()).Run.StateHash();
            var reused = new ShopFlow(config, new SaveText.MemorySaveStore(), 2026, new FlowSettings { EnterTicks = 1, LeaveTicks = 1 });
            reused.StartNew();
            for (int t = 0; t < Playability.MaxTicks && reused.Screen != FlowScreen.Result; t++)
            {
                foreach (var i in merchant.Next(reused)) { reused.Enqueue(i); }
                reused.StepTicks(1);
            }

            Assert.That(reused.Run!.StateHash(), Is.EqualTo(fresh));
        }

        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new ShopConfig()), Is.Empty);
        }

        [Test]
        public void UnreachableGoalIsNotPlayable()
        {
            var e = Playability.Check(new ShopConfig { GoalProfit = 50_000, TwoStarProfit = 50_000, ThreeStarProfit = 50_000 });
            Assert.That(e.Any(x => x.Contains("届かない", System.StringComparison.Ordinal)), Is.True);
        }

        [Test]
        public void TooEasyGoalIsNotPlayable()
        {
            var e = Playability.Check(new ShopConfig { GoalProfit = 1, TwoStarProfit = 1, ThreeStarProfit = 1 });
            Assert.That(e.Any(x => x.Contains("意味がない", System.StringComparison.Ordinal)), Is.True);
        }
    }

    /// <summary>固定値（規則の既定値・操縦役を変えたら測り直す）。</summary>
    internal static class ExpectedApp
    {
        public const uint MerchantHash = 0xD8B8F576;
    }
}
