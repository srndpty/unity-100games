using System;
using TileMotion;

namespace Game.Core
{
    public enum RefusalReason
    {
        None = 0,
        GoalAlreadyReached = 1,
        InvalidIndex = 2,
        InsufficientFunds = 3,
        AlreadyPurchased = 4,
        LockedUpgrade = 5,
        MaxOwnedReached = 6,
        NegativeElapsedTime = 7,
    }

    public enum OfflineStatus
    {
        NoElapsed = 0,
        Applied = 1,
        AppliedClamped = 2,
        RejectedNegative = 3,
    }

    public readonly struct OfflineResult
    {
        public OfflineResult(OfflineStatus status, long rawElapsedSeconds, long appliedSeconds, decimal produced, bool reachedGoal)
        {
            Status = status;
            RawElapsedSeconds = rawElapsedSeconds;
            AppliedSeconds = appliedSeconds;
            Produced = produced;
            ReachedGoal = reachedGoal;
        }

        public OfflineStatus Status { get; }
        public long RawElapsedSeconds { get; }
        public long AppliedSeconds { get; }
        public decimal Produced { get; }
        public bool ReachedGoal { get; }
    }

    /// <summary>
    /// 放置インクリメンタルのコア状態とルール。
    /// すべての生産・残高・コストは整数 decimal で管理し、1/60 秒の端数は分母 60 の整数剰余で保持する。
    /// </summary>
    public sealed class IncrementalGame
    {
        private readonly int[] _owned;
        private readonly bool[] _upgrades;

        public IncrementalGame(IncrementalConfig config, long initialUtcSeconds)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (initialUtcSeconds < 0) { throw new ArgumentOutOfRangeException(nameof(initialUtcSeconds), "UTC 秒は 0 以上である必要があります。"); }

            config.Validate();
            Config = config;
            Fingerprint = config.ComputeFingerprint();
            _owned = new int[IncrementalConfig.FacilityCount];
            _upgrades = new bool[IncrementalConfig.UpgradeCount];
            LastSavedUtcSeconds = initialUtcSeconds;
        }

        private IncrementalGame(
            IncrementalConfig config,
            uint fingerprint,
            decimal balance,
            decimal totalProduced,
            decimal productionRemainder,
            long onlineTicks,
            long offlineSeconds,
            long totalClicks,
            long lastSavedUtcSeconds,
            bool isGoalReached,
            int[] owned,
            bool[] upgrades)
        {
            Config = config;
            Fingerprint = fingerprint;
            Balance = DecimalMath.NormalizeWhole(balance);
            TotalProduced = DecimalMath.NormalizeWhole(totalProduced);
            ProductionRemainder = DecimalMath.NormalizeWhole(productionRemainder);
            OnlineTicks = onlineTicks;
            OfflineSeconds = offlineSeconds;
            TotalClicks = totalClicks;
            LastSavedUtcSeconds = lastSavedUtcSeconds;
            IsGoalReached = isGoalReached;
            _owned = owned;
            _upgrades = upgrades;
        }

        public IncrementalConfig Config { get; }
        public uint Fingerprint { get; }
        public decimal Balance { get; private set; }
        public decimal TotalProduced { get; private set; }
        public decimal ProductionRemainder { get; private set; }
        public long OnlineTicks { get; private set; }
        public long OfflineSeconds { get; private set; }
        public long TotalClicks { get; private set; }
        public long LastSavedUtcSeconds { get; private set; }
        public bool IsGoalReached { get; private set; }

        public int OwnedCount(int index)
        {
            if (index < 0 || index >= _owned.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            return _owned[index];
        }

        public bool IsUpgradePurchased(int index)
        {
            if (index < 0 || index >= _upgrades.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            return _upgrades[index];
        }

        public int TotalFacilitiesOwned()
        {
            var total = 0;
            for (var i = 0; i < _owned.Length; i++) { total += _owned[i]; }
            return total;
        }

        public int TotalUpgradesPurchased()
        {
            var total = 0;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (_upgrades[i]) { total++; }
            }

            return total;
        }

        public decimal ClickPower()
        {
            var power = Config.BaseClickPower;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (_upgrades[i] && Config.Upgrades[i].Kind == UpgradeKind.ClickMultiplier)
                {
                    power = DecimalMath.SaturatingMultiply(power, Config.Upgrades[i].Value, Config.MaxAmount);
                }
            }

            return power;
        }

        public decimal FacilityUnitRate(int index)
        {
            if (index < 0 || index >= _owned.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            var rate = Config.Facilities[index].BaseRatePerSecond;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (_upgrades[i] && Config.Upgrades[i].Kind == UpgradeKind.FacilityMultiplier && Config.Upgrades[i].TargetFacilityIndex == index)
                {
                    rate = DecimalMath.SaturatingMultiply(rate, Config.Upgrades[i].Value, Config.MaxAmount);
                }
            }

            return rate;
        }

