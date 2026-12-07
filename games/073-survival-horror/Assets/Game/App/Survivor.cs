using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using TileMotion;

namespace Game.App
{
    /// <summary>操縦役の方針。</summary>
    public enum SurvivorStyle
    {
        /// <summary>一発も撃たない。敵を避けた道を選び、追われたら走り、追跡者の前で扉を閉めて撒く。</summary>
        Evade,

        /// <summary>近づいた徘徊者を撃ち、迫った追跡者を撃って怯ませる。弾の箱にも寄る。弾が尽きたら逃げる。</summary>
        Fight,
    }

    /// <summary>
    /// 脱出を目指す操縦役。人と同じく、窓口（<see cref="PlayerView"/>）と固定の間取り（地図・鍵の置き場）だけを読む。
    /// 敵の位置は見えたものを覚えておくだけで、見えない敵は知らない。
    /// <list type="bullet">
    /// <item>目標：銅の鍵 → 銅の扉 → 銀の鍵 → 銀の扉 → 通用口。近くに見えた回復の品（撃つ型は弾も）には寄る。</item>
    /// <item>道：覚えている敵の周りを重くした最短路（ダイクストラ法）。閉じた扉は向いて開けてから通る。</item>
    /// <item>
    /// 操作（扉・回復・装填・撃つ）を送ったら、次の入力を決める前に、その Tick の操作の結果（<see cref="PlayerView.Actions"/>）と
    /// 事後条件（狙った扉が狙った状態になった・弾が 1 減った・装填を始めた・回復の品を使った）を確かめ、効かなければ理由を <see cref="Refusals"/> に数える。
    /// 試合が終わった Tick に送った操作は次の入力がないので、<see cref="Finish"/> で照合する（069・071）。
    /// </item>
    /// </list>
    /// </summary>
    public sealed class Survivor : IPilot
    {
        private const int Tile = Units.Tile;

        /// <summary>覚えた敵を忘れるまでの Tick 数。</summary>
        private const int MemoryTicks = 240;

        /// <summary>道を作り直す間隔（Tick）。</summary>
        private const int ReplanTicks = 15;

        private readonly HorrorConfig _config;
        private readonly RandomSeries _random;
        private readonly Dictionary<int, Sighting> _sightings = new();
        private readonly List<Cell> _path = new();
        private Mansion? _mansion;
        private int[] _cost = Array.Empty<int>();
        private int[] _from = Array.Empty<int>();
        private long _plannedAt = long.MinValue / 2;
        private Cell _plannedGoal;
        private PlayerInput? _sent;
        private long _sentTick;
        private int _sentDoor = -1;
        private DoorState _sentDoorWant;
        private ResourceLedger _sentLedger;
        private int _sentMagazine;
        private int _closeDoor = -1;
        private Vec2i _lastCenter;
        private long _lastMovedAt;
        private int _nudgeLeft;
        private int _nudgeX;
        private int _nudgeY;

        public Survivor(SurvivorStyle style, HorrorConfig config, int seed)
        {
            Style = style;
            _config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            _config.Validate();
            _random = new RandomSeries(seed);
        }

        public SurvivorStyle Style { get; }

        /// <summary>
        /// 効かなかった操作の数（理由ごと）。拒否は <see cref="Notice"/> の名前、待ちで何もしなかったものは「Waiting(操作)」、
        /// 結果が記録されていないものは「Missing(操作)」、受け付けたが事後条件が成り立たないものは「Unconfirmed(操作)」。
        /// </summary>
        public Dictionary<string, int> Refusals { get; } = new();

        /// <summary>送った操作の数（1 Tick に複数の操作を送れば、それぞれ数える）。</summary>
        public int Sent { get; private set; }

        /// <summary>結果を照合した操作の数。</summary>
        public int Checked { get; private set; }

        /// <summary>送ったがまだ照合していない操作の数（試合の後に <see cref="Finish"/> を呼べば 0）。</summary>
        public int Unchecked => Sent - Checked;

        /// <summary>扉を閉めて追跡者を阻んだ回数。</summary>
        public int DoorsShut { get; private set; }

        /// <summary>立ち往生を抜け出すために横へずれた回数。</summary>
        public int Nudges { get; private set; }

