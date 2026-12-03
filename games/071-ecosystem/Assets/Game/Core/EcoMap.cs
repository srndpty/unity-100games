using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>地形（変わらない）。マスの番号は <c>y * Width + x</c>、y = 0 が一番上の行。</summary>
    public sealed class EcoMap
    {
        private static readonly Vec2i[] _steps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

        private readonly Ground[] _ground;
        private readonly bool[] _waterside;

        private EcoMap(int width, int height, Ground[] ground)
        {
            Width = width;
            Height = height;
            _ground = ground;
            _waterside = new bool[ground.Length];
            for (var i = 0; i < ground.Length; i++)
            {
                if (ground[i] != Ground.Meadow) { continue; }
                MeadowCount++;
                var p = PointOf(i);
                foreach (var s in _steps)
                {
                    var q = p + s;
                    if (Contains(q) && ground[IndexOf(q)] == Ground.Water) { _waterside[i] = true; }
                }
            }
        }

        public int Width { get; }

        public int Height { get; }

        public int CellCount => _ground.Length;

        public int MeadowCount { get; }

        /// <summary>上下左右の 4 近傍の向き（右・左・下・上の順）。</summary>
        public static IReadOnlyList<Vec2i> Neighbors { get; } = Array.AsReadOnly(_steps);

        /// <summary>4 近傍の k 番目（0〜3）。毎 Tick の走査で列挙子を作らないために添字で読む（027）。</summary>
        public static Vec2i Dir(int k) => _steps[k];

        public static bool IsKnown(char c) => c == '.' || c == '#' || c == '~';

        public static EcoMap Parse(IReadOnlyList<string> rows)
        {
            var h = rows.Count;
            var w = rows[0].Length;
            var g = new Ground[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    g[(y * w) + x] = rows[y][x] switch
                    {
                        '.' => Ground.Meadow,
                        '#' => Ground.Rock,
                        '~' => Ground.Water,
                        _ => throw new ArgumentException($"地図の文字が不明（{rows[y][x]}）"),
                    };
                }
            }

            return new EcoMap(w, h, g);
        }

        public bool Contains(Vec2i p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

        public int IndexOf(Vec2i p) => (p.Y * Width) + p.X;

        public Vec2i PointOf(int index) => new(index % Width, index / Width);

        public Ground GroundAt(int index) => _ground[index];

        public Ground GroundAt(Vec2i p) => _ground[IndexOf(p)];

        /// <summary>草地か（地図の外は false）。草地だけが歩ける・草が育つ。</summary>
        public bool IsMeadow(Vec2i p) => Contains(p) && _ground[IndexOf(p)] == Ground.Meadow;

        /// <summary>上下左右に水がある草地か。</summary>
        public bool IsWaterside(int index) => _waterside[index];

        /// <summary>草地が上下左右で 1 つにつながっているか。</summary>
        public bool MeadowsConnected()
        {
            var start = Array.IndexOf(_ground, Ground.Meadow);
            if (start < 0) { return false; }
            var seen = new bool[_ground.Length];
            var queue = new Queue<int>();
            queue.Enqueue(start);
            seen[start] = true;
            var count = 0;
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                count++;
                var p = PointOf(i);
                foreach (var s in _steps)
                {
                    var q = p + s;
                    if (!IsMeadow(q)) { continue; }
                    var j = IndexOf(q);
                    if (seen[j]) { continue; }
                    seen[j] = true;
                    queue.Enqueue(j);
                }
            }

            return count == MeadowCount;
        }
    }
}
