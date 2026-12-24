using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>勝敗記録の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "social-deduction";
        public const int Version = 1;

        internal const int MaxWins = 1000000;

        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルのバイト数の上限。文字数の上限まで受け付けるデータを拒否しない大きさにする
        /// （UTF-16 の 1 単位は UTF-8 で最大 3 バイト、BOM が 3 バイト）。
        /// </summary>
        public const int MaxFileBytes = (int)((3L * MaxTextLength) + 3);

        public static uint Fingerprint(DeductionConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            return hash.Value;
        }

        public static string Encode(DeductionConfig config, int crewWins, int impostorWins)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("crewWins", SaveLines.Num(crewWins)));
            builder.Append(SaveLines.Line("impostorWins", SaveLines.Num(impostorWins)));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, DeductionConfig config, out int crewWins, out int impostorWins, out string reason)
        {
            crewWins = 0;
            impostorWins = 0;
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

            if (!SaveLines.TryInt(map, "crewWins", 0, MaxWins, out crewWins, out error) ||
                !SaveLines.TryInt(map, "impostorWins", 0, MaxWins, out impostorWins, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            return true;
        }
    }
}
