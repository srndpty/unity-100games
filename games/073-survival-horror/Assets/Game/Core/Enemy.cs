using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>敵の種類。</summary>
    public enum EnemyKind
    {
        /// <summary>倒せる。遅く、音に寄る。扉を開けられない。</summary>
        Wanderer,

        /// <summary>倒せない（撃たれると怯むだけ）。速く、目で追う。発砲だけ聞く。閉じた扉を時間をかけて開ける。</summary>
        Stalker,
    }

    /// <summary>敵の判断の状態。</summary>
    public enum EnemyMode
    {
        /// <summary>巡回点を順に歩き、各点で見回す。</summary>
        Roam,

        /// <summary>聞こえた音の位置へ歩き、着いたら見回す。</summary>
        Investigate,

        /// <summary>見えたプレイヤーを、最後に見た位置へ追う。</summary>
        Chase,

        /// <summary>見失った位置の周りを巡る。</summary>
        Search,

        /// <summary>撃たれて怯んでいる（動かない・触れても傷つけない）。</summary>
        Stunned,

        /// <summary>プレイヤーに触れた直後で止まっている（触れても傷つけない）。</summary>
        Recover,

        /// <summary>倒れた（徘徊者だけ）。</summary>
        Dead,
    }

    /// <summary>敵の歩き方。速さは種類の設定で決まる。</summary>
    public enum Pace
    {
        Roam,
        Investigate,
        Chase,
        Search,
    }

    /// <summary>巡回点。そのマスに着いたら <see cref="DwellTicks"/> の間、<see cref="LookAngle"/> を中心に見回す。</summary>
    public readonly struct Waypoint
    {
        public Waypoint(Cell cell, int dwellTicks, int lookAngle)
        {
            if (dwellTicks < 1) { throw new ArgumentOutOfRangeException(nameof(dwellTicks), dwellTicks, "見回す Tick 数は 1 以上にしてください。"); }
            Cell = cell;
            DwellTicks = dwellTicks;
            LookAngle = Trig.Normalize(lookAngle);
        }

        public Cell Cell { get; }

        public int DwellTicks { get; }

        public int LookAngle { get; }
    }

    /// <summary>判断が体に出す指示の種類。</summary>
    public enum OrderKind
    {
        /// <summary>動かず、向きも変えない。</summary>
        Stay,

        /// <summary><see cref="Order.Goal"/> へ歩く。</summary>
        Walk,

        /// <summary>その場で見回す。</summary>
        Look,
    }

    /// <summary>判断が体に出す指示。</summary>
    public readonly struct Order
    {
        private Order(OrderKind kind, Cell goal, Pace pace, int lookBase, int lookElapsed, Vec2i? facePoint)
        {
            Kind = kind;
            Goal = goal;
            Pace = pace;
            LookBase = lookBase;
            LookElapsed = lookElapsed;
            FacePoint = facePoint;
        }

        public OrderKind Kind { get; }

        public Cell Goal { get; }

        public Pace Pace { get; }

        /// <summary>見回しの中心の向き。</summary>
        public int LookBase { get; }

        /// <summary>見回しを始めてからの Tick 数（0 から）。</summary>
        public int LookElapsed { get; }

        /// <summary>見えているプレイヤーの位置。あれば体はそちらを向く。</summary>
        public Vec2i? FacePoint { get; }

        public static Order Stay => new(OrderKind.Stay, default, Pace.Roam, 0, 0, null);

        public static Order Walk(Cell goal, Pace pace, Vec2i? facePoint) => new(OrderKind.Walk, goal, pace, 0, 0, facePoint);

        public static Order Look(int lookBase, int elapsed, Vec2i? facePoint) => new(OrderKind.Look, default, Pace.Roam, lookBase, elapsed, facePoint);
    }

    /// <summary>
    /// 敵の判断（巡回 → 調査 → 追跡 → 捜索 の FSM と、怯み・回復・倒れ）。入力はセンサが作った <see cref="Percept"/> だけで、
    /// 地図も視線の計算も知らない（捜索で向かうマスだけを渡された関数に選ばせる）。030 の警備員から気づき値を除いた形。
    /// <list type="bullet">
    /// <item>見えたら即追跡（気づき値で待たない）。聞こえた音は調査にしかならない。追跡中に聞こえたら、その位置へ追い先を変える。</item>
    /// <item>見失ったまま最後の位置に着いたら捜索。捜索中に見えたら追跡へ戻る。捜索が時間切れになったら巡回へ戻る。</item>
    /// <item>向かう先へ届く経路がない（扉が閉まった）ときは、着いたものとして次へ進む。</item>
    /// <item>怯み・回復の間は何もしない。明けたら覚えていた位置（撃ったプレイヤーのマス・触れたプレイヤーのマス）へ追う。</item>
    /// </list>
    /// </summary>
    internal sealed class EnemyBrain
    {
        private readonly HorrorConfig _config;
        private readonly EnemyStats _stats;
        private readonly ReadOnlyCollection<Waypoint> _route;
        private readonly RandomSeries _random;
        private int _lookLeft;

        public EnemyBrain(HorrorConfig config, EnemyStats stats, IReadOnlyList<Waypoint> route, RandomSeries random)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            if (route == null) { throw new ArgumentNullException(nameof(route)); }
            if (route.Count == 0) { throw new ArgumentException("巡回点がありません。", nameof(route)); }
            var copy = new Waypoint[route.Count];
            for (var i = 0; i < copy.Length; i++) { copy[i] = route[i]; }
            _route = Array.AsReadOnly(copy);
            _random = random ?? throw new ArgumentNullException(nameof(random));
            Goal = _route[0].Cell;
        }

        private EnemyBrain(EnemyBrain source)
        {
            _config = source._config;
            _stats = source._stats;
            _route = source._route;
            _random = source._random.Clone();
            _lookLeft = source._lookLeft;
            Mode = source.Mode;
            Goal = source.Goal;
            IsLooking = source.IsLooking;
            LookBase = source.LookBase;
            LookElapsed = source.LookElapsed;
            RouteIndex = source.RouteIndex;
            SearchLeft = source.SearchLeft;
            SearchCenter = source.SearchCenter;
            HoldLeft = source.HoldLeft;
            Resume = source.Resume;
            StartedChase = source.StartedChase;
        }

        public EnemyMode Mode { get; private set; }

        /// <summary>今向かっている（向かい終えた）マス。</summary>
        public Cell Goal { get; private set; }

        public bool IsLooking { get; private set; }

        public int LookBase { get; private set; }

        public int LookElapsed { get; private set; }

        public int RouteIndex { get; private set; }

        public IReadOnlyList<Waypoint> Route => _route;

        /// <summary>捜索の残り Tick 数。</summary>
        public int SearchLeft { get; private set; }

        /// <summary>捜索の中心（見失ったマス）。</summary>
        public Cell SearchCenter { get; private set; }

        /// <summary>怯み・回復の残り Tick 数。</summary>
        public int HoldLeft { get; private set; }

        /// <summary>怯み・回復が明けたら追う位置。</summary>
        public Cell? Resume { get; private set; }

        /// <summary>直前の <see cref="Think"/> で追跡に入ったか。</summary>
        public bool StartedChase { get; private set; }

        /// <summary>触れても傷つけない状態か（怯み・回復・倒れ）。</summary>
        public bool IsHarmless => Mode == EnemyMode.Stunned || Mode == EnemyMode.Recover || Mode == EnemyMode.Dead;

        public EnemyBrain Clone() => new(this);

        /// <summary>撃たれて怯む。<paramref name="shooter"/> は撃ったプレイヤーのマス（明けたらそこへ追う）。</summary>
        public void Stun(Cell shooter)
        {
            if (Mode == EnemyMode.Dead) { return; }
            Hold(EnemyMode.Stunned, _stats.StunTicks, shooter);
        }

        /// <summary>プレイヤーに触れた後で止まる。<paramref name="player"/> は触れたプレイヤーのマス。</summary>
        public void Recover(Cell player)
        {
            if (Mode == EnemyMode.Dead) { return; }
            Hold(EnemyMode.Recover, _stats.RecoverTicks, player);
        }

        public void Kill()
        {
            Mode = EnemyMode.Dead;
            HoldLeft = 0;
            Resume = null;
            IsLooking = false;
        }

        /// <summary>1 Tick の判断。<paramref name="pickSearch"/> は捜索の中心から次に向かうマスを選ぶ関数。</summary>
        public Order Think(Percept percept, Func<Cell, RandomSeries, Cell> pickSearch)
        {
            if (pickSearch == null) { throw new ArgumentNullException(nameof(pickSearch)); }
            StartedChase = false;
            if (Mode == EnemyMode.Dead) { return Order.Stay; }
            if (Mode == EnemyMode.Stunned || Mode == EnemyMode.Recover)
            {
                HoldLeft--;
                if (HoldLeft > 0) { return Order.Stay; }
                HoldLeft = 0;
                var resume = Resume;
                Resume = null;
                Mode = EnemyMode.Chase;
                StartedChase = true;
                SetGoal(resume ?? Goal);
            }

            if (percept.Seen != null)
            {
                StartedChase = StartedChase || Mode != EnemyMode.Chase;
                Mode = EnemyMode.Chase;
                SetGoal(Cell.Of(percept.Seen.Value));
            }
            else if (Mode == EnemyMode.Chase)
            {
                if (percept.Heard != null) { SetGoal(percept.Heard.Value); }
            }
            else if (percept.Heard != null)
            {
                Mode = EnemyMode.Investigate;
                SetGoal(percept.Heard.Value);
            }

            return Mode switch
            {
                EnemyMode.Roam => Roam(percept),
                EnemyMode.Investigate => Investigate(percept),
                EnemyMode.Chase => Chase(percept, pickSearch),
                EnemyMode.Search => Search(percept, pickSearch),
                _ => throw new InvalidOperationException($"未定義の状態 {Mode} です。"),
            };
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix((int)Mode);
            hash.Mix(Goal.Column);
            hash.Mix(Goal.Row);
            hash.Mix(IsLooking);
            hash.Mix(LookBase);
            hash.Mix(LookElapsed);
            hash.Mix(_lookLeft);
            hash.Mix(RouteIndex);
            hash.Mix(SearchLeft);
            hash.Mix(SearchCenter.Column);
            hash.Mix(SearchCenter.Row);
            hash.Mix(HoldLeft);
            hash.Mix(Resume != null);
            hash.Mix(Resume?.Column ?? 0);
            hash.Mix(Resume?.Row ?? 0);
            hash.Mix(StartedChase);
            hash.Mix(_random.State);
        }

        private void Hold(EnemyMode mode, int ticks, Cell resume)
        {
            Mode = mode;
            HoldLeft = ticks;
            Resume = resume;
            IsLooking = false;
        }

        private static bool Arrived(Percept percept, Cell goal) => percept.StandingOn == goal || percept.Stuck;

        private Order Roam(Percept percept)
        {
            var waypoint = _route[RouteIndex];
            if (!IsLooking)
            {
                if (!Arrived(percept, waypoint.Cell))
                {
                    Goal = waypoint.Cell;
                    return Order.Walk(waypoint.Cell, Pace.Roam, null);
                }

                StartLook(waypoint.LookAngle, waypoint.DwellTicks);
            }

            var order = Order.Look(LookBase, LookElapsed, null);
            if (AdvanceLook()) { RouteIndex = (RouteIndex + 1) % _route.Count; }
            return order;
        }

        private Order Investigate(Percept percept)
        {
            if (!IsLooking)
            {
                if (!Arrived(percept, Goal)) { return Order.Walk(Goal, Pace.Investigate, null); }
                StartLook(percept.Facing, _config.InvestigateLookTicks);
            }

            var order = Order.Look(LookBase, LookElapsed, null);
            if (AdvanceLook()) { Mode = EnemyMode.Roam; }
            return order;
        }

        private Order Chase(Percept percept, Func<Cell, RandomSeries, Cell> pickSearch)
        {
            if (percept.Seen != null || !Arrived(percept, Goal)) { return Order.Walk(Goal, Pace.Chase, percept.Seen); }

            // 見失ったまま最後の位置に着いた（届かなかった）。
            Mode = EnemyMode.Search;
            SearchCenter = Goal;
            SearchLeft = _stats.SearchTicks;
            SetGoal(pickSearch(SearchCenter, _random));
            return Search(Percept.Nothing(percept.StandingOn, percept.Facing), pickSearch);
        }

        private Order Search(Percept percept, Func<Cell, RandomSeries, Cell> pickSearch)
        {
            SearchLeft--;
            if (SearchLeft <= 0)
            {
                SearchLeft = 0;
                Mode = EnemyMode.Roam;
                IsLooking = false;
                return Roam(percept);
            }

            if (!IsLooking)
            {
                if (!Arrived(percept, Goal)) { return Order.Walk(Goal, Pace.Search, null); }
                StartLook(percept.Facing, _config.SearchLookTicks);
            }

            var order = Order.Look(LookBase, LookElapsed, null);
            if (AdvanceLook()) { SetGoal(pickSearch(SearchCenter, _random)); }
            return order;
        }

        private void SetGoal(Cell goal)
        {
            Goal = goal;
            IsLooking = false;
        }

        private void StartLook(int lookBase, int ticks)
        {
            IsLooking = true;
            LookBase = lookBase;
            LookElapsed = 0;
            _lookLeft = ticks;
        }

        /// <summary>見回しを 1 Tick 進める。終わったら true。</summary>
        private bool AdvanceLook()
        {
            LookElapsed++;
            _lookLeft--;
            if (_lookLeft > 0) { return false; }
            IsLooking = false;
            return true;
        }
    }

    /// <summary>
    /// 敵の体。マスの中心から隣のマスの中心へ 1 軸ずつ歩き（1 Tick の移動は直線）、着いた Tick はそこで止まる。
    /// 向きは 1 Tick に <see cref="HorrorConfig.EnemyTurnSpeed"/> まで回す。次のマスが閉じた扉なら、開けられる種類はその場で
    /// <see cref="EnemyStats.OpenDoorTicks"/> かけて開け、開けられない種類は今のマスの中心へ戻る。
    /// </summary>
    internal sealed class EnemyBody
    {
        private readonly HorrorConfig _config;
        private readonly EnemyStats _stats;
        private readonly PathField _path;
        private int _stepCounter;

        public EnemyBody(HorrorConfig config, EnemyStats stats, IPassage passage, Cell start, int facing)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _path = new PathField(passage);
            Position = start.Center;
            PreviousPosition = Position;
            Facing = Trig.Normalize(facing);
        }

        private EnemyBody(EnemyBody source, IPassage passage)
        {
            _config = source._config;
            _stats = source._stats;
            _path = source._path.CloneFor(passage);
            _stepCounter = source._stepCounter;
            Position = source.Position;
            PreviousPosition = source.PreviousPosition;
            LastWalkSpeed = source.LastWalkSpeed;
            Facing = source.Facing;
            Leg = source.Leg;
            Opening = source.Opening;
            Stuck = source.Stuck;
        }

        /// <summary>体の中心（目の位置）。</summary>
        public Vec2i Position { get; private set; }

        /// <summary>直前の Tick の始めの位置。</summary>
        public Vec2i PreviousPosition { get; private set; }

        public int Facing { get; private set; }

        /// <summary>歩いている途中なら向かっている隣のマス。</summary>
        public Cell? Leg { get; private set; }

        /// <summary>閉じた扉を開けている Tick 数（開けていなければ 0）。</summary>
        public int Opening { get; private set; }

        /// <summary>直前の Tick に、向かう先へ届く経路がなくて進めなかったか。</summary>
        public bool Stuck { get; private set; }

        public int LastWalkSpeed { get; private set; }

        /// <summary>マスの中心にちょうど立っていればそのマス。</summary>
        public Cell? StandingOn
        {
            get
            {
                if (Leg != null) { return null; }
                var cell = Cell.Of(Position);
                return cell.Center == Position ? cell : (Cell?)null;
            }
        }

        public Box BoxAt(Vec2i center) => new(center.X - (_stats.BodySize / 2), center.Y - (_stats.BodySize / 2), _stats.BodySize, _stats.BodySize);

        public Box Box => BoxAt(Position);

        public Box PreviousBox => BoxAt(PreviousPosition);

        public EnemyBody CloneFor(IPassage passage) => new(this, passage);

        /// <summary>
        /// 指示を 1 Tick 実行する。開けた扉の番号（開けなければ -1）を返す。足音が出たら <paramref name="stepped"/> が true。
        /// </summary>
        public int Execute(Order order, DoorSet doors, out bool stepped)
        {
            PreviousPosition = Position;
            LastWalkSpeed = 0;
            Stuck = false;
            stepped = false;
            var opened = -1;
            switch (order.Kind)
            {
                case OrderKind.Stay:
                    Opening = 0;
                    _stepCounter = 0;
                    return -1;
                case OrderKind.Look:
                    Opening = 0;
                    _stepCounter = 0;
                    Turn(order.FacePoint != null ? AngleTo(order.FacePoint.Value) : order.LookBase + SweepOffset(order.LookElapsed));
                    return -1;
            }

            opened = Walk(order.Goal, SpeedOf(order.Pace), doors);
            if (order.FacePoint != null) { Turn(AngleTo(order.FacePoint.Value)); }
            else if (Leg != null) { Turn(AngleTo(Leg.Value.Center)); }

            if (Position == PreviousPosition)
            {
                _stepCounter = 0;
                return opened;
            }

            stepped = _stepCounter == 0;
            _stepCounter = (_stepCounter + 1) % _config.StepTicks;
            return opened;
        }

        /// <summary>見回しの向きのずれ。三角波（0 → +振れ幅 → 0 → −振れ幅 → 0）を周期で繰り返す。</summary>
        public int SweepOffset(int elapsed)
        {
            var quarter = _config.LookPeriodTicks / 4;
            var t = elapsed % _config.LookPeriodTicks;
            int num;
            if (t < quarter) { num = t; }
            else if (t < 3 * quarter) { num = (2 * quarter) - t; }
            else { num = t - (4 * quarter); }
            return (int)((long)_config.LookSweep * num / quarter);
        }

        public int SpeedOf(Pace pace) => pace switch
        {
            Pace.Roam => _stats.RoamSpeed,
            Pace.Investigate => _stats.InvestigateSpeed,
            Pace.Chase => _stats.ChaseSpeed,
            Pace.Search => _stats.SearchSpeed,
            _ => throw new ArgumentOutOfRangeException(nameof(pace), pace, "未定義の歩き方です。"),
        };

        /// <summary>テスト・撮影用：体をマスの中心に置く。</summary>
        public void Place(Cell cell, int facing)
        {
            Position = cell.Center;
            PreviousPosition = Position;
            LastWalkSpeed = 0;
            Leg = null;
            Opening = 0;
            Stuck = false;
            _stepCounter = 0;
            Facing = Trig.Normalize(facing);
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Position.X);
            hash.Mix(Position.Y);
            hash.Mix(PreviousPosition.X);
            hash.Mix(PreviousPosition.Y);
            hash.Mix(LastWalkSpeed);
            hash.Mix(Facing);
            hash.Mix(Leg != null);
            hash.Mix(Leg?.Column ?? 0);
            hash.Mix(Leg?.Row ?? 0);
            hash.Mix(Opening);
            hash.Mix(Stuck);
            hash.Mix(_stepCounter);
        }

        private int Walk(Cell goal, int speed, DoorSet doors)
        {
            if (Leg == null)
            {
                var here = Cell.Of(Position);
                if (here == goal && Position == here.Center) { return -1; }
                var next = here == goal ? here : _path.NextStep(here, goal);
                if (next == here && here != goal)
                {
                    // 届く経路がない（扉が閉まった・鍵の扉の向こう）。中心にいなければ中心へ戻る。
                    Stuck = Position == here.Center;
                    if (Stuck) { return -1; }
                }

                Leg = next;
            }

            var leg = Leg.Value;
            var door = doors.Map.DoorIndexOf(leg);
            if (door >= 0 && doors[door] != DoorState.Open)
            {
                if (doors[door] == DoorState.Closed && _stats.OpensDoors)
                {
                    Opening++;
                    if (Opening < _stats.OpenDoorTicks) { return -1; }
                    Opening = 0;
                    doors.Open(door);
                    return door;
                }

                // 開けられない扉が前で閉まった。今のマスの中心へ戻り、次の Tick に経路を選び直す。
                Opening = 0;
                Leg = Cell.Of(Position);
                leg = Leg.Value;
                if (Position == leg.Center)
                {
                    Leg = null;
                    Stuck = true;
                    return -1;
                }
            }

            Opening = 0;
            LastWalkSpeed = speed;
            var target = leg.Center;
            var dx = target.X - Position.X;
            var dy = target.Y - Position.Y;
            var remaining = Math.Abs(dx) + Math.Abs(dy);
            if (remaining <= speed)
            {
                Position = target;
                Leg = null;
                return -1;
            }

            Position = new Vec2i(Position.X + (Math.Sign(dx) * speed), Position.Y + (Math.Sign(dy) * speed));
            return -1;
        }

        private int AngleTo(Vec2i point)
        {
            var d = point - Position;
            return d.IsZero ? Facing : Trig.Atan2(d.Y, d.X, Facing);
        }

        private void Turn(int target)
        {
            var diff = Trig.Normalize(target - Facing);
            if (diff > Trig.FullTurn / 2) { diff -= Trig.FullTurn; }
            var step = Math.Max(-_config.EnemyTurnSpeed, Math.Min(_config.EnemyTurnSpeed, diff));
            Facing = Trig.Normalize(Facing + step);
        }
    }

    /// <summary>敵 1 体（判断と体と体力の組）。</summary>
    internal sealed class Enemy
    {
        public Enemy(int id, EnemyPlan plan, EnemyStats stats, EnemyBrain brain, EnemyBody body)
        {
            Id = id;
            Plan = plan;
            Stats = stats;
            Brain = brain;
            Body = body;
            Health = stats.Health;
        }

        public int Id { get; }

        public EnemyPlan Plan { get; }

        public EnemyKind Kind => Plan.Kind;

        public EnemyStats Stats { get; }

        public EnemyBrain Brain { get; }

        public EnemyBody Body { get; }

        /// <summary>残りの体力（倒せない種類は 0 のまま）。</summary>
        public int Health { get; set; }

        /// <summary>直前の Tick にプレイヤーが見えていたか。</summary>
        public bool Sees { get; set; }

        public bool IsDead => Brain.Mode == EnemyMode.Dead;

        public Enemy CloneFor(IPassage passage) => new(Id, Plan, Stats, Brain.Clone(), Body.CloneFor(passage)) { Health = Health, Sees = Sees };

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Health);
            hash.Mix(Sees);
            Brain.MixInto(ref hash);
            Body.MixInto(ref hash);
        }
    }
}
