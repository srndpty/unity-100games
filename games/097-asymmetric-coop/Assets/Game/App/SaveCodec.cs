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

        public const int MaxClears = 1000000;

        /// <summary>見出し・署名・改行も含めたファイル全体の文字数（UTF-16 の単位数）の上限。</summary>
        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルのバイト数の上限。文字数の上限まで受け付けるデータを拒否しない大きさにする
        /// （UTF-16 の 1 単位は UTF-8 で最大 3 バイト、BOM が 3 バイト）。
        /// </summary>
        public const int MaxFileBytes = (int)((3L * MaxTextLength) + 3);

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

        /// <summary>クリア回数の合算（上限で止まる足し算）。</summary>
        public static int Merge(int a, int b) => (int)Math.Min(MaxClears, (long)a + b);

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
