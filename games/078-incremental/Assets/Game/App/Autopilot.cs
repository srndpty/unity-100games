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
                    var cost = game.Rules.UpgradeAt(i).Cost;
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

    /// <summary>ビルド前検証：既定設定が操縦役で目標生産量に到達でき、全命令の事後条件を満たすことを確かめる。</summary>
    public static class Playability
    {
        public const int MaxVerificationTicks = IncrementalConfig.TickRate * 600; // 最大 10 分相当
        public const int ClickIntervalTicks = 12; // 毎秒 5 クリック相当
        public const int MinRequiredFacilities = 5;
        public const int MinRequiredUpgrades = 3;

        public static PlayabilityReport Verify(IncrementalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var rules = IncrementalRules.From(config);

            var store = new MemorySaveStore();
            var clock = new FakeClock(1_700_000_000);
            var flow = new IncrementalFlow(rules, store, clock);

            if (!flow.Apply(Intent.StartNew()) || flow.Screen != ScreenState.Playing || flow.Game == null)
            {
                return Fail(flow, 0, "StartNew によるゲーム開始に失敗しました。");
            }

            var ticks = 0;
            while (flow.Screen == ScreenState.Playing && ticks < MaxVerificationTicks)
            {
                var intent = Autopilot.Decide(flow);
                var shouldExecute = intent.Kind == IntentKind.BuyFacility
                    || intent.Kind == IntentKind.BuyUpgrade
                    || (intent.Kind == IntentKind.ClickProduce && ticks % ClickIntervalTicks == 0);

                if (shouldExecute)
                {
                    var verifyError = ApplyAndVerify(flow, intent);
                    if (verifyError != null)
                    {
                        return Fail(flow, ticks, verifyError);
                    }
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
                return Fail(flow, ticks, "上限時間内に目標生産量へ到達できませんでした。");
            }

            var facilities = flow.Game.TotalFacilitiesOwned();
            var upgrades = flow.Game.TotalUpgradesPurchased();
            if (facilities < MinRequiredFacilities)
            {
                return Fail(flow, ticks, $"購入施設数が少なすぎます（{facilities} < {MinRequiredFacilities}）。");
            }

            if (upgrades < MinRequiredUpgrades)
            {
                return Fail(flow, ticks, $"購入強化数が少なすぎます（{upgrades} < {MinRequiredUpgrades}）。");
            }

            return new PlayabilityReport(true, ticks, (int)flow.Game.TotalClicks, facilities, upgrades, "");
        }

        internal static string? ApplyAndVerify(IncrementalFlow flow, Intent intent)
        {
            var game = flow.Game;
            if (game == null) { return "Game が未初期化です。"; }

            switch (intent.Kind)
            {
                case IntentKind.ClickProduce:
                    {
                        var clicksBefore = game.TotalClicks;
                        if (!flow.Apply(intent)) { return "ClickProduce が拒否されました。"; }
                        if (game.TotalClicks != clicksBefore + 1) { return "ClickProduce 後に TotalClicks が増加していません。"; }
                        return null;
                    }

                case IntentKind.BuyFacility:
                    {
                        var idx = intent.Index;
                        var ownedBefore = game.OwnedCount(idx);
                        var costBefore = game.FacilityCost(idx);
                        var balanceBefore = game.Balance;
                        if (!flow.Apply(intent)) { return $"BuyFacility({idx}) が拒否されました。"; }
                        if (game.OwnedCount(idx) != ownedBefore + 1) { return $"BuyFacility({idx}) 後に所持数が増加していません。"; }
                        if (game.Balance != balanceBefore - costBefore) { return $"BuyFacility({idx}) 後の残高減算が価格と一致しません。"; }
                        return null;
                    }

                case IntentKind.BuyUpgrade:
                    {
                        var idx = intent.Index;
                        var wasBought = game.IsUpgradePurchased(idx);
                        var cost = game.Rules.UpgradeAt(idx).Cost;
                        var balanceBefore = game.Balance;
                        if (wasBought) { return $"購入済みの強化 BuyUpgrade({idx}) が選択されました。"; }
                        if (!flow.Apply(intent)) { return $"BuyUpgrade({idx}) が拒否されました。"; }
                        if (!game.IsUpgradePurchased(idx)) { return $"BuyUpgrade({idx}) 後に購入済みになっていません。"; }
                        if (game.Balance != balanceBefore - cost) { return $"BuyUpgrade({idx}) 後の残高減算が価格と一致しません。"; }
                        return null;
                    }

                default:
                    return $"未対応の操縦役命令です: {intent.Kind}";
            }
        }

        private static PlayabilityReport Fail(IncrementalFlow flow, int ticks, string reason) => new(
            false,
            ticks,
            (int)(flow.Game?.TotalClicks ?? 0),
            flow.Game?.TotalFacilitiesOwned() ?? 0,
            flow.Game?.TotalUpgradesPurchased() ?? 0,
            reason);
    }
}
