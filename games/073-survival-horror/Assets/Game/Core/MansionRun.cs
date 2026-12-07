using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>乱数の用途（試合シードから系列を派生する）。</summary>
    internal enum RandomPurpose
    {
        /// <summary>敵の捜索先。番号は敵の番号。</summary>
        Search = 1,
    }

    /// <summary>
    /// 試合。1 Tick の順序：
    /// <list type="number">
    /// <item>時間：撃つ間隔・無敵・装填の残りを減らす（装填が終われば弾倉へ移す）。</item>
    /// <item>操作：扉 → 回復 → 装填 → 歩く → 撃つ（ノックバックの間は歩く・撃つの代わりに押し出される）。撃った弾はその場で当たり、敵は怯む・倒れる。</item>
    /// <item>拾う：その Tick の移動の経路が品に触れたら拾う。</item>
    /// <item>敵：知覚（視覚・聴覚）→ 判断 → 移動（追跡者は閉じた扉を開ける）。</item>
    /// <item>接触：プレイヤーの経路と敵の移動を掃引し、触れたら被弾（無敵の間は受けない）。プレイヤーは敵から押し離され、触れた敵はその場で止まる。</item>
    /// <item>視界：プレイヤーの今の位置と向きで、見える敵・扉・品と、聞こえた敵の音を写す（<see cref="PlayerView"/>）。</item>
    /// <item>勝敗：体力 0 → 敗北、通用口 → 脱出、制限時間 → 時間切れ（同じ Tick ならこの順）。終わった試合の Tick は何も変えない。</item>
    /// </list>
    /// 乱数は試合シード・敵の番号・用途から派生した系列だけを使う（ある敵の乱数の使用回数が他に影響しない）。
    /// </summary>
    public sealed class MansionRun
    {
        private readonly HorrorConfig _config;
        private readonly DoorSet _doors;
        private readonly Enemy[] _enemies;
        private readonly int[] _itemLeft;
        private readonly bool[] _itemSeen;
        private readonly DoorState[] _knownDoors;
        private readonly Hearing _hearing;
        private readonly SearchArea _search;
        private readonly Func<Cell, RandomSeries, Cell> _pickWander;
        private readonly Func<Cell, RandomSeries, Cell> _pickStalk;
        private readonly Sound[] _sounds = new Sound[4];
        private readonly Cell?[] _heard;
        private readonly ViewList<EnemyView> _visible;
        private readonly ViewList<ItemView> _knownItems;
        private readonly ViewList<HeardSound> _heardSounds;
        private readonly ViewList<ActionResult> _actions;
        private readonly uint _fingerprint;
        private int _soundCount;
        private HorrorEvents _events;

        public MansionRun(HorrorConfig config, Mansion mansion, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();

            // 検証済みの設定はこの試合だけが持つ（外へは複製しか渡さない）。複製した試合とは共有する。
            _config = config.Copy();
            Mansion = mansion ?? throw new ArgumentNullException(nameof(mansion));
            Seed = seed;
            _fingerprint = Fingerprint(_config, mansion);
            _doors = new DoorSet(mansion.Map);
            Player = new Player(_config, mansion.Start);
            _search = new SearchArea(mansion.Map.Count, _config.SearchRadius);
            _pickWander = (center, random) => _search.Pick(_doors.WanderPassage, center, random);
            _pickStalk = (center, random) => _search.Pick(_doors.StalkerPassage, center, random);
            _enemies = new Enemy[mansion.Enemies.Count];
            for (var i = 0; i < _enemies.Length; i++)
            {
                var plan = mansion.Enemies[i];
                var stats = _config.StatsOf(plan.Kind);
                var brain = new EnemyBrain(_config, stats, plan.Route, RandomSeries.Derive(seed, i, (int)RandomPurpose.Search));
                var body = new EnemyBody(_config, stats, PassageOf(plan.Kind), plan.Start, plan.StartFacing);
                _enemies[i] = new Enemy(i, plan, stats, brain, body);
            }

            _itemLeft = new int[mansion.Items.Count];
            for (var i = 0; i < _itemLeft.Length; i++) { _itemLeft[i] = mansion.Items[i].Amount; }
            _itemSeen = new bool[_itemLeft.Length];
            _knownDoors = new DoorState[_doors.Count];
            for (var i = 0; i < _knownDoors.Length; i++) { _knownDoors[i] = _doors[i]; }
            _hearing = new Hearing(_doors, _config.DoorMuffle);
            _heard = new Cell?[_enemies.Length];
            _visible = new ViewList<EnemyView>(_enemies.Length);
            _knownItems = new ViewList<ItemView>(_itemLeft.Length);
            _heardSounds = new ViewList<HeardSound>(_enemies.Length * 2);
            _actions = new ViewList<ActionResult>(ActionCapacity(_itemLeft.Length));
            View = new PlayerView(this);
            Observe();
        }

        private MansionRun(MansionRun source)
        {
            _config = source._config;
            Mansion = source.Mansion;
            Seed = source.Seed;
            _fingerprint = source._fingerprint;
            _doors = source._doors.Clone();
            Player = source.Player.Clone();
            _search = new SearchArea(Mansion.Map.Count, _config.SearchRadius);
            _pickWander = (center, random) => _search.Pick(_doors.WanderPassage, center, random);
            _pickStalk = (center, random) => _search.Pick(_doors.StalkerPassage, center, random);
            _enemies = new Enemy[source._enemies.Length];
            for (var i = 0; i < _enemies.Length; i++) { _enemies[i] = source._enemies[i].CloneFor(PassageOf(source._enemies[i].Kind)); }
            _itemLeft = (int[])source._itemLeft.Clone();
            _itemSeen = (bool[])source._itemSeen.Clone();
            _knownDoors = (DoorState[])source._knownDoors.Clone();
            _hearing = new Hearing(_doors, _config.DoorMuffle);
            _heard = new Cell?[_enemies.Length];
            _visible = new ViewList<EnemyView>(_enemies.Length);
            _knownItems = new ViewList<ItemView>(_itemLeft.Length);
            _heardSounds = new ViewList<HeardSound>(_enemies.Length * 2);
            _actions = new ViewList<ActionResult>(ActionCapacity(_itemLeft.Length));
            for (var i = 0; i < source._visible.Count; i++) { _visible.Add(source._visible[i]); }
            for (var i = 0; i < source._knownItems.Count; i++) { _knownItems.Add(source._knownItems[i]); }
            for (var i = 0; i < source._heardSounds.Count; i++) { _heardSounds.Add(source._heardSounds[i]); }
            for (var i = 0; i < source._actions.Count; i++) { _actions.Add(source._actions[i]); }
            Status = source.Status;
            Ticks = source.Ticks;
            Ledger = source.Ledger;
            LastShot = source.LastShot;
            _events = source._events;
            View = new PlayerView(this);
        }

        public Mansion Mansion { get; }

        public int Seed { get; }

        public MatchStatus Status { get; private set; }

        public bool IsOver => Status != MatchStatus.Playing;

        public long Ticks { get; private set; }

        /// <summary>プレイヤーに見えるものだけの窓口。画面と操縦役はこれを読む。</summary>
        public PlayerView View { get; }

        /// <summary>検証済みの設定の複製。書き換えても試合には効かない。</summary>
        public HorrorConfig Config => _config.Copy();

        internal Player Player { get; }

        internal DoorSet Doors => _doors;

        internal ISightGrid Sight => _doors;

        internal IReadOnlyList<Enemy> Enemies => _enemies;

        internal long TimeLimit => _config.TimeLimitTicks;

        internal int MaxHealth => _config.MaxHealth;

        internal VisionSpec Light => _config.Light;

        internal VisionSpec Ambient => _config.Ambient;

        internal ResourceLedger Ledger { get; private set; }

        internal ShotView? LastShot { get; private set; }

        /// <summary>最後の Tick の操作の結果（処理した順）。</summary>
        internal ViewList<ActionResult> Actions => _actions;

        internal ViewList<EnemyView> VisibleEnemies => _visible;

        internal ViewList<ItemView> KnownItems => _knownItems;

        internal ViewList<HeardSound> HeardSounds => _heardSounds;

        /// <summary>品の残り（拾い切ったら 0）。</summary>
        internal int ItemLeft(int index) => _itemLeft[index];

        internal DoorState KnownDoor(int index) => _knownDoors[index];

        public MansionRun Clone() => new(this);

        public HorrorEvents TakeEvents()
        {
            var events = _events;
            _events = HorrorEvents.None;
            return events;
        }

        public void Tick(PlayerInput input)
        {
            if (IsOver) { return; }
            Ticks++;
            _actions.Clear();
            _soundCount = 0;

            Countdown();
            if (input.Interact) { Interact(); }
            if (input.Heal) { Heal(); }
            if (input.Reload) { StartReload(); }
            var pushed = Player.KnockLeft > 0;
            if (pushed)
            {
                Player.Push(_doors);
            }
            else
            {
                var step = Player.Move(_doors, input.X, input.Y, input.Run);
                if (step != null)
                {
                    AddSound(step.Value);
                    _events |= HorrorEvents.Step;
                }

                if (input.Fire) { Fire(); }
            }

            if (pushed && input.Fire) { Record(ActionKind.Fire, ActionOutcome.Waiting); }

            PickUp();
            MoveEnemies();
            Contact();
            Observe();
            Judge();
        }

        /// <summary>
        /// 状態のハッシュ。以後の動きを決める状態（プレイヤー・扉・品・敵・乱数）と、窓口が覚えている状態をすべて含める。
        /// 設定と洋館のデータの指紋（試合を作るときに 1 回計算する）も混ぜるので、今の状態が同じでも規則やデータが違えば別のハッシュになる（040）。
        /// </summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(_fingerprint);
            hash.Mix(Ticks);
            hash.Mix((int)Status);
            Player.MixInto(ref hash);
            _doors.MixInto(ref hash);
            foreach (var left in _itemLeft) { hash.Mix(left); }
            foreach (var seen in _itemSeen) { hash.Mix(seen); }
            foreach (var known in _knownDoors) { hash.Mix((int)known); }
            foreach (var enemy in _enemies) { enemy.MixInto(ref hash); }
            Ledger.MixInto(ref hash);
            return hash.Value;
        }

        /// <summary>設定と洋館のデータの指紋。</summary>
        internal static uint Fingerprint(HorrorConfig config, Mansion mansion)
        {
            var hash = StateHash.Start();
            config.MixInto(ref hash);
            mansion.MixInto(ref hash);
            return hash.Value;
        }

        /// <summary>テスト・撮影用：プレイヤーをマスの中心に置く。</summary>
        internal void PlacePlayer(Cell cell, int facing)
        {
            Player.Place(cell);
            Player.Facing = Trig.Normalize(facing);
            Observe();
        }

        /// <summary>テスト・撮影用：敵の体をマスの中心に置く（判断の状態はそのまま）。</summary>
        internal void PlaceEnemy(int index, Cell cell, int facing)
        {
            _enemies[index].Body.Place(cell, facing);
            Observe();
        }

        private IPassage PassageOf(EnemyKind kind) => kind == EnemyKind.Stalker ? _doors.StalkerPassage : _doors.WanderPassage;

        private void Countdown()
        {
            if (Player.FireCooldown > 0) { Player.FireCooldown--; }
            if (Player.Invulnerable > 0) { Player.Invulnerable--; }
            if (Player.ReloadLeft <= 0) { return; }
            Player.ReloadLeft--;
            if (Player.ReloadLeft > 0) { return; }
            var moved = Math.Min(_config.MagazineSize - Player.Magazine, Player.Reserve);
            Player.Magazine += moved;
            Player.Reserve -= moved;
            _events |= HorrorEvents.Reloaded;
        }

        /// <summary>向いた先（4 方向に丸めた隣のマス）の扉を開ける・閉める・鍵で開ける。</summary>
        private void Interact()
        {
            var direction = (Trig.Normalize(Player.Facing + (Trig.FullTurn / 8)) / (Trig.FullTurn / 4)) % 4;
            var cell = Grid.Neighbor(Player.Cell, direction);
            var index = _doors.Map.DoorIndexOf(cell);
            if (index < 0)
            {
                Refuse(ActionKind.Interact, Notice.NoDoor);
                return;
            }

            switch (_doors[index])
            {
                case DoorState.Locked:
                    var kind = _doors.Map.LockOf(cell);
                    if (Player.KeysOf(kind) <= 0)
                    {
                        Refuse(ActionKind.Interact, HoldsAnyKey() ? Notice.WrongKey : Notice.Locked, index, DoorState.Locked);
                        return;
                    }

                    Player.UseKey(kind);
                    var ledger = Ledger;
                    ledger.KeysUsed++;
                    Ledger = ledger;
                    _doors.Open(index);
                    _events |= HorrorEvents.DoorUnlocked;
                    break;
                case DoorState.Closed:
                    _doors.Open(index);
                    _events |= HorrorEvents.DoorOpened;
                    break;
                default:
                    if (Occupied(cell))
                    {
                        Refuse(ActionKind.Interact, Notice.Blocked, index, DoorState.Open);
                        return;
                    }

                    _doors.Close(index);
                    _events |= HorrorEvents.DoorClosed;
                    break;
            }

            _knownDoors[index] = _doors[index];
            Record(ActionKind.Interact, ActionOutcome.Done, index, _doors[index]);
            AddSound(new Sound(SoundKind.Door, cell, _config.DoorNoise));
        }

        /// <summary>1 Tick の操作の結果の数の上限：扉・回復・装填・撃つの 4 つと、品ごとに 1 つ。</summary>
        private static int ActionCapacity(int items) => 4 + items;

        private void Record(ActionKind action, ActionOutcome outcome, int target = -1, DoorState door = default)
        {
            _actions.Add(new ActionResult(Ticks, action, outcome, Notice.None, target, door));
        }

        private void Refuse(ActionKind action, Notice reason, int target = -1, DoorState door = default)
        {
            _actions.Add(new ActionResult(Ticks, action, ActionOutcome.Refused, reason, target, door));
            _events |= HorrorEvents.Refused;
        }

        private bool HoldsAnyKey()
        {
            foreach (KeyKind kind in Enum.GetValues(typeof(KeyKind)))
            {
                if (Player.KeysOf(kind) > 0) { return true; }
            }

            return false;
        }

        /// <summary>扉のマスに体（プレイヤー・敵。倒れた敵も）が重なっているか。</summary>
        private bool Occupied(Cell door)
        {
            var box = door.Box;
            if (Player.Body.Overlaps(box)) { return true; }
            foreach (var enemy in _enemies)
            {
                if (enemy.Body.Box.Overlaps(box)) { return true; }
            }

            return false;
        }

        private void Heal()
        {
            if (Player.Herbs <= 0)
            {
                Refuse(ActionKind.Heal, Notice.NoHerb);
                return;
            }

            if (Player.Health >= _config.MaxHealth)
            {
                Refuse(ActionKind.Heal, Notice.HealthFull);
                return;
            }

            var restored = Math.Min(_config.HerbHeal, _config.MaxHealth - Player.Health);
            Player.Herbs--;
            Player.Health += restored;
            var ledger = Ledger;
            ledger.HerbsUsed++;
            ledger.HealthRestored += restored;
            Ledger = ledger;
            Record(ActionKind.Heal, ActionOutcome.Done);
            _events |= HorrorEvents.Healed;
        }

        private void StartReload()
        {
            if (Player.ReloadLeft > 0)
            {
                Record(ActionKind.Reload, ActionOutcome.Waiting);
                return;
            }

            if (Player.Magazine >= _config.MagazineSize)
            {
                Refuse(ActionKind.Reload, Notice.MagazineFull);
                return;
            }

            if (Player.Reserve <= 0)
            {
                Refuse(ActionKind.Reload, Notice.NoReserve);
                return;
            }

            Player.ReloadLeft = _config.ReloadTicks;
            Record(ActionKind.Reload, ActionOutcome.Done);
            _events |= HorrorEvents.ReloadStarted;
        }

        private void Fire()
        {
            if (Player.ReloadLeft > 0)
            {
                Refuse(ActionKind.Fire, Notice.Reloading);
                return;
            }

            if (Player.FireCooldown > 0)
            {
                Record(ActionKind.Fire, ActionOutcome.Waiting);
                return;
            }

            if (Player.Magazine <= 0)
            {
                Refuse(ActionKind.Fire, Notice.Empty);
                _events |= HorrorEvents.Empty;
                return;
            }

            Record(ActionKind.Fire, ActionOutcome.Done);

            Player.Facing = AimDirection();
            Player.Magazine--;
            Player.FireCooldown = _config.FireIntervalTicks;
            var ledger = Ledger;
            ledger.ShotsFired++;
            AddSound(new Sound(SoundKind.Gunshot, Player.Cell, _config.GunNoise));
            _events |= HorrorEvents.Gunshot;

            var eye = Player.Center;
            var end = Vision.PointAt(eye, Player.Facing, _config.ShotRange);
            var target = Trace(eye, end, out var hitPoint);
            if (target == null)
            {
                var reach = Vision.Reach(_doors, eye, Player.Facing, _config.ShotRange);
                LastShot = new ShotView(Ticks, eye, Vision.PointAt(eye, Player.Facing, reach), false);
                Ledger = ledger;
                return;
            }

            LastShot = new ShotView(Ticks, eye, hitPoint, true);
            ledger.Hits++;
            _events |= HorrorEvents.Hit;
            if (target.Stats.Killable)
            {
                target.Health--;
                if (target.Health <= 0)
                {
                    target.Brain.Kill();
                    ledger.Kills++;
                    _events |= HorrorEvents.Kill;
                }
                else
                {
                    target.Brain.Stun(Player.Cell);
                }
            }
            else
            {
                target.Brain.Stun(Player.Cell);
                ledger.StalkerStuns++;
            }

            Ledger = ledger;
        }

        /// <summary>
        /// 撃つ向き。今の向きから <see cref="HorrorConfig.AimAssistHalfAngle"/> 以内に、プレイヤーに見えていて射程の中の倒れていない敵がいれば、
        /// 角度の差が最も小さい敵（同じなら近い敵、それも同じなら番号の小さい敵）の中心へ向ける。いなければ今の向き。
        /// 見えている敵だけを候補にするので、視界の外の敵の有無で撃つ向きは変わらない（<see cref="PlayerView"/> で隠す情報を漏らさない）。
        /// </summary>
        private int AimDirection()
        {
            var eye = Player.Center;
            var facing = Player.Facing;
            var best = facing;
            var bestDiff = int.MaxValue;
            long bestDistance = 0;
            var range = (long)_config.ShotRange;
            foreach (var enemy in _enemies)
            {
                if (enemy.IsDead) { continue; }
                var position = enemy.Body.Position;
                var d = position - eye;
                if (d.IsZero) { continue; }
                var distance = ((long)d.X * d.X) + ((long)d.Y * d.Y);
                if (distance > range * range || !Sees(eye, position, null)) { continue; }
                var angle = Trig.Atan2(d.Y, d.X, facing);
                var diff = Math.Abs(Signed(angle - facing));
                if (diff > _config.AimAssistHalfAngle) { continue; }
                if (diff > bestDiff || (diff == bestDiff && distance >= bestDistance)) { continue; }
                best = angle;
                bestDiff = diff;
                bestDistance = distance;
            }

            return best;
        }

        /// <summary>角度の差を -半周〜半周に直す。</summary>
        private static int Signed(int angle)
        {
            var a = Trig.Normalize(angle);
            return a >= Trig.FullTurn / 2 ? a - Trig.FullTurn : a;
        }

        /// <summary>
        /// 射線（目から射程の端まで）が最初に触れる、倒れていない敵。敵の箱に入る位置までの視線が壁・閉じた扉で遮られる敵には当たらない。
        /// 入る位置が同じなら番号の小さい敵。
        /// </summary>
        private Enemy? Trace(Vec2i eye, Vec2i end, out Vec2i hitPoint)
        {
            Enemy? best = null;
            long bestNum = 0;
            long bestDen = 1;
            hitPoint = end;
            foreach (var enemy in _enemies)
            {
                if (enemy.IsDead) { continue; }
                if (!LineOfSight.Enter(eye, end, enemy.Body.Box, out var num, out var den)) { continue; }
                if (best != null && (num * bestDen) >= (bestNum * den)) { continue; }
                var point = new Vec2i(eye.X + (int)((end.X - eye.X) * num / den), eye.Y + (int)((end.Y - eye.Y) * num / den));
                if (!LineOfSight.Clear(_doors, eye, point)) { continue; }
                best = enemy;
                bestNum = num;
                bestDen = den;
                hitPoint = point;
            }

            return best;
        }

        private void PickUp()
        {
            var ledger = Ledger;
            for (var i = 0; i < _itemLeft.Length; i++)
            {
                if (_itemLeft[i] <= 0) { continue; }
                var item = Mansion.Items[i];
                var box = item.Cell.Box;
                var reach = new Box(box.X + (Units.Tile / 4), box.Y + (Units.Tile / 4), Units.Tile / 2, Units.Tile / 2);
                if (!Player.Motion.Touches(reach)) { continue; }
                _itemSeen[i] = true;
                switch (item.Kind)
                {
                    case ItemKind.Ammo:
                        var take = Math.Min(_itemLeft[i], _config.ReserveCap - Player.Reserve);
                        if (take <= 0)
                        {
                            Refuse(ActionKind.PickUp, Notice.ReserveFull, i);
                            continue;
                        }

                        Player.Reserve += take;
                        _itemLeft[i] -= take;
                        ledger.AmmoPicked += take;
                        Record(ActionKind.PickUp, ActionOutcome.Done, i);
                        _events |= HorrorEvents.Picked;
                        break;
                    case ItemKind.Herb:
                        if (Player.Herbs >= _config.HerbCap)
                        {
                            Refuse(ActionKind.PickUp, Notice.HerbsFull, i);
                            continue;
                        }

                        Player.Herbs++;
                        _itemLeft[i] = 0;
                        ledger.HerbsPicked++;
                        Record(ActionKind.PickUp, ActionOutcome.Done, i);
                        _events |= HorrorEvents.Picked;
                        break;
                    default:
                        Player.AddKey(item.Key);
                        _itemLeft[i] = 0;
                        ledger.KeysPicked++;
                        Record(ActionKind.PickUp, ActionOutcome.Done, i);
                        _events |= HorrorEvents.KeyPicked;
                        break;
                }
            }

            Ledger = ledger;
        }

        private void MoveEnemies()
        {
            // 敵が聞く音：発砲 → 扉 → 走り・歩きの順に、まだ何も聞いていない敵へ割り当てる。
            for (var i = 0; i < _heard.Length; i++) { _heard[i] = null; }
            AssignHeard(SoundKind.Gunshot);
            AssignHeard(SoundKind.Door);
            AssignHeard(SoundKind.Run);
            AssignHeard(SoundKind.Walk);

            _heardSounds.Clear();
            var target = Player.Center;
            foreach (var enemy in _enemies)
            {
                if (enemy.IsDead) { continue; }
                var body = enemy.Body;
                var holding = enemy.Brain.Mode == EnemyMode.Stunned || enemy.Brain.Mode == EnemyMode.Recover;
                var seen = !holding && Vision.Sees(_doors, body.Position, body.Facing, enemy.Stats.Sight, target);
                enemy.Sees = seen;
                var percept = new Percept(seen ? target : (Vec2i?)null, holding ? null : _heard[enemy.Id], body.StandingOn, body.Stuck, body.Facing);
                var order = enemy.Brain.Think(percept, enemy.Kind == EnemyKind.Stalker ? _pickStalk : _pickWander);
                var opened = body.Execute(order, _doors, out var stepped);
                if (opened >= 0) { HearEnemy(new Sound(SoundKind.Door, _doors.Map.Doors[opened], _config.DoorNoise)); }
                if (stepped)
                {
                    var kind = enemy.Kind == EnemyKind.Stalker ? SoundKind.StalkerStep : SoundKind.WandererStep;
                    HearEnemy(new Sound(kind, Cell.Of(body.Position), enemy.Stats.StepNoise));
                }
            }
        }

        private void AssignHeard(SoundKind kind)
        {
            for (var s = 0; s < _soundCount; s++)
            {
                var sound = _sounds[s];
                if (sound.Kind != kind) { continue; }
                _hearing.Spread(sound.Source, sound.Radius);
                foreach (var enemy in _enemies)
                {
                    if (_heard[enemy.Id] != null || enemy.IsDead || !Accepts(enemy.Stats, kind)) { continue; }
                    if (_hearing.Hears(Cell.Of(enemy.Body.Position))) { _heard[enemy.Id] = sound.Source; }
                }
            }
        }

        private static bool Accepts(EnemyStats stats, SoundKind kind) => kind switch
        {
            SoundKind.Gunshot => true,
            SoundKind.Door => stats.HearsDoors,
            SoundKind.Walk => stats.HearsSteps,
            SoundKind.Run => stats.HearsSteps,
            _ => false,
        };

        /// <summary>敵の音がプレイヤーに届いたら、向きだけを聞こえた音に足す。</summary>
        private void HearEnemy(Sound sound)
        {
            _hearing.Spread(sound.Source, sound.Radius);
            if (!_hearing.Hears(Player.Cell)) { return; }
            var d = sound.Source.Center - Player.Center;
            _heardSounds.Add(new HeardSound(sound.Kind, d.IsZero ? Player.Facing : Trig.Atan2(d.Y, d.X, Player.Facing)));
            _events |= HorrorEvents.Heard;
        }

        private void AddSound(Sound sound)
        {
            if (_soundCount < _sounds.Length) { _sounds[_soundCount++] = sound; }
        }

        /// <summary>プレイヤーの経路と敵の移動を掃引し、触れたら被弾する（無敵の間は受けない。1 Tick に 1 回、番号の小さい敵から）。</summary>
        private void Contact()
        {
            foreach (var enemy in _enemies)
            {
                if (enemy.Brain.IsHarmless || !BoxSweep.Touches(Player.Motion, enemy.Body)) { continue; }
                if (Player.Invulnerable > 0) { continue; }
                var damage = Math.Min(enemy.Stats.Damage, Player.Health);
                Player.Health -= damage;
                Player.Invulnerable = _config.InvulnerableTicks;
                KnockBack(enemy.Body.Position);
                var ledger = Ledger;
                ledger.DamageTaken += damage;
                Ledger = ledger;
                enemy.Brain.Recover(Player.Cell);
                _events |= HorrorEvents.Damaged;
            }
        }

        /// <summary>
        /// 触れた敵の中心から遠ざかる向きへ押し出す（次の Tick から <see cref="HorrorConfig.KnockbackTicks"/> Tick）。
        /// 中心が重なっていたら向きの反対へ。装填は続ける。
        /// </summary>
        private void KnockBack(Vec2i from)
        {
            var away = Player.Center - from;
            if (away.IsZero) { away = Vision.PointAt(Vec2i.Zero, Player.Facing + (Trig.FullTurn / 2), Units.Tile); }
            Player.Knock = IntMath.Scale(away, _config.KnockbackSpeed);
            Player.KnockLeft = Player.Knock.IsZero ? 0 : _config.KnockbackTicks;
        }

        /// <summary>プレイヤーの今の位置と向きで、見える敵・扉・品を写す。</summary>
        private void Observe()
        {
            var eye = Player.Center;
            _visible.Clear();
            foreach (var enemy in _enemies)
            {
                var position = enemy.Body.Position;
                if (!Sees(eye, position, null)) { continue; }
                _visible.Add(new EnemyView(enemy.Id, enemy.Kind, position, enemy.Body.Facing, enemy.Brain.Mode));
                if (enemy.Brain.StartedChase) { _events |= HorrorEvents.Spotted; }
            }

            for (var i = 0; i < _knownDoors.Length; i++)
            {
                var door = _doors.Map.Doors[i];
                if (Sees(eye, door.Center, door)) { _knownDoors[i] = _doors[i]; }
            }

            _knownItems.Clear();
            for (var i = 0; i < _itemLeft.Length; i++)
            {
                var item = Mansion.Items[i];
                if (!_itemSeen[i] && Sees(eye, item.Cell.Center, item.Cell)) { _itemSeen[i] = true; }
                if (_itemSeen[i] && _itemLeft[i] > 0) { _knownItems.Add(new ItemView(i, item.Cell, item.Kind, _itemLeft[i], item.Key)); }
            }
        }

        private bool Sees(Vec2i eye, Vec2i point, Cell? ignore)
        {
            return Vision.Sees(_doors, eye, Player.Facing, _config.Light, point, ignore) || Vision.Sees(_doors, eye, Player.Facing, _config.Ambient, point, ignore);
        }

        private void Judge()
        {
            if (Player.Health <= 0)
            {
                Status = MatchStatus.Dead;
                _events |= HorrorEvents.Died;
            }
            else if (Player.Cell == Mansion.Exit)
            {
                Status = MatchStatus.Escaped;
                _events |= HorrorEvents.Escaped;
            }
            else if (Ticks >= _config.TimeLimitTicks)
            {
                Status = MatchStatus.TimeUp;
                _events |= HorrorEvents.TimeUp;
            }
        }
    }
}
