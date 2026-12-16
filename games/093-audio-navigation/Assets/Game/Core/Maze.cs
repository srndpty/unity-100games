using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// グリッド迷路。セルは 2m 四方で、座標は x 右・z 奥（Unity と同じ向き）。
    /// 壁セルと床セルを持ち、生成はシードから決定的（再帰的バックトラッカ）。
    /// </summary>
    public sealed class Maze
    {
        public const int CellUnits = 8192;

        private readonly bool[] _walls;

        private Maze(int size, bool[] walls, int startX, int startZ, int goalX, int goalZ)
        {
            Size = size;
            _walls = walls;
            StartX = startX;
            StartZ = startZ;
            GoalX = goalX;
            GoalZ = goalZ;
        }

        /// <summary>1 辺のセル数（奇数）。</summary>
        public int Size { get; }

        public int StartX { get; }

        public int StartZ { get; }

        public int GoalX { get; }

        public int GoalZ { get; }

        /// <summary>問ごとの大きさ。問が進むほど広くなる。</summary>
        public static int SizeForStage(int stage) => 9 + (stage * 2);

        public static Maze Generate(int seed, int stage)
        {
            var size = SizeForStage(stage);
            var walls = new bool[size * size];
            for (var i = 0; i < walls.Length; i++)
            {
                walls[i] = true;
            }

            var rng = new SeededRandom(seed + (stage * 7919));
            var stack = new Stack<(int X, int Z)>();
            walls[Index(size, 1, 1)] = false;
            stack.Push((1, 1));
            var dirs = new[] { (2, 0), (-2, 0), (0, 2), (0, -2) };
            while (stack.Count > 0)
            {
                var (x, z) = stack.Peek();
                var candidates = new List<(int X, int Z)>();
                foreach (var (dx, dz) in dirs)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (nx > 0 && nx < size - 1 && nz > 0 && nz < size - 1 && walls[Index(size, nx, nz)])
                    {
                        candidates.Add((nx, nz));
                    }
                }

                if (candidates.Count == 0)
                {
                    stack.Pop();
                    continue;
                }

                var next = candidates[rng.Next(candidates.Count)];
                walls[Index(size, (x + next.X) / 2, (z + next.Z) / 2)] = false;
                walls[Index(size, next.X, next.Z)] = false;
                stack.Push(next);
            }

            return new Maze(size, walls, 1, 1, size - 2, size - 2);
        }

        public bool IsWall(int cellX, int cellZ) =>
            cellX < 0 || cellZ < 0 || cellX >= Size || cellZ >= Size || _walls[Index(Size, cellX, cellZ)];

        public static int CellOf(int units) => FloorDiv(units, CellUnits);

        public static int CenterOf(int cell) => (cell * CellUnits) + (CellUnits / 2);

        /// <summary>スタートからゴールへ到達できるか（幅優先）。</summary>
        public bool IsSolvable() => ShortestPathLength() >= 0;

        public int ShortestPathLength()
        {
            var distance = new int[Size * Size];
            for (var i = 0; i < distance.Length; i++)
            {
                distance[i] = -1;
            }

            var queue = new Queue<(int X, int Z)>();
            distance[Index(Size, StartX, StartZ)] = 0;
            queue.Enqueue((StartX, StartZ));
            var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                var (x, z) = queue.Dequeue();
                if (x == GoalX && z == GoalZ)
                {
                    return distance[Index(Size, x, z)];
                }

                foreach (var (dx, dz) in dirs)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (!IsWall(nx, nz) && distance[Index(Size, nx, nz)] < 0)
                    {
                        distance[Index(Size, nx, nz)] = distance[Index(Size, x, z)] + 1;
                        queue.Enqueue((nx, nz));
                    }
                }
            }

            return -1;
        }

        private static int Index(int size, int x, int z) => x + (size * z);

        private static int FloorDiv(int a, int b)
        {
            var q = a / b;
            return a % b != 0 && (a < 0) != (b < 0) ? q - 1 : q;
        }
    }
}
