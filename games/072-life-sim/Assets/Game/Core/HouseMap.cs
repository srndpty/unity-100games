using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>家具の種類（5 種）。Unity の型名と重ねない（059）。</summary>
    public enum FurnitureKind
    {
        Stove = 0,
        Bed = 1,
        Shower = 2,
        Tv = 3,
        Bookshelf = 4,
    }

    /// <summary>家具 1 つ：種類・占めるマス・席。家具のマスは通れない。席は家具の隣の床で、使う住人がそこに立つ。</summary>
    public sealed class Furniture
    {
        private readonly int[] _cells;
        private readonly int[] _seats;

        internal Furniture(int id, FurnitureKind kind, int[] cells, int[] seats)
        {
            Id = id;
            Kind = kind;
            _cells = cells;
            _seats = seats;
        }

        public int Id { get; }
        public FurnitureKind Kind { get; }

        /// <summary>占めるマス（番号の順）。</summary>
        public IReadOnlyList<int> Cells => Array.AsReadOnly(_cells);

        /// <summary>席の番号（<see cref="HouseMap.SeatCell"/> で立つマス）。番号の順。</summary>
        public IReadOnlyList<int> Seats => Array.AsReadOnly(_seats);

        internal int SeatCount => _seats.Length;

        internal int SeatAt(int index) => _seats[index];
    }

    /// <summary>
    /// 間取り。文字の行で、先頭の行が一番上（y は下から数える）：
    /// <c>#</c> 壁・<c>.</c> 床・<c>E</c> 玄関（床・出勤の出入口）・<c>@</c> 住人の開始位置（床）・
    /// 家具の大文字 <c>S</c> コンロ・<c>B</c> ベッド・<c>H</c> シャワー・<c>T</c> テレビ・<c>K</c> 本棚（上下左右につながった同じ文字が 1 つの家具）・
    /// 席の小文字 <c>s b h t k</c>（床。上下左右に同じ種類の家具がちょうど 1 つ）。
    /// 地図の形の検査は <see cref="Errors"/>、作るのは検査を通った行だけ。
    /// </summary>
    public sealed class HouseMap
    {
        public const int MaxWidth = 48;
        public const int MaxHeight = 27;
        public const int MaxSeatsPerFurniture = 4;
        public const int ResidentCount = 2;

        private const string FurnitureLetters = "SBHTK";
        private const string SeatLetters = "sbhtk";

        private readonly bool[] _walkable;
        private readonly int[] _furnitureAt;
        private readonly int[] _seatAt;
        private readonly int[] _seatCell;
        private readonly int[] _seatFurniture;
        private readonly int[] _starts;
        private readonly Furniture[] _furniture;

        private HouseMap(string[] rows)
        {
            Height = rows.Length;
            Width = rows[0].Length;
            var n = Width * Height;
            _walkable = new bool[n];
            _furnitureAt = new int[n];
            _seatAt = new int[n];
            Array.Fill(_furnitureAt, -1);
            Array.Fill(_seatAt, -1);
            var starts = new List<int>();
            for (var cell = 0; cell < n; cell++)
            {
                var c = CharAt(rows, cell);
                _walkable[cell] = c == '.' || c == 'E' || c == '@' || SeatLetters.Contains(c);
                if (c == 'E') { Entrance = cell; }
                if (c == '@') { starts.Add(cell); }
            }

            _starts = starts.ToArray();

            // 家具：同じ大文字の上下左右のつながり。番号は最初のマスの番号の順
            var furniture = new List<Furniture>();
            var blockCells = new List<List<int>>();
            for (var cell = 0; cell < n; cell++)
            {
                var c = CharAt(rows, cell);
                var k = FurnitureLetters.IndexOf(c);
                if (k < 0 || _furnitureAt[cell] >= 0) { continue; }
                var id = blockCells.Count;
                var cells = Flood(rows, cell, c);
                foreach (var x in cells) { _furnitureAt[x] = id; }
                blockCells.Add(cells);
            }

            var seatCells = new List<int>();
            var seatFurniture = new List<int>();
            var seatsOf = new List<int>[blockCells.Count];
            for (var i = 0; i < seatsOf.Length; i++) { seatsOf[i] = new List<int>(); }
            for (var cell = 0; cell < n; cell++)
            {
                var k = SeatLetters.IndexOf(CharAt(rows, cell));
                if (k < 0) { continue; }
                var owner = OwnerOfSeat(rows, cell, FurnitureLetters[k]);
                _seatAt[cell] = seatCells.Count;
                seatsOf[owner].Add(seatCells.Count);
                seatCells.Add(cell);
                seatFurniture.Add(owner);
            }

            for (var i = 0; i < blockCells.Count; i++)
            {
                var kind = (FurnitureKind)FurnitureLetters.IndexOf(CharAt(rows, blockCells[i][0]));
                furniture.Add(new Furniture(i, kind, blockCells[i].ToArray(), seatsOf[i].ToArray()));
            }

            _furniture = furniture.ToArray();
            _seatCell = seatCells.ToArray();
            _seatFurniture = seatFurniture.ToArray();
        }

        public int Width { get; }
        public int Height { get; }
        public int CellCount => _walkable.Length;

        /// <summary>玄関のマス。</summary>
        public int Entrance { get; } = -1;

        /// <summary>住人の開始位置（マスの番号の順に住人 0・1）。</summary>
        public IReadOnlyList<int> Starts => Array.AsReadOnly(_starts);

        public IReadOnlyList<Furniture> Furniture => Array.AsReadOnly(_furniture);

        public int FurnitureCount => _furniture.Length;

        public int SeatCount => _seatCell.Length;

        public int CellOf(int x, int y) => (y * Width) + x;

        public int XOf(int cell) => cell % Width;

        public int YOf(int cell) => cell / Width;

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool Walkable(int cell) => _walkable[cell];

        /// <summary>そのマスを占める家具の番号（なければ −1）。</summary>
        public int FurnitureAt(int cell) => _furnitureAt[cell];

        /// <summary>そのマスの席の番号（なければ −1）。</summary>
        public int SeatAt(int cell) => _seatAt[cell];

        public int SeatCell(int seat) => _seatCell[seat];

        public int SeatFurniture(int seat) => _seatFurniture[seat];

        /// <summary>上・右・下・左の d 番目の隣（地図の外は −1）。</summary>
        public int Neighbor(int cell, int d)
        {
            var x = XOf(cell);
            var y = YOf(cell);
            switch (d)
            {
                case 0: return y + 1 < Height ? cell + Width : -1;
                case 1: return x + 1 < Width ? cell + 1 : -1;
                case 2: return y > 0 ? cell - Width : -1;
                default: return x > 0 ? cell - 1 : -1;
            }
        }

        /// <summary>検査を通った行から作る。</summary>
        public static HouseMap Parse(string[] rows)
        {
            var errors = Errors(rows);
            if (errors.Count > 0) { throw new ArgumentException("間取りが正しくありません: " + string.Join(" / ", errors), nameof(rows)); }
            return new HouseMap(rows);
        }

        /// <summary>間取りの誤りを理由付きで返す（空なら正しい）。</summary>
        public static IReadOnlyList<string> Errors(string[]? rows)
        {
            var e = new List<string>();
            if (rows == null || rows.Length == 0 || rows[0] == null)
            {
                e.Add("間取りがありません");
                return e;
            }

            var h = rows.Length;
            var w = rows[0].Length;
            if (h < 4 || h > MaxHeight) { e.Add($"間取りの高さは 4〜{MaxHeight}（{h}）"); }
            if (w < 4 || w > MaxWidth) { e.Add($"間取りの幅は 4〜{MaxWidth}（{w}）"); }
            for (var r = 0; r < h; r++)
            {
                if (rows[r] == null || rows[r].Length != w)
                {
                    e.Add($"間取りの {r} 行目の幅が {w} ではない");
                    return e;
                }
            }

            if (e.Count > 0) { return e; }

            int starts = 0, entrances = 0;
            for (var r = 0; r < h; r++)
            {
                for (var x = 0; x < w; x++)
                {
                    var c = rows[r][x];
                    var known = c == '#' || c == '.' || c == 'E' || c == '@' || FurnitureLetters.Contains(c) || SeatLetters.Contains(c);
                    if (!known) { e.Add($"{r} 行目 {x} 列目の文字が不明（{c}）"); }
                    var border = r == 0 || x == 0 || r == h - 1 || x == w - 1;
                    if (border && c != '#' && c != 'E') { e.Add($"外周（{r} 行目 {x} 列目）は壁か玄関"); }
                    if (c == '@') { starts++; }
                    if (c == 'E') { entrances++; }
                }
            }

            if (starts != ResidentCount) { e.Add($"住人の開始位置（@）は {ResidentCount} つ（{starts}）"); }
            if (entrances != 1) { e.Add($"玄関（E）は 1 つ（{entrances}）"); }
            if (e.Count > 0) { return e; }

            var probe = new HouseMap(rows, probeOnly: true);
            probe.SeatErrors(rows, e);
            if (e.Count > 0) { return e; }

            var map = new HouseMap(rows);
            var kinds = new bool[FurnitureLetters.Length];
            foreach (var f in map._furniture)
            {
                kinds[(int)f.Kind] = true;
                if (f.SeatCount < 1 || f.SeatCount > MaxSeatsPerFurniture) { e.Add($"{f.Kind}（{f.Id}）の席は 1〜{MaxSeatsPerFurniture}（{f.SeatCount}）"); }
            }

            for (var k = 0; k < kinds.Length; k++)
            {
                if (!kinds[k]) { e.Add($"{(FurnitureKind)k} がありません"); }
            }

            var bedCount = 0;
            foreach (var f in map._furniture)
            {
                if (f.Kind == FurnitureKind.Bed) { bedCount += f.SeatCount; }
            }

            if (bedCount < ResidentCount) { e.Add($"ベッドの席は住人の数（{ResidentCount}）以上（{bedCount}）"); }

            // 開始位置から全ての席・玄関・もう 1 つの開始位置へ歩いて届く
            var reach = map.ReachableFrom(map._starts[0]);
            if (!reach[map.Entrance]) { e.Add("玄関へ開始位置から届かない"); }
            foreach (var s in map._starts)
            {
                if (!reach[s]) { e.Add("住人の開始位置どうしが歩いてつながっていない"); }
            }

            for (var s = 0; s < map.SeatCount; s++)
            {
                if (!reach[map._seatCell[s]]) { e.Add($"席（{map.XOf(map._seatCell[s])},{map.YOf(map._seatCell[s])}）へ開始位置から届かない"); }
            }

            return e;
        }

        /// <summary>歩いて届くマス。</summary>
        public bool[] ReachableFrom(int origin)
        {
            var seen = new bool[CellCount];
            var stack = new Stack<int>();
            seen[origin] = true;
            stack.Push(origin);
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                for (var d = 0; d < 4; d++)
                {
                    var n = Neighbor(c, d);
                    if (n < 0 || seen[n] || !_walkable[n]) { continue; }
                    seen[n] = true;
                    stack.Push(n);
                }
            }

            return seen;
        }

        // 席の検査のためだけに、家具のつながりを数える（席の持ち主を決める前に使う）
        private HouseMap(string[] rows, bool probeOnly)
        {
            _ = probeOnly;
            Height = rows.Length;
            Width = rows[0].Length;
            var n = Width * Height;
            _walkable = new bool[n];
            _furnitureAt = new int[n];
            _seatAt = new int[n];
            Array.Fill(_furnitureAt, -1);
            Array.Fill(_seatAt, -1);
            var id = 0;
            for (var cell = 0; cell < n; cell++)
            {
                var c = CharAt(rows, cell);
                if (FurnitureLetters.IndexOf(c) < 0 || _furnitureAt[cell] >= 0) { continue; }
                foreach (var x in Flood(rows, cell, c)) { _furnitureAt[x] = id; }
                id++;
            }

            _starts = Array.Empty<int>();
            _furniture = Array.Empty<Furniture>();
            _seatCell = Array.Empty<int>();
            _seatFurniture = Array.Empty<int>();
        }

        private void SeatErrors(string[] rows, List<string> e)
        {
            for (var cell = 0; cell < CellCount; cell++)
            {
                var k = SeatLetters.IndexOf(CharAt(rows, cell));
                if (k < 0) { continue; }
                var owners = new HashSet<int>();
                for (var d = 0; d < 4; d++)
                {
                    var nb = Neighbor(cell, d);
                    if (nb >= 0 && CharAt(rows, nb) == FurnitureLetters[k]) { owners.Add(_furnitureAt[nb]); }
                }

                if (owners.Count != 1) { e.Add($"席（{XOf(cell)},{YOf(cell)}）の隣の {FurnitureLetters[k]} は 1 つ（{owners.Count}）"); }
            }
        }

        private int OwnerOfSeat(string[] rows, int cell, char letter)
        {
            for (var d = 0; d < 4; d++)
            {
                var nb = Neighbor(cell, d);
                if (nb >= 0 && CharAt(rows, nb) == letter) { return _furnitureAt[nb]; }
            }

            throw new InvalidOperationException("席の隣に家具がありません");
        }

        private List<int> Flood(string[] rows, int start, char letter)
        {
            var cells = new List<int>();
            var seen = new HashSet<int> { start };
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                cells.Add(c);
                for (var d = 0; d < 4; d++)
                {
                    var n = Neighbor(c, d);
                    if (n < 0 || seen.Contains(n) || CharAt(rows, n) != letter) { continue; }
                    seen.Add(n);
                    stack.Push(n);
                }
            }

            cells.Sort();
            return cells;
        }

        private char CharAt(string[] rows, int cell)
        {
            var x = cell % Width;
            var y = cell / Width;
            return rows[Height - 1 - y][x];
        }
    }
}
