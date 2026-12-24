using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>クリア記録の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "systemic-action";
        public const int Version = 2;

        internal const int MaxValue = 1000000;

        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルのバイト数の上限。文字数の上限まで受け付けるデータを拒否しない大きさにする
        /// （UTF-16 の 1 単位は UTF-8 で最大 3 バイト、BOM が 3 バイト）。
        /// </summary>
        public const int MaxFileBytes = (int)((3L * MaxTextLength) + 3);

        public static uint Fingerprint(SystemicConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            return hash.Value;
        }

        public static string Encode(SystemicConfig config, int clears, int solutions)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("clears", SaveLines.Num(clears)));
            builder.Append(SaveLines.Line("solutionMask", SaveLines.Num(solutions)));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, SystemicConfig config, out int clears, out int solutions, out string reason)
        {
            clears = 0;
            solutions = 0;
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

            if (!SaveLines.TryInt(map, "clears", 0, MaxValue, out clears, out error) ||
                !SaveLines.TryInt(map, "solutionMask", 0, 3, out solutions, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            if ((clears == 0) != (solutions == 0) || CountSolutions(solutions) > clears)
            {
                reason = "クリア記録とクリア回数が矛盾しています。";
                return false;
            }

            return true;
        }

        internal static int CountSolutions(int mask) => (mask & 1) + ((mask >> 1) & 1);
    }
}
