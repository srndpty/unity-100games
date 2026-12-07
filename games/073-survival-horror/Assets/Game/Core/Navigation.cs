using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 目標のマスへの歩く経路（4 近傍、030 から複製）。目標から幅優先で歩数を数え、歩数が 1 小さい隣へ進む。
    /// 同じ歩数の隣が複数あれば 右・上・左・下 の順で選ぶ（決まった経路になる）。目標か、歩ける所（扉の開閉）が変わったときだけ数え直す。
    /// </summary>
    internal sealed class PathField
    {
        private readonly IPassage _passage;
        private readonly int[] _distance;
        private readonly int[] _queue;
        private int _version = -1;

        public PathField(IPassage passage)
        {
            _passage = passage ?? throw new ArgumentNullException(nameof(passage));
            _distance = new int[passage.Map.Count];
            _queue = new int[passage.Map.Count];
        }

        /// <summary>同じ扉の状態を読む別の経路として複製する（複製した試合の扉を読む）。</summary>
        public PathField CloneFor(IPassage passage)
        {
            var copy = new PathField(passage);
            Array.Copy(_distance, copy._distance, _distance.Length);
            copy.Goal = Goal;
            copy._version = _version;
            return copy;
        }

        /// <summary>今の目標（まだ数えていなければ null）。</summary>
        public Cell? Goal { get; private set; }

        /// <summary>目標までの歩数（届かなければ -1）。</summary>
        public int DistanceTo(Cell from, Cell goal)
        {
            Prepare(goal);
            var map = _passage.Map;
            return map.Contains(from) ? _distance[map.IndexOf(from)] : -1;
        }

        /// <summary><paramref name="from"/> から <paramref name="goal"/> へ 1 歩進んだマス。着いている・届かないなら <paramref name="from"/>。</summary>
        public Cell NextStep(Cell from, Cell goal)
        {
            Prepare(goal);
            var map = _passage.Map;
            if (!map.Contains(from)) { return from; }
            var d = _distance[map.IndexOf(from)];
            if (d <= 0) { return from; }
            for (var direction = 0; direction < 4; direction++)
            {
                var next = Grid.Neighbor(from, direction);
                if (map.Contains(next) && _distance[map.IndexOf(next)] == d - 1) { return next; }
            }

            return from;
        }

        private void Prepare(Cell goal)
        {
            if (Goal == goal && _version == _passage.Version) { return; }
            Goal = goal;
            _version = _passage.Version;
            Flood(_passage, goal, int.MaxValue, _distance, _queue);
        }

        /// <summary>歩けるマスを <paramref name="start"/> から幅優先で数える（<paramref name="limit"/> 歩まで）。数えたマスの数を返す。</summary>
        internal static int Flood(IPassage passage, Cell start, int limit, int[] distance, int[] queue)
        {
            for (var i = 0; i < distance.Length; i++) { distance[i] = -1; }
            var map = passage.Map;
            if (!passage.Passable(start)) { return 0; }
            var head = 0;
            var tail = 0;
            var first = map.IndexOf(start);
            distance[first] = 0;
            queue[tail++] = first;
            while (head < tail)
            {
                var index = queue[head++];
                var d = distance[index];
                if (d >= limit) { continue; }
                var cell = map.CellAt(index);
                for (var direction = 0; direction < 4; direction++)
                {
                    var next = Grid.Neighbor(cell, direction);
                    if (!passage.Passable(next)) { continue; }
                    var nextIndex = map.IndexOf(next);
                    if (distance[nextIndex] >= 0) { continue; }
                    distance[nextIndex] = d + 1;
                    queue[tail++] = nextIndex;
                }
            }

            return tail;
        }
    }

    /// <summary>
    /// 捜索で次に向かうマスを選ぶ。見失った位置から歩いて <c>radius</c> 歩以内の歩けるマスから、乱数で 1 つ選ぶ
    /// （中心と扉は除く。ほかになければ中心）。
    /// </summary>
    internal sealed class SearchArea
    {
        private readonly int _radius;
        private readonly int[] _distance;
        private readonly int[] _queue;

        public SearchArea(int cellCount, int radius)
        {
            if (radius < 0) { throw new ArgumentOutOfRangeException(nameof(radius), radius, "範囲は 0 以上にしてください。"); }
            _radius = radius;
            _distance = new int[cellCount];
            _queue = new int[cellCount];
        }

        public Cell Pick(IPassage passage, Cell center, RandomSeries random)
        {
            if (passage == null) { throw new ArgumentNullException(nameof(passage)); }
            if (random == null) { throw new ArgumentNullException(nameof(random)); }
            var count = PathField.Flood(passage, center, _radius, _distance, _queue);

            // 幅優先の順（決まった順）に並んだ候補から、中心（先頭）と扉を除いて選ぶ。
            var candidates = 0;
            for (var i = 1; i < count; i++)
            {
                if (!passage.Map.IsDoor(passage.Map.CellAt(_queue[i]))) { _queue[1 + candidates++] = _queue[i]; }
            }

            return candidates == 0 ? center : passage.Map.CellAt(_queue[1 + random.Next(candidates)]);
        }
    }
}
