using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using IntGeometry;
using SaveText;

namespace Game.Core
{
    /// <summary>
    /// 家のセーブ（1 枠・行指向のテキスト、save-text）。保存するのは依頼・使った額・床・辺・家具（番号・種類・位置・向き）・次の番号で、取り消しの履歴は保存しない。
    /// 読み込みは空の家に保存した内容を受付（<see cref="Builder.Apply"/>）で床 → 壁 → 扉・窓 → 家具の順に 1 つずつ当て直し、
    /// 1 つでも拒否されたら理由付きで読まない（規則に合わない家を作らない）。最後に使った額と次の番号が保存値と一致するかも確かめる。
    /// </summary>
    public static class HouseSaveCodec
    {
        public const string Kind = "house";
        public const int Version = 1;

        /// <summary>
        /// ファイルの大きさの上限（バイト）。敷地が 16 × 12 マスに決まっているので、書けるセーブは最大 5,712 文字（ASCII）。
        /// 読めるファイルは、項目の数と数の書き方を 1 通りに限るので、改行を CRLF・文字コードを UTF-32 にしても 24 KB に届かない。
        /// </summary>
        public const int MaxFileBytes = 64 * 1024;

        public static string Encode(Builder builder)
        {
            if (builder == null) { throw new ArgumentNullException(nameof(builder)); }
            var h = builder.House;
            var b = new StringBuilder();
            b.Append(SaveLines.Header(Kind, Version, builder.Rules.Fingerprint));
            b.Append(SaveLines.Line("brief", SaveLines.Num(builder.BriefIndex)));
            b.Append(SaveLines.Line("spent", SaveLines.Num(builder.Spent)));
            b.Append(SaveLines.Line("next", SaveLines.Num(h.NextId)));
            var floor = new StringBuilder(Lot.CellCount);
            for (var i = 0; i < Lot.CellCount; i++) { floor.Append((char)('0' + (int)h.FloorAt(i))); }
            b.Append(SaveLines.Line("floor", floor.ToString()));
            var edges = new StringBuilder(Lot.EdgeCount);
            for (var i = 0; i < Lot.EdgeCount; i++) { edges.Append((char)('0' + (int)h.EdgeAt(i))); }
            b.Append(SaveLines.Line("edges", edges.ToString()));
            b.Append(SaveLines.Line("pieces", SaveLines.Num(h.Pieces.Count)));
            for (var i = 0; i < h.Pieces.Count; i++)
            {
                var p = h.Pieces[i];
                b.Append(SaveLines.Line(PieceKey(i), string.Join(",", SaveLines.Num(p.Id), SaveLines.Num(p.Kind), SaveLines.Num(p.Origin.X), SaveLines.Num(p.Origin.Y), SaveLines.Num(p.Rotation))));
            }

            return SaveLines.Sign(b.ToString());
        }

        public static bool TryDecode(HouseRules rules, string? text, out Builder? builder, out SaveError? error)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            builder = null;
            if (!SaveLines.TryOpen(text, Kind, Version, rules.Fingerprint, out var map, out error)) { return false; }
            if (!SaveLines.TryInt(map, "brief", 0, rules.Briefs.Count - 1, out var brief, out error)) { return false; }
            if (!SaveLines.TryLong(map, "spent", out var spent, out error)) { return false; }
            if (!SaveLines.TryInt(map, "next", 1, House.MaxPieceId + 1, out var next, out error)) { return false; }
            if (!SaveLines.TryInt(map, "pieces", 0, Lot.CellCount, out var count, out error)) { return false; }
            if (!Digits(map, "floor", Lot.CellCount, (int)FloorKind.Tatami, out var floor, out error)) { return false; }
            if (!Digits(map, "edges", Lot.EdgeCount, (int)EdgeFill.Window, out var edges, out error)) { return false; }
            const int fixedKeys = 9; // kind・version・fingerprint・brief・spent・next・floor・edges・pieces（チェックサムの行は含まない）
            if (map.Count != fixedKeys + count) { return SaveLines.Fail(SaveErrorKind.Invalid, $"項目の数が違います（{map.Count}）", out error); }

