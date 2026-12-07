using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>拾える品の種類。</summary>
    public enum ItemKind
    {
        /// <summary>弾（<see cref="ItemPlan.Amount"/> 発）。予備の弾が上限なら拾わない（上限まで拾って残りは置いたまま）。</summary>
        Ammo,

        /// <summary>回復の品。持てる数が上限なら拾わない。</summary>
        Herb,

        /// <summary>鍵（<see cref="ItemPlan.Key"/> の種類）。</summary>
        Key,
    }

    /// <summary>品の置き場。</summary>
    public readonly struct ItemPlan
    {
        public ItemPlan(Cell cell, ItemKind kind, int amount, KeyKind key)
        {
            if (!Enum.IsDefined(typeof(ItemKind), kind)) { throw new ArgumentOutOfRangeException(nameof(kind), kind, "未定義の品です。"); }
            if (amount < 1 || amount > HorrorConfig.MaxCarry) { throw new ArgumentOutOfRangeException(nameof(amount), amount, $"数は 1〜{HorrorConfig.MaxCarry} にしてください。"); }
            Cell = cell;
            Kind = kind;
            Amount = amount;
            Key = key;
        }

        public Cell Cell { get; }

        public ItemKind Kind { get; }

        public int Amount { get; }

        public KeyKind Key { get; }
    }

    /// <summary>敵 1 体の配置。巡回点の最初のマスから、<see cref="StartFacing"/> を向いて始める。</summary>
    public sealed class EnemyPlan
    {
        public EnemyPlan(string name, EnemyKind kind, int startFacing, params Waypoint[] route)
        {
            if (string.IsNullOrEmpty(name)) { throw new ArgumentException("名前を指定してください。", nameof(name)); }
            if (!Enum.IsDefined(typeof(EnemyKind), kind)) { throw new ArgumentOutOfRangeException(nameof(kind), kind, "未定義の敵です。"); }
            if (route == null) { throw new ArgumentNullException(nameof(route)); }
            if (route.Length == 0) { throw new ArgumentException("巡回点がありません。", nameof(route)); }
            Name = name;
            Kind = kind;
            StartFacing = Trig.Normalize(startFacing);
            Route = Array.AsReadOnly((Waypoint[])route.Clone());
        }

        public string Name { get; }

        public EnemyKind Kind { get; }

        public int StartFacing { get; }

        public ReadOnlyCollection<Waypoint> Route { get; }

        public Cell Start => Route[0].Cell;
    }

    /// <summary>
    /// 洋館（地図・開始位置・通用口・部屋の名前・品・敵の配置）。作るときに次を確かめ、満たさなければ例外にする。
    /// <list type="bullet">
    /// <item>部屋（壁と扉で区切られた床のつながり）に名前がちょうど 1 つずつ付く。</item>
    /// <item>品は扉でない床に 1 つずつ。扉は左右か上下を壁に挟まれる。</item>
    /// <item>鍵と扉の状態をどうたどっても通用口へ届く（<see cref="KeyGraph"/>）。</item>
    /// <item>どの部屋も、出入口が 2 つ以上あるか、周りを回れる柱がある（弾がなくても敵をかわして回れる）。</item>
    /// <item>徘徊者の巡回点は始めの部屋の中（扉を開けられないので）。追跡者の巡回点は始めの扉の状態で届く。</item>
    /// </list>
    /// </summary>
    public sealed class Mansion
    {
        private readonly string[] _roomNames;

        public Mansion(MansionMap map, Cell start, IReadOnlyList<(string Name, Cell Anchor)> rooms, IReadOnlyList<ItemPlan> items, IReadOnlyList<EnemyPlan> enemies)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            if (rooms == null) { throw new ArgumentNullException(nameof(rooms)); }
            if (items == null) { throw new ArgumentNullException(nameof(items)); }
            if (enemies == null) { throw new ArgumentNullException(nameof(enemies)); }
            Start = start;
            Exit = map.Find(TileKind.Exit);
            if (map.RoomOf(start) < 0) { throw new ArgumentException($"開始位置 {start} が床にありません。", nameof(start)); }

            _roomNames = new string[map.RoomCount];
            if (rooms.Count != map.RoomCount) { throw new ArgumentException($"部屋は {map.RoomCount} つありますが、名前が {rooms.Count} つです。", nameof(rooms)); }
            foreach (var (name, anchor) in rooms)
            {
                var room = map.RoomOf(anchor);
                if (string.IsNullOrEmpty(name)) { throw new ArgumentException("部屋の名前が空です。", nameof(rooms)); }
                if (room < 0) { throw new ArgumentException($"部屋「{name}」の目印 {anchor} が床にありません。", nameof(rooms)); }
                if (_roomNames[room] != null) { throw new ArgumentException($"部屋「{name}」と「{_roomNames[room]}」が同じ部屋です。", nameof(rooms)); }
                _roomNames[room] = name;
            }

            foreach (var door in map.Doors) { RequireDoorBetweenWalls(map, door); }

            var used = new HashSet<Cell>();
            var keys = new List<(Cell, KeyKind)>();
            foreach (var item in items)
            {
                if (map.RoomOf(item.Cell) < 0) { throw new ArgumentException($"品 {item.Kind} {item.Cell} が床にありません。", nameof(items)); }
                if (!used.Add(item.Cell)) { throw new ArgumentException($"{item.Cell} に品が 2 つあります。", nameof(items)); }
                if (item.Kind == ItemKind.Key) { keys.Add((item.Cell, item.Key)); }
            }

            Items = Array.AsReadOnly(Copy(items));
            KeyCheck = KeyGraph.Check(map, start, keys);
            if (!KeyCheck.Ok) { throw new ArgumentException("鍵の使い方によって詰みます：" + KeyCheck.Reason, nameof(items)); }

            for (var room = 0; room < map.RoomCount; room++)
            {
                if (DoorsOf(room) < 2 && !HasPillar(room)) { throw new ArgumentException($"部屋「{_roomNames[room]}」は出入口が 1 つで、回り込める柱もありません。", nameof(map)); }
            }

            var doors = new DoorSet(map);
            foreach (var enemy in enemies)
            {
                if (enemy == null) { throw new ArgumentException("敵が null です。", nameof(enemies)); }
                RequireRoute(enemy, doors);
            }

            Enemies = Array.AsReadOnly(Copy(enemies));
        }

        public MansionMap Map { get; }

        public Cell Start { get; }

        public Cell Exit { get; }

        public ReadOnlyCollection<ItemPlan> Items { get; }

        public ReadOnlyCollection<EnemyPlan> Enemies { get; }

        /// <summary>鍵と扉の状態空間の検証の結果（通ったものだけが作られる）。</summary>
        public KeyGraph.Result KeyCheck { get; }

        public string RoomName(int room) => _roomNames[room];

        /// <summary>以後の動きを決める洋館のデータ（地図・鍵の扉・開始・品・敵の巡回）を全て混ぜる（試合の指紋）。部屋の名前は表示だけなので混ぜない。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(Map.Width);
            hash.Mix(Map.Height);
            for (var row = 0; row < Map.Height; row++)
            {
                for (var column = 0; column < Map.Width; column++)
                {
                    var tile = Map[column, row];
                    hash.Mix((int)tile);
                    if (tile == TileKind.LockedDoor) { hash.Mix((int)Map.LockOf(new Cell(column, row))); }
                }
            }

            Mix(ref hash, Start);
            hash.Mix(Items.Count);
            foreach (var item in Items)
            {
                Mix(ref hash, item.Cell);
                hash.Mix((int)item.Kind);
                hash.Mix(item.Amount);
                hash.Mix((int)item.Key);
            }

            hash.Mix(Enemies.Count);
            foreach (var enemy in Enemies)
            {
                hash.Mix((int)enemy.Kind);
                hash.Mix(enemy.StartFacing);
                hash.Mix(enemy.Route.Count);
                foreach (var waypoint in enemy.Route)
                {
                    Mix(ref hash, waypoint.Cell);
                    hash.Mix(waypoint.DwellTicks);
                    hash.Mix(waypoint.LookAngle);
                }
            }
        }

        private static void Mix(ref StateHash hash, Cell cell)
        {
            hash.Mix(cell.Column);
            hash.Mix(cell.Row);
        }

        /// <summary>部屋の出入口（隣り合う扉）の数。</summary>
        public int DoorsOf(int room)
        {
            var count = 0;
            foreach (var door in Map.Doors)
            {
                for (var direction = 0; direction < 4; direction++)
                {
                    if (Map.RoomOf(Grid.Neighbor(door, direction)) != room) { continue; }
                    count++;
                    break;
                }
            }

            return count;
        }

        /// <summary>
        /// 部屋の中に、周りを回れる柱（地図の端に触れず、4 近傍の周りがすべてその部屋の床の壁のかたまり）があるか。
        /// </summary>
        public bool HasPillar(int room)
        {
            var seen = new bool[Map.Count];
            var queue = new int[Map.Count];
            for (var i = 0; i < Map.Count; i++)
            {
                if (seen[i] || Map[Map.CellAt(i)] != TileKind.Wall) { continue; }
                var head = 0;
                var tail = 0;
                var free = true;
                var touchesRoom = false;
                seen[i] = true;
                queue[tail++] = i;
                while (head < tail)
                {
                    var cell = Map.CellAt(queue[head++]);
                    if (cell.Column == 0 || cell.Row == 0 || cell.Column == Map.Width - 1 || cell.Row == Map.Height - 1) { free = false; }
                    for (var direction = 0; direction < 4; direction++)
                    {
                        var next = Grid.Neighbor(cell, direction);
                        if (!Map.Contains(next)) { continue; }
                        var index = Map.IndexOf(next);
                        if (Map[next] == TileKind.Wall)
                        {
                            if (seen[index]) { continue; }
                            seen[index] = true;
                            queue[tail++] = index;
                        }
                        else if (Map.RoomOf(next) == room) { touchesRoom = true; }
                        else { free = false; }
                    }
                }

                if (free && touchesRoom) { return true; }
            }

            return false;
        }

        /// <summary>
        /// 弾の収支の問題（なければ null）。始めの弾と置いた弾の合計が、全ての徘徊者を倒すのに要る数以上なら問題
        /// （全部は倒せない量にして、撃つか逃げるかを選ばせる）。設定と洋館の組み合わせの検証で、ビルド前に確かめる。
        /// </summary>
        public string? AmmoProblem(HorrorConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var ammo = TotalAmmo(config);
            var needed = 0L;
            foreach (var enemy in Enemies)
            {
                if (enemy.Kind == EnemyKind.Wanderer) { needed += config.Wanderer.Health; }
            }

            return ammo >= needed ? $"弾が {ammo} 発あり、徘徊者を全て倒すのに要る {needed} 発以上です。全部は倒せない量にしてください。" : null;
        }

        /// <summary>始めの弾と置いた弾の合計。</summary>
        public long TotalAmmo(HorrorConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            long ammo = (long)config.StartMagazine + config.StartReserve;
            foreach (var item in Items)
            {
                if (item.Kind == ItemKind.Ammo) { ammo += item.Amount; }
            }

            return ammo;
        }

        /// <summary>本番の洋館の地図（行 0 が最下段。最初の行が最上段）。</summary>
        public static readonly IReadOnlyList<string> ManorRows = Array.AsReadOnly(new[]
        {
            "########################################", // 21
            "#............#............#............#", // 20
            "#............#......a.....#..........s.#", // 19
            "#.........c..#............+............#", // 18
            "#............#............#....####....#", // 17
            "#...#####....#...##....##.#....####....#", // 16
            "#...#####....#...##....##.#....####....#", // 15
            "#............#............#............#", // 14
            "#............#............+............#", // 13
            "#............#............#.h..........#", // 12
            "#............#............#............#", // 11
            "###+######+########1############2#######", // 10
            "#............#............#............#", // 9
            "#..........a.#...........a#.a..........#", // 8
            "#............+............#............#", // 7
            "#....####....#...##..##...#....####....#", // 6
            "#....####....#...##..##...#....####....#", // 5
            "#....####....#............#............#", // 4
            "#............+............#............#", // 3
            "#.h..........#......S.....#..........E.#", // 2
            "#............#............#............#", // 1
            "########################################", // 0
        });

        /// <summary>弾の箱 1 つの数。</summary>
        public const int AmmoPerBox = 2;

        /// <summary>
        /// 本番の洋館。南の玄関ホールから始め、書斎の銅の鍵で回廊へ、温室の銀の鍵で通用口の部屋へ入って脱出する。
        /// 徘徊者は 5 部屋に 1 体ずつ（玄関ホールを除く）。追跡者は書斎から、鍵のない部屋（書斎・食堂・玄関ホール）を巡る。
        /// </summary>
        public static Mansion Manor()
        {
            const int up = Trig.Up;
            const int down = Trig.Down;
            const int left = Trig.Left;
            const int right = Trig.Right;
            var rooms = new (string, Cell)[]
            {
                ("書斎", new Cell(1, 20)),
                ("回廊", new Cell(14, 20)),
                ("温室", new Cell(27, 20)),
                ("食堂", new Cell(1, 1)),
                ("玄関ホール", new Cell(14, 1)),
                ("通用口", new Cell(27, 1)),
            };
            var enemies = new[]
            {
                new EnemyPlan("追跡者", EnemyKind.Stalker, down, new Waypoint(new Cell(7, 19), 90, down), new Waypoint(new Cell(6, 8), 60, right), new Waypoint(new Cell(22, 8), 90, down), new Waypoint(new Cell(16, 1), 60, up), new Waypoint(new Cell(6, 2), 60, up), new Waypoint(new Cell(2, 13), 90, right)),
                new EnemyPlan("徘徊者（書斎）", EnemyKind.Wanderer, right, new Waypoint(new Cell(2, 18), 120, right), new Waypoint(new Cell(11, 12), 120, left)),
                new EnemyPlan("徘徊者（回廊）", EnemyKind.Wanderer, up, new Waypoint(new Cell(15, 13), 120, up), new Waypoint(new Cell(24, 19), 120, down)),
                new EnemyPlan("徘徊者（温室）", EnemyKind.Wanderer, down, new Waypoint(new Cell(29, 19), 120, down), new Waypoint(new Cell(37, 13), 120, left)),
                new EnemyPlan("徘徊者（食堂）", EnemyKind.Wanderer, right, new Waypoint(new Cell(2, 7), 120, right), new Waypoint(new Cell(11, 2), 120, up)),
                new EnemyPlan("徘徊者（通用口）", EnemyKind.Wanderer, left, new Waypoint(new Cell(36, 8), 120, left), new Waypoint(new Cell(29, 3), 120, right)),
            };
            return Parse(ManorRows, rooms, enemies, AmmoPerBox);
        }

        /// <summary>
        /// 文字の地図から作る。<see cref="MansionMap.Parse"/> の文字に加えて、<c>S</c> 開始位置、<c>a</c> 弾（<paramref name="ammoPerBox"/> 発）、
        /// <c>h</c> 回復の品、<c>c</c> 銅の鍵、<c>s</c> 銀の鍵。
        /// </summary>
        public static Mansion Parse(IReadOnlyList<string> rows, IReadOnlyList<(string Name, Cell Anchor)> rooms, IReadOnlyList<EnemyPlan> enemies, int ammoPerBox)
        {
            var marks = new List<(char Mark, Cell Cell)>();
            var map = MansionMap.Parse(rows, "Sahcs", marks);
            Cell? start = null;
            var items = new List<ItemPlan>();
            foreach (var (mark, cell) in marks)
            {
                switch (mark)
                {
                    case 'S':
                        if (start != null) { throw new ArgumentException("開始位置が 2 つあります。", nameof(rows)); }
                        start = cell;
                        break;
                    case 'a': items.Add(new ItemPlan(cell, ItemKind.Ammo, ammoPerBox, default)); break;
                    case 'h': items.Add(new ItemPlan(cell, ItemKind.Herb, 1, default)); break;
                    case 'c': items.Add(new ItemPlan(cell, ItemKind.Key, 1, KeyKind.Copper)); break;
                    case 's': items.Add(new ItemPlan(cell, ItemKind.Key, 1, KeyKind.Silver)); break;
                    default: throw new ArgumentException($"未知の印 '{mark}'。", nameof(rows));
                }
            }

            return new Mansion(map, start ?? throw new ArgumentException("開始位置がありません。", nameof(rows)), rooms, items, enemies);
        }

        private void RequireRoute(EnemyPlan enemy, DoorSet doors)
        {
            var start = enemy.Start;
            var room = Map.RoomOf(start);
            if (room < 0) { throw new ArgumentException($"{enemy.Name} の始めのマス {start} が床にありません。", nameof(enemy)); }
            var passage = enemy.Kind == EnemyKind.Stalker ? doors.StalkerPassage : doors.WanderPassage;
            var path = new PathField(passage);
            foreach (var waypoint in enemy.Route)
            {
                if (Map.RoomOf(waypoint.Cell) < 0) { throw new ArgumentException($"{enemy.Name} の巡回点 {waypoint.Cell} が床にありません。", nameof(enemy)); }
                if (enemy.Kind == EnemyKind.Wanderer && Map.RoomOf(waypoint.Cell) != room) { throw new ArgumentException($"{enemy.Name} の巡回点 {waypoint.Cell} が始めの部屋の外です（徘徊者は扉を開けられません）。", nameof(enemy)); }
                if (path.DistanceTo(start, waypoint.Cell) < 0) { throw new ArgumentException($"{enemy.Name} の巡回点 {waypoint.Cell} へ届きません。", nameof(enemy)); }
            }
        }

        private static void RequireDoorBetweenWalls(MansionMap map, Cell door)
        {
            var horizontal = map.IsWall(door.Column - 1, door.Row) && map.IsWall(door.Column + 1, door.Row);
            var vertical = map.IsWall(door.Column, door.Row - 1) && map.IsWall(door.Column, door.Row + 1);
            if (horizontal == vertical) { throw new ArgumentException($"扉 {door} は左右か上下の一方だけを壁に挟んでください。", nameof(map)); }
        }

        private static T[] Copy<T>(IReadOnlyList<T> source)
        {
            var copy = new T[source.Count];
            for (var i = 0; i < copy.Length; i++) { copy[i] = source[i]; }
            return copy;
        }
    }
}
