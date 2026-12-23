using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Core;
using SaveText;
using TileMotion;

namespace Game.App
{
    /// <summary>
    /// セーブの読み書き。シード＋編集差分＋自機と目標の状態を、save-text の形式
    /// （kind・version・fingerprint・checksum）で保存する。読み込みは地形を再生成して
    /// 差分を当て、世界ハッシュが保存時と一致しなければ理由付きで拒否する（移行はしない）。
    /// </summary>
    public static class SaveCodec
    {
        public const string Kind = "voxel-world";
        public const int Version = 1;

        /// <summary>編集差分の上限（これを超えたら保存できない）。</summary>
        public const int MaxEdits = 20000;

        private const int MaxTextLength = 1024 * 1024;

        /// <summary>
        /// ファイルの大きさの上限。受け付ける文字数は UTF-16 の単位で数えるので、UTF-8 では 1 単位が最大 3 バイト、それに BOM の 3 バイト。
        /// 書けるセーブ（編集が上限の 20000 件）は 200 KB に収まる。
        /// </summary>
        public const int MaxFileBytes = (3 * MaxTextLength) + 3;

        /// <summary>規則と世界の大きさの指紋。設定が変われば古いセーブは読めない。</summary>
        public static uint Fingerprint(VoxelConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var hash = StateHash.Start();
            config.MixInto(ref hash);
            hash.Mix(VoxelWorld.SizeX);
            hash.Mix(VoxelWorld.SizeY);
            hash.Mix(VoxelWorld.SizeZ);
            hash.Mix(VoxelWorld.ChunkSize);
            return hash.Value;
        }

        public static string Encode(VoxelRun run, VoxelConfig config)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var edits = run.Edits;
            if (edits.Count > MaxEdits)
            {
                throw new InvalidOperationException($"編集が多すぎて保存できません（{edits.Count} 件、上限 {MaxEdits} 件）。");
            }

            run.PlayerPosition(out var playerX, out var playerY, out var playerZ);
            var builder = new StringBuilder();
            builder.Append(SaveLines.Header(Kind, Version, Fingerprint(config)));
            builder.Append(SaveLines.Line("seed", SaveLines.Num(run.Seed)));
            builder.Append(SaveLines.Line("tick", SaveLines.Num(run.Tick)));
            builder.Append(SaveLines.Line("goalTick", SaveLines.Num(run.GoalTick)));
            builder.Append(SaveLines.Line("playerX", SaveLines.Num(playerX)));
            builder.Append(SaveLines.Line("playerY", SaveLines.Num(playerY)));
            builder.Append(SaveLines.Line("playerZ", SaveLines.Num(playerZ)));
            builder.Append(SaveLines.Line("yaw", SaveLines.Num(run.Yaw)));
            builder.Append(SaveLines.Line("pitch", SaveLines.Num(run.Pitch)));
            builder.Append(SaveLines.Line("selected", SaveLines.Num((int)run.Selected)));
            builder.Append(SaveLines.Line("mined", SaveLines.Num(run.MinedCount)));
            builder.Append(SaveLines.Line("placed", SaveLines.Num(run.PlacedCount)));
            builder.Append(SaveLines.Line("across", run.Goal.PlacedAcrossChunk ? "1" : "0"));
            var kinds = new char[BlockTiles.KindCount];
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                kinds[kind - 1] = run.HasMined((BlockKind)kind) ? '1' : '0';
            }

            builder.Append(SaveLines.Line("minedKinds", new string(kinds)));
            var indices = new List<int>(edits.Keys);
            indices.Sort();
            var editText = new StringBuilder();
            foreach (var index in indices)
            {
                if (editText.Length > 0) { editText.Append(';'); }
                editText.Append(index.ToString(CultureInfo.InvariantCulture));
                editText.Append(':');
                editText.Append(((int)edits[index]).ToString(CultureInfo.InvariantCulture));
            }

