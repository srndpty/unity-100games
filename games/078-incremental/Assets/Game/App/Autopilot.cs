using System;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 人と同じ Intent 列でプレイする操縦役。Playability 検証と証跡撮影で共用する。
    /// </summary>
    public sealed class Autopilot
    {
        public static Intent Decide(IncrementalFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Screen == ScreenState.Title) { return Intent.StartNew(); }
            if (flow.Screen != ScreenState.Playing || flow.Game == null) { return new Intent(IntentKind.None); }

            var game = flow.Game;

            // 1. 買える強化があれば最安のものから購入
            var bestUpgrade = -1;
            var bestUpgradeCost = decimal.MaxValue;
            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                if (game.CanBuyUpgrade(i) == RefusalReason.None)
                {
                    var cost = game.Config.Upgrades[i].Cost;
                    if (cost < bestUpgradeCost)
                    {
                        bestUpgradeCost = cost;
                        bestUpgrade = i;
                    }
                }
            }

            if (bestUpgrade >= 0) { return Intent.BuyUpgrade(bestUpgrade); }

            // 2. 買える施設のうち、投資回収秒数（Cost / UnitRate）が最も短いものを購入
            var bestFacility = -1;
            var bestPayback = decimal.MaxValue;
            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                if (game.CanBuyFacility(i) == RefusalReason.None)
                {
                    var cost = game.FacilityCost(i);
                    var rate = game.FacilityUnitRate(i);
                    var payback = cost / rate;
                    if (payback < bestPayback)
                    {
                        bestPayback = payback;
                        bestFacility = i;
                    }
                }
            }

            if (bestFacility >= 0) { return Intent.BuyFacility(bestFacility); }

            // 3. 買えない間は手動クリック
            return Intent.ClickProduce();
        }
    }

    public readonly struct PlayabilityReport
    {
        public PlayabilityReport(bool ok, int ticks, int clicks, int facilitiesOwned, int upgradesPurchased, string reason)
        {
            Ok = ok;
            Ticks = ticks;
            Clicks = clicks;
            FacilitiesOwned = facilitiesOwned;
            UpgradesPurchased = upgradesPurchased;
            Reason = reason;
        }

        public bool Ok { get; }
        public int Ticks { get; }
        public int Clicks { get; }
        public int FacilitiesOwned { get; }
        public int UpgradesPurchased { get; }
        public string Reason { get; }
    }

    /// <summary>ビルド前検証：既定設定が操縦役で目標生産量に到達できることを確かめる。</summary>
    public static class Playability
    {
        public const int MaxVerificationTicks = IncrementalConfig.TickRate * 600; // 最大 10 分相当
        public const int ClickIntervalTicks = 12; // 毎秒 5 クリック相当

        public static PlayabilityReport Verify(IncrementalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();

            var store = new MemorySaveStore();
            var clock = new FakeClock(1_700_000_000);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());

            var ticks = 0;
            while (flow.Screen == ScreenState.Playing && ticks < MaxVerificationTicks)
            {
                // 購入はいつでも試行、クリックは人間相当の頻度（5 回/秒）に制限
                var intent = Autopilot.Decide(flow);
                if (intent.Kind == IntentKind.BuyFacility || intent.Kind == IntentKind.BuyUpgrade)
                {
                    flow.Apply(intent);
                }
                else if (intent.Kind == IntentKind.ClickProduce && ticks % ClickIntervalTicks == 0)
                {
                    flow.Apply(intent);
                }

                if (flow.Screen != ScreenState.Playing) { break; }
                flow.StepFixedTicks(1);
                ticks++;
                if (ticks % IncrementalConfig.TickRate == 0)
                {
                    clock.Advance(1);
                }
            }

            if (flow.Screen != ScreenState.Result || flow.Game == null || !flow.Game.IsGoalReached)
            {
                return new PlayabilityReport(false, ticks, (int)(flow.Game?.TotalClicks ?? 0), flow.Game?.TotalFacilitiesOwned() ?? 0, flow.Game?.TotalUpgradesPurchased() ?? 0, "上限時間内に目標生産量へ到達できませんでした。");
            }

            return new PlayabilityReport(
                true,
                ticks,
                (int)flow.Game.TotalClicks,
                flow.Game.TotalFacilitiesOwned(),
                flow.Game.TotalUpgradesPurchased(),
                "");
        }
    }
}
