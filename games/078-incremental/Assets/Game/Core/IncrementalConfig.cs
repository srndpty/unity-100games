using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum UpgradeKind
    {
        ClickMultiplier = 0,
        FacilityMultiplier = 1,
        GlobalAddPercent = 2,
        GlobalMultiplier = 3,
    }

    public sealed class FacilityDef
    {
        public string Name = "";
        public decimal BaseCost;
        public decimal BaseRatePerSecond;
        public int GrowthNum = 115;
        public int GrowthDen = 100;
    }

    public sealed class UpgradeDef
    {
        public string Name = "";
        public string Description = "";
        public decimal Cost;
        public UpgradeKind Kind;
        public int TargetFacilityIndex = -1;
        public int Value = 2;
        public int RequiredFacilityOwned;
    }

    /// <summary>
    /// 放置インクリメンタルのルールとデータ定義（施設 5 種・強化 10 種・目標・上限）。
    /// </summary>
    public sealed class IncrementalConfig
    {
        public const int TickRate = 60;
        public const int FacilityCount = 5;
        public const int UpgradeCount = 10;

        public decimal BaseClickPower = 1m;
        public decimal GoalAmount = 1_000_000m;
        public long MaxOfflineSeconds = 86_400;
        public decimal MaxAmount = DecimalMath.MaxAmount;
        public int MaxOwned = 999;
        public FacilityDef[] Facilities = Array.Empty<FacilityDef>();
        public UpgradeDef[] Upgrades = Array.Empty<UpgradeDef>();

        public static IncrementalConfig CreateDefault() => new()
        {
            BaseClickPower = 1m,
            GoalAmount = 1_000_000m,
            MaxOfflineSeconds = 86_400,
            MaxAmount = DecimalMath.MaxAmount,
            MaxOwned = 999,
            Facilities = new[]
            {
                new FacilityDef { Name = "手回しクランク", BaseCost = 15m, BaseRatePerSecond = 1m, GrowthNum = 115, GrowthDen = 100 },
                new FacilityDef { Name = "ぜんまいばね", BaseCost = 120m, BaseRatePerSecond = 8m, GrowthNum = 115, GrowthDen = 100 },
                new FacilityDef { Name = "歯車プレス", BaseCost = 1_200m, BaseRatePerSecond = 55m, GrowthNum = 115, GrowthDen = 100 },
                new FacilityDef { Name = "蒸気ボイラー", BaseCost = 14_000m, BaseRatePerSecond = 420m, GrowthNum = 115, GrowthDen = 100 },
                new FacilityDef { Name = "永久機関コア", BaseCost = 150_000m, BaseRatePerSecond = 3_500m, GrowthNum = 115, GrowthDen = 100 },
            },
            Upgrades = new[]
            {
                new UpgradeDef { Name = "油差し", Description = "手動生産 ×2", Cost = 50m, Kind = UpgradeKind.ClickMultiplier, TargetFacilityIndex = -1, Value = 2, RequiredFacilityOwned = 0 },
                new UpgradeDef { Name = "精密ハンドル", Description = "手動生産 ×3", Cost = 600m, Kind = UpgradeKind.ClickMultiplier, TargetFacilityIndex = -1, Value = 3, RequiredFacilityOwned = 0 },
                new UpgradeDef { Name = "強化クランク", Description = "手回しクランク ×2", Cost = 150m, Kind = UpgradeKind.FacilityMultiplier, TargetFacilityIndex = 0, Value = 2, RequiredFacilityOwned = 1 },
                new UpgradeDef { Name = "焼入れぜんまい", Description = "ぜんまいばね ×2", Cost = 1_000m, Kind = UpgradeKind.FacilityMultiplier, TargetFacilityIndex = 1, Value = 2, RequiredFacilityOwned = 1 },
                new UpgradeDef { Name = "複動プレス", Description = "歯車プレス ×2", Cost = 9_000m, Kind = UpgradeKind.FacilityMultiplier, TargetFacilityIndex = 2, Value = 2, RequiredFacilityOwned = 1 },
                new UpgradeDef { Name = "高圧ボイラー", Description = "蒸気ボイラー ×2", Cost = 95_000m, Kind = UpgradeKind.FacilityMultiplier, TargetFacilityIndex = 3, Value = 2, RequiredFacilityOwned = 1 },
                new UpgradeDef { Name = "共鳴コア", Description = "永久機関コア ×2", Cost = 450_000m, Kind = UpgradeKind.FacilityMultiplier, TargetFacilityIndex = 4, Value = 2, RequiredFacilityOwned = 1 },
                new UpgradeDef { Name = "潤滑ライン", Description = "全自動生産 +25%", Cost = 3_500m, Kind = UpgradeKind.GlobalAddPercent, TargetFacilityIndex = -1, Value = 25, RequiredFacilityOwned = 0 },
                new UpgradeDef { Name = "連動ベルト", Description = "全自動生産 +50%", Cost = 35_000m, Kind = UpgradeKind.GlobalAddPercent, TargetFacilityIndex = -1, Value = 50, RequiredFacilityOwned = 0 },
                new UpgradeDef { Name = "黄金の調速機", Description = "全自動生産 ×2", Cost = 250_000m, Kind = UpgradeKind.GlobalMultiplier, TargetFacilityIndex = -1, Value = 2, RequiredFacilityOwned = 0 },
            },
        };

        public List<string> GetValidationErrors()
        {
            var errors = new List<string>();
            if (!DecimalMath.IsWholeNonNegative(MaxAmount) || MaxAmount < 100m || MaxAmount > DecimalMath.MaxAmount)
            {
                errors.Add($"MaxAmount は 100〜{DecimalMath.FormatExact(DecimalMath.MaxAmount)} の整数である必要があります。");
            }

            if (!DecimalMath.IsWholeNonNegative(BaseClickPower) || BaseClickPower < 1m || BaseClickPower > MaxAmount)
            {
                errors.Add("BaseClickPower は 1 以上 MaxAmount 以下の整数である必要があります。");
            }

            if (!DecimalMath.IsWholeNonNegative(GoalAmount) || GoalAmount < 1m || GoalAmount > MaxAmount)
            {
                errors.Add("GoalAmount は 1 以上 MaxAmount 以下の整数である必要があります。");
            }

            if (MaxOfflineSeconds <= 0 || MaxOfflineSeconds > 31_536_000)
            {
                errors.Add("MaxOfflineSeconds は 1〜31536000（1年）の範囲である必要があります。");
            }

            if (MaxOwned < 1 || MaxOwned > 10_000)
            {
                errors.Add("MaxOwned は 1〜10000 の範囲である必要があります。");
            }

            if (Facilities == null || Facilities.Length != FacilityCount)
            {
                errors.Add($"施設はちょうど {FacilityCount} 種必要です。");
            }
            else
            {
                for (var i = 0; i < Facilities.Length; i++)
                {
                    var f = Facilities[i];
                    if (f == null)
                    {
                        errors.Add($"施設 {i} が null です。");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(f.Name))
                    {
                        errors.Add($"施設 {i} の名前が空です。");
                    }

                    if (!DecimalMath.IsWholeNonNegative(f.BaseCost) || f.BaseCost < 1m || f.BaseCost > MaxAmount)
                    {
                        errors.Add($"施設 {i} の BaseCost は 1 以上 MaxAmount 以下の整数である必要があります。");
                    }

                    if (!DecimalMath.IsWholeNonNegative(f.BaseRatePerSecond) || f.BaseRatePerSecond < 1m || f.BaseRatePerSecond > MaxAmount)
                    {
                        errors.Add($"施設 {i} の BaseRatePerSecond は 1 以上 MaxAmount 以下の整数である必要があります。");
                    }

                    if (f.GrowthDen <= 0 || f.GrowthNum < f.GrowthDen || f.GrowthNum > 1_000)
                    {
                        errors.Add($"施設 {i} の成長率 ({f.GrowthNum}/{f.GrowthDen}) が不正です。");
                    }
                    else if (DecimalMath.IsWholeNonNegative(MaxAmount) && MaxAmount > 0m && MaxAmount > decimal.MaxValue / f.GrowthNum)
                    {
                        errors.Add($"施設 {i} の成長率と MaxAmount の積が decimal の上限を超えます。");
                    }
                }
            }

            if (Upgrades == null || Upgrades.Length != UpgradeCount)
            {
                errors.Add($"強化はちょうど {UpgradeCount} 種必要です。");
            }
            else
            {
                for (var i = 0; i < Upgrades.Length; i++)
                {
                    var u = Upgrades[i];
                    if (u == null)
                    {
                        errors.Add($"強化 {i} が null です。");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(u.Name))
                    {
                        errors.Add($"強化 {i} の名前が空です。");
                    }

                    if (!DecimalMath.IsWholeNonNegative(u.Cost) || u.Cost < 1m || u.Cost > MaxAmount)
                    {
                        errors.Add($"強化 {i} の Cost は 1 以上 MaxAmount 以下の整数である必要があります。");
                    }

                    if (u.RequiredFacilityOwned < 0 || u.RequiredFacilityOwned > MaxOwned)
                    {
                        errors.Add($"強化 {i} の RequiredFacilityOwned が範囲外です。");
                    }

                    switch (u.Kind)
                    {
                        case UpgradeKind.ClickMultiplier:
                        case UpgradeKind.GlobalMultiplier:
                            if (u.Value < 2 || u.Value > 100)
                            {
                                errors.Add($"強化 {i} の倍率は 2〜100 である必要があります。");
                            }

                            if (u.TargetFacilityIndex != -1)
                            {
                                errors.Add($"強化 {i} の TargetFacilityIndex は -1 である必要があります。");
                            }

                            break;
                        case UpgradeKind.GlobalAddPercent:
                            if (u.Value < 1 || u.Value > 1_000)
                            {
                                errors.Add($"強化 {i} の加算%は 1〜1000 である必要があります。");
                            }

                            if (u.TargetFacilityIndex != -1)
                            {
                                errors.Add($"強化 {i} の TargetFacilityIndex は -1 である必要があります。");
                            }

                            break;
                        case UpgradeKind.FacilityMultiplier:
                            if (u.Value < 2 || u.Value > 100)
                            {
                                errors.Add($"強化 {i} の倍率は 2〜100 である必要があります。");
                            }

                            if (u.TargetFacilityIndex < 0 || u.TargetFacilityIndex >= FacilityCount)
                            {
                                errors.Add($"強化 {i} の TargetFacilityIndex が施設範囲外です。");
                            }

                            break;
                        default:
                            errors.Add($"強化 {i} の種別が不正です。");
                            break;
                    }
                }
            }

            return errors;
        }

        public void Validate()
        {
            var errors = GetValidationErrors();
            if (errors.Count > 0)
            {
                throw new ArgumentException("設定が不正です: " + string.Join(" / ", errors));
            }
        }

        public uint ComputeFingerprint()
        {
            Validate();
            var h = StateHash.Start();
            DecimalMath.Mix(ref h, BaseClickPower);
            DecimalMath.Mix(ref h, GoalAmount);
            h.Mix(MaxOfflineSeconds);
            DecimalMath.Mix(ref h, MaxAmount);
            h.Mix(MaxOwned);
            for (var i = 0; i < Facilities.Length; i++)
            {
                var f = Facilities[i];
                DecimalMath.Mix(ref h, f.BaseCost);
                DecimalMath.Mix(ref h, f.BaseRatePerSecond);
                h.Mix(f.GrowthNum);
                h.Mix(f.GrowthDen);
            }

            for (var i = 0; i < Upgrades.Length; i++)
            {
                var u = Upgrades[i];
                DecimalMath.Mix(ref h, u.Cost);
                h.Mix((int)u.Kind);
                h.Mix(u.TargetFacilityIndex);
                h.Mix(u.Value);
                h.Mix(u.RequiredFacilityOwned);
            }

            return h.Value;
        }

        public IncrementalConfig Copy()
        {
            var facilities = new FacilityDef[Facilities?.Length ?? 0];
            if (Facilities != null)
            {
                for (var i = 0; i < Facilities.Length; i++)
                {
                    var f = Facilities[i];
                    facilities[i] = f == null
                        ? new FacilityDef()
                        : new FacilityDef
                        {
                            Name = f.Name,
                            BaseCost = f.BaseCost,
                            BaseRatePerSecond = f.BaseRatePerSecond,
                            GrowthNum = f.GrowthNum,
                            GrowthDen = f.GrowthDen,
                        };
                }
            }

            var upgrades = new UpgradeDef[Upgrades?.Length ?? 0];
            if (Upgrades != null)
            {
                for (var i = 0; i < Upgrades.Length; i++)
                {
                    var u = Upgrades[i];
                    upgrades[i] = u == null
                        ? new UpgradeDef()
                        : new UpgradeDef
                        {
                            Name = u.Name,
                            Description = u.Description,
                            Cost = u.Cost,
                            Kind = u.Kind,
                            TargetFacilityIndex = u.TargetFacilityIndex,
                            Value = u.Value,
                            RequiredFacilityOwned = u.RequiredFacilityOwned,
                        };
                }
            }

            return new IncrementalConfig
            {
                BaseClickPower = BaseClickPower,
                GoalAmount = GoalAmount,
                MaxOfflineSeconds = MaxOfflineSeconds,
                MaxAmount = MaxAmount,
                MaxOwned = MaxOwned,
                Facilities = facilities,
                Upgrades = upgrades,
            };
        }
    }

    public sealed class FacilityRule
    {
        public FacilityRule(string name, decimal baseCost, decimal baseRatePerSecond, int growthNum, int growthDen)
        {
            Name = name;
            BaseCost = DecimalMath.NormalizeWhole(baseCost);
            BaseRatePerSecond = DecimalMath.NormalizeWhole(baseRatePerSecond);
            GrowthNum = growthNum;
            GrowthDen = growthDen;
        }

        public string Name { get; }
        public decimal BaseCost { get; }
        public decimal BaseRatePerSecond { get; }
        public int GrowthNum { get; }
        public int GrowthDen { get; }
    }

    public sealed class UpgradeRule
    {
        public UpgradeRule(string name, string description, decimal cost, UpgradeKind kind, int targetFacilityIndex, int value, int requiredFacilityOwned)
        {
            Name = name;
            Description = description;
            Cost = DecimalMath.NormalizeWhole(cost);
            Kind = kind;
            TargetFacilityIndex = targetFacilityIndex;
            Value = value;
            RequiredFacilityOwned = requiredFacilityOwned;
        }

        public string Name { get; }
        public string Description { get; }
        public decimal Cost { get; }
        public UpgradeKind Kind { get; }
        public int TargetFacilityIndex { get; }
        public int Value { get; }
        public int RequiredFacilityOwned { get; }
    }

    /// <summary>検証済み・不変のゲームルール。生成元の IncrementalConfig を後から書き換えても影響を受けない。</summary>
    public sealed class IncrementalRules
    {
        private readonly FacilityRule[] _facilities;
        private readonly UpgradeRule[] _upgrades;

        private IncrementalRules(
            decimal baseClickPower,
            decimal goalAmount,
            long maxOfflineSeconds,
            decimal maxAmount,
            int maxOwned,
            uint fingerprint,
            FacilityRule[] facilities,
            UpgradeRule[] upgrades)
        {
            BaseClickPower = baseClickPower;
            GoalAmount = goalAmount;
            MaxOfflineSeconds = maxOfflineSeconds;
            MaxAmount = maxAmount;
            MaxOwned = maxOwned;
            Fingerprint = fingerprint;
            _facilities = facilities;
            _upgrades = upgrades;
        }

        public decimal BaseClickPower { get; }
        public decimal GoalAmount { get; }
        public long MaxOfflineSeconds { get; }
        public decimal MaxAmount { get; }
        public int MaxOwned { get; }
        public uint Fingerprint { get; }
        public int FacilityCount => _facilities.Length;
        public int UpgradeCount => _upgrades.Length;

        public FacilityRule FacilityAt(int index) => _facilities[index];
        public UpgradeRule UpgradeAt(int index) => _upgrades[index];

        public static IncrementalRules From(IncrementalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var copy = config.Copy();
            var fingerprint = copy.ComputeFingerprint();

            var facilities = new FacilityRule[copy.Facilities.Length];
            for (var i = 0; i < copy.Facilities.Length; i++)
            {
                var f = copy.Facilities[i];
                facilities[i] = new FacilityRule(f.Name, f.BaseCost, f.BaseRatePerSecond, f.GrowthNum, f.GrowthDen);
            }

            var upgrades = new UpgradeRule[copy.Upgrades.Length];
            for (var i = 0; i < copy.Upgrades.Length; i++)
            {
                var u = copy.Upgrades[i];
                upgrades[i] = new UpgradeRule(u.Name, u.Description, u.Cost, u.Kind, u.TargetFacilityIndex, u.Value, u.RequiredFacilityOwned);
            }

            return new IncrementalRules(
                DecimalMath.NormalizeWhole(copy.BaseClickPower),
                DecimalMath.NormalizeWhole(copy.GoalAmount),
                copy.MaxOfflineSeconds,
                DecimalMath.NormalizeWhole(copy.MaxAmount),
                copy.MaxOwned,
                fingerprint,
                facilities,
                upgrades);
        }
    }
}