        public decimal CurrentRatePerSecond()
        {
            var sum = 0m;
            for (var i = 0; i < _owned.Length; i++)
            {
                if (_owned[i] == 0) { continue; }
                var facilityRate = DecimalMath.SaturatingMultiply(FacilityUnitRate(i), _owned[i], Config.MaxAmount);
                sum = DecimalMath.SaturatingAdd(sum, facilityRate, Config.MaxAmount);
            }

            if (sum == 0m) { return 0m; }

            var addPercent = 0;
            var multiplier = 1m;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (!_upgrades[i]) { continue; }
                var u = Config.Upgrades[i];
                if (u.Kind == UpgradeKind.GlobalAddPercent)
                {
                    addPercent += u.Value;
                }
                else if (u.Kind == UpgradeKind.GlobalMultiplier)
                {
                    multiplier = DecimalMath.SaturatingMultiply(multiplier, u.Value, Config.MaxAmount);
                }
            }

            if (addPercent > 0)
            {
                // 整数演算：(sum * (100 + addPercent)) / 100 の切り捨て
                var num = 100m + addPercent;
                if (sum > Config.MaxAmount / num)
                {
                    sum = DecimalMath.SaturatingMultiply(decimal.Truncate(sum / 100m), num, Config.MaxAmount);
                }
                else
                {
                    sum = DecimalMath.NormalizeWhole(decimal.Truncate(sum * num / 100m));
                }
            }

            if (multiplier > 1m)
            {
                sum = DecimalMath.SaturatingMultiply(sum, multiplier, Config.MaxAmount);
            }

