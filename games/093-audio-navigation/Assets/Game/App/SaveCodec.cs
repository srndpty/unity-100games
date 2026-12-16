using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>
    /// セーブの読み書き。迷路はシードから再生成し、問・位置・向き・記録を
    /// save-text 形式で保存する。読み込みではハッシュが合わなければ理由付きで拒否する。
    /// </summary>
    public static class SaveCodec
    {
        public const string Kind = "audio-navigation";
        public const int Version = 1;

        private const int MaxTextLength = 64 * 1024;

        public static uint Fingerprint(EchoConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            hash.Mix(Maze.CellUnits);
            return hash.Value;
        }

        public static string Encode(EchoRun run, EchoConfig config)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }

            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("seed", SaveLines.Num(run.Seed)));
            builder.Append(SaveLines.Line("stage", SaveLines.Num(run.Stage)));
            builder.Append(SaveLines.Line("x", SaveLines.Num(run.PlayerX)));
            builder.Append(SaveLines.Line("z", SaveLines.Num(run.PlayerZ)));
            builder.Append(SaveLines.Line("yaw", SaveLines.Num(run.Yaw)));
            builder.Append(SaveLines.Line("tick", SaveLines.Num(run.Tick)));
            builder.Append(SaveLines.Line("stageTick", SaveLines.Num(run.StageTick)));
            builder.Append(SaveLines.Line("collisions", SaveLines.Num(run.Collisions)));
            builder.Append(SaveLines.Line("totalCollisions", SaveLines.Num(run.TotalCollisions)));
            builder.Append(SaveLines.Line("totalTicks", SaveLines.Num(run.TotalTicks)));
            builder.Append(SaveLines.Line("runHash", SaveLines.Hex(run.Hash())));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(string? raw, EchoConfig config, out EchoRun? run, out string reason)
        {
            run = null;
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

            if (!SaveLines.TryInt(map, "seed", out var seed, out error) ||
                !SaveLines.TryInt(map, "stage", 0, config.StageCount, out var stage, out error) ||
                !SaveLines.TryInt(map, "x", out var x, out error) ||
                !SaveLines.TryInt(map, "z", out var z, out error) ||
                !SaveLines.TryInt(map, "yaw", 0, 65535, out var yaw, out error) ||
                !SaveLines.TryLong(map, "tick", out var tick, out error) ||
                !SaveLines.TryLong(map, "stageTick", out var stageTick, out error) ||
                !SaveLines.TryInt(map, "collisions", 0, int.MaxValue, out var collisions, out error) ||
                !SaveLines.TryInt(map, "totalCollisions", 0, int.MaxValue, out var totalCollisions, out error) ||
                !SaveLines.TryLong(map, "totalTicks", out var totalTicks, out error) ||
                !SaveLines.TryString(map, "runHash", out var hashText, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            if (tick < 0 || stageTick < 0 || totalTicks < 0 || stageTick > tick || totalTicks < tick)
            {
                reason = "セーブデータの数が範囲外です。";
                return false;
            }

            var restored = EchoRun.Restore(
                config, seed, stage, x, z, yaw, tick, stageTick,
                collisions, totalCollisions, totalTicks);
            if (stage < config.StageCount &&
                restored.Maze.IsWall(Maze.CellOf(x), Maze.CellOf(z)))
            {
                reason = "壁の中の位置は読めません。";
                return false;
            }

            if (!string.Equals(SaveLines.Hex(restored.Hash()), hashText, StringComparison.Ordinal))
            {
                reason = "状態のハッシュが合いません。";
                return false;
            }

            run = restored;
            return true;
        }
    }
}
