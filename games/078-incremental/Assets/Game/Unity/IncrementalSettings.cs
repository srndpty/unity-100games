#nullable enable
using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    [Serializable]
    public sealed class FacilityEntry
    {
        public string Name = "";
        public string BaseCost = "15";
        public string BaseRatePerSecond = "1";
        public int GrowthNum = 115;
        public int GrowthDen = 100;
    }

    [Serializable]
    public sealed class UpgradeEntry
    {
        public string Name = "";
        public string Description = "";
        public string Cost = "50";
        public UpgradeKind Kind = UpgradeKind.ClickMultiplier;
        public int TargetFacilityIndex = -1;
        public int Value = 2;
        public int RequiredFacilityOwned;
    }

    /// <summary>
    /// 放置インクリメンタルの設定アセット（ScriptableObject）。
    /// Unity のシリアライザは decimal を直接シリアライズできないため、整数文字列として保持し Core の DecimalMath で厳密検証する。
    /// </summary>
    public sealed class IncrementalSettings : ScriptableObject
    {
        [Header("基本ルール")]
        public string BaseClickPower = "1";
        public string GoalAmount = "1000000";
        public long MaxOfflineSeconds = 86_400;
        public string MaxAmount = "1000000000000000000000";
        public int MaxOwned = 999;

        [Header("音量")]
        [Range(0f, 1f)]
        public float Volume = 0.25f;

        [Header("施設 5 種")]
        public FacilityEntry[] Facilities = Array.Empty<FacilityEntry>();

        [Header("強化 10 種")]
        public UpgradeEntry[] Upgrades = Array.Empty<UpgradeEntry>();

        public void ResetToDefault()
        {
            var def = IncrementalConfig.CreateDefault();
            BaseClickPower = DecimalMath.FormatExact(def.BaseClickPower);
            GoalAmount = DecimalMath.FormatExact(def.GoalAmount);
            MaxOfflineSeconds = def.MaxOfflineSeconds;
            MaxAmount = DecimalMath.FormatExact(def.MaxAmount);
            MaxOwned = def.MaxOwned;
            Volume = 0.25f;

            Facilities = new FacilityEntry[def.Facilities.Length];
            for (var i = 0; i < def.Facilities.Length; i++)
            {
                var f = def.Facilities[i];
                Facilities[i] = new FacilityEntry
                {
                    Name = f.Name,
                    BaseCost = DecimalMath.FormatExact(f.BaseCost),
                    BaseRatePerSecond = DecimalMath.FormatExact(f.BaseRatePerSecond),
                    GrowthNum = f.GrowthNum,
                    GrowthDen = f.GrowthDen,
                };
            }

            Upgrades = new UpgradeEntry[def.Upgrades.Length];
            for (var i = 0; i < def.Upgrades.Length; i++)
            {
                var u = def.Upgrades[i];
                Upgrades[i] = new UpgradeEntry
                {
                    Name = u.Name,
                    Description = u.Description,
                    Cost = DecimalMath.FormatExact(u.Cost),
                    Kind = u.Kind,
                    TargetFacilityIndex = u.TargetFacilityIndex,
                    Value = u.Value,
                    RequiredFacilityOwned = u.RequiredFacilityOwned,
                };
            }
        }

        public IncrementalConfig ToConfig()
        {
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f)
            {
                throw new InvalidOperationException("Volume は 0〜1 の有限値である必要があります。");
            }

            var config = new IncrementalConfig
            {
                BaseClickPower = ParseRequired(BaseClickPower, nameof(BaseClickPower)),
                GoalAmount = ParseRequired(GoalAmount, nameof(GoalAmount)),
                MaxOfflineSeconds = MaxOfflineSeconds,
                MaxAmount = ParseRequired(MaxAmount, nameof(MaxAmount)),
                MaxOwned = MaxOwned,
                Facilities = new FacilityDef[Facilities?.Length ?? 0],
                Upgrades = new UpgradeDef[Upgrades?.Length ?? 0],
            };

            if (Facilities != null)
            {
                for (var i = 0; i < Facilities.Length; i++)
                {
                    var f = Facilities[i];
                    if (f == null) { throw new InvalidOperationException($"施設 {i} が未設定です。"); }
                    config.Facilities[i] = new FacilityDef
                    {
                        Name = f.Name,
                        BaseCost = ParseRequired(f.BaseCost, $"Facilities[{i}].BaseCost"),
                        BaseRatePerSecond = ParseRequired(f.BaseRatePerSecond, $"Facilities[{i}].BaseRatePerSecond"),
                        GrowthNum = f.GrowthNum,
                        GrowthDen = f.GrowthDen,
                    };
                }
            }

            if (Upgrades != null)
            {
                for (var i = 0; i < Upgrades.Length; i++)
                {
                    var u = Upgrades[i];
                    if (u == null) { throw new InvalidOperationException($"強化 {i} が未設定です。"); }
                    config.Upgrades[i] = new UpgradeDef
                    {
                        Name = u.Name,
                        Description = u.Description,
                        Cost = ParseRequired(u.Cost, $"Upgrades[{i}].Cost"),
                        Kind = u.Kind,
                        TargetFacilityIndex = u.TargetFacilityIndex,
                        Value = u.Value,
                        RequiredFacilityOwned = u.RequiredFacilityOwned,
                    };
                }
            }

            try
            {
                config.Validate();
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException(ex.Message, ex);
            }

            return config;
        }

        public void Validate() => ToConfig();

        private static decimal ParseRequired(string? raw, string label)
        {
            if (!DecimalMath.TryParseExact(raw, out var value))
            {
                throw new InvalidOperationException($"{label} の値 \"{raw}\" は 0 以上の整数文字列である必要があります。");
            }

            return value;
        }
    }
}