        public PlayerInput InputFor(PlayerView view)
        {
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            if (!ReferenceEquals(_mansion, view.Mansion)) { Reset(view.Mansion); }
            Verify(view);
            Remember(view);
            _sentDoor = -1;
            var input = Decide(view);
            Send(view, input);
            return input;
        }

        /// <summary>試合が終わった後に呼び、最後の Tick に送った操作を照合する。</summary>
        public void Finish(PlayerView view)
        {
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            Verify(view);
        }

        private PlayerInput Decide(PlayerView view)
        {
            if (view.Health <= _config.MaxHealth - _config.HerbHeal && view.Herbs > 0) { return new PlayerInput(0, 0, heal: true); }
            if (Style == SurvivorStyle.Fight && TryShoot(view, out var shot)) { return shot; }
            if (view.Magazine == 0 && view.Reserve > 0 && view.ReloadLeft == 0 && !Threatened(view, 3 * Tile)) { return new PlayerInput(0, 0, reload: true); }
            if (TryCloseBehind(view, out var close)) { return close; }
            return Walk(view);
        }

        /// <summary>操作を含む入力なら、照合のために送った Tick と送る前の数を覚える。</summary>
        private void Send(PlayerView view, PlayerInput input)
        {
            var count = (input.Interact ? 1 : 0) + (input.Heal ? 1 : 0) + (input.Reload ? 1 : 0) + (input.Fire ? 1 : 0);
            if (count == 0) { return; }
            if (input.Interact && _sentDoor < 0) { throw new InvalidOperationException("扉を決めずに扉の操作を送りました。"); }
            Sent += count;
            _sent = input;
            _sentTick = view.Ticks + 1;
            _sentLedger = view.Ledger;
            _sentMagazine = view.Magazine;
        }

        private void Reset(Mansion mansion)
        {
            _mansion = mansion;
            _cost = new int[mansion.Map.Count];
            _from = new int[mansion.Map.Count];
            _sightings.Clear();
            _path.Clear();
            _plannedAt = long.MinValue / 2;
            _sent = null;
            _sentDoor = -1;
            _closeDoor = -1;
            _nudgeLeft = 0;
            _lastMovedAt = 0;
            _lastCenter = default;
        }

        /// <summary>前の Tick に送った操作を、その Tick の操作の結果と事後条件で照合する。</summary>
        private void Verify(PlayerView view)
        {
            if (_sent == null) { return; }
            var sent = _sent.Value;
            _sent = null;
            if (sent.Interact) { Check(view, ActionKind.Interact); }
            if (sent.Heal) { Check(view, ActionKind.Heal); }
            if (sent.Reload) { Check(view, ActionKind.Reload); }
            if (sent.Fire) { Check(view, ActionKind.Fire); }
            if (_sentDoor == _closeDoor) { _closeDoor = -1; }
            _sentDoor = -1;
        }

        private void Check(PlayerView view, ActionKind kind)
        {
            Checked++;
            ActionResult? found = null;
            foreach (var result in view.Actions)
            {
                if (result.Action == kind && result.Tick == _sentTick)
                {
                    found = result;
                    break;
                }
            }

            if (found == null)
            {
                Count($"Missing({kind})");
                return;
            }

            var r = found.Value;
            switch (r.Outcome)
            {
                case ActionOutcome.Refused:
                    Count(r.Reason.ToString());
                    return;
                case ActionOutcome.Waiting:
                    Count($"Waiting({kind})");
                    return;
            }

            if (!Confirmed(view, r))
            {
                Count($"Unconfirmed({kind})");
                return;
            }

            if (kind == ActionKind.Interact && _sentDoor == _closeDoor && r.Door == DoorState.Closed) { DoorsShut++; }
        }

        /// <summary>受け付けた操作の事後条件。撃った弾が当たったかは問わない（外れても撃ったことは成り立つ）。</summary>
        private bool Confirmed(PlayerView view, ActionResult result) => result.Action switch
        {
            ActionKind.Interact => result.Target == _sentDoor && result.Door == _sentDoorWant,
            ActionKind.Fire => view.Ledger.ShotsFired == _sentLedger.ShotsFired + 1 && view.Magazine == _sentMagazine - 1,
            ActionKind.Reload => view.ReloadLeft == _config.ReloadTicks,
            ActionKind.Heal => view.Ledger.HerbsUsed == _sentLedger.HerbsUsed + 1 && view.Ledger.HealthRestored > _sentLedger.HealthRestored,
            _ => false,
        };

