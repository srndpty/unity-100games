using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>達成状況と機体状態の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "orbital-mechanics";
        public const int Version = 1;

        private const int MaxTextLength = 64 * 1024;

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
            OrbitConfig config, bool[] cleared, int mission, Spacecraft ship)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("mission", SaveLines.Num(mission)));
            for (var i = 0; i < config.MissionCount; i++)
            {
                builder.Append(SaveLines.Line($"cleared{i}", cleared[i] ? "1" : "0"));
            }

            builder.Append(SaveLines.Line("x", SaveLines.Num(ship.X)));
            builder.Append(SaveLines.Line("y", SaveLines.Num(ship.Y)));
            builder.Append(SaveLines.Line("vx", SaveLines.Num(ship.Vx)));
            builder.Append(SaveLines.Line("vy", SaveLines.Num(ship.Vy)));
            builder.Append(SaveLines.Line("heading", SaveLines.Num(ship.Heading)));
            builder.Append(SaveLines.Line("fuel", SaveLines.Num(ship.Fuel)));
            builder.Append(SaveLines.Line("tick", SaveLines.Num(ship.Tick)));
            builder.Append(SaveLines.Line("shipHash", SaveLines.Hex(ship.Hash())));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, OrbitConfig config,
            out bool[]? cleared, out int mission, out Spacecraft? ship, out string reason)
        {
            cleared = null;
            mission = 0;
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
                !SaveLines.TryLong(map, "x", out var x, out error) ||
                !SaveLines.TryLong(map, "y", out var y, out error) ||
                !SaveLines.TryLong(map, "vx", out var vx, out error) ||
                !SaveLines.TryLong(map, "vy", out var vy, out error) ||
                !SaveLines.TryInt(map, "heading", 0, 65535, out var heading, out error) ||
                !SaveLines.TryLong(map, "fuel", out var fuel, out error) ||
                !SaveLines.TryLong(map, "tick", out var tick, out error) ||
                !SaveLines.TryString(map, "shipHash", out var hashText, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            var flags = new bool[config.MissionCount];
            for (var i = 0; i < config.MissionCount; i++)
            {
                if (!SaveLines.TryInt(map, $"cleared{i}", 0, 1, out var flag, out error))
                {
                    reason = error?.Message ?? "セーブデータの項目が足りません。";
                    return false;
                }

                flags[i] = flag == 1;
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

            if (restored.Radius() < config.PlanetRadius)
            {
                reason = "惑星の中の位置は読めません。";
                return false;
            }

            if (!string.Equals(SaveLines.Hex(restored.Hash()), hashText, StringComparison.Ordinal))
            {
                reason = "状態のハッシュが合いません。";
                return false;
            }

            cleared = flags;
            ship = restored;
            return true;
        }
    }
}
