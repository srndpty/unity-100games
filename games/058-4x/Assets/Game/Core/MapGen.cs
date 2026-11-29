using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>生成した地図：地形・遺跡・2 文明の開始地点。</summary>
    public sealed class MapData
    {
        public MapData(Terrain[] terrain, bool[] ruins, int[] starts)
        {
            Terrain = terrain;
            Ruins = ruins;
            Starts = starts;
        }

        public Terrain[] Terrain { get; }

        public bool[] Ruins { get; }

        /// <summary>文明ごとの開始地点（開拓者のマス）。</summary>
        public int[] Starts { get; }
    }

    /// <summary>
    /// 地図の生成：シードで盤の前半（番号 0〜Count/2−1）の地形を決め、点対称（番号 i と Count−1−i）に写す。
    /// 開始地点と周り 1 は平地か草原、遺跡は開始地点から 3 以上離して対称に置く。
    /// 開始地点どうしが通れるマスでつながらなければ、同じ系列の次の候補を作る。
    /// </summary>
    public static class MapGen
    {
        private static readonly int[] _weights = { 30, 26, 14, 12, 8, 10 };

        public static MapData Generate(GameRules rules, RandomSeries random)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (random == null) { throw new ArgumentNullException(nameof(random)); }
            for (var attempt = 0; attempt < 200; attempt++)
            {
                var map = TryGenerate(rules, random);
                if (map != null) { return map; }
            }

            throw new InvalidOperationException("つながった地図を作れませんでした。");
        }

        /// <summary>開始地点（文明 0）：左から 2 列目・中ほどの行。文明 1 はその向かい。</summary>
        public static int StartOf(GameRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return StartOf(rules.Width, rules.Height);
        }

        /// <summary>盤の大きさから開始地点（設定の検証でも使う）。</summary>
        public static int StartOf(int width, int height) => ((height / 2) * width) + 2;

        private static MapData? TryGenerate(GameRules rules, RandomSeries random)
        {
            var board = rules.Board;
            var n = board.Count;
            var terrain = new Terrain[n];
            for (var i = 0; i < n / 2; i++) { terrain[i] = (Terrain)random.Weighted(_weights); }

            // 海と山は塊にする：隣の過半が同じなら同じにする 1 回の均し（前半だけ、写す前）
            var smooth = (Terrain[])terrain.Clone();
            for (var i = 0; i < n / 2; i++)
            {
                var counts = new int[6];
                foreach (var nb in board.Neighbors(i))
                {
                    if (nb < n / 2) { counts[(int)terrain[nb]]++; }
                }

                for (var t = 0; t < 6; t++)
                {
                    if (counts[t] >= 4) { smooth[i] = (Terrain)t; }
                }
            }

            terrain = smooth;
            var start = StartOf(rules);
            terrain[start] = Terrain.Grassland;
            foreach (var nb in board.Neighbors(start))
            {
                if (!Catalog.Of(terrain[nb]).Passable || terrain[nb] == Terrain.Forest) { terrain[nb] = Terrain.Plains; }
            }

            for (var i = 0; i < n / 2; i++) { terrain[board.Mirror(i)] = terrain[i]; }

            // 開始地点の周りは前半と後半をまたぎうるので、写した後にもう一度整える（対称を保つ）
            foreach (var s in new[] { start, board.Mirror(start) })
            {
                terrain[s] = Terrain.Grassland;
                foreach (var nb in board.Neighbors(s))
                {
                    if (!Catalog.Of(terrain[nb]).Passable || terrain[nb] == Terrain.Forest)
                    {
                        terrain[nb] = Terrain.Plains;
                        terrain[board.Mirror(nb)] = Terrain.Plains;
                    }
                }
            }

            var ruins = new bool[n];
            var candidates = new List<int>();
            for (var i = 0; i < n / 2; i++)
            {
                if (Catalog.Of(terrain[i]).Passable && board.Distance(i, start) >= 3 && board.Distance(i, board.Mirror(start)) >= 3 && board.Distance(i, board.Mirror(i)) >= 2)
                {
                    candidates.Add(i);
                }
            }

            for (var k = 0; k < rules.Ruins / 2; k++)
            {
                if (candidates.Count == 0) { return null; }
                var pick = candidates[random.Next(candidates.Count)];
                candidates.Remove(pick);
                ruins[pick] = true;
                ruins[board.Mirror(pick)] = true;
            }

            var starts = new[] { start, board.Mirror(start) };
            return Connected(board, terrain, starts[0], starts[1]) ? new MapData(terrain, ruins, starts) : null;
        }

        /// <summary>通れるマスだけで a から b へ行けるか。</summary>
        public static bool Connected(Board board, Terrain[] terrain, int a, int b)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            if (terrain == null) { throw new ArgumentNullException(nameof(terrain)); }
            var seen = new bool[board.Count];
            var queue = new Queue<int>();
            queue.Enqueue(a);
            seen[a] = true;
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                if (i == b) { return true; }
                foreach (var nb in board.Neighbors(i))
                {
                    if (seen[nb] || !Catalog.Of(terrain[nb]).Passable) { continue; }
                    seen[nb] = true;
                    queue.Enqueue(nb);
                }
            }

            return false;
        }
    }
}
