using System;
using System.Collections.Generic;
using System.Text;
using SaveText;

namespace Game.Core
{
    /// <summary>
    /// 農場のセーブ（行指向・末尾のチェックサム・規則の指紋の照合、移行はしない）。
    /// 全てのマスと持ち物・人物・帳簿を書き、読み込みは範囲と整合を全て確かめて理由付きで拒否する。
    /// 終わった試合は書かない（結果の画面ではセーブを消す）。
    /// </summary>
    public static class FarmSaveCodec
    {
        public const string Kind = "farm-061";
        public const int Version = 2;

        /// <summary>
        /// セーブファイルの大きさの上限（バイト）。検証を通る設定で最も長いセーブを、読める中で最も大きい書き方（CRLF・UTF-32・BOM）にしても収まる。
        /// </summary>
        public const int MaxFileBytes = 8 * 1024;

        /// <summary>読み込む Tick の上限（60 Tick/秒で 500 年余り。以後の Step で桁あふれしない）。</summary>
        public const long MaxTick = 1_000_000_000_000L;

        public static string Encode(FarmState s)
        {
            if (s == null) { throw new ArgumentNullException(nameof(s)); }
            if (s.Finished) { throw new InvalidOperationException("終わった試合はセーブしません"); }
            var b = new StringBuilder();
            b.Append(SaveLines.Header(Kind, Version, s.Rules.Fingerprint));
            void L(string key, long v) => b.Append(SaveLines.Line(key, SaveLines.Num(v)));
            L("seed", s.Seed);
            L("day", s.Day);
            L("money", s.Money);
            L("energy", s.Energy);
            L("tick", s.Tick);
            L("tool", (int)s.Tool);
            L("seedChoice", s.SeedChoice);
            var f = s.Farmer;
            b.Append(SaveLines.Line("farmer", Join(f.X, f.Y, f.FromX, f.FromY, (int)f.Facing, f.StepLeft, f.PrevHeld, f.HoldTicks, f.Committed ? 1 : 0, f.UseQueued ? 1 : 0)));
            b.Append(SaveLines.Line("seeds", Join(s.SeedsArray)));
            b.Append(SaveLines.Line("produce", Join(s.ProduceArray)));
            b.Append(SaveLines.Line("bin", Join(s.BinArray)));
            b.Append(SaveLines.Line("sales", Join(s.SalesArray)));
            b.Append(SaveLines.Line("seedCost", Join(s.SeedCostArray)));
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) != Ground.Field) { continue; }
                    var p = s.PlotAt(x, y);
                    b.Append(SaveLines.Line(PlotKey(x, y), Join(p.Tilled ? 1 : 0, p.Watered ? 1 : 0, p.Crop, p.Growth, p.Regrow, p.LastGrownDay)));
                }
            }

            return SaveLines.Sign(b.ToString());
        }

        public static bool TryDecode(FarmRules rules, string? text, out FarmState? state, out SaveError? error)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            state = null;
            if (!SaveLines.TryOpen(text, Kind, Version, rules.Fingerprint, out var map, out error)) { return false; }

            int expectedKeys = 3 + 7 + 6 + FarmMap.FieldCellCount;
            if (map.Count != expectedKeys) { return SaveLines.Fail(SaveErrorKind.Invalid, $"項目の数が違います（{map.Count}、{expectedKeys}）", out error); }
            if (!SaveLines.TryInt(map, "seed", out var seed, out error)) { return false; }
            if (!SaveLines.TryInt(map, "day", 1, rules.Days, out var day, out error)) { return false; }
            if (!SaveLines.TryLong(map, "money", out var money, out error)) { return false; }
            if (money < 0 || money > FarmConfig.MaxMoney) { return SaveLines.Fail(SaveErrorKind.Invalid, $"所持金 {money} が範囲の外です", out error); }
            if (!SaveLines.TryInt(map, "energy", 0, rules.MaxEnergy, out var energy, out error)) { return false; }
            if (!SaveLines.TryLong(map, "tick", out var tick, out error)) { return false; }
            if (tick < 0 || tick > MaxTick) { return SaveLines.Fail(SaveErrorKind.Invalid, $"Tick {tick} が範囲の外です", out error); }
            if (!SaveLines.TryInt(map, "tool", 0, (int)Tool.Seeds, out var tool, out error)) { return false; }
            if (!SaveLines.TryInt(map, "seedChoice", 0, FarmConfig.CropCount - 1, out var seedChoice, out error)) { return false; }

            var s = new FarmState(rules, seed)
            {
                Day = day,
                Money = money,
                Energy = energy,
                Tick = tick,
                Tool = (Tool)tool,
                SeedChoice = seedChoice,
            };

            if (!TryFarmer(map, rules, s.Farmer, out error)) { return false; }
            if (!TryCounts(map, "seeds", s.SeedsArray, out error)) { return false; }
            if (!TryCounts(map, "produce", s.ProduceArray, out error)) { return false; }
            if (!TryCounts(map, "bin", s.BinArray, out error)) { return false; }
            if (!TryLedger(map, "sales", s.SalesArray, day, out error)) { return false; }
            if (!TryLedger(map, "seedCost", s.SeedCostArray, day, out error)) { return false; }
            if (!TryBalance(rules, s.SalesArray, s.SeedCostArray, day, money, out error)) { return false; }

            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) != Ground.Field) { continue; }
                    if (!TryPlot(map, rules, x, y, day, out var plot, out error)) { return false; }
                    s.SetPlot(FarmMap.Index(x, y), plot);
                }
            }

            state = s;
            error = null;
            return true;
        }

        /// <summary>
        /// 帳簿から所持金を作り直して照合する。日ごとに「種代を払う（その日に払える額まで）→ 過ぎた夜なら売上を足す（上限で切り詰め）」と進める。
        /// 売上は夜にだけ入るので、その日の種代はその日の始めの所持金を超えない。
        /// </summary>
        private static bool TryBalance(FarmRules rules, long[] sales, long[] seedCost, int day, long money, out SaveError? error)
        {
            long m = rules.StartMoney;
            for (int d = 1; d <= day; d++)
            {
                if (seedCost[d - 1] > m) { return SaveLines.Fail(SaveErrorKind.Invalid, $"{d} 日目の種代 {seedCost[d - 1]} がその日の所持金 {m} を超えます", out error); }
                m -= seedCost[d - 1];
                if (d < day) { m = Math.Min(FarmConfig.MaxMoney, m + sales[d - 1]); }
            }

            if (m != money) { return SaveLines.Fail(SaveErrorKind.Invalid, $"所持金 {money} が帳簿から求めた額 {m} と合いません", out error); }
            error = null;
            return true;
        }

        private static string PlotKey(int x, int y) => $"plot.{x}.{y}";

        private static string Join(params int[] values) => string.Join(",", Array.ConvertAll(values, v => SaveLines.Num(v)));

        private static string Join(long[] values) => string.Join(",", Array.ConvertAll(values, v => SaveLines.Num(v)));

        private static bool TryList(Dictionary<string, string> map, string key, int count, out long[] values, out SaveError? error)
        {
            values = Array.Empty<long>();
            if (!SaveLines.TryString(map, key, out var raw, out error)) { return false; }
            var parts = raw.Split(',');
            if (parts.Length != count) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の値の数が違います（{parts.Length}、{count}）", out error); }
            values = new long[count];
            for (int i = 0; i < count; i++)
            {
                var one = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = parts[i] };
                if (!SaveLines.TryLong(one, key, out values[i], out error)) { return false; }
            }

            return true;
        }

        private static bool TryCounts(Dictionary<string, string> map, string key, int[] into, out SaveError? error)
        {
            if (!TryList(map, key, into.Length, out var v, out error)) { return false; }
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] < 0 || v[i] > FarmConfig.MaxStack) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の {i + 1} 番目 {v[i]} が範囲の外です", out error); }
                into[i] = (int)v[i];
            }

            return true;
        }

        private static bool TryLedger(Dictionary<string, string> map, string key, long[] into, int day, out SaveError? error)
        {
            if (!TryList(map, key, into.Length, out var v, out error)) { return false; }
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] < 0 || v[i] > FarmConfig.MaxMoney) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} の {i + 1} 日目 {v[i]} が範囲の外です", out error); }

                // 売上は過ぎた夜にだけ、種代は今日までにだけある
                bool future = key == "sales" ? i + 1 >= day : i + 1 > day;
                if (future && v[i] != 0) { return SaveLines.Fail(SaveErrorKind.Invalid, $"キー {key} にまだ来ていない {i + 1} 日目の値があります", out error); }
                into[i] = v[i];
            }

            return true;
        }

        private static bool TryFarmer(Dictionary<string, string> map, FarmRules rules, Farmer f, out SaveError? error)
        {
            if (!TryList(map, "farmer", 10, out var v, out error)) { return false; }
            int x = (int)v[0], y = (int)v[1], fx = (int)v[2], fy = (int)v[3];
            bool InMap(long a, long b) => a >= 0 && b >= 0 && a < FarmMap.Width && b < FarmMap.Height;
            if (!InMap(v[0], v[1]) || !FarmMap.Walkable(x, y)) { return SaveLines.Fail(SaveErrorKind.Invalid, "人物の位置が歩けるマスではありません", out error); }
            if (!InMap(v[2], v[3]) || !FarmMap.Walkable(fx, fy)) { return SaveLines.Fail(SaveErrorKind.Invalid, "人物の歩き始めの位置が歩けるマスではありません", out error); }
            if (v[4] < 0 || v[4] > (int)Dir.Left) { return SaveLines.Fail(SaveErrorKind.Invalid, "人物の向きが不正です", out error); }
            if (v[5] < 0 || v[5] > rules.StepTicks) { return SaveLines.Fail(SaveErrorKind.Invalid, "歩きの残り Tick が範囲の外です", out error); }
            long dist = Math.Abs(v[0] - v[2]) + Math.Abs(v[1] - v[3]);
            if (dist > 1 || (v[5] > 0 && dist != 1)) { return SaveLines.Fail(SaveErrorKind.Invalid, "人物の歩きの途中の位置が合いません", out error); }
            if (v[6] < Farmer.NoDir || v[6] > (int)Dir.Left) { return SaveLines.Fail(SaveErrorKind.Invalid, "押していた方向が不正です", out error); }
            if (v[7] < 0 || v[7] > FarmState.MaxHoldTicks) { return SaveLines.Fail(SaveErrorKind.Invalid, "押し続けた Tick が範囲の外です", out error); }
            if (v[8] != 0 && v[8] != 1) { return SaveLines.Fail(SaveErrorKind.Invalid, "歩く印が不正です", out error); }
            if (v[9] != 0 && (v[9] != 1 || v[5] == 0)) { return SaveLines.Fail(SaveErrorKind.Invalid, "先行入力の印が不正です（歩いている途中だけ持てる）", out error); }
            f.X = x;
            f.Y = y;
            f.FromX = fx;
            f.FromY = fy;
            f.Facing = (Dir)v[4];
            f.StepLeft = (int)v[5];
            f.PrevHeld = (int)v[6];
            f.HoldTicks = (int)v[7];
            f.Committed = v[8] == 1;
            f.UseQueued = v[9] == 1;
            return true;
        }

        private static bool TryPlot(Dictionary<string, string> map, FarmRules rules, int x, int y, int day, out Plot plot, out SaveError? error)
        {
            plot = Plot.Empty;
            var key = PlotKey(x, y);
            if (!TryList(map, key, 6, out var v, out error)) { return false; }
            bool Bad(string why, out SaveError? e) => SaveLines.Fail(SaveErrorKind.Invalid, $"マス ({x}, {y}) が不正です：{why}", out e);
            if ((v[0] != 0 && v[0] != 1) || (v[1] != 0 && v[1] != 1)) { return Bad("耕した・水の印", out error); }
            bool tilled = v[0] == 1, watered = v[1] == 1;
            if (watered && !tilled) { return Bad("耕していないのに水が入っている", out error); }
            if (v[2] < Plot.NoCrop || v[2] >= FarmConfig.CropCount) { return Bad("作物の種類", out error); }
            int crop = (int)v[2];
            if (v[5] < 0 || v[5] >= day) { return Bad("最後に育った日は今日より前", out error); }
            if (crop == Plot.NoCrop)
            {
                if (v[3] != 0 || v[4] != 0 || v[5] != 0) { return Bad("作物がないのに育った記録がある", out error); }
            }
            else
            {
                var c = rules.Crop(crop);
                if (!tilled) { return Bad("耕していないのに作物がある", out error); }
                if (v[3] < 0 || v[3] > c.GrowDays) { return Bad("育った日数", out error); }
                if (v[4] < 0 || v[4] > c.RegrowDays || (v[4] > 0 && v[3] != c.GrowDays)) { return Bad("再収穫の日数", out error); }

                // 育った夜の数はまいた日から数えて今日より前の夜の数を超えない
                if (v[3] > 0 && v[5] == 0) { return Bad("育ったのに最後に育った日がない", out error); }
                if (v[3] == 0 && v[4] == 0 && v[5] != 0) { return Bad("育っていないのに最後に育った日がある", out error); }
                if (v[3] > day - 1) { return Bad("育った日数が過ぎた夜の数を超える", out error); }

                // 1 夜に 1 回しか育たないので、最後に育った日までに育てる夜の数は最後に育った日を超えない
                if (v[3] > v[5]) { return Bad("育った日数が最後に育った日までの夜の数を超える", out error); }
            }

            plot = new Plot(tilled, watered, crop, (int)v[3], (int)v[4], (int)v[5]);
            return true;
        }
    }
}
