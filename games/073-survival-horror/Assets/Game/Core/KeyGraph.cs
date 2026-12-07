using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 鍵と扉の状態空間の検証（題材固有「鍵消費で進行不能にならない」）。状態は（拾った鍵の集合, 開けた鍵の扉の集合）で、
    /// 持っている鍵は「拾った − 開けるのに使った」を種類ごとに数える。開始から届く全ての状態について、そこから通用口へ届く状態があることを確かめる。
    /// <list type="bullet">
    /// <item>歩ける所：壁でないマス。ふつうの扉は開けて通れるので通れる。鍵の扉は開けた後だけ通れる。敵と弾は数えない（弾を使わずに進める）。</item>
    /// <item>状態の移り方：届く所にある鍵を拾う。届く所に隣り合う鍵の扉を、同じ種類の鍵を持っていれば開ける（鍵は消える）。</item>
    /// </list>
    /// どの順に拾い・使っても詰まない地図だけを通す。1 本の鍵で 2 枚の扉のどちらかを開けられる地図は、行き止まりの側に使った状態で拒否される。
    /// </summary>
    public static class KeyGraph
    {
        /// <summary>鍵と鍵の扉の合計の上限（状態の数を 2^上限 に抑える）。</summary>
        public const int MaxParts = 16;

        /// <summary>検証の結果。詰む状態が見つかったら <see cref="Ok"/> が false で、その状態を <see cref="Reason"/> に書く。</summary>
        public readonly struct Result
        {
            public Result(bool ok, int states, string reason)
            {
                Ok = ok;
                States = states;
                Reason = reason;
            }

            public bool Ok { get; }

            /// <summary>開始から届いた状態の数。</summary>
            public int States { get; }

            public string Reason { get; }
        }

        /// <summary>地図・開始・鍵の置き場から検証する。</summary>
        public static Result Check(MansionMap map, Cell start, IReadOnlyList<(Cell Cell, KeyKind Kind)> keys)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            if (keys == null) { throw new ArgumentNullException(nameof(keys)); }
            var exit = map.Find(TileKind.Exit);
            var locked = new List<Cell>();
            foreach (var door in map.Doors)
            {
                if (map[door] == TileKind.LockedDoor) { locked.Add(door); }
            }

            if (keys.Count + locked.Count > MaxParts) { throw new ArgumentException($"鍵と鍵の扉は合わせて {MaxParts} 個までにしてください。", nameof(keys)); }

            var region = new bool[map.Count];
            var queue = new int[map.Count];
            var states = new List<int>();
            var index = new Dictionary<int, int>();
            var edges = new List<List<int>>();
            var goal = new List<bool>();
            var keyBits = keys.Count;
            Visit(0);
            for (var s = 0; s < states.Count; s++)
            {
                var state = states[s];
                var picked = state & ((1 << keyBits) - 1);
                var opened = state >> keyBits;
                Flood(map, start, locked, opened, region, queue);
                goal[s] = region[map.IndexOf(exit)];
                for (var k = 0; k < keys.Count; k++)
                {
                    if ((picked & (1 << k)) != 0 || !region[map.IndexOf(keys[k].Cell)]) { continue; }
                    edges[s].Add(Visit(state | (1 << k)));
                }

                for (var d = 0; d < locked.Count; d++)
                {
                    if ((opened & (1 << d)) != 0) { continue; }
                    var kind = map.LockOf(locked[d]);
                    if (Held(keys, locked, map, picked, opened, kind) <= 0 || !Beside(map, locked[d], region)) { continue; }
                    edges[s].Add(Visit(state | (1 << (keyBits + d))));
                }
            }

            // 通用口へ届く状態から逆にたどり、届けない状態を探す（状態は高々 2^16 なので不動点で十分）。
            var good = new bool[states.Count];
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var s = 0; s < states.Count; s++)
                {
                    if (good[s]) { continue; }
                    var ok = goal[s];
                    foreach (var next in edges[s]) { ok |= good[next]; }
                    if (!ok) { continue; }
                    good[s] = true;
                    changed = true;
                }
            }

            for (var s = 0; s < states.Count; s++)
            {
                if (!good[s]) { return new Result(false, states.Count, Describe(states[s], keys, locked)); }
            }

            return new Result(true, states.Count, string.Empty);

            int Visit(int state)
            {
                if (index.TryGetValue(state, out var found)) { return found; }
                index[state] = states.Count;
                states.Add(state);
                edges.Add(new List<int>());
                goal.Add(false);
                return states.Count - 1;
            }

            string Describe(int state, IReadOnlyList<(Cell Cell, KeyKind Kind)> allKeys, List<Cell> doors)
            {
                var parts = new List<string>();
                for (var k = 0; k < allKeys.Count; k++)
                {
                    if ((state & (1 << k)) != 0) { parts.Add($"{allKeys[k].Kind} の鍵 {allKeys[k].Cell} を拾った"); }
                }

                for (var d = 0; d < doors.Count; d++)
                {
                    if ((state & (1 << (keyBits + d))) != 0) { parts.Add($"扉 {doors[d]} を開けた"); }
                }

                var what = parts.Count == 0 ? "始めの状態" : string.Join("・", parts);
                return $"{what}の後、通用口へ届かなくなります。";
            }
        }

        private static int Held(IReadOnlyList<(Cell Cell, KeyKind Kind)> keys, List<Cell> locked, MansionMap map, int picked, int opened, KeyKind kind)
        {
            var count = 0;
            for (var k = 0; k < keys.Count; k++)
            {
                if ((picked & (1 << k)) != 0 && keys[k].Kind == kind) { count++; }
            }

            for (var d = 0; d < locked.Count; d++)
            {
                if ((opened & (1 << d)) != 0 && map.LockOf(locked[d]) == kind) { count--; }
            }

            return count;
        }

        private static bool Beside(MansionMap map, Cell door, bool[] region)
        {
            for (var direction = 0; direction < 4; direction++)
            {
                var next = Grid.Neighbor(door, direction);
                if (map.Contains(next) && region[map.IndexOf(next)]) { return true; }
            }

            return false;
        }

        private static void Flood(MansionMap map, Cell start, List<Cell> locked, int opened, bool[] region, int[] queue)
        {
            for (var i = 0; i < region.Length; i++) { region[i] = false; }
            if (!map.Contains(start) || map[start] == TileKind.Wall) { return; }
            var head = 0;
            var tail = 0;
            region[map.IndexOf(start)] = true;
            queue[tail++] = map.IndexOf(start);
            while (head < tail)
            {
                var cell = map.CellAt(queue[head++]);
                for (var direction = 0; direction < 4; direction++)
                {
                    var next = Grid.Neighbor(cell, direction);
                    if (!map.Contains(next) || map[next] == TileKind.Wall) { continue; }
                    var nextIndex = map.IndexOf(next);
                    if (region[nextIndex]) { continue; }
                    if (map[next] == TileKind.LockedDoor && (opened & (1 << locked.IndexOf(next))) == 0) { continue; }
                    region[nextIndex] = true;
                    queue[tail++] = nextIndex;
                }
            }
        }
    }
}
