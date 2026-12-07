using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>洋館のマスの種類（変わらない地形）。扉の開閉は <see cref="DoorSet"/> が持つ。</summary>
    public enum TileKind
    {
        Floor,

        /// <summary>移動・視線・音を遮る。</summary>
        Wall,

        /// <summary>開閉できる扉（始めは閉じている）。プレイヤーと追跡者が開けられる。</summary>
        Door,

        /// <summary>鍵の扉。対応する鍵を使うと開いて、以後はふつうの扉になる。</summary>
        LockedDoor,

        /// <summary>通用口（床と同じく通れる）。体の中心が入ったら脱出。</summary>
        Exit,
    }

    /// <summary>鍵の種類。鍵の扉は同じ種類の鍵でだけ開き、使った鍵は消える。</summary>
    public enum KeyKind
    {
        Copper,
        Silver,
    }

    /// <summary>マスの位置（列・行。行 0 が最下段）。</summary>
    public readonly struct Cell : IEquatable<Cell>
    {
        public Cell(int column, int row)
        {
            Column = column;
            Row = row;
        }

        public int Column { get; }

        public int Row { get; }

        /// <summary>マスの中心の座標（単位）。</summary>
        public Vec2i Center => new((Column * Units.Tile) + (Units.Tile / 2), (Row * Units.Tile) + (Units.Tile / 2));

        /// <summary>マス全体の箱。</summary>
        public Box Box => new(Column * Units.Tile, Row * Units.Tile, Units.Tile, Units.Tile);

        /// <summary>点を含むマス（境界の点は右・上のマス）。</summary>
        public static Cell Of(Vec2i point) => new(Units.FloorDiv(point.X, Units.Tile), Units.FloorDiv(point.Y, Units.Tile));

        public bool Equals(Cell other) => Column == other.Column && Row == other.Row;

        public override bool Equals(object? obj) => obj is Cell other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Column, Row);

        public override string ToString() => $"({Column}, {Row})";

        public static bool operator ==(Cell left, Cell right) => left.Equals(right);

        public static bool operator !=(Cell left, Cell right) => !left.Equals(right);
    }

    /// <summary>
    /// 洋館の地形（変わらない）。列 0 が左端、行 0 が最下段。地図の外は壁。
    /// 部屋は「壁と扉で区切られた床のつながり」で、作るときに番号を振る（扉のマスはどの部屋にも入らない）。
    /// </summary>
    public sealed class MansionMap
    {
        private readonly TileKind[] _tiles;
        private readonly KeyKind[] _locks;
        private readonly int[] _room;
        private readonly int[] _doorIndex;

        public MansionMap(int width, int height, TileKind[] tiles, KeyKind[] locks)
        {
            if (tiles == null) { throw new ArgumentNullException(nameof(tiles)); }
            if (locks == null) { throw new ArgumentNullException(nameof(locks)); }
            if (width <= 0) { throw new ArgumentOutOfRangeException(nameof(width), width, "幅は正の値にしてください。"); }
            if (height <= 0) { throw new ArgumentOutOfRangeException(nameof(height), height, "高さは正の値にしてください。"); }
            if (tiles.Length != width * height) { throw new ArgumentException($"タイル数 {tiles.Length} が {width}×{height} と一致しません。", nameof(tiles)); }
            if (locks.Length != tiles.Length) { throw new ArgumentException("鍵の表の大きさがタイル数と違います。", nameof(locks)); }
            foreach (var tile in tiles)
            {
                if (!Enum.IsDefined(typeof(TileKind), tile)) { throw new ArgumentException($"未定義のタイル {tile} があります。", nameof(tiles)); }
            }

            foreach (var key in locks)
            {
                if (!Enum.IsDefined(typeof(KeyKind), key)) { throw new ArgumentException($"未定義の鍵 {key} があります。", nameof(locks)); }
            }

            Width = width;
            Height = height;
            _tiles = (TileKind[])tiles.Clone();
            _locks = (KeyKind[])locks.Clone();

            var doors = new List<Cell>();
            _doorIndex = new int[_tiles.Length];
            for (var i = 0; i < _tiles.Length; i++)
            {
                _doorIndex[i] = -1;
                if (_tiles[i] != TileKind.Door && _tiles[i] != TileKind.LockedDoor) { continue; }
                _doorIndex[i] = doors.Count;
                doors.Add(CellAt(i));
            }

            Doors = doors.AsReadOnly();
            _room = new int[_tiles.Length];
            RoomCount = NumberRooms(_room);
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>マスの数。</summary>
        public int Count => Width * Height;

        /// <summary>扉のマス（通し番号の順 = マスの番号の順）。</summary>
        public ReadOnlyCollection<Cell> Doors { get; }

        /// <summary>部屋の数。</summary>
        public int RoomCount { get; }

        public TileKind this[Cell cell] => this[cell.Column, cell.Row];

        public TileKind this[int column, int row] => Contains(column, row) ? _tiles[(row * Width) + column] : TileKind.Wall;

        public bool Contains(int column, int row) => column >= 0 && column < Width && row >= 0 && row < Height;

        public bool Contains(Cell cell) => Contains(cell.Column, cell.Row);

        /// <summary>マスの通し番号（行優先）。</summary>
        public int IndexOf(Cell cell) => (cell.Row * Width) + cell.Column;

        public Cell CellAt(int index) => new(index % Width, index / Width);

        public bool IsWall(int column, int row) => this[column, row] == TileKind.Wall;

        public bool IsDoor(Cell cell) => DoorIndexOf(cell) >= 0;

        /// <summary>扉の番号（扉でなければ -1）。</summary>
        public int DoorIndexOf(Cell cell) => Contains(cell) ? _doorIndex[IndexOf(cell)] : -1;

        /// <summary>鍵の扉の鍵の種類。</summary>
        public KeyKind LockOf(Cell cell)
        {
            if (this[cell] != TileKind.LockedDoor) { throw new ArgumentException($"{cell} は鍵の扉ではありません。", nameof(cell)); }
            return _locks[IndexOf(cell)];
        }

        /// <summary>そのマスの部屋の番号（壁・扉は -1）。</summary>
        public int RoomOf(Cell cell) => Contains(cell) ? _room[IndexOf(cell)] : -1;

        /// <summary>
        /// 文字の地図から作る。行は上から下の順（最初の行が最上段）。
        /// <c>#</c> 壁、<c>.</c> 床、<c>+</c> 扉、<c>1</c> 銅の鍵の扉、<c>2</c> 銀の鍵の扉、<c>E</c> 通用口。
        /// 品・開始位置などの文字は <paramref name="floorMarks"/> に入れたものを床として読み、位置を <paramref name="marks"/> に返す。
        /// </summary>
        public static MansionMap Parse(IReadOnlyList<string> rows, string floorMarks, IList<(char Mark, Cell Cell)> marks)
        {
            if (rows == null) { throw new ArgumentNullException(nameof(rows)); }
            if (floorMarks == null) { throw new ArgumentNullException(nameof(floorMarks)); }
            if (marks == null) { throw new ArgumentNullException(nameof(marks)); }
            if (rows.Count == 0) { throw new ArgumentException("行がありません。", nameof(rows)); }
            var width = rows[0].Length;
            var height = rows.Count;
            var tiles = new TileKind[width * height];
            var locks = new KeyKind[width * height];
            for (var line = 0; line < height; line++)
            {
                if (rows[line].Length != width) { throw new ArgumentException($"{line} 行目の幅 {rows[line].Length} が {width} と違います。", nameof(rows)); }
                var row = height - 1 - line;
                for (var column = 0; column < width; column++)
                {
                    var c = rows[line][column];
                    var index = (row * width) + column;
                    switch (c)
                    {
                        case '#': tiles[index] = TileKind.Wall; break;
                        case '.': tiles[index] = TileKind.Floor; break;
                        case '+': tiles[index] = TileKind.Door; break;
                        case '1':
                            tiles[index] = TileKind.LockedDoor;
                            locks[index] = KeyKind.Copper;
                            break;
                        case '2':
                            tiles[index] = TileKind.LockedDoor;
                            locks[index] = KeyKind.Silver;
                            break;
                        case 'E': tiles[index] = TileKind.Exit; break;
                        default:
                            if (floorMarks.IndexOf(c) < 0) { throw new ArgumentException($"未知の文字 '{c}'（{line} 行目 {column} 列）。", nameof(rows)); }
                            tiles[index] = TileKind.Floor;
                            marks.Add((c, new Cell(column, row)));
                            break;
                    }
                }
            }

            return new MansionMap(width, height, tiles, locks);
        }

        /// <summary>その種類のマスを 1 つ探す（ちょうど 1 つでなければ例外）。</summary>
        public Cell Find(TileKind kind)
        {
            Cell? found = null;
            for (var i = 0; i < _tiles.Length; i++)
            {
                if (_tiles[i] != kind) { continue; }
                if (found != null) { throw new InvalidOperationException($"{kind} が 2 つ以上あります。"); }
                found = CellAt(i);
            }

            return found ?? throw new InvalidOperationException($"{kind} がありません。");
        }

        private int NumberRooms(int[] room)
        {
            for (var i = 0; i < room.Length; i++) { room[i] = -1; }
            var queue = new int[room.Length];
            var count = 0;
            for (var i = 0; i < room.Length; i++)
            {
                if (room[i] >= 0 || !IsRoomTile(_tiles[i])) { continue; }
                var head = 0;
                var tail = 0;
                room[i] = count;
                queue[tail++] = i;
                while (head < tail)
                {
                    var cell = CellAt(queue[head++]);
                    for (var direction = 0; direction < 4; direction++)
                    {
                        var next = Grid.Neighbor(cell, direction);
                        if (!Contains(next)) { continue; }
                        var index = IndexOf(next);
                        if (room[index] >= 0 || !IsRoomTile(_tiles[index])) { continue; }
                        room[index] = count;
                        queue[tail++] = index;
                    }
                }

                count++;
            }

            return count;
        }

        private static bool IsRoomTile(TileKind kind) => kind == TileKind.Floor || kind == TileKind.Exit;
    }

    /// <summary>マス目の小道具。</summary>
    public static class Grid
    {
        /// <summary>隣のマス。<paramref name="direction"/> は 0 右・1 上・2 左・3 下。</summary>
        public static Cell Neighbor(Cell cell, int direction) => direction switch
        {
            0 => new Cell(cell.Column + 1, cell.Row),
            1 => new Cell(cell.Column, cell.Row + 1),
            2 => new Cell(cell.Column - 1, cell.Row),
            3 => new Cell(cell.Column, cell.Row - 1),
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "向きは 0〜3 です。"),
        };
    }
}
