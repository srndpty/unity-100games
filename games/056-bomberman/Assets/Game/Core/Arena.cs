using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>マスの種類。</summary>
    public enum Tile
    {
        Floor = 0,

        /// <summary>硬い壁（外周と柱）。爆風はこのマスを含めずに止まる。</summary>
        Hard,

        /// <summary>壊せる壁。爆風はこのマスを含めて止まり、壁は燃え終わると床になる。</summary>
        Soft,
    }

    /// <summary>アイテム。壊せる壁の下に隠れ、壁が燃え終わると床に出る。</summary>
    public enum Item
    {
        None = 0,

        /// <summary>火力 +1（爆風の長さ）。</summary>
        Fire,

        /// <summary>爆弾数 +1（同時に置ける数）。</summary>
        Bomb,
    }

    /// <summary>
    /// 盤：マスの種類・アイテム・壊れる途中の印・炎の残り Tick。
    /// マスの番号は 行 × 幅 ＋ 列（行 0 が下、y は上向き）。書き換えは <see cref="Match"/> だけが行う。
    /// </summary>
    public sealed class Arena
    {
        /// <summary>対戦で使う盤の幅（画面の配置がこの大きさ専用なので固定）。</summary>
        public const int StandardWidth = 15;

        /// <summary>対戦で使う盤の高さ。</summary>
        public const int StandardHeight = 13;

        private readonly Tile[] _tiles;
        private readonly Item[] _items;
        private readonly bool[] _breaking;
        private readonly int[] _fire;

        internal Arena(int width, int height)
        {
            if (width < 3 || height < 3) { throw new ArgumentOutOfRangeException(nameof(width), "盤は 3 × 3 以上です。"); }
            Width = width;
            Height = height;
            _tiles = new Tile[width * height];
            _items = new Item[width * height];
            _breaking = new bool[width * height];
            _fire = new int[width * height];
        }

        private Arena(Arena source)
        {
            Width = source.Width;
            Height = source.Height;
            _tiles = (Tile[])source._tiles.Clone();
            _items = (Item[])source._items.Clone();
            _breaking = (bool[])source._breaking.Clone();
            _fire = (int[])source._fire.Clone();
        }

        public int Width { get; }

        public int Height { get; }

        public int CellCount => _tiles.Length;

        public int Index(int column, int row) => (row * Width) + column;

        public int Column(int cell) => cell % Width;

        public int Row(int cell) => cell / Width;

        public bool InBounds(int column, int row) => column >= 0 && column < Width && row >= 0 && row < Height;

        public Tile TileAt(int cell) => _tiles[cell];

        /// <summary>床に出ているアイテム（壁の下に隠れている物は None）。</summary>
        public Item VisibleItem(int cell) => _tiles[cell] == Tile.Floor ? _items[cell] : Item.None;

        /// <summary>壁の下に隠れている物も含めたアイテム（生成の検査・テスト用）。</summary>
        public Item ItemUnder(int cell) => _items[cell];

        /// <summary>爆風が当たって燃え終わるのを待っている壊せる壁か。</summary>
        public bool IsBreaking(int cell) => _breaking[cell];

        /// <summary>炎の残り Tick（0 なら燃えていない）。</summary>
        public int Fire(int cell) => _fire[cell];

        public bool IsBurning(int cell) => _fire[cell] > 0;

        internal void SetTile(int cell, Tile tile) => _tiles[cell] = tile;

        internal void SetItem(int cell, Item item) => _items[cell] = item;

        internal void SetBreaking(int cell, bool value) => _breaking[cell] = value;

        internal void SetFire(int cell, int ticks) => _fire[cell] = ticks;

        internal Arena Clone() => new(this);

        /// <summary>硬い壁の配置：外周と、内側の (偶数, 偶数) の柱。</summary>
        public static bool IsStandardPillar(int width, int height, int column, int row)
        {
            if (column == 0 || row == 0 || column == width - 1 || row == height - 1) { return true; }
            return column % 2 == 0 && row % 2 == 0;
        }

        /// <summary>開始マス（座席の順：左上・右上・左下・右下）の列。</summary>
        public static int SpawnColumn(int width, int seat) => seat % 2 == 0 ? 1 : width - 2;

        /// <summary>開始マスの行。</summary>
        public static int SpawnRow(int height, int seat) => seat < 2 ? height - 2 : 1;

        /// <summary>開始マスと、その内側の横・縦の隣（L 字の 3 マス）か。壊せる壁を置かない。</summary>
        public static bool IsSpawnClearing(int width, int height, int column, int row)
        {
            for (var seat = 0; seat < Match.Seats; seat++)
            {
                var c = SpawnColumn(width, seat);
                var r = SpawnRow(height, seat);
                var sx = c == 1 ? 1 : -1;
                var sy = r == 1 ? 1 : -1;
                if ((column == c && row == r) || (column == c + sx && row == r) || (column == c && row == r + sy)) { return true; }
            }

            return false;
        }

        /// <summary>壊せる壁を置ける候補のマスの数（標準の盤で 101）。</summary>
        public static int SoftCandidateCount(int width, int height)
        {
            var count = 0;
            for (var row = 0; row < height; row++)
            {
                for (var column = 0; column < width; column++)
                {
                    if (!IsStandardPillar(width, height, column, row) && !IsSpawnClearing(width, height, column, row)) { count++; }
                }
            }

            return count;
        }

        /// <summary>設定の割合で置く壊せる壁の数（切り捨て）。</summary>
        public static int SoftWallCount(MatchConfig config) =>
            SoftCandidateCount(StandardWidth, StandardHeight) * config.SoftWallPercent / 100;

        /// <summary>
        /// 標準の盤を作る。壊せる壁は候補をシードでシャッフルして先頭から決まった数だけ置き、
        /// アイテムは置いた壁を別の系列でシャッフルして先頭から火力・爆弾数の順に隠す。
        /// </summary>
        internal static Arena Generate(MatchConfig config, int seed)
        {
            var arena = new Arena(StandardWidth, StandardHeight);
            var candidates = new int[SoftCandidateCount(StandardWidth, StandardHeight)];
            var n = 0;
            for (var row = 0; row < StandardHeight; row++)
            {
                for (var column = 0; column < StandardWidth; column++)
                {
                    var cell = arena.Index(column, row);
                    if (IsStandardPillar(StandardWidth, StandardHeight, column, row))
                    {
                        arena._tiles[cell] = Tile.Hard;
                    }
                    else if (!IsSpawnClearing(StandardWidth, StandardHeight, column, row))
                    {
                        candidates[n++] = cell;
                    }
                }
            }

            Shuffle(candidates, RandomSeries.Derive(seed, 0, RandomPurpose.Walls));
            var walls = new int[SoftWallCount(config)];
            Array.Copy(candidates, walls, walls.Length);
            foreach (var cell in walls) { arena._tiles[cell] = Tile.Soft; }

            Shuffle(walls, RandomSeries.Derive(seed, 0, RandomPurpose.Items));
            for (var i = 0; i < config.FireItems + config.BombItems; i++)
            {
                arena._items[walls[i]] = i < config.FireItems ? Item.Fire : Item.Bomb;
            }

            return arena;
        }

        private static void Shuffle(int[] values, RandomSeries random)
        {
            for (var i = values.Length - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }
    }

    /// <summary>乱数の用途（試合シードから系列を分ける）。</summary>
    public static class RandomPurpose
    {
        public const int Walls = 1;
        public const int Items = 2;

        /// <summary>CPU の判断。座席ごとに Cpu + 座席。</summary>
        public const int Cpu = 10;
    }
}
