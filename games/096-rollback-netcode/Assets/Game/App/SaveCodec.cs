using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>対戦成績と疑似回線設定の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        internal const int MaxResults = 1_000_000;

        public const string Kind = "rollback-netcode";
        public const int Version = 1;

        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルのバイト数の上限。文字数の上限まで受け付けるデータを拒否しない大きさにする
        /// （UTF-16 の 1 単位は UTF-8 で最大 3 バイト、BOM が 3 バイト）。
        /// </summary>
        public const int MaxFileBytes = (int)((3L * MaxTextLength) + 3);

        public static uint Fingerprint(PongConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            return hash.Value;
        }

        public static string Encode(PongConfig config, int wins, int losses, LinkSettings link)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("wins", SaveLines.Num(wins)));
            builder.Append(SaveLines.Line("losses", SaveLines.Num(losses)));
            builder.Append(SaveLines.Line("delay", SaveLines.Num(link.DelayTicks)));
            builder.Append(SaveLines.Line("jitter", SaveLines.Num(link.JitterTicks)));
            builder.Append(SaveLines.Line("loss", SaveLines.Num(link.LossPermille)));
            builder.Append(SaveLines.Line("reorder", SaveLines.Num(link.ReorderPermille)));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, PongConfig config,
            out int wins, out int losses, out LinkSettings? link, out string reason)
        {
            wins = 0;
            losses = 0;
            link = null;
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

            if (!SaveLines.TryInt(map, "wins", 0, MaxResults, out wins, out error) ||
                !SaveLines.TryInt(map, "losses", 0, MaxResults, out losses, out error) ||
                !SaveLines.TryInt(map, "delay", 0, 120, out var delay, out error) ||
                !SaveLines.TryInt(map, "jitter", 0, 60, out var jitter, out error) ||
                !SaveLines.TryInt(map, "loss", 0, 1000, out var loss, out error) ||
                !SaveLines.TryInt(map, "reorder", 0, 1000, out var reorder, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            link = new LinkSettings
            {
                DelayTicks = delay,
                JitterTicks = jitter,
                LossPermille = loss,
                ReorderPermille = reorder,
            };
            return true;
        }
    }
}