        private void Count(string reason) => Refusals[reason] = Refusals.TryGetValue(reason, out var count) ? count + 1 : 1;

        private void Remember(PlayerView view)
        {
            foreach (var enemy in view.Enemies)
            {
                if (enemy.Mode == EnemyMode.Dead) { _sightings.Remove(enemy.Id); }
                else { _sightings[enemy.Id] = new Sighting(enemy.Kind, enemy.Position, enemy.Mode, view.Ticks); }
            }

            var expired = new List<int>();
            foreach (var pair in _sightings)
            {
                if (view.Ticks - pair.Value.Tick > MemoryTicks) { expired.Add(pair.Key); }
            }

            foreach (var id in expired) { _sightings.Remove(id); }
        }

        /// <summary>覚えている敵（倒れていない）が <paramref name="range"/> 以内にいるか。</summary>
        private bool Threatened(PlayerView view, int range)
        {
            foreach (var sighting in _sightings.Values)
            {
                if (Harmless(sighting.Mode)) { continue; }
                if ((sighting.Position - view.Center).LengthSquared <= (long)range * range) { return true; }
            }

            return false;
        }

        private static bool Harmless(EnemyMode mode) => mode == EnemyMode.Stunned || mode == EnemyMode.Recover || mode == EnemyMode.Dead;

        private static bool TryShoot(PlayerView view, out PlayerInput input)
        {
            input = default;
            if (view.Magazine == 0 || view.ReloadLeft > 0 || view.FireCooldown > 0 || view.KnockLeft > 0) { return false; }
            EnemyView? target = null;
            long best = long.MaxValue;
            foreach (var enemy in view.Enemies)
            {
                // 怯んだ徘徊者は倒し切るまで撃つ（触れた後で止まっている敵と倒れた敵は撃たない）。
                if (enemy.Mode == EnemyMode.Dead || enemy.Mode == EnemyMode.Recover) { continue; }
                if (enemy.Kind == EnemyKind.Stalker && enemy.Mode == EnemyMode.Stunned) { continue; }
                var range = enemy.Kind == EnemyKind.Wanderer ? 4 * Tile : 3 * Tile;
                if (enemy.Kind == EnemyKind.Stalker && enemy.Mode != EnemyMode.Chase) { continue; }
                var distance = (enemy.Position - view.Center).LengthSquared;
                if (distance > (long)range * range || distance >= best) { continue; }
                best = distance;
                target = enemy;
            }

            if (target == null) { return false; }
            var offset = target.Value.Position - view.Center;
            var desired = Trig.Atan2(offset.Y, offset.X, view.Facing);

            // 人と同じく 8 方向のキーで向きを合わせて撃つ（照準の補助が残りのずれを埋める）。
            // 今の向きが敵に最も近い 8 方向なら立ち止まって撃ち、違えばその方向へ 1 Tick 踏み出しながら撃つ。
            var octant = Trig.Normalize(desired + (Trig.FullTurn / 16)) / (Trig.FullTurn / 8) * (Trig.FullTurn / 8);
            var x = Axis(Trig.Cos(octant));
            var y = Axis(Trig.Sin(octant));
            input = Trig.Normalize(view.Facing) == octant ? new PlayerInput(0, 0, fire: true) : new PlayerInput(x, y, fire: true);
            return true;
        }

        /// <summary>扉を抜けた直後に、後ろから追跡者が来ていたら扉を閉める（向きを合わせる 1 Tick と、閉める 1 Tick）。</summary>
        private bool TryCloseBehind(PlayerView view, out PlayerInput input)
        {
            input = default;
            var map = view.Map;
            var here = view.Cell;
            for (var direction = 0; direction < 4; direction++)
            {
                var door = map.DoorIndexOf(Grid.Neighbor(here, direction));
                if (door < 0 || view.KnownDoor(door) != DoorState.Open) { continue; }
                if (!StalkerBehind(view, map.Doors[door], here)) { continue; }
                if (view.Body.Overlaps(map.Doors[door].Box)) { continue; }
                _closeDoor = door;
                return Press(view, door, direction, out input);
            }

            return false;
        }

