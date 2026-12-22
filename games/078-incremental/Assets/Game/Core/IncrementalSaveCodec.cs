using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SaveText;

namespace Game.Core
{
    /// <summary>
    /// save-text（行指向テキスト＋チェックサム）による 1 枠セーブコーデック。
    /// 数値はすべて整数 decimal の 1 対 1 文字列で保存し、読み込み時に購入費用の保存則を含む不変条件を検証する。
    /// </summary>
    public static class IncrementalSaveCodec
    {
        public const string Kind = "incremental";
        public const int Version = 1;

        /// <summary>
        /// ファイルの大きさの上限（バイト）。項目の数と数の書き方が 1 通りに決まっているので、読めるセーブは最長でも 400 文字に届かない。
        /// 改行を CRLF・文字コードを UTF-32 にしても収まる。超えるファイルは読まずに「読めない」とする。
        /// </summary>
        public const int MaxFileBytes = 4 * 1024;

        public static string Encode(IncrementalGame game)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }

            var b = new StringBuilder();
            b.Append(SaveLines.Header(Kind, Version, game.Fingerprint));
            b.Append(SaveLines.Line("balance", DecimalMath.FormatExact(game.Balance)));
            b.Append(SaveLines.Line("total_produced", DecimalMath.FormatExact(game.TotalProduced)));
            b.Append(SaveLines.Line("prod_rem", DecimalMath.FormatExact(game.ProductionRemainder)));
            b.Append(SaveLines.Line("online_ticks", SaveLines.Num(game.OnlineTicks)));
            b.Append(SaveLines.Line("offline_seconds", SaveLines.Num(game.OfflineSeconds)));
            b.Append(SaveLines.Line("clicks", SaveLines.Num(game.TotalClicks)));
            b.Append(SaveLines.Line("last_saved_utc", SaveLines.Num(game.LastSavedUtcSeconds)));
            b.Append(SaveLines.Line("goal_reached", game.IsGoalReached ? "1" : "0"));

