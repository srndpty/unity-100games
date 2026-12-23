using System;
using System.Globalization;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>
    /// セーブの読み書き。世界全体（セルを RLE、火の寿命は一覧）を save-text 形式で保存し、
    /// 読み込みでは世界のハッシュが保存時と一致しなければ理由付きで拒否する（移行はしない）。
    /// </summary>
    public static class SaveCodec
    {
        public const string Kind = "pixel-physics";
        public const int Version = 1;

        private const int MaxTextLength = 1024 * 1024;

        /// <summary>
        /// ファイルの大きさの上限。受け付ける文字数は UTF-16 の単位で数えるので、UTF-8 では 1 単位が最大 3 バイト、それに BOM の 3 バイト。
        /// 書けるセーブは、どの盤面でも 600 KB に収まる（セルは 1 つ 4 文字、火の寿命は 1 つ 12 文字まで）。
        /// </summary>
        public const int MaxFileBytes = (3 * MaxTextLength) + 3;

        public static uint Fingerprint(SandConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var hash = StateHash.Start();
            config.MixInto(ref hash);
            hash.Mix(SandWorld.Width);
            hash.Mix(SandWorld.Height);
            return hash.Value;
        }

        public static string Encode(SandRun run, SandConfig config)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }

            var world = run.World;
            var cells = world.CopyCells();
            var life = world.CopyLife();
            var rle = new StringBuilder();
            var i = 0;
            while (i < cells.Length)
            {
                var value = cells[i];
                var runLength = 1;
                while (i + runLength < cells.Length && cells[i + runLength] == value)
                {
                    runLength++;
                }

                if (rle.Length > 0)
                {
                    rle.Append(';');
                }

                rle.Append(value.ToString(CultureInfo.InvariantCulture));
                rle.Append(':');
                rle.Append(runLength.ToString(CultureInfo.InvariantCulture));
                i += runLength;
            }

            var lives = new StringBuilder();
            for (var index = 0; index < cells.Length; index++)
            {
                if (cells[index] != (byte)Material.Fire)
                {
                    continue;
                }

                if (lives.Length > 0)
                {
                    lives.Append(';');
                }

                lives.Append(index.ToString(CultureInfo.InvariantCulture));
                lives.Append(':');
                lives.Append(life[index].ToString(CultureInfo.InvariantCulture));
            }

            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("seed", SaveLines.Num(world.Seed)));
            builder.Append(SaveLines.Line("tick", SaveLines.Num(world.Tick)));
            builder.Append(SaveLines.Line("goalTick", SaveLines.Num(run.GoalTick)));
            builder.Append(SaveLines.Line("initialWood", SaveLines.Num(run.InitialWood)));
            builder.Append(SaveLines.Line("edited", SaveLines.Num(world.EditedCells)));
            builder.Append(SaveLines.Line("burned", SaveLines.Num(world.BurnedWood)));
            builder.Append(SaveLines.Line(
                "goal",
                $"{Flag(run.Goal.WaterPooled)}{Flag(run.Goal.WoodBurned)}{Flag(run.Goal.SandPiled)}"));
            builder.Append(SaveLines.Line("cells", rle.ToString()));
            builder.Append(SaveLines.Line("lives", lives.ToString()));
            builder.Append(SaveLines.Line("worldHash", SaveLines.Hex(world.Hash())));
            return SaveLines.Sign(builder.ToString());
        }

        public static bool TryDecode(
            string? raw, SandConfig config, out SandRun? run, out string reason)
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
                !SaveLines.TryLong(map, "tick", out var tick, out error) ||
                !SaveLines.TryLong(map, "goalTick", out var goalTick, out error) ||
                !SaveLines.TryInt(map, "initialWood", 0, SandWorld.CellCount, out var initialWood, out error) ||
                !SaveLines.TryLong(map, "edited", out var edited, out error) ||
                !SaveLines.TryLong(map, "burned", out var burned, out error) ||
                !SaveLines.TryString(map, "goal", out var goalText, out error) ||
                !SaveLines.TryString(map, "cells", out var cellsText, out error) ||
                !SaveLines.TryString(map, "lives", out var livesText, out error) ||
                !SaveLines.TryString(map, "worldHash", out var hashText, out error))
            {
                reason = error?.Message ?? "セーブデータの項目が足りません。";
                return false;
            }

            if (tick < 0 || edited < 0 || burned < 0 || goalTick < -1 || goalTick > tick)
            {
                reason = "セーブデータの数が範囲外です。";
                return false;
            }

            if (goalText.Length != 3 || !IsFlag(goalText[0]) || !IsFlag(goalText[1]) || !IsFlag(goalText[2]))
            {
                reason = "目標の記録が壊れています。";
                return false;
            }

            var goal = new GoalState(goalText[0] == '1', goalText[1] == '1', goalText[2] == '1');
            if (goal.All != (goalTick >= 0))
            {
                reason = "目標と達成時刻が合いません。";
                return false;
            }

            if (!TryParseCells(cellsText, out var cells, out reason))
            {
                return false;
            }

            var life = new short[SandWorld.CellCount];
            if (!TryParseLives(livesText, cells, life, out reason) ||
                !CheckLives(cells, life, config, out reason))
            {
                return false;
            }

            // 初めの木の数は同じシードの初期地形から決まる。木の目標はその数を燃やしたら達成する（達成は保持する）。
            var generated = TerrainGenerator.Generate(config, seed);
            if (initialWood != generated.CountOf(Material.Wood))
            {
                reason = "初めの木の数が地形と合いません。";
                return false;
            }

            if (goal.WoodBurned != (initialWood > 0 && burned >= initialWood))
            {
                reason = "木の目標と燃えた木の数が合いません。";
                return false;
            }

            var world = SandWorld.Restore(config, seed, tick, cells, life, edited, burned);
            if (!string.Equals(SaveLines.Hex(world.Hash()), hashText, StringComparison.Ordinal))
            {
                reason = "世界のハッシュが合いません。";
                return false;
            }

            run = SandRun.Restore(world, initialWood, goal, goalTick);
            return true;
        }

        private static string Flag(bool value) => value ? "1" : "0";

        private static bool IsFlag(char c) => c == '0' || c == '1';

        private static bool TryParseCells(string text, out byte[] cells, out string reason)
        {
            cells = new byte[SandWorld.CellCount];
            reason = string.Empty;
            var position = 0;
            foreach (var part in text.Split(';'))
            {
                var pair = part.Split(':');
                if (pair.Length != 2 ||
                    !TryStrictInt(pair[0], out var value) ||
                    !TryStrictInt(pair[1], out var length) ||
                    value < 0 || value > (int)Material.Stone ||
                    length < 1 || length > cells.Length - position)
                {
                    reason = "セルの記録が壊れています。";
                    return false;
                }

                for (var i = 0; i < length; i++)
                {
                    cells[position++] = (byte)value;
                }
            }

            if (position != cells.Length)
            {
                reason = "セルの数が合いません。";
                return false;
            }

            return true;
        }

        private static bool TryParseLives(string text, byte[] cells, short[] life, out string reason)
        {
            reason = string.Empty;
            if (text.Length == 0)
            {
                return true;
            }

            var previous = -1;
            foreach (var part in text.Split(';'))
            {
                var pair = part.Split(':');
                if (pair.Length != 2 ||
                    !TryStrictInt(pair[0], out var index) ||
                    !TryStrictInt(pair[1], out var value) ||
                    index <= previous || index >= cells.Length ||
                    cells[index] != (byte)Material.Fire ||
                    value < 1 || value > short.MaxValue)
                {
                    reason = "火の寿命の記録が壊れています。";
                    return false;
                }

                previous = index;
                life[index] = (short)value;
            }

            return true;
        }

        /// <summary>火には 1 以上・設定の最大以下の寿命があり、火以外の寿命は 0。</summary>
        private static bool CheckLives(byte[] cells, short[] life, SandConfig config, out string reason)
        {
            reason = string.Empty;
            var max = config.MaxFireLife;
            for (var i = 0; i < cells.Length; i++)
            {
                var ok = cells[i] == (byte)Material.Fire
                    ? life[i] >= 1 && life[i] <= max
                    : life[i] == 0;
                if (!ok)
                {
                    reason = "火の寿命の記録が壊れています。";
                    return false;
                }
            }

            return true;
        }

        private static bool TryStrictInt(string text, out int value)
        {
            value = 0;
            if (text.Length == 0 || (text.Length > 1 && text[0] == '0'))
            {
                return false;
            }

            foreach (var c in text)
            {
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }
    }
}
