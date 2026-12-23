using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SaveText;

namespace Game.Core
{
    /// <summary>
    /// 店のセーブ（行指向・末尾のチェックサム・規則の指紋の照合、移行はしない）。朝の始めにだけ書く。
    /// 中身はシード・日・値札・台帳の全ての行・過ぎた日の客の集計と、照合用の要約（資金・倉庫・棚）。
    /// 読み込みは台帳を 1 日目から当て直して状態を作り（<see cref="ShopRun.Replay"/>）、要約と一致するときだけ受け付ける（050）。
    /// </summary>
    public static class ShopSaveCodec
    {
        public const string Kind = "shop-064";
        public const int Version = 1;

        /// <summary>台帳の行数の上限（読み込みで資源を使い切らないため）。Core が 1 朝の取引数を制限して保証する値と同じ（書いたセーブは必ず読める）。</summary>
        public const int MaxEntries = ShopConfig.MaxLedgerEntries;

        /// <summary>台帳の 1 行の最長（改行を含む）：<c>e14419=3,13,9,99,99999,29</c>。数は検証を通る設定の最大の桁（1 回の数量 99・値段 99,999・客 30 人まで）。</summary>
        public const int LongestEntryChars = 26;

        /// <summary>台帳の外の行（見出し・要約・日ごとの客・チェックサム）の合計の上限。</summary>
        public const int OtherChars = 512;

        /// <summary>
        /// セーブファイルの大きさの上限（バイト）。検証を通る設定で最も長いセーブを、読める中で最も大きい書き方
        /// （行ごとに CR が 1 文字増え、1 文字 4 バイトの UTF-32 で、BOM が 4 バイト）にしても収まる。CR の分は、台帳の外の行では <see cref="OtherChars"/> に含める。
        /// </summary>
        public const int MaxFileBytes = 4 + (4 * (((LongestEntryChars + 1) * MaxEntries) + OtherChars));

        public static string Encode(ShopRun s)
        {
            if (s == null) { throw new ArgumentNullException(nameof(s)); }
            if (s.Phase != Phase.Morning) { throw new InvalidOperationException("セーブは朝の始めにだけ書きます"); }
            foreach (var e in s.Ledger.Entries)
            {
                if (e.Day >= s.Day) { throw new InvalidOperationException("今日の取引がある朝はセーブしません（朝の始めにだけ書く）"); }
            }

            if (s.Ledger.Count > MaxEntries) { throw new InvalidOperationException($"台帳の行数 {s.Ledger.Count} が読み込める上限 {MaxEntries} を超えます"); }

            var b = new StringBuilder();
            b.Append(SaveLines.Header(Kind, Version, s.Rules.Fingerprint));
            b.Append(SaveLines.Line("seed", SaveLines.Num(s.Seed)));
            b.Append(SaveLines.Line("day", SaveLines.Num(s.Day)));
            b.Append(SaveLines.Line("funds", SaveLines.Num(s.Funds)));
            b.Append(SaveLines.Line("tags", Join(s.Tags)));
            b.Append(SaveLines.Line("warehouse", Join(s.Warehouse)));
            b.Append(SaveLines.Line("shelf", Join(s.Shelf)));
            b.Append(SaveLines.Line("entries", SaveLines.Num(s.Ledger.Count)));
            foreach (var e in s.Ledger.Entries)
            {
                b.Append(SaveLines.Line(EntryKey(e.Seq), Join(new[] { (int)e.Kind, e.Day, e.Item, e.Quantity, e.UnitPrice, e.Visitor })));
            }

            for (int d = 1; d < s.Day; d++)
            {
                var st = s.Stats[d - 1];
                b.Append(SaveLines.Line(StatsKey(d), Join(new[] { st.Browsed, st.Walked })));
            }

            return SaveLines.Sign(b.ToString());
        }

