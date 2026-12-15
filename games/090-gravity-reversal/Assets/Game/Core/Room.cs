using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>地図の 1 マスの種類。</summary>
    public enum TileKind : byte
    {
        Empty,

        /// <summary>壁。どの面にも立てる。</summary>
        Wall,

        /// <summary>灰色の床（固体）。この面に立っている間は重力を切り替えられない。</summary>
        Lock,

        /// <summary>トゲ。向きを持たず、マスを各辺 3 px 内側へ縮めた箱に触れると倒れる。</summary>
        Spike,

        /// <summary>ゴール。マスに重なるとクリア。</summary>
        Goal,
    }

    /// <summary>
    /// 1 部屋。正方形で、行 0 が最下段。範囲外は空き（体が部屋の外へ出たら倒れる）。
    /// 固体は壁と灰色の床。
    /// </summary>
    public sealed class Room : ISolidGrid
    {
        /// <summary>トゲの当たりをマスの各辺から縮める幅。</summary>
        public const int SpikeInset = 3 * Units.Pixel;

        private readonly TileKind[] _tiles;

        internal Room(int index, string name, string hint, int size, TileKind[] tiles, int startColumn, int startRow, Gravity startGravity)
        {
            Index = index;
            Name = name;
            Hint = hint;
            Size = size;
            _tiles = tiles;
            StartColumn = startColumn;
            StartRow = startRow;
            StartGravity = startGravity;
            StartBox = GravityFrame.PlaceInTile(startGravity, startColumn, startRow, Player.Width, Player.Height);
            Fingerprint = ComputeFingerprint();
        }

        /// <summary>0 から数えた部屋の番号。</summary>
        public int Index { get; }
        public string Name { get; }
        public string Hint { get; }

        /// <summary>一辺のマス数。</summary>
        public int Size { get; }

        /// <summary>一辺の長さ（単位）。</summary>
        public int Extent => Size * Units.Tile;

        public int StartColumn { get; }
        public int StartRow { get; }
        public Gravity StartGravity { get; }

        /// <summary>自機の始めの箱（始めの重力の側の面に足を着ける）。</summary>
        public Box StartBox { get; }

        /// <summary>動きを決める内容（大きさ・全てのマス・始めの位置と重力）の指紋。名前と案内は含まない。</summary>
        public uint Fingerprint { get; }

        public bool InRange(int column, int row) => column >= 0 && column < Size && row >= 0 && row < Size;

        public TileKind TileAt(int column, int row) => InRange(column, row) ? _tiles[(row * Size) + column] : TileKind.Empty;

        public bool IsSolid(int column, int row)
        {
            var kind = TileAt(column, row);
            return kind == TileKind.Wall || kind == TileKind.Lock;
        }

        /// <summary>箱が部屋の中に収まっているか。</summary>
        public bool Contains(Box box) => box.Left >= 0 && box.Bottom >= 0 && box.Right <= Extent && box.Top <= Extent;

        public static Box TileBox(int column, int row) => new(column * Units.Tile, row * Units.Tile, Units.Tile, Units.Tile);

        public static Box SpikeBox(int column, int row) =>
            new((column * Units.Tile) + SpikeInset, (row * Units.Tile) + SpikeInset, Units.Tile - (2 * SpikeInset), Units.Tile - (2 * SpikeInset));

        /// <summary>箱が重なるマスに、指定の種類の当たりがあるか（トゲは縮めた箱、ゴールはマス全体）。</summary>
        public bool Touches(Box box, TileKind kind)
        {
            var c0 = Units.FloorDiv(box.Left, Units.Tile);
            var c1 = Units.FloorDiv(box.Right - 1, Units.Tile);
            var r0 = Units.FloorDiv(box.Bottom, Units.Tile);
            var r1 = Units.FloorDiv(box.Top - 1, Units.Tile);
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    if (TileAt(c, r) != kind) { continue; }
                    var hit = kind == TileKind.Spike ? SpikeBox(c, r) : TileBox(c, r);
                    if (hit.Overlaps(box)) { return true; }
                }
            }

            return false;
        }

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(Size);
            foreach (var tile in _tiles) { hash.Mix((int)tile); }
            hash.Mix(StartColumn);
            hash.Mix(StartRow);
            hash.Mix((int)StartGravity);
            return hash.Value;
        }
    }
}