            var ownedParts = new string[IncrementalConfig.FacilityCount];
            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                ownedParts[i] = SaveLines.Num(game.OwnedCount(i));
            }

            b.Append(SaveLines.Line("owned", string.Join(",", ownedParts)));

            var upg = new StringBuilder(IncrementalConfig.UpgradeCount);
            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                upg.Append(game.IsUpgradePurchased(i) ? '1' : '0');
            }

            b.Append(SaveLines.Line("upgrades", upg.ToString()));
            return SaveLines.Sign(b.ToString());
        }

        public static bool TryDecode(IncrementalConfig config, string? raw, out IncrementalGame? game, out SaveError? error) =>
            TryDecode(IncrementalRules.From(config), raw, out game, out error);

        public static bool TryDecode(IncrementalRules rules, string? raw, out IncrementalGame? game, out SaveError? error)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            game = null;

            if (!SaveLines.TryOpen(raw, Kind, Version, rules.Fingerprint, out var map, out error)) { return false; }

            const int expectedKeyCount = 13; // kind, version, fingerprint + 10 項目
            if (map.Count != expectedKeyCount)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, $"項目の数が違います（{map.Count}）", out error);
            }

            if (!TryDecimal(map, "balance", rules.MaxAmount, out var balance, out error)) { return false; }
            if (!TryDecimal(map, "total_produced", rules.MaxAmount, out var totalProduced, out error)) { return false; }
            if (!TryDecimal(map, "prod_rem", IncrementalConfig.TickRate - 1, out var prodRem, out error)) { return false; }
            if (!SaveLines.TryLong(map, "online_ticks", out var onlineTicks, out error)) { return false; }
            if (!SaveLines.TryLong(map, "offline_seconds", out var offlineSeconds, out error)) { return false; }
            if (!SaveLines.TryLong(map, "clicks", out var clicks, out error)) { return false; }
            if (!SaveLines.TryLong(map, "last_saved_utc", out var lastSavedUtc, out error)) { return false; }
            if (!SaveLines.TryInt(map, "goal_reached", 0, 1, out var goalReachedInt, out error)) { return false; }

            if (onlineTicks < 0 || offlineSeconds < 0 || clicks < 0 || lastSavedUtc < 0)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, "時間または回数が負です", out error);
            }

            if (balance > totalProduced)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, "残高が累計生産量を超えています", out error);
            }

            var goalReached = goalReachedInt == 1;
            var expectedGoal = totalProduced >= rules.GoalAmount;
            if (goalReached != expectedGoal)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, "目標到達フラグと累計生産量が一致しません", out error);
            }

            if (!SaveLines.TryString(map, "owned", out var ownedRaw, out error)) { return false; }
            var ownedParts = ownedRaw.Split(',');
            if (ownedParts.Length != IncrementalConfig.FacilityCount)
            {
                return SaveLines.Fail(SaveErrorKind.Syntax, "施設数の書式が違います", out error);
            }

            var owned = new int[IncrementalConfig.FacilityCount];
            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                if (!int.TryParse(ownedParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var count)
                    || SaveLines.Num(count) != ownedParts[i])
                {
                    return SaveLines.Fail(SaveErrorKind.Syntax, $"施設 {i} の所持数が整数ではありません", out error);
                }

                if (count < 0 || count > rules.MaxOwned)
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, $"施設 {i} の所持数が範囲外です", out error);
                }

                owned[i] = count;
            }

            if (!SaveLines.TryString(map, "upgrades", out var upgRaw, out error)) { return false; }
            if (upgRaw.Length != IncrementalConfig.UpgradeCount)
            {
                return SaveLines.Fail(SaveErrorKind.Syntax, "強化ビット列の長さが違います", out error);
            }

            var upgrades = new bool[IncrementalConfig.UpgradeCount];
            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                var ch = upgRaw[i];
                if (ch != '0' && ch != '1')
                {
                    return SaveLines.Fail(SaveErrorKind.Syntax, $"強化 {i} の値が 0/1 ではありません", out error);
                }

                upgrades[i] = ch == '1';
                if (upgrades[i])
                {
                    var def = rules.UpgradeAt(i);
                    if (def.RequiredFacilityOwned > 0 && def.TargetFacilityIndex >= 0 && owned[def.TargetFacilityIndex] < def.RequiredFacilityOwned)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"強化 {i} の解放条件を満たしていません", out error);
                    }
                }
            }

            // 購入費用の保存則を検証（TotalProduced 未飽和時は TotalProduced == Balance + 施設購入費 + 強化購入費）
            var totalSpent = ComputeTotalExpenses(rules, owned, upgrades, out var expensesExceededMax);
            if (totalProduced < rules.MaxAmount)
            {
                if (expensesExceededMax || totalSpent > totalProduced || (totalProduced - totalSpent) != balance)
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, "残高と購入費用の合計が累計生産量と一致しません", out error);
                }
            }

            game = IncrementalGame.Restore(
                rules,
                balance,
                totalProduced,
                prodRem,
                onlineTicks,
                offlineSeconds,
                clicks,
                lastSavedUtc,
                goalReached,
                owned,
                upgrades);
            error = null;
            return true;
        }

        private static decimal ComputeTotalExpenses(IncrementalRules rules, int[] owned, bool[] upgrades, out bool exceededMax)
        {
            exceededMax = false;
            var total = 0m;
            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                var def = rules.FacilityAt(i);
                for (var k = 0; k < owned[i]; k++)
                {
                    var cost = DecimalMath.ComputeFacilityCost(def.BaseCost, def.GrowthNum, def.GrowthDen, k, rules.MaxAmount);
                    if (total > rules.MaxAmount - cost)
                    {
                        exceededMax = true;
                        return rules.MaxAmount;
                    }

                    total += cost;
                }
            }

            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                if (!upgrades[i]) { continue; }
                var cost = rules.UpgradeAt(i).Cost;
                if (total > rules.MaxAmount - cost)
                {
                    exceededMax = true;
                    return rules.MaxAmount;
                }

                total += cost;
            }

            return DecimalMath.NormalizeWhole(total);
        }

        private static bool TryDecimal(Dictionary<string, string> map, string key, decimal max, out decimal value, out SaveError? error)
        {
            value = 0m;
            if (!SaveLines.TryString(map, key, out var raw, out error)) { return false; }
            if (!DecimalMath.TryParseExact(raw, out value))
            {
                return SaveLines.Fail(SaveErrorKind.Syntax, $"キー {key} の値 {raw} は整数 decimal ではありません", out error);
            }

            if (value > max)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の値が上限を超えています", out error);
            }

            error = null;
            return true;
        }
    }
}