        public static bool TryDecode(ShopRules rules, string? text, out ShopRun? state, out SaveError? error)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            state = null;
            if (!SaveLines.TryOpen(text, Kind, Version, rules.Fingerprint, out var map, out error)) { return false; }
            if (!SaveLines.TryInt(map, "seed", out var seed, out error)) { return false; }
            if (!SaveLines.TryInt(map, "day", 1, rules.Days, out var day, out error)) { return false; }
            if (!SaveLines.TryLong(map, "funds", out var funds, out error)) { return false; }
            if (!SaveLines.TryInt(map, "entries", 0, MaxEntries, out var count, out error)) { return false; }

            var expectedKeys = 3 + 7 + count + (day - 1);
            if (map.Count != expectedKeys) { return SaveLines.Fail(SaveErrorKind.Invalid, $"項目の数が違います（{map.Count}、{expectedKeys}）", out error); }
            if (!TryInts(map, "tags", ShopConfig.ItemCount, out var tags, out error)) { return false; }
            if (!TryInts(map, "warehouse", ShopConfig.ItemCount, out var warehouse, out error)) { return false; }
            if (!TryInts(map, "shelf", ShopConfig.ItemCount, out var shelf, out error)) { return false; }

            var entries = new List<LedgerEntry>(count);
            for (int i = 0; i < count; i++)
            {
                if (!TryInts(map, EntryKey(i), 6, out var f, out error)) { return false; }
                if (f[0] < 0 || f[0] > (int)EntryKind.Sale) { return SaveLines.Fail(SaveErrorKind.Invalid, $"台帳の {i} 行目の種類 {f[0]} がありません", out error); }
                entries.Add(new LedgerEntry(i, (EntryKind)f[0], f[1], f[2], f[3], f[4], f[5]));
            }

            var s = ShopRun.Replay(rules, seed, day, entries, out var replayError);
            if (s == null) { return SaveLines.Fail(SaveErrorKind.Invalid, "台帳を当て直せません：" + replayError, out error); }

            for (int d = 1; d < day; d++)
            {
                if (!TryInts(map, StatsKey(d), 2, out var st, out error)) { return false; }
                if (!s.RestoreVisitorStats(d, st[0], st[1], out var statsError)) { return SaveLines.Fail(SaveErrorKind.Invalid, statsError, out error); }
            }

            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                var t = tags[i];
                if (t < ShopConfig.MinTag || t > ShopConfig.MaxTag || t % ShopConfig.TagStep != 0)
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, $"値札 {t} が範囲の外です", out error);
                }

                s.RestoreTag(i, t);
                if (s.Warehouse[i] != warehouse[i] || s.Shelf[i] != shelf[i])
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, $"品 {i} の在庫（倉庫 {warehouse[i]}・棚 {shelf[i]}）が台帳から求めた数（{s.Warehouse[i]}・{s.Shelf[i]}）と合いません", out error);
                }
            }

            if (s.Funds != funds) { return SaveLines.Fail(SaveErrorKind.Invalid, $"資金 {funds} が台帳から求めた額 {s.Funds} と合いません", out error); }
            state = s;
            error = null;
            return true;
        }

        private static string EntryKey(int i) => "e" + i.ToString(CultureInfo.InvariantCulture);

        private static string StatsKey(int day) => "s" + day.ToString(CultureInfo.InvariantCulture);

        private static string Join(IReadOnlyList<int> values)
        {
            var b = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) { b.Append(','); }
                b.Append(SaveLines.Num(values[i]));
            }

            return b.ToString();
        }

        private static bool TryInts(Dictionary<string, string> map, string key, int length, out int[] values, out SaveError? error)
        {
            values = Array.Empty<int>();
            if (!SaveLines.TryString(map, key, out var raw, out error)) { return false; }
            var parts = raw.Split(',');
            if (parts.Length != length) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の値の数 {parts.Length} が {length} ではありません", out error); }
            var result = new int[length];
            for (int i = 0; i < length; i++)
            {
                var one = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = parts[i] };
                if (!SaveLines.TryInt(one, key, out result[i], out error)) { return false; }
            }

            values = result;
            return true;
        }
    }
}