            return sum;
        }

        public decimal FacilityCost(int index)
        {
            if (index < 0 || index >= _owned.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            var def = Config.Facilities[index];
            return DecimalMath.ComputeFacilityCost(def.BaseCost, def.GrowthNum, def.GrowthDen, _owned[index], Config.MaxAmount);
        }

        public bool IsUpgradeUnlocked(int index)
        {
            if (index < 0 || index >= _upgrades.Length) { return false; }
            var u = Config.Upgrades[index];
            if (u.RequiredFacilityOwned <= 0 || u.TargetFacilityIndex < 0) { return true; }
            return _owned[u.TargetFacilityIndex] >= u.RequiredFacilityOwned;
        }

        public RefusalReason CanBuyFacility(int index)
        {
            if (IsGoalReached) { return RefusalReason.GoalAlreadyReached; }
            if (index < 0 || index >= _owned.Length) { return RefusalReason.InvalidIndex; }
            if (_owned[index] >= Config.MaxOwned) { return RefusalReason.MaxOwnedReached; }
            if (Balance < FacilityCost(index)) { return RefusalReason.InsufficientFunds; }
            return RefusalReason.None;
        }

        public RefusalReason BuyFacility(int index)
        {
            var refusal = CanBuyFacility(index);
            if (refusal != RefusalReason.None) { return refusal; }

            var cost = FacilityCost(index);
            Balance = DecimalMath.NormalizeWhole(Balance - cost);
            _owned[index]++;
            return RefusalReason.None;
        }

        public RefusalReason CanBuyUpgrade(int index)
        {
            if (IsGoalReached) { return RefusalReason.GoalAlreadyReached; }
            if (index < 0 || index >= _upgrades.Length) { return RefusalReason.InvalidIndex; }
            if (_upgrades[index]) { return RefusalReason.AlreadyPurchased; }
            if (!IsUpgradeUnlocked(index)) { return RefusalReason.LockedUpgrade; }
            if (Balance < Config.Upgrades[index].Cost) { return RefusalReason.InsufficientFunds; }
            return RefusalReason.None;
        }

        public RefusalReason BuyUpgrade(int index)
        {
            var refusal = CanBuyUpgrade(index);
            if (refusal != RefusalReason.None) { return refusal; }

            Balance = DecimalMath.NormalizeWhole(Balance - Config.Upgrades[index].Cost);
            _upgrades[index] = true;
            return RefusalReason.None;
        }

        public RefusalReason Click(out decimal produced)
        {
            produced = 0m;
            if (IsGoalReached) { return RefusalReason.GoalAlreadyReached; }

            var gain = ClickPower();
            AddProduction(gain);
            TotalClicks++;
            produced = gain;
            return RefusalReason.None;
        }

        /// <summary>1/60 秒の固定 Tick を進める。</summary>
        public decimal StepTick()
        {
            if (IsGoalReached) { return 0m; }

            OnlineTicks++;
            var rate = CurrentRatePerSecond();
            if (rate == 0m) { return 0m; }

            // rate <= MaxAmount かつ MaxAmount + 60 <= decimal.MaxValue なので加算は安全
            var numerator = ProductionRemainder + rate;
            var gain = DecimalMath.NormalizeWhole(decimal.Truncate(numerator / IncrementalConfig.TickRate));
            ProductionRemainder = DecimalMath.NormalizeWhole(numerator - gain * IncrementalConfig.TickRate);
            if (gain > 0m)
            {
                AddProduction(gain);
            }

            return gain;
        }

        /// <summary>
        /// 経過時間（nowUtcSeconds - LastSavedUtcSeconds）に応じたオフライン進行を精算する。
        /// 負の経過時間は拒否し、状態と LastSavedUtcSeconds を変更しない。
        /// </summary>
        public OfflineResult ApplyOffline(long nowUtcSeconds)
        {
            if (IsGoalReached)
            {
                return new OfflineResult(OfflineStatus.NoElapsed, 0, 0, 0m, false);
            }

            var delta = nowUtcSeconds - LastSavedUtcSeconds;
            if (delta < 0)
            {
                return new OfflineResult(OfflineStatus.RejectedNegative, delta, 0, 0m, false);
            }

            if (delta == 0)
            {
                return new OfflineResult(OfflineStatus.NoElapsed, 0, 0, 0m, false);
            }

            var clamped = delta > Config.MaxOfflineSeconds;
            var applied = clamped ? Config.MaxOfflineSeconds : delta;
            var gain = DecimalMath.SaturatingMultiply(CurrentRatePerSecond(), applied, Config.MaxAmount);

            var wasGoalReached = IsGoalReached;
            if (gain > 0m)
            {
                AddProduction(gain);
            }

            OfflineSeconds += applied;
            LastSavedUtcSeconds = nowUtcSeconds;
            return new OfflineResult(
                clamped ? OfflineStatus.AppliedClamped : OfflineStatus.Applied,
                delta,
                applied,
                gain,
                !wasGoalReached && IsGoalReached);
        }

        /// <summary>保存時のタイムスタンプを記録する。過去時刻への巻き戻しは拒否する。</summary>
        public bool TryStampSavedTime(long nowUtcSeconds)
        {
            if (nowUtcSeconds < LastSavedUtcSeconds) { return false; }
            LastSavedUtcSeconds = nowUtcSeconds;
            return true;
        }

        public uint ComputeHash()
        {
            var h = StateHash.Start();
            h.Mix(Fingerprint);
            DecimalMath.Mix(ref h, Balance);
            DecimalMath.Mix(ref h, TotalProduced);
            DecimalMath.Mix(ref h, ProductionRemainder);
            h.Mix(OnlineTicks);
            h.Mix(OfflineSeconds);
            h.Mix(TotalClicks);
            h.Mix(LastSavedUtcSeconds);
            h.Mix(IsGoalReached);
            for (var i = 0; i < _owned.Length; i++) { h.Mix(_owned[i]); }
            for (var i = 0; i < _upgrades.Length; i++) { h.Mix(_upgrades[i]); }
            return h.Value;
        }

        public IncrementalGame Clone()
        {
            var ownedCopy = new int[_owned.Length];
            Array.Copy(_owned, ownedCopy, _owned.Length);
            var upgradesCopy = new bool[_upgrades.Length];
            Array.Copy(_upgrades, upgradesCopy, _upgrades.Length);
            return new IncrementalGame(
                Config,
                Fingerprint,
                Balance,
                TotalProduced,
                ProductionRemainder,
                OnlineTicks,
                OfflineSeconds,
                TotalClicks,
                LastSavedUtcSeconds,
                IsGoalReached,
                ownedCopy,
                upgradesCopy);
        }

        internal static IncrementalGame Restore(
            IncrementalConfig config,
            decimal balance,
            decimal totalProduced,
            decimal productionRemainder,
            long onlineTicks,
            long offlineSeconds,
            long totalClicks,
            long lastSavedUtcSeconds,
            bool isGoalReached,
            int[] owned,
            bool[] upgrades) => new(
                config,
                config.ComputeFingerprint(),
                balance,
                totalProduced,
                productionRemainder,
                onlineTicks,
                offlineSeconds,
                totalClicks,
                lastSavedUtcSeconds,
                isGoalReached,
                owned,
                upgrades);

        private void AddProduction(decimal gain)
        {
            if (gain <= 0m) { return; }
            Balance = DecimalMath.SaturatingAdd(Balance, gain, Config.MaxAmount);
            TotalProduced = DecimalMath.SaturatingAdd(TotalProduced, gain, Config.MaxAmount);
            if (TotalProduced >= Config.GoalAmount)
            {
                IsGoalReached = true;
            }
        }
    }
}
