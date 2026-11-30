using System;
using TileMotion;

namespace Game.Core
{
    public enum Dir
    {
        Up,
        Right,
        Down,
        Left,
    }

    public enum Ground
    {
        /// <summary>歩ける地面（耕せない）。</summary>
        Grass,

        /// <summary>畑のマス（歩ける・耕せる）。</summary>
        Field,

        /// <summary>柵・家の壁（通れない）。</summary>
        Wall,

        /// <summary>寝床（家の戸口。通れない。向かって使うと寝る）。</summary>
        Bed,

        /// <summary>種屋の台（通れない。向かって使うと店を開く）。</summary>
        Shop,

        /// <summary>出荷箱（通れない。向かって使うと収穫物を全て入れる）。</summary>
        ShipBox,
    }

    /// <summary>
    /// 農場の地図（固定。画面の配置がこの大きさ専用なので設定にしない）。y は上から下へ増える。
    /// 畑は 8 × 5 マスの 1 枚。
    /// </summary>
    public static class FarmMap
    {
        public const int Width = 20;
        public const int Height = 11;

        private static readonly string[] _layout =
        {
            "####################",
            "#HHHH..............#",
            "#HHHH...FFFFFFFF...#",
            "#HHBH...FFFFFFFF.S.#",
            "#.......FFFFFFFF...#",
            "#.P.....FFFFFFFF...#",
            "#.......FFFFFFFF.X.#",
            "#..................#",
            "#..................#",
            "#..................#",
            "####################",
        };

        private static readonly Ground[] _cells = Parse(out StartX, out StartY, out FieldCellCount);

        public static readonly int StartX;
        public static readonly int StartY;

        /// <summary>畑のマスの数（40）。</summary>
        public static readonly int FieldCellCount;

        public static readonly uint Fingerprint = ComputeFingerprint();

        public static bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public static Ground At(int x, int y) => InBounds(x, y) ? _cells[Index(x, y)] : Ground.Wall;

        public static int Index(int x, int y) => (y * Width) + x;

        public static bool Walkable(int x, int y)
        {
            var g = At(x, y);
            return g == Ground.Grass || g == Ground.Field;
        }

        public static int Dx(Dir d) => d == Dir.Right ? 1 : d == Dir.Left ? -1 : 0;

        public static int Dy(Dir d) => d == Dir.Down ? 1 : d == Dir.Up ? -1 : 0;

        private static Ground[] Parse(out int startX, out int startY, out int fieldCount)
        {
            if (_layout.Length != Height) { throw new InvalidOperationException("地図の高さが違います"); }
            var cells = new Ground[Width * Height];
            startX = -1;
            startY = -1;
            fieldCount = 0;
            for (int y = 0; y < Height; y++)
            {
                if (_layout[y].Length != Width) { throw new InvalidOperationException($"地図の {y} 行目の幅が違います"); }
                for (int x = 0; x < Width; x++)
                {
                    var ch = _layout[y][x];
                    Ground g;
                    switch (ch)
                    {
                        case '.': g = Ground.Grass; break;
                        case 'P': g = Ground.Grass; startX = x; startY = y; break;
                        case 'F': g = Ground.Field; fieldCount++; break;
                        case '#':
                        case 'H': g = Ground.Wall; break;
                        case 'B': g = Ground.Bed; break;
                        case 'S': g = Ground.Shop; break;
                        case 'X': g = Ground.ShipBox; break;
                        default: throw new InvalidOperationException($"地図の文字 {ch} は使えません");
                    }

                    cells[(y * Width) + x] = g;
                }
            }

            return cells;
        }

        private static uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(Width);
            h.Mix(Height);
            foreach (var g in _cells) { h.Mix((int)g); }
            h.Mix(StartX);
            h.Mix(StartY);
            return h.Value;
        }
    }
}
