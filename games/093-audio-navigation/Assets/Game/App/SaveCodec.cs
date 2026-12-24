using System;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>
    /// セーブの読み書き。迷路はシードから再生成し、問・位置・向き・記録に加えて、
    /// 以後の動きを決める一時状態（壁に触れているか・反響ピンの再使用待ち・直近の反響距離）も
    /// save-text 形式で保存する。状態のハッシュの対象と保存する値は同じにする。
    /// 読み込みでは値の範囲・不変条件・体の置き場所・ハッシュを確かめ、合わなければ理由付きで拒否する。
    /// </summary>
    public static class SaveCodec
    {
        public const string Kind = "audio-navigation";
        /// <summary>版 2：一時状態（touchingWall・pingCooldown・lastPing）を足した。版 1 は読まない。</summary>
        public const int Version = 2;

        private const int MaxTextLength = 64 * 1024;

        /// <summary>
        /// ファイルの大きさの上限。受け付ける文字数は UTF-16 の単位で数えるので、UTF-8 では 1 単位が最大 3 バイト、それに BOM の 3 バイト。
        /// 書けるセーブは、どの値でも 1 KB に収まる（数の行が 14 と見出しだけ）。
        /// </summary>
        public const int MaxFileBytes = (3 * MaxTextLength) + 3;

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
            builder.Append(SaveLines.Line("touchingWall", SaveLines.Num(run.TouchingWall ? 1 : 0)));
            builder.Append(SaveLines.Line("pingCooldown", SaveLines.Num(run.PingCooldown)));
            builder.Append(SaveLines.Line("lastPing", SaveLines.Num(run.LastPingDistance)));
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
                !SaveLines.TryInt(map, "touchingWall", 0, 1, out var touchingWall, out error) ||
                !SaveLines.TryInt(map, "pingCooldown", 0, config.PingCooldownTicks, out var pingCooldown, out error) ||
                !SaveLines.TryInt(map, "lastPing", -1, Acoustics.PingRangeUnits, out var lastPing, out error) ||
                !SaveLines.TryString(map, "runHash", out var hashText, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            // Core は Tick・StageTick・TotalTicks を同時に進め、問の衝突は全体の衝突の一部。
            if (tick < 0 || stageTick < 0 || stageTick > tick || totalTicks != tick ||
                collisions > totalCollisions || lastPing == 0)
            {
                reason = "セーブデータの数が範囲外です。";
                return false;
            }

            var restored = EchoRun.Restore(
                config, seed, stage, x, z, yaw, tick, stageTick,
                collisions, totalCollisions, totalTicks,
                touchingWall == 1, pingCooldown, lastPing);
            if (!restored.CanOccupy(x, z))
            {
                reason = "体が壁に重なる位置は読めません。";
                return false;
            }

            if (restored.Finished &&
                (Maze.CellOf(x) != restored.Maze.GoalX || Maze.CellOf(z) != restored.Maze.GoalZ))
            {
                reason = "全問を解いた記録なのに、最後の問のゴールにいません。";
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