        /// <summary>追跡者が扉の向こう側（自分のいる側でない）の 6 マス以内にいて、扉のマスと隣にはいないか。</summary>
        private bool StalkerBehind(PlayerView view, Cell door, Cell here)
        {
            foreach (var sighting in _sightings.Values)
            {
                if (sighting.Kind != EnemyKind.Stalker || Harmless(sighting.Mode)) { continue; }
                if (view.Ticks - sighting.Tick > 30) { continue; }
                var cell = Cell.Of(sighting.Position);
                var away = Math.Abs(cell.Column - door.Column) + Math.Abs(cell.Row - door.Row);
                if (away <= 1 || away > 6) { continue; }
                var mine = (here.Column - door.Column, here.Row - door.Row);
                var theirs = (Math.Sign(cell.Column - door.Column), Math.Sign(cell.Row - door.Row));
                if ((mine.Item1 != 0 && theirs.Item1 == -mine.Item1) || (mine.Item2 != 0 && theirs.Item2 == -mine.Item2)) { return true; }
            }

            return false;
        }

        /// <summary>扉の方向へ向いていなければ 1 Tick 向き、向いていれば操作を押す。</summary>
        private bool Press(PlayerView view, int door, int direction, out PlayerInput input)
        {
            var facing = (Trig.Normalize(view.Facing + (Trig.FullTurn / 8)) / (Trig.FullTurn / 4)) % 4;
            if (facing != direction)
            {
                var (x, y) = Step(direction);
                input = new PlayerInput(x, y);
                return true;
            }

            _sentDoor = door;
            _sentDoorWant = view.KnownDoor(door) == DoorState.Open ? DoorState.Closed : DoorState.Open;
            input = new PlayerInput(0, 0, interact: true);
            return true;
        }

        private PlayerInput Walk(PlayerView view)
        {
            var goal = Goal(view);
            if (goal != _plannedGoal || view.Ticks - _plannedAt >= ReplanTicks || !OnPath(view.Cell))
            {
                Plan(view, goal);
            }

            // 立ち往生（1.5 秒ほとんど動いていない）なら、しばらく横へずれる。
            if ((view.Center - _lastCenter).LengthSquared > 32L * 32)
            {
                _lastCenter = view.Center;
                _lastMovedAt = view.Ticks;
            }
            else if (view.Ticks - _lastMovedAt > 90 && _nudgeLeft == 0)
            {
                _nudgeLeft = 12;
                _nudgeX = _random.Range(-1, 1);
                _nudgeY = _random.Range(-1, 1);
                _lastMovedAt = view.Ticks;
                Nudges++;
            }

            if (_nudgeLeft > 0)
            {
                _nudgeLeft--;
                return new PlayerInput(_nudgeX, _nudgeY, run: true);
            }

            while (_path.Count > 0 && _path[0] == view.Cell) { _path.RemoveAt(0); }
            if (_path.Count == 0) { return Toward(view, goal.Center, Run(view)); }

            var next = _path[0];
            var door = view.Map.DoorIndexOf(next);
            if (door >= 0 && view.KnownDoor(door) != DoorState.Open && IsBeside(view.Cell, next, out var direction))
            {
                return Press(view, door, direction, out var press) ? press : default;
            }

            return Toward(view, next.Center, Run(view));
        }

        private bool Run(PlayerView view)
        {
            foreach (var sighting in _sightings.Values)
            {
                if (Harmless(sighting.Mode) || view.Ticks - sighting.Tick > 60) { continue; }
                if (sighting.Mode == EnemyMode.Chase) { return true; }
                if (sighting.Kind == EnemyKind.Stalker) { return true; }
            }

            return false;
        }

