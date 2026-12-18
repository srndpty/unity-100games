using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>クリア回数の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "asymmetric-coop";
        public const int Version = 1;

        internal const int MaxClears = 1000000;

        private const int MaxTextLength = 64 * 1024;

        public static uint Fingerprint(CoopConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            return hash.Value;
        }

        public static string Encode(CoopConfig config, int clears)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("clears", SaveLines.Num(clears)));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, CoopConfig config, out int clears, out string reason)
        {
            clears = 0;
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

            if (!SaveLines.TryInt(map, "clears", 0, MaxClears, out clears, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            return true;
        }
    }
}
