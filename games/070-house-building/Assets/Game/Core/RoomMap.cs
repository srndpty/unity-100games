using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>床のつながり 1 つ（壁のない辺でたどった床のマスの集まり）。</summary>
    public sealed class Room
    {
        internal Room(int index, Vec2i anchor)
        {
            Index = index;
            Anchor = anchor;
        }

        public int Index { get; }

        /// <summary>最初に見つけたマス（番号の一番小さいマス。名札の位置）。</summary>
        public Vec2i Anchor { get; }

        public int CellCount { get; internal set; }

        /// <summary>壁で囲まれている（壁のない辺の先が全て同じ部屋の床）。</summary>
        public bool Closed { get; internal set; } = true;

        /// <summary>中の家具から決めた種類（閉じていない床では None）。</summary>
        public RoomKind Kinds { get; internal set; }

        /// <summary>ベッドで寝られる人数。</summary>
        public int Sleeps { get; internal set; }

        /// <summary>部屋に面する窓の数。</summary>
        public int Windows { get; internal set; }

        /// <summary>玄関（片側が床なし・敷地の外の扉）がある。</summary>
        public bool HasEntrance { get; internal set; }

        /// <summary>玄関から扉を通って行ける。</summary>
        public bool Reachable { get; internal set; }

        internal int Tags { get; set; }

        /// <summary>中にその役割（<see cref="FurnitureTag"/>）の家具がある（要件の説明で足りない物を挙げるのに使う）。</summary>
        public bool Has(FurnitureTag tag) => tag != FurnitureTag.None && (Tags & (1 << (int)tag)) != 0;
    }

    /// <summary>
    /// 部屋と接続。家の状態から毎回作り直す純粋な計算で、作り直しの口は Core の中だけ（065：派生の状態を外から作り直させない）。
    /// 扉・窓は壁として部屋を分け、扉は両側の部屋をつなぐ。片側が床なし（敷地の外を含む）の扉が玄関。
    /// </summary>
    public sealed class RoomMap
    {
        private readonly int[] _roomOf;

        private RoomMap(int[] roomOf, List<Room> rooms, int entrances)
        {
            _roomOf = roomOf;
            Rooms = new ReadOnlyCollection<Room>(rooms);
            EntranceCount = entrances;
        }

        public IReadOnlyList<Room> Rooms { get; }

        /// <summary>玄関（片側が床なし・敷地の外の扉）の数。</summary>
        public int EntranceCount { get; }

        /// <summary>マスの部屋の番号（床がなければ -1）。</summary>
        public int RoomAt(Vec2i cell) => Lot.Contains(cell) ? _roomOf[Lot.Cell(cell)] : -1;

        internal static RoomMap Compute(House house, HouseRules rules)
        {
            var roomOf = new int[Lot.CellCount];
            for (var i = 0; i < roomOf.Length; i++) { roomOf[i] = -1; }
            var rooms = new List<Room>();
            var queue = new Queue<Vec2i>();
            for (var i = 0; i < Lot.CellCount; i++)
            {
                var start = Lot.CellAt(i);
                if (roomOf[i] >= 0 || house.FloorAt(start) == FloorKind.None) { continue; }
                var room = new Room(rooms.Count, start);
                rooms.Add(room);
                roomOf[i] = room.Index;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue();
                    room.CellCount++;
                    foreach (var f in Lot.Directions)
                    {
                        if (house.HasWall(Lot.EdgeToward(c, f))) { continue; }
                        var n = Lot.Step(c, f);
                        if (!Lot.Contains(n) || house.FloorAt(n) == FloorKind.None)
                        {
                            room.Closed = false;
                            continue;
                        }

                        var ni = Lot.Cell(n);
                        if (roomOf[ni] >= 0) { continue; }
                        roomOf[ni] = room.Index;
                        queue.Enqueue(n);
                    }
                }
            }

            foreach (var p in house.Pieces)
            {
                var room = rooms[roomOf[Lot.Cell(p.Origin)]];
                var type = rules.Furniture[p.Kind];
                room.Tags |= 1 << (int)type.Tag;
                room.Sleeps += type.Sleeps;
            }

            var entrances = 0;
            var links = new List<(int, int)>();
            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var e = Edge.FromIndex(i);
                var fill = house.EdgeAt(e);
                if (fill is not (EdgeFill.Door or EdgeFill.Window)) { continue; }
                var a = Lot.Contains(e.SideA) ? roomOf[Lot.Cell(e.SideA)] : -1;
                var b = Lot.Contains(e.SideB) ? roomOf[Lot.Cell(e.SideB)] : -1;
                if (fill == EdgeFill.Window)
                {
                    if (a >= 0) { rooms[a].Windows++; }
                    if (b >= 0 && b != a) { rooms[b].Windows++; }
                    continue;
                }

                if (a < 0 || b < 0)
                {
                    // 片側が床なし・敷地の外の扉が玄関。
                    entrances++;
                    rooms[a >= 0 ? a : b].HasEntrance = true;
                }
                else if (a != b)
                {
                    links.Add((a, b));
                }
            }

            var reach = new Queue<int>();
            foreach (var r in rooms)
            {
                r.Kinds = r.Closed ? KindsOf(r) : RoomKind.None;
                if (r.HasEntrance)
                {
                    r.Reachable = true;
                    reach.Enqueue(r.Index);
                }
            }

            while (reach.Count > 0)
            {
                var r = reach.Dequeue();
                foreach (var (a, b) in links)
                {
                    var other = a == r ? b : b == r ? a : -1;
                    if (other < 0 || rooms[other].Reachable) { continue; }
                    rooms[other].Reachable = true;
                    reach.Enqueue(other);
                }
            }

            return new RoomMap(roomOf, rooms, entrances);
        }

        /// <summary>
        /// 種類：寝室＝ベッド、台所＝コンロ・流し台・冷蔵庫、浴室＝トイレと（浴槽か洗面台）、居間＝ソファとテレビ台。1 つの部屋が複数を兼ねうる。
        /// </summary>
        private static RoomKind KindsOf(Room r)
        {
            bool Has(FurnitureTag t) => (r.Tags & (1 << (int)t)) != 0;
            var k = RoomKind.None;
            if (r.Sleeps > 0) { k |= RoomKind.Bedroom; }
            if (Has(FurnitureTag.Stove) && Has(FurnitureTag.Sink) && Has(FurnitureTag.Fridge)) { k |= RoomKind.Kitchen; }
            if (Has(FurnitureTag.Toilet) && (Has(FurnitureTag.Bath) || Has(FurnitureTag.Washbasin))) { k |= RoomKind.Bathroom; }
            if (Has(FurnitureTag.Sofa) && Has(FurnitureTag.Television)) { k |= RoomKind.Living; }
            return k;
        }
    }

    /// <summary>要件 1 つの合否。<see cref="Actual"/> は要件ごとの実際の数（部屋の数・人数・満たさない部屋の数）。</summary>
    public readonly struct RequirementResult
    {
        public RequirementResult(Requirement requirement, bool passed, int actual)
        {
            Requirement = requirement;
            Passed = passed;
            Actual = actual;
        }

        public Requirement Requirement { get; }
        public bool Passed { get; }
        public int Actual { get; }
    }

    /// <summary>依頼の要件の評価（編集中の一覧と申告の結果で同じもの）。</summary>
    public sealed class Evaluation
    {
        private Evaluation(List<RequirementResult> results, long spent, long budget, int roomCount)
        {
            Results = new ReadOnlyCollection<RequirementResult>(results);
            Spent = spent;
            Budget = budget;
            RoomCount = roomCount;
            Passed = results.TrueForAll(r => r.Passed);
        }

        public IReadOnlyList<RequirementResult> Results { get; }

        public bool Passed { get; }

        public long Spent { get; }

        public long Budget { get; }

        /// <summary>閉じた部屋の数。</summary>
        public int RoomCount { get; }

        internal static Evaluation Of(Builder b)
        {
            var map = b.Rooms;
            var results = new List<RequirementResult>();
            var closed = 0;
            foreach (var r in map.Rooms)
            {
                if (r.Closed) { closed++; }
            }

            foreach (var req in b.Brief.Requirements)
            {
                results.Add(Judge(req, map, closed));
            }

            return new Evaluation(results, b.Spent, b.Budget, closed);
        }

        private static RequirementResult Judge(Requirement req, RoomMap map, int closed)
        {
            var count = 0;
            switch (req.Kind)
            {
                case RequirementKind.Rooms:
                    foreach (var r in map.Rooms)
                    {
                        if ((r.Kinds & req.Room) != 0) { count++; }
                    }

                    return new RequirementResult(req, count >= req.Count, count);
                case RequirementKind.Sleeps:
                    foreach (var r in map.Rooms)
                    {
                        if ((r.Kinds & RoomKind.Bedroom) != 0) { count += r.Sleeps; }
                    }

                    return new RequirementResult(req, count >= req.Count, count);
                case RequirementKind.Connected:
                    foreach (var r in map.Rooms)
                    {
                        if (r.Closed && !r.Reachable) { count++; }
                    }

                    return new RequirementResult(req, map.EntranceCount > 0 && closed > 0 && count == 0, count);
                case RequirementKind.Enclosed:
                    foreach (var r in map.Rooms)
                    {
                        if (!r.Closed) { count++; }
                    }

                    return new RequirementResult(req, count == 0, count);
                case RequirementKind.BedroomWindows:
                    foreach (var r in map.Rooms)
                    {
                        if ((r.Kinds & RoomKind.Bedroom) != 0 && r.Windows == 0) { count++; }
                    }

                    return new RequirementResult(req, count == 0, count);
                case RequirementKind.SeparateBath:
                    foreach (var r in map.Rooms)
                    {
                        if ((r.Kinds & RoomKind.Bathroom) != 0 && r.Kinds != RoomKind.Bathroom) { count++; }
                    }

                    return new RequirementResult(req, count == 0, count);
                default:
                    throw new ArgumentOutOfRangeException(nameof(req));
            }
        }
    }
}