        /// <summary>今の目標のマス。</summary>
        private Cell Goal(PlayerView view)
        {
            var mansion = view.Mansion;
            var detour = Detour(view);
            if (detour != null) { return detour.Value; }
            foreach (var kind in new[] { KeyKind.Copper, KeyKind.Silver })
            {
                // 鍵の扉のない洋館（テストの小さな洋館）では、その鍵を飛ばす。
                if (LockedDoor(view.Map, kind) is not Cell door) { continue; }
                if (view.KnownDoor(view.Map.DoorIndexOf(door)) != DoorState.Locked) { continue; }
                if (view.KeysOf(kind) == 0) { return KeyCell(mansion, kind); }
                return door;
            }

            return mansion.Exit;
        }

        /// <summary>見えている品で、道のりが近く、持てるものへ寄る（撃たない型は回復の品だけ）。</summary>
        private Cell? Detour(PlayerView view)
        {
            Cell? best = null;
            var bestDistance = 9;
            foreach (var item in view.Items)
            {
                if (item.Kind == ItemKind.Key) { continue; }
                if (item.Kind == ItemKind.Herb && view.Herbs >= _config.HerbCap) { continue; }
                if (item.Kind == ItemKind.Ammo && (Style != SurvivorStyle.Fight || view.Reserve >= _config.ReserveCap)) { continue; }
                var distance = Math.Abs(item.Cell.Column - view.Cell.Column) + Math.Abs(item.Cell.Row - view.Cell.Row);
                if (distance >= bestDistance || view.Map.RoomOf(item.Cell) != view.Room) { continue; }
                bestDistance = distance;
                best = item.Cell;
            }

            return best;
        }

        private static Cell KeyCell(Mansion mansion, KeyKind kind)
        {
            foreach (var item in mansion.Items)
            {
                if (item.Kind == ItemKind.Key && item.Key == kind) { return item.Cell; }
            }

            throw new InvalidOperationException($"{kind} の鍵がありません。");
        }

        private static Cell? LockedDoor(MansionMap map, KeyKind kind)
        {
            foreach (var door in map.Doors)
            {
                if (map[door] == TileKind.LockedDoor && map.LockOf(door) == kind) { return door; }
            }

            return null;
        }

        private bool OnPath(Cell cell)
        {
            if (_path.Count == 0) { return false; }
            foreach (var step in _path)
            {
                if (step == cell) { return true; }
            }

            return IsBeside(cell, _path[0], out _);
        }

        /// <summary>覚えている敵の周りを重くした最短路を作る（目標が鍵の扉なら、その手前まで）。</summary>
        private void Plan(PlayerView view, Cell goal)
        {
            _plannedGoal = goal;
            _plannedAt = view.Ticks;
            _path.Clear();
            var map = view.Map;
            for (var i = 0; i < _cost.Length; i++)
            {
                _cost[i] = int.MaxValue;
                _from[i] = -1;
            }

            var danger = Danger(view);
            var start = map.IndexOf(view.Cell);
            var target = map.IndexOf(goal);
            var heap = new MinHeap();
            _cost[start] = 0;
            heap.Push(0, start);
            while (heap.Count > 0)
            {
                var (cost, index) = heap.Pop();
                if (cost != _cost[index]) { continue; }
                if (index == target) { break; }
                var cell = map.CellAt(index);
                for (var direction = 0; direction < 4; direction++)
                {
                    var next = Grid.Neighbor(cell, direction);
                    if (!Passable(view, next, goal)) { continue; }
                    var nextIndex = map.IndexOf(next);
                    var nextCost = cost + 1 + danger[nextIndex];
                    if (nextCost >= _cost[nextIndex]) { continue; }
                    _cost[nextIndex] = nextCost;
                    _from[nextIndex] = index;
                    heap.Push(nextCost, nextIndex);
                }
            }

            if (_cost[target] == int.MaxValue) { return; }
            for (var index = target; index != start; index = _from[index]) { _path.Add(map.CellAt(index)); }
            _path.Reverse();
            if (map.DoorIndexOf(goal) >= 0 && map[goal] == TileKind.LockedDoor && view.KnownDoor(map.DoorIndexOf(goal)) == DoorState.Locked)
            {
                // 鍵の扉は開けてから入る（手前で止まり、扉の操作は Walk が押す）。
                _path.RemoveAt(_path.Count - 1);
                _path.Add(goal);
            }
        }

