using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>台の置き場所（地図で決まる。台の上の物は試合の状態が持つ）。</summary>
    public readonly struct StationSpot
    {
        public StationSpot(StationKind kind, int column, int row, int crateNode)
        {
            Kind = kind;
            Column = column;
            Row = row;
            CrateNode = crateNode;
        }

        public StationKind Kind { get; }

        public int Column { get; }

        public int Row { get; }

        /// <summary>食材箱が出す節点（箱でなければ -1）。</summary>
        public int CrateNode { get; }
    }

    /// <summary>
    /// キッチンの地図。マス単位で、床だけが通れる（台と壁と地図の外は固体）。行 0 が下（y は上向き）。
    /// 記号：'#' 壁、'.' 床、'1' '2' 人物の初めの位置（床）、'=' 作業台、'B' まな板、'S' コンロ、
    /// 'P' 皿置き場、'W' 提供口、'X' ゴミ箱、それ以外は工程 DAG の箱の記号（<see cref="NodeDef.Crate"/>）。
    /// </summary>
    public sealed class KitchenLayout : ISolidGrid
    {
        public const int MaxWidth = 32;
        public const int MaxHeight = 18;

        private readonly bool[] _floor;
        private readonly int[] _stationAt;
        private readonly StationSpot[] _stations;
        private readonly string[] _rows;

        private KitchenLayout(string[] rows, RecipeBook book)
        {
            _rows = rows;
            Height = rows.Length;
            Width = rows[0].Length;
            _floor = new bool[Width * Height];
            _stationAt = new int[Width * Height];
            var stations = new List<StationSpot>();
            var spawns = new Vec[2];
            for (var row = 0; row < Height; row++)
            {
                var line = rows[Height - 1 - row];
                for (var column = 0; column < Width; column++)
                {
                    var c = line[column];
                    var i = (row * Width) + column;
                    _stationAt[i] = -1;
                    if (c == '.' || c == '1' || c == '2')
                    {
                        _floor[i] = true;
                        if (c != '.') { spawns[c - '1'] = new Vec(column, row); }
                        continue;
                    }

                    var kind = KindOf(c);
                    if (kind == null) { continue; }
                    _stationAt[i] = stations.Count;
                    stations.Add(new StationSpot(kind.Value, column, row, kind == StationKind.Crate ? book.CrateNode(c) : -1));
                }
            }

            _stations = stations.ToArray();
            Stations = Array.AsReadOnly(_stations);
            Spawn1 = spawns[0];
            Spawn2 = spawns[1];
            Fingerprint = ComputeFingerprint();
        }

        public int Width { get; }

        public int Height { get; }

        public ReadOnlyCollection<StationSpot> Stations { get; }

        public Vec Spawn1 { get; }

        public Vec Spawn2 { get; }

        public uint Fingerprint { get; }

        /// <summary>既定のキッチン（16 × 9、上の行から）。</summary>
        public static IReadOnlyList<string> DefaultRows { get; } = Array.AsReadOnly(new[]
        {
            "#T=L=R=M=F==P=W#",
            "=..............=",
            "B..............S",
            "B.....====.....S",
            "=..............=",
            "=..1......2....X",
            "=..............=",
            "=..............=",
            "#==============#",
        });

        public bool IsFloor(int column, int row)
        {
            if (column < 0 || row < 0 || column >= Width || row >= Height) { return false; }
            return _floor[(row * Width) + column];
        }

        public bool IsSolid(int column, int row) => !IsFloor(column, row);

        /// <summary>マスの台の番号（台でなければ -1）。</summary>
        public int StationAt(int column, int row)
        {
            if (column < 0 || row < 0 || column >= Width || row >= Height) { return -1; }
            return _stationAt[(row * Width) + column];
        }

        public string Row(int fromTop) => _rows[fromTop];

        public static KitchenLayout Parse(IReadOnlyList<string> rows, RecipeBook book)
        {
            var errors = Validate(rows, book);
            if (errors.Count > 0) { throw new ArgumentException("地図の検証に失敗しました：" + string.Join(" / ", errors)); }
            var copy = new string[rows.Count];
            for (var i = 0; i < copy.Length; i++) { copy[i] = rows[i]; }
            return new KitchenLayout(copy, book);
        }

        /// <summary>地図の誤りを全て挙げる（空なら有効）。</summary>
        public static IReadOnlyList<string> Validate(IReadOnlyList<string> rows, RecipeBook book)
        {
            var e = new List<string>();
            if (rows == null || rows.Count < 3 || rows.Count > MaxHeight) { e.Add($"地図の行は 3〜{MaxHeight}（{rows?.Count ?? 0}）"); return e; }
            var width = rows[0]?.Length ?? 0;
            if (width < 3 || width > MaxWidth) { e.Add($"地図の幅は 3〜{MaxWidth}（{width}）"); return e; }
            var height = rows.Count;
            var floor = new bool[width * height];
            var kinds = new HashSet<StationKind>();
            var crates = new HashSet<char>();
            var spawn = new int[2];
            var spawnAt = new int[2];
            for (var top = 0; top < height; top++)
            {
                var line = rows[top];
                if (line == null || line.Length != width) { e.Add($"上から {top + 1} 行目の幅が {width} ではありません"); return e; }
                var row = height - 1 - top;
                for (var column = 0; column < width; column++)
                {
                    var c = line[column];
                    if (c == '.' || c == '1' || c == '2')
                    {
                        floor[(row * width) + column] = true;
                        if (c != '.')
                        {
                            spawn[c - '1']++;
                            spawnAt[c - '1'] = (row * width) + column;
                        }

                        continue;
                    }

                    if (c == '#') { continue; }
                    var kind = KindOf(c);
                    if (kind == null || (kind == StationKind.Crate && book.CrateNode(c) < 0))
                    {
                        e.Add($"記号 {c} は台でも箱でもありません（上から {top + 1} 行目）");
                        continue;
                    }

                    kinds.Add(kind.Value);
                    if (kind == StationKind.Crate) { crates.Add(c); }
                }
            }

            if (spawn[0] != 1 || spawn[1] != 1) { e.Add($"人物の初めの位置 '1' '2' はそれぞれ 1 つ（{spawn[0]}・{spawn[1]}）"); return e; }
            foreach (var need in new[] { StationKind.PlateRack, StationKind.Serve, StationKind.Trash })
            {
                if (!kinds.Contains(need)) { e.Add($"台 {need} がありません"); }
            }

            // 床の連結（'1' から歩ける床）
            var reach = new bool[floor.Length];
            var queue = new Queue<int>();
            reach[spawnAt[0]] = true;
            queue.Enqueue(spawnAt[0]);
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                var x = i % width;
                var y = i / width;
                foreach (var (dx, dy) in Neighbors)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) { continue; }
                    var j = (ny * width) + nx;
                    if (floor[j] && !reach[j])
                    {
                        reach[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            if (!reach[spawnAt[1]]) { e.Add("'2' は '1' から歩けません"); }
            for (var top = 0; top < height; top++)
            {
                var row = height - 1 - top;
                for (var column = 0; column < width; column++)
                {
                    var c = rows[top][column];
                    if (KindOf(c) == null) { continue; }
                    var ok = false;
                    foreach (var (dx, dy) in Neighbors)
                    {
                        var nx = column + dx;
                        var ny = row + dy;
                        if (nx >= 0 && ny >= 0 && nx < width && ny < height && reach[(ny * width) + nx]) { ok = true; }
                    }

                    if (!ok) { e.Add($"台 {c}（上から {top + 1} 行目・左から {column + 1} 列目）に隣の床から届きません"); }
                }
            }

            e.AddRange(book.Unreachable(crates, kinds));
            return e;
        }

        internal static readonly (int Dx, int Dy)[] Neighbors = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        private static StationKind? KindOf(char c)
        {
            return c switch
            {
                '=' => StationKind.Counter,
                'B' => StationKind.Board,
                'S' => StationKind.Stove,
                'P' => StationKind.PlateRack,
                'W' => StationKind.Serve,
                'X' => StationKind.Trash,
                '#' or '.' or '1' or '2' => null,
                _ => char.IsLetter(c) ? StationKind.Crate : null,
            };
        }

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(Width);
            h.Mix(Height);
            foreach (var r in _rows) { RecipeBook.MixText(ref h, r); }
            return h.Value;
        }
    }

    /// <summary>マスの座標。</summary>
    public readonly struct Vec : IEquatable<Vec>
    {
        public Vec(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X { get; }

        public int Y { get; }

        public bool Equals(Vec other) => X == other.X && Y == other.Y;

        public override bool Equals(object? obj) => obj is Vec other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y);

        public override string ToString() => $"({X}, {Y})";

        public static bool operator ==(Vec left, Vec right) => left.Equals(right);

        public static bool operator !=(Vec left, Vec right) => !left.Equals(right);
    }
}
