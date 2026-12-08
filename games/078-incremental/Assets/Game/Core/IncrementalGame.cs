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
            : this(IncrementalRules.From(config), initialUtcSeconds)
        {
        }

        public IncrementalGame(IncrementalRules rules, long initialUtcSeconds)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (initialUtcSeconds < 0) { throw new ArgumentOutOfRangeException(nameof(initialUtcSeconds), "UTC 秒は 0 以上である必要があります。"); }

            Rules = rules;
            _owned = new int[IncrementalConfig.FacilityCount];
            _upgrades = new bool[IncrementalConfig.UpgradeCount];
            LastSavedUtcSeconds = initialUtcSeconds;
        }

        private IncrementalGame(
            IncrementalRules rules,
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
            Rules = rules;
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

        public IncrementalRules Rules { get; }
        public uint Fingerprint => Rules.Fingerprint;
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
            var power = Rules.BaseClickPower;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (_upgrades[i] && Rules.UpgradeAt(i).Kind == UpgradeKind.ClickMultiplier)
                {
                    power = DecimalMath.SaturatingMultiply(power, Rules.UpgradeAt(i).Value, Rules.MaxAmount);
                }
            }

            return power;
        }

        public decimal FacilityUnitRate(int index)
        {
            if (index < 0 || index >= _owned.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            var rate = Rules.FacilityAt(index).BaseRatePerSecond;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                var u = Rules.UpgradeAt(i);
                if (_upgrades[i] && u.Kind == UpgradeKind.FacilityMultiplier && u.TargetFacilityIndex == index)
                {
                    rate = DecimalMath.SaturatingMultiply(rate, u.Value, Rules.MaxAmount);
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
                var facilityRate = DecimalMath.SaturatingMultiply(FacilityUnitRate(i), _owned[i], Rules.MaxAmount);
                sum = DecimalMath.SaturatingAdd(sum, facilityRate, Rules.MaxAmount);
            }

            if (sum == 0m) { return 0m; }

            var addPercent = 0;
            var multiplier = 1m;
            for (var i = 0; i < _upgrades.Length; i++)
            {
                if (!_upgrades[i]) { continue; }
                var u = Rules.UpgradeAt(i);
                if (u.Kind == UpgradeKind.GlobalAddPercent)
                {
                    addPercent += u.Value;
                }
                else if (u.Kind == UpgradeKind.GlobalMultiplier)
                {
                    multiplier = DecimalMath.SaturatingMultiply(multiplier, u.Value, Rules.MaxAmount);
                }
            }

            if (addPercent > 0)
            {
                // MaxAmount <= 10^21 かつ 100 + addPercent <= 10,100 のため中間積は最大 1.01×10^25 < decimal.MaxValue (7.92×10^28)
                var num = 100m + addPercent;
                var boosted = decimal.Truncate(sum * num / 100m);
                sum = DecimalMath.NormalizeWhole(boosted > Rules.MaxAmount ? Rules.MaxAmount : boosted);
            }

            if (multiplier > 1m)
            {
                sum = DecimalMath.SaturatingMultiply(sum, multiplier, Rules.MaxAmount);
            }

            return sum;
        }

        public decimal FacilityCost(int index)
        {
            if (index < 0 || index >= _owned.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
            var def = Rules.FacilityAt(index);
            return DecimalMath.ComputeFacilityCost(def.BaseCost, def.GrowthNum, def.GrowthDen, _owned[index], Rules.MaxAmount);
        }

        public bool IsUpgradeUnlocked(int index)
        {
            if (index < 0 || index >= _upgrades.Length) { return false; }
            var u = Rules.UpgradeAt(index);
            if (u.RequiredFacilityOwned <= 0 || u.TargetFacilityIndex < 0) { return true; }
            return _owned[u.TargetFacilityIndex] >= u.RequiredFacilityOwned;
        }

        public RefusalReason CanBuyFacility(int index)
        {
            if (IsGoalReached) { return RefusalReason.GoalAlreadyReached; }
            if (index < 0 || index >= _owned.Length) { return RefusalReason.InvalidIndex; }
            if (_owned[index] >= Rules.MaxOwned) { return RefusalReason.MaxOwnedReached; }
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
            if (Balance < Rules.UpgradeAt(index).Cost) { return RefusalReason.InsufficientFunds; }
            return RefusalReason.None;
        }

        public RefusalReason BuyUpgrade(int index)
        {
            var refusal = CanBuyUpgrade(index);
            if (refusal != RefusalReason.None) { return refusal; }

            Balance = DecimalMath.NormalizeWhole(Balance - Rules.UpgradeAt(index).Cost);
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
        /// オフライン中に目標生産量へ到達した場合は、オンラインと同じ Tick 位置で生産を停止する。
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

            var clamped = delta > Rules.MaxOfflineSeconds;
            var applied = clamped ? Rules.MaxOfflineSeconds : delta;
            var rate = CurrentRatePerSecond();
            var wasGoalReached = IsGoalReached;

            decimal gain;
            long countedSeconds;
            if (rate == 0m)
            {
                gain = 0m;
                countedSeconds = applied;
            }
            else
            {
                // 目標到達までに必要な Tick 数 n_goal = ceil((60 * remainingToGoal - ProductionRemainder) / rate)
                var remainingToGoal = Rules.GoalAmount - TotalProduced;
                var neededNum = (remainingToGoal * IncrementalConfig.TickRate) - ProductionRemainder;
                var goalTicks = neededNum <= 0m
                    ? 0m
                    : decimal.Truncate((neededNum + rate - 1m) / rate);
                var availableTicks = (decimal)applied * IncrementalConfig.TickRate;

                if (goalTicks <= availableTicks)
                {
                    var totalNum = ProductionRemainder + (rate * goalTicks);
                    gain = DecimalMath.NormalizeWhole(decimal.Truncate(totalNum / IncrementalConfig.TickRate));
                    ProductionRemainder = DecimalMath.NormalizeWhole(totalNum - gain * IncrementalConfig.TickRate);
                    countedSeconds = (long)decimal.Truncate((goalTicks + IncrementalConfig.TickRate - 1m) / IncrementalConfig.TickRate);
                }
                else
                {
                    gain = DecimalMath.SaturatingMultiply(rate, applied, Rules.MaxAmount);
                    countedSeconds = applied;
                }
            }

            if (gain > 0m)
            {
                AddProduction(gain);
            }

            OfflineSeconds += countedSeconds;
            LastSavedUtcSeconds = nowUtcSeconds;
            return new OfflineResult(
                clamped ? OfflineStatus.AppliedClamped : OfflineStatus.Applied,
                delta,
                countedSeconds,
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
                Rules,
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
            IncrementalRules rules,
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
                rules,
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
            Balance = DecimalMath.SaturatingAdd(Balance, gain, Rules.MaxAmount);
            TotalProduced = DecimalMath.SaturatingAdd(TotalProduced, gain, Rules.MaxAmount);
            if (TotalProduced >= Rules.GoalAmount)
            {
                IsGoalReached = true;
            }
        }
    }
}
