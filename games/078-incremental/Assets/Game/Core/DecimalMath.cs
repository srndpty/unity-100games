using System;
using System.Globalization;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 放置インクリメンタル用の十進整数演算と表示整形。
    /// Core では float / double / Math.Pow を使わず、すべて整数 decimal（上限 MaxAmount）で決定論的に計算する。
    /// </summary>
    public static class DecimalMath
    {
        /// <summary>通貨・累計生産量の上限（10^21 = 10 垓）。decimal の最大値（約 7.9×10^28）に対して十分な余裕を残す。</summary>
        public const decimal MaxAmount = 1_000_000_000_000_000_000_000m;

        private static readonly string[] _suffixes = { "", "K", "M", "B", "T", "Qa", "Qi", "Sx" };

        public static bool IsWholeNonNegative(decimal value) => value >= 0m && decimal.Truncate(value) == value;

        /// <summary>負でない整数 decimal の末尾スケールを 0 に正規化する。</summary>
        public static decimal NormalizeWhole(decimal value)
        {
            if (!IsWholeNonNegative(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "0 以上の整数 decimal が必要です。");
            }

            if (value == 0m) { return 0m; }
            var bits = decimal.GetBits(value);
            var scale = (bits[3] >> 16) & 0x7F;
            if (scale == 0) { return value; }
            return decimal.Parse(value.ToString("0", CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        /// <summary>上限 maxAmount で飽和する非負整数加算。</summary>
        public static decimal SaturatingAdd(decimal a, decimal b, decimal maxAmount)
        {
            a = NormalizeWhole(a);
            b = NormalizeWhole(b);
            if (a >= maxAmount) { return maxAmount; }
            if (b >= maxAmount - a) { return maxAmount; }
            return NormalizeWhole(a + b);
        }

        /// <summary>上限 maxAmount で飽和する非負整数乗算。</summary>
        public static decimal SaturatingMultiply(decimal a, decimal b, decimal maxAmount)
        {
            a = NormalizeWhole(a);
            b = NormalizeWhole(b);
            if (a == 0m || b == 0m) { return 0m; }
            if (a > maxAmount / b) { return maxAmount; }
            return NormalizeWhole(a * b);
        }

        /// <summary>
        /// 施設価格の計算。owned 回だけ Ceiling(cost * growthNum / growthDen) を繰り返す。
        /// 途中で maxAmount を超えたら maxAmount で飽和する。
        /// </summary>
        public static decimal ComputeFacilityCost(decimal baseCost, int growthNum, int growthDen, int owned, decimal maxAmount)
        {
            if (owned < 0) { throw new ArgumentOutOfRangeException(nameof(owned)); }
            if (growthNum <= 0 || growthDen <= 0) { throw new ArgumentOutOfRangeException(nameof(growthNum)); }

            var cost = NormalizeWhole(baseCost);
            if (cost > maxAmount) { return maxAmount; }

            var num = (decimal)growthNum;
            var den = (decimal)growthDen;
            for (var i = 0; i < owned; i++)
            {
                // cost <= maxAmount かつ maxAmount * growthNum <= decimal.MaxValue が設定検証で保証される
                var scaled = cost * num;
                var next = (scaled + den - 1m) / den;
                next = NormalizeWhole(decimal.Truncate(next));
                if (next <= cost && growthNum > growthDen)
                {
                    next = cost + 1m;
                }

                if (next >= maxAmount) { return maxAmount; }
                cost = next;
            }

            return cost;
        }

        /// <summary>セーブ用の厳密な整数表現（先頭ゼロ・符号・小数点なし）。</summary>
        public static string FormatExact(decimal value) => NormalizeWhole(value).ToString("0", CultureInfo.InvariantCulture);

        /// <summary>FormatExact と 1 対 1 に対応する厳密パース。</summary>
        public static bool TryParseExact(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrEmpty(text)) { return false; }
            if (!decimal.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) { return false; }
            if (!IsWholeNonNegative(parsed)) { return false; }
            var normalized = NormalizeWhole(parsed);
            if (FormatExact(normalized) != text) { return false; }
            value = normalized;
            return true;
        }

        /// <summary>
        /// UI 表示用の短縮文字列（小数第 2 位切り捨て）。
        /// 購入可否は表示文字列ではなく厳密な整数 decimal 残高で判定する。
        /// </summary>
        public static string FormatShort(decimal value)
        {
            var v = NormalizeWhole(value);
            if (v < 1000m) { return FormatExact(v); }

            var unitIndex = 0;
            var divisor = 1m;
            while (unitIndex + 1 < _suffixes.Length && v / divisor >= 1000m)
            {
                divisor *= 1000m;
                unitIndex++;
            }

            // 小数第 2 位まで切り捨てて表示（v * 100 / divisor の整数部を使用）
            var whole = decimal.Truncate(v / divisor);
            var rem = v - whole * divisor;
            var hundredths = decimal.Truncate(rem * 100m / divisor);
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}.{1:00}{2}",
                whole.ToString("0", CultureInfo.InvariantCulture),
                (int)hundredths,
                _suffixes[unitIndex]);
        }

        /// <summary>正規化済み整数 decimal を StateHash に混ぜる。</summary>
        public static void Mix(ref StateHash hash, decimal value)
        {
            var normalized = NormalizeWhole(value);
            var bits = decimal.GetBits(normalized);
            hash.Mix(bits[0]);
            hash.Mix(bits[1]);
            hash.Mix(bits[2]);
            hash.Mix(bits[3]);
        }
    }
}