            builder.Append(SaveLines.Line("edits", editText.ToString()));
            builder.Append(SaveLines.Line("worldHash", SaveLines.Hex(run.WorldHash())));
            return SaveLines.Sign(builder.ToString());
        }

        /// <summary>読み込み。失敗したら理由を返し、進行は作らない。</summary>
        public static bool TryDecode(string? raw, VoxelConfig config, out VoxelRun? run, out string error)
        {
            run = null;
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (raw != null && raw.Length > MaxTextLength)
            {
                error = "データが大きすぎます。";
                return false;
            }

            if (!SaveLines.TryOpen(raw, Kind, Version, Fingerprint(config), out var map, out var saveError))
            {
                error = saveError!.Message;
                return false;
            }

            if (!SaveLines.TryInt(map, "seed", out var seed, out saveError) ||
                !SaveLines.TryLong(map, "tick", out var tick, out saveError) ||
                !SaveLines.TryLong(map, "goalTick", out var goalTick, out saveError) ||
                !SaveLines.TryInt(map, "playerX", out var playerX, out saveError) ||
                !SaveLines.TryInt(map, "playerY", out var playerY, out saveError) ||
                !SaveLines.TryInt(map, "playerZ", out var playerZ, out saveError) ||
                !SaveLines.TryInt(map, "yaw", out var yaw, out saveError) ||
                !SaveLines.TryInt(map, "pitch", out var pitch, out saveError) ||
                !SaveLines.TryInt(map, "selected", 1, BlockTiles.KindCount, out var selected, out saveError) ||
                !SaveLines.TryInt(map, "mined", 0, int.MaxValue, out var mined, out saveError) ||
                !SaveLines.TryInt(map, "placed", 0, int.MaxValue, out var placed, out saveError) ||
                !SaveLines.TryInt(map, "across", 0, 1, out var across, out saveError) ||
                !SaveLines.TryString(map, "minedKinds", out var minedKindsText, out saveError) ||
                !SaveLines.TryString(map, "edits", out var editsText, out saveError) ||
                !SaveLines.TryString(map, "worldHash", out var worldHashText, out saveError))
            {
                error = saveError!.Message;
                return false;
            }

            if (tick < 0 || goalTick < -1 || goalTick > tick)
            {
                error = "Tick の値が不正です。";
                return false;
            }

            if (minedKindsText.Length != BlockTiles.KindCount)
            {
                error = "採掘した種類の記録が不正です。";
                return false;
            }

            var minedKinds = new bool[BlockTiles.KindCount + 1];
            for (var i = 0; i < minedKindsText.Length; i++)
            {
                if (minedKindsText[i] != '0' && minedKindsText[i] != '1')
                {
                    error = "採掘した種類の記録が不正です。";
                    return false;
                }

                minedKinds[i + 1] = minedKindsText[i] == '1';
            }

            if (!TryParseEdits(editsText, out var edits, out error))
            {
                return false;
            }

            if (!uint.TryParse(worldHashText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var worldHash) ||
                SaveLines.Hex(worldHash) != worldHashText)
            {
                error = "世界ハッシュの書式が不正です。";
                return false;
            }

            var restored = VoxelRun.Restore(
                config, seed, edits, playerX, playerY, playerZ, yaw, pitch, (BlockKind)selected,
                mined, placed, across == 1, minedKinds, tick, goalTick);
            if (restored.WorldHash() != worldHash)
            {
                error = "世界が保存したときと一致しません（データが壊れています）。";
                return false;
            }

            // 世界を戻した後で、自機の体（世界の外・ブロックとの重なり）と目標の記録の矛盾を見る。
            var inconsistency = restored.Inconsistency();
            if (inconsistency != null)
            {
                error = inconsistency;
                return false;
            }

            run = restored;
            error = string.Empty;
            return true;
        }

        private static bool TryParseEdits(string text, out Dictionary<int, BlockKind> edits, out string error)
        {
            edits = new Dictionary<int, BlockKind>();
            error = string.Empty;
            if (text.Length == 0) { return true; }
            var parts = text.Split(';');
            if (parts.Length > MaxEdits)
            {
                error = "編集が多すぎます。";
                return false;
            }

            var previous = -1;
            foreach (var part in parts)
            {
                var colon = part.IndexOf(':');
                if (colon <= 0 || colon != part.LastIndexOf(':'))
                {
                    error = "編集差分の書式が不正です。";
                    return false;
                }

                var indexText = part.Substring(0, colon);
                var kindText = part.Substring(colon + 1);
                if (!int.TryParse(indexText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index) ||
                    SaveLines.Num(index) != indexText ||
                    !int.TryParse(kindText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var kind) ||
                    SaveLines.Num(kind) != kindText)
                {
                    error = "編集差分の数が不正です。";
                    return false;
                }

                if (index <= previous || index >= VoxelWorld.BlockCount)
                {
                    error = "編集差分の添字が不正です（昇順で範囲内）。";
                    return false;
                }

                if (kind < 0 || kind > BlockTiles.KindCount)
                {
                    error = "編集差分のブロックが不正です。";
                    return false;
                }

                VoxelWorld.CoordinatesOf(index, out _, out var y, out _);
                if (y == 0)
                {
                    error = "最下層の編集は保存できません。";
                    return false;
                }

                previous = index;
                edits[index] = (BlockKind)kind;
            }

            return true;
        }
    }
}