        private static bool Passable(PlayerView view, Cell cell, Cell goal)
        {
            var map = view.Map;
            if (!map.Contains(cell) || map[cell] == TileKind.Wall) { return false; }
            var door = map.DoorIndexOf(cell);
            if (door < 0) { return true; }
            var state = view.KnownDoor(door);
            return state != DoorState.Locked || cell == goal || view.KeysOf(map.LockOf(cell)) > 0;
        }

        private int[] Danger(PlayerView view)
        {
            var map = view.Map;
            var danger = new int[map.Count];
            var weight = Style == SurvivorStyle.Evade ? 30 : 12;
            foreach (var sighting in _sightings.Values)
            {
                if (sighting.Mode == EnemyMode.Dead) { continue; }
                var center = Cell.Of(sighting.Position);
                var scale = sighting.Kind == EnemyKind.Stalker ? 2 : 1;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var cell = new Cell(center.Column + dx, center.Row + dy);
                        if (!map.Contains(cell)) { continue; }
                        var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        danger[map.IndexOf(cell)] += weight * scale / (ring + 1);
                    }
                }
            }

            return danger;
        }

        /// <summary>マスの中心へ向かう入力。各軸、残りが小さければ止め、行き過ぎで往復しないようにする。</summary>
        private PlayerInput Toward(PlayerView view, Vec2i target, bool run)
        {
            var d = target - view.Center;
            var speed = run ? _config.RunSpeed : _config.WalkSpeed;
            var x = Math.Abs(d.X) > speed / 2 ? Math.Sign(d.X) : 0;
            var y = Math.Abs(d.Y) > speed / 2 ? Math.Sign(d.Y) : 0;
            return new PlayerInput(x, y, run && (x != 0 || y != 0));
        }

        private static bool IsBeside(Cell a, Cell b, out int direction)
        {
            for (direction = 0; direction < 4; direction++)
            {
                if (Grid.Neighbor(a, direction) == b) { return true; }
            }

            return false;
        }

        private static (int X, int Y) Step(int direction) => direction switch
        {
            0 => (1, 0),
            1 => (0, 1),
            2 => (-1, 0),
            _ => (0, -1),
        };

        private static int Axis(int component) => component > Trig.One / 4 ? 1 : component < -Trig.One / 4 ? -1 : 0;

        private readonly struct Sighting
        {
            public Sighting(EnemyKind kind, Vec2i position, EnemyMode mode, long tick)
            {
                Kind = kind;
                Position = position;
                Mode = mode;
                Tick = tick;
            }

            public EnemyKind Kind { get; }

            public Vec2i Position { get; }

            public EnemyMode Mode { get; }

            public long Tick { get; }
        }

        /// <summary>（費用, 番号）の二分ヒープ。同じ費用なら番号の小さい方から出す（決まった道になる）。</summary>
        private sealed class MinHeap
        {
            private readonly List<(int Cost, int Index)> _items = new();

            public int Count => _items.Count;

            public void Push(int cost, int index)
            {
                _items.Add((cost, index));
                var i = _items.Count - 1;
                while (i > 0)
                {
                    var parent = (i - 1) / 2;
                    if (!Less(_items[i], _items[parent])) { break; }
                    (_items[i], _items[parent]) = (_items[parent], _items[i]);
                    i = parent;
                }
            }

            public (int Cost, int Index) Pop()
            {
                var top = _items[0];
                var last = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (_items.Count == 0) { return top; }
                _items[0] = last;
                var i = 0;
                while (true)
                {
                    var left = (2 * i) + 1;
                    var right = left + 1;
                    var smallest = i;
                    if (left < _items.Count && Less(_items[left], _items[smallest])) { smallest = left; }
                    if (right < _items.Count && Less(_items[right], _items[smallest])) { smallest = right; }
                    if (smallest == i) { break; }
                    (_items[i], _items[smallest]) = (_items[smallest], _items[i]);
                    i = smallest;
                }

                return top;
            }

            private static bool Less((int Cost, int Index) a, (int Cost, int Index) b) => a.Cost < b.Cost || (a.Cost == b.Cost && a.Index < b.Index);
        }
    }
}