            var pieces = new List<Piece>();
            for (var i = 0; i < count; i++)
            {
                if (!SaveLines.TryString(map, PieceKey(i), out var raw, out error)) { return false; }
                var parts = raw.Split(',');
                if (parts.Length != 5) { return SaveLines.Fail(SaveErrorKind.Syntax, $"家具 {i + 1} の書式が違います", out error); }
                var v = new int[5];
                for (var j = 0; j < 5; j++)
                {
                    if (!int.TryParse(parts[j], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[j]) || SaveLines.Num(v[j]) != parts[j])
                    {
                        return SaveLines.Fail(SaveErrorKind.Syntax, $"家具 {i + 1} の値 {parts[j]} は整数ではありません", out error);
                    }
                }

                if (v[0] < 1 || v[0] > House.MaxPieceId) { return SaveLines.Fail(SaveErrorKind.Invalid, $"家具 {i + 1} の番号 {v[0]} は 1〜{House.MaxPieceId}", out error); }
                pieces.Add(new Piece(v[0], v[1], new Vec2i(v[2], v[3]), v[4]));
            }

            var b = new Builder(rules, brief);
            for (var i = 0; i < Lot.CellCount; i++)
            {
                if (floor[i] == 0) { continue; }
                var c = Lot.CellAt(i);
                if (!Put(b, Command.PaintFloor(c, c, (FloorKind)floor[i]), $"床 {c}", out error)) { return false; }
            }

            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                if (edges[i] == 0) { continue; }
                var e = Edge.FromIndex(i);
                var from = new Vec2i(e.X, e.Y);
                var to = e.IsVertical ? new Vec2i(e.X, e.Y + 1) : new Vec2i(e.X + 1, e.Y);
                if (!Put(b, Command.BuildWalls(from, to), $"壁 {e}", out error)) { return false; }
            }

            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                if (edges[i] <= (int)EdgeFill.Wall) { continue; }
                var e = Edge.FromIndex(i);
                var cmd = edges[i] == (int)EdgeFill.Door ? Command.PlaceDoor(e) : Command.PlaceWindow(e);
                if (!Put(b, cmd, $"扉・窓 {e}", out error)) { return false; }
            }

            foreach (var p in pieces)
            {
                if (!Put(b, Command.PlaceFurnitureAs(p.Id, p.Kind, p.Origin, p.Rotation), $"家具 #{p.Id}", out error)) { return false; }
            }

            if (b.Spent != spent) { return SaveLines.Fail(SaveErrorKind.Invalid, $"使った額が合いません（{spent}、配置から {b.Spent}）", out error); }
            if (next <= MaxId(b.House)) { return SaveLines.Fail(SaveErrorKind.Invalid, $"次の番号 {next} が置いた家具の番号以下です", out error); }
            b.House.NextId = next;
            b.ClearHistory();
            builder = b;
            error = null;
            return true;
        }

        private static string PieceKey(int i) => "piece." + SaveLines.Num(i);

        private static int MaxId(House h)
        {
            var max = 0;
            foreach (var p in h.Pieces) { max = Math.Max(max, p.Id); }
            return max;
        }

        private static bool Put(Builder b, Command c, string what, out SaveError? error)
        {
            var r = b.Apply(c);
            if (r == Refusal.None)
            {
                error = null;
                return true;
            }

            return SaveLines.Fail(SaveErrorKind.Invalid, $"{what} を置けません（{r}）", out error);
        }

        private static bool Digits(Dictionary<string, string> map, string key, int length, int max, out int[] values, out SaveError? error)
        {
            values = new int[length];
            if (!SaveLines.TryString(map, key, out var s, out error)) { return false; }
            if (s.Length != length) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の長さが違います（{s.Length}、{length}）", out error); }
            for (var i = 0; i < length; i++)
            {
                var d = s[i] - '0';
                if (d < 0 || d > max) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の {i + 1} 文字目 {s[i]} は 0〜{max}", out error); }
                values[i] = d;
            }

            return true;
        }
    }
}
