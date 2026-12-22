using System;
using System.Collections.Generic;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>復号と検証を通ったセーブ 1 つ分の進行。遊んでいる進行とは関わらない。</summary>
    internal sealed class SavedWorld
    {
        public SavedWorld(Spacecraft?[] records, int mission, Spacecraft ship, int flightTicks)
        {
            Records = records;
            Mission = mission;
            Ship = ship;
            FlightTicks = flightTicks;
        }

        public Spacecraft?[] Records { get; }

        public int Mission { get; }

        public Spacecraft Ship { get; }

        public int FlightTicks { get; }
    }

    /// <summary>達成状況と機体状態の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "orbital-mechanics";
        public const int Version = 3;

        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルの大きさの上限。受け付ける文字数は UTF-16 の単位で数えるので、UTF-8 では 1 単位が最大 3 バイト、それに BOM の 3 バイト。
        /// 書けるセーブは 1 KB ほど。
        /// </summary>
        public const int MaxFileBytes = (3 * MaxTextLength) + 3;

        public static uint Fingerprint(OrbitConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            hash.Mix(Spacecraft.Scale);
            return hash.Value;
        }

        public static string Encode(
            OrbitConfig config, Spacecraft?[] records, int mission, Spacecraft ship, int flightTicks)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("flightTicks", SaveLines.Num(flightTicks)));
            builder.Append(SaveLines.Line("mission", SaveLines.Num(mission)));
            for (var i = 0; i < config.MissionCount; i++)
            {
                if (records[i] is Spacecraft record)
                {
                    WriteShip(builder, $"m{i}_", record);
                }
            }

            WriteShip(builder, string.Empty, ship);
            return SaveLines.Sign(builder.ToString());
        }

        private static void WriteShip(StringBuilder builder, string prefix, Spacecraft ship)
        {
            builder.Append(SaveLines.Line(prefix + "x", SaveLines.Num(ship.X)));
            builder.Append(SaveLines.Line(prefix + "y", SaveLines.Num(ship.Y)));
            builder.Append(SaveLines.Line(prefix + "vx", SaveLines.Num(ship.Vx)));
            builder.Append(SaveLines.Line(prefix + "vy", SaveLines.Num(ship.Vy)));
            builder.Append(SaveLines.Line(prefix + "heading", SaveLines.Num(ship.Heading)));
            builder.Append(SaveLines.Line(prefix + "fuel", SaveLines.Num(ship.Fuel)));
            builder.Append(SaveLines.Line(prefix + "tick", SaveLines.Num(ship.Tick)));
            builder.Append(SaveLines.Line(prefix + "shipHash", SaveLines.Hex(ship.Hash())));
        }

        public static bool TryDecode(
            string? raw, OrbitConfig config,
            out Spacecraft?[]? records, out int mission, out Spacecraft? ship, out int flightTicks, out string reason)
        {
            records = null;
            mission = 0;
            flightTicks = 0;
            ship = null;
            reason = string.Empty;
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (raw == null || raw.Length == 0 || raw.Length > MaxTextLength)
            {
                reason = "セーブデータが空か大きすぎます。";
                return false;
            }

            if (!SaveLines.TryOpen(raw, Kind, Version, Fingerprint(config), out var map, out var error))
            {
                reason = error?.Message ?? "セーブデータを読めません。";
                return false;
            }

            if (!SaveLines.TryInt(map, "mission", 0, config.MissionCount - 1, out mission, out error) ||
                !SaveLines.TryInt(map, "flightTicks", 0, int.MaxValue, out flightTicks, out error))
            {
                reason = error?.Message ?? "進行記録が不正です。";
                return false;
            }

            long minimumTicks = 0;
            var results = new Spacecraft?[config.MissionCount];
            for (var i = 0; i < results.Length; i++)
            {
                var prefix = $"m{i}_";
                if (!map.ContainsKey(prefix + "shipHash"))
                {
                    continue;
                }

                if (!ReadShip(config, map, prefix, out var result, out reason))
                {
                    return false;
                }

                if (result!.Tick < OrbitFlow.HoldTicks || !Missions.Satisfied(i, result.Elements()))
                {
                    reason = "達成記録がミッション条件を満たしていません。";
                    return false;
                }

                results[i] = result;
                minimumTicks += result.Tick;
            }

            var next = Array.IndexOf(results, null);
            if (mission != (next < 0 ? results.Length - 1 : next) ||
                Array.FindIndex(results, mission + 1, item => item != null) >= 0)
            {
                reason = "達成記録とミッション番号が一致しません。";
                return false;
            }

            if (!ReadShip(config, map, string.Empty, out ship, out reason))
            {
                return false;
            }

            if (next < 0 && !ship!.SameState(results[mission]!))
            {
                reason = "最終達成記録と機体が一致しません。";
                return false;
            }

            if (minimumTicks + (next < 0 ? 0 : ship!.Tick) > flightTicks)
            {
                reason = "記録に対して合計飛行時間が短すぎます。";
                return false;
            }

            records = results;
            return true;
        }

        private static bool ReadShip(
            OrbitConfig config, Dictionary<string, string> map, string prefix,
            out Spacecraft? ship, out string reason)
        {
            ship = null;
            reason = string.Empty;
            if (!SaveLines.TryLong(map, prefix + "x", out var x, out var error) ||
                !SaveLines.TryLong(map, prefix + "y", out var y, out error) ||
                !SaveLines.TryLong(map, prefix + "vx", out var vx, out error) ||
                !SaveLines.TryLong(map, prefix + "vy", out var vy, out error) ||
                !SaveLines.TryInt(map, prefix + "heading", 0, 65535, out var heading, out error) ||
                !SaveLines.TryLong(map, prefix + "fuel", out var fuel, out error) ||
                !SaveLines.TryLong(map, prefix + "tick", out var tick, out error) ||
                !SaveLines.TryString(map, prefix + "shipHash", out var hashText, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            Spacecraft restored;
            try
            {
                restored = Spacecraft.Restore(config, x, y, vx, vy, heading, fuel, tick);
            }
            catch (ArgumentOutOfRangeException)
            {
                reason = "機体の状態が範囲外です。";
                return false;
            }

            if (!string.Equals(SaveLines.Hex(restored.Hash()), hashText, StringComparison.Ordinal))
            {
                reason = "状態のハッシュが合いません。";
                return false;
            }

            ship = restored;
            return true;
        }
    }
}
