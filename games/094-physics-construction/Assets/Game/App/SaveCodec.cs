using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>接続構造と達成状況の保存（save-text 形式）。</summary>
    public static class SaveCodec
    {
        public const string Kind = "physics-construction";
        public const int Version = 1;

        private const int MaxTextLength = 64 * 1024;

        public static uint Fingerprint(ContraptionConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            hash.Mix(Machine.Width);
            hash.Mix(Machine.Height);
            return hash.Value;
        }

        public static string Encode(
            ContraptionConfig config, Machine[] machines, bool[] cleared, int challenge)
        {
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("challenge", SaveLines.Num(challenge)));
            for (var i = 0; i < config.ChallengeCount; i++)
            {
                builder.Append(SaveLines.Line(
                    $"machine{i}", Convert.ToBase64String(machines[i].ToBytes())));
                builder.Append(SaveLines.Line($"cleared{i}", cleared[i] ? "1" : "0"));
            }

            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, ContraptionConfig config,
            out Machine[]? machines, out bool[]? cleared, out int challenge, out string reason)
        {
            machines = null;
            cleared = null;
            challenge = 0;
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

            if (!SaveLines.TryInt(
                    map, "challenge", 0, config.ChallengeCount - 1, out challenge, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            var loadedMachines = new Machine[config.ChallengeCount];
            var loadedCleared = new bool[config.ChallengeCount];
            for (var i = 0; i < config.ChallengeCount; i++)
            {
                if (!SaveLines.TryString(map, $"machine{i}", out var encoded, out error) ||
                    !SaveLines.TryInt(map, $"cleared{i}", 0, 1, out var flag, out error))
                {
                    reason = error?.Message ?? "セーブデータの項目が足りません。";
                    return false;
                }

                try
                {
                    loadedMachines[i] = Machine.FromBytes(Convert.FromBase64String(encoded));
                }
                catch (Exception invalid) when (invalid is FormatException or ArgumentException)
                {
                    reason = "機械の構造を読めません。";
                    return false;
                }

                loadedCleared[i] = flag == 1;
            }

            machines = loadedMachines;
            cleared = loadedCleared;
            return true;
        }
    }
}
