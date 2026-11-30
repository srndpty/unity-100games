using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>1 人の 1 Tick の入力。移動は -1〜1、持つ・置くは「この Tick に押下が起きた」、作業は「押している」。</summary>
    public readonly struct ChefInput : IEquatable<ChefInput>
    {
        public ChefInput(int dx, int dy, bool grab, bool work)
        {
            Dx = Math.Sign(dx);
            Dy = Math.Sign(dy);
            Grab = grab;
            Work = work;
        }

        public static ChefInput None => default;

        public int Dx { get; }

        public int Dy { get; }

        public bool Grab { get; }

        public bool Work { get; }

        public bool Equals(ChefInput other) => Dx == other.Dx && Dy == other.Dy && Grab == other.Grab && Work == other.Work;

        public override bool Equals(object? obj) => obj is ChefInput other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Dx, Dy, Grab, Work);

        public static bool operator ==(ChefInput left, ChefInput right) => left.Equals(right);

        public static bool operator !=(ChefInput left, ChefInput right) => !left.Equals(right);
    }

    /// <summary>操作を受け付けない理由。</summary>
    public enum Refusal
    {
        None,

        /// <summary>営業が終わっている。</summary>
        Finished,

        /// <summary>向いた先に台がない。</summary>
        NoStation,

        /// <summary>手も台も空。</summary>
        NothingToTake,

        /// <summary>この台には置けない（箱・皿置き場・まな板に工程のない物・コンロに焼けない物・皿をまな板やコンロへ）。</summary>
        NotAccepted,

        /// <summary>皿に載せられない（未加工・途中・焦げ）。</summary>
        NotAPart,

        /// <summary>載せるとどのレシピにも合わない（多すぎる・組み合わせが違う）。</summary>
        DoesNotFit,

        /// <summary>台も手もふさがっている。</summary>
        Occupied,

        /// <summary>提供口には皿で出す。</summary>
        NotPlate,

        /// <summary>皿の中身がどのレシピとも一致しない。</summary>
        NoRecipe,

        /// <summary>そのレシピの注文が出ていない。</summary>
        NoOrder,

        /// <summary>捨てる物がない。</summary>
        NothingToTrash,

        /// <summary>手がふさがっていて取れない。</summary>
        HandsFull,
    }

    /// <summary>まな板での作業の状態（その Tick の結果。表示に使う）。</summary>
    public enum WorkState
    {
        Idle,

        /// <summary>切っている。</summary>
        Working,

        /// <summary>ほかの人がそのまな板で作業中。</summary>
        BoardBusy,

        /// <summary>向いた先に切れる物がない。</summary>
        NothingToWork,
    }

    public enum ShiftEventKind
    {
        OrderAdded,
        OrderExpired,
        Served,
        Took,
        Placed,
        Plated,
        Trashed,
        Chopped,
        Cooked,
        Burnt,
        Refused,
        ShiftOver,
    }

    /// <summary>試合で起きた出来事。表示・効果音はここから作る。</summary>
    public readonly struct ShiftEvent
    {
        public ShiftEvent(ShiftEventKind kind, int chef = -1, int station = -1, int order = -1, long value = 0, Refusal refusal = Refusal.None)
        {
            Kind = kind;
            Chef = chef;
            Station = station;
            Order = order;
            Value = value;
            Refusal = refusal;
        }

        public ShiftEventKind Kind { get; }

        public int Chef { get; }

        public int Station { get; }

        public int Order { get; }

        /// <summary>提供・期限切れの点（減点は負）、工程の終点の節点など。</summary>
        public long Value { get; }

        public Refusal Refusal { get; }
    }

    /// <summary>人物。状態は試合だけが変える。</summary>
    public sealed class Chef
    {
        internal Chef(int index, Box body)
        {
            Index = index;
            Body = body;
            FaceY = 1;
        }

        public int Index { get; }

        public Box Body { get; internal set; }

        /// <summary>向き（-1〜1。最後に動いた方向）。</summary>
        public int FaceX { get; internal set; }

        public int FaceY { get; internal set; }

        public Held Hand { get; internal set; }

        public WorkState Work { get; internal set; }

        internal Chef Clone() => (Chef)MemberwiseClone();
    }

    /// <summary>台。上の物と、まな板で作業中の人物を持つ。</summary>
    public sealed class Station
    {
        internal Station(int index, StationSpot spot)
        {
            Index = index;
            Spot = spot;
            Worker = -1;
        }

        public int Index { get; }

        public StationSpot Spot { get; }

        public StationKind Kind => Spot.Kind;

        public Held Item { get; internal set; }

        /// <summary>まな板で作業中の人物（いなければ -1）。</summary>
        public int Worker { get; internal set; }

        internal Station Clone() => (Station)MemberwiseClone();
    }

    public enum OrderOutcome
    {
        /// <summary>待っている。</summary>
        Pending,
        Served,
        Expired,

        /// <summary>営業の終わりまで出せなかった（点は 0）。</summary>
        Unserved,
    }

    /// <summary>注文 1 件の記録。得点は全ての記録の点の合計に一致する。</summary>
    public sealed class OrderRecord
    {
        internal OrderRecord(int id, int recipe, int issuedTick, int deadlineTick)
        {
            Id = id;
            Recipe = recipe;
            IssuedTick = issuedTick;
            DeadlineTick = deadlineTick;
            ResolvedTick = -1;
            Chef = -1;
        }

        public int Id { get; }

        public int Recipe { get; }

        public int IssuedTick { get; }

        /// <summary>この Tick から期限切れ（この Tick より前なら出せる）。</summary>
        public int DeadlineTick { get; }

        public OrderOutcome Outcome { get; internal set; }

        public int ResolvedTick { get; internal set; }

        /// <summary>出した人物（提供のときだけ）。</summary>
        public int Chef { get; internal set; }

        public long Points { get; internal set; }

        internal OrderRecord Clone() => (OrderRecord)MemberwiseClone();
    }

    /// <summary>
    /// 営業 1 回（1 試合 = 1 シード）。1 Tick の順序：
    /// 期限切れ → 注文の追加 → 移動（1P → 2P）→ 持つ・置く（1P → 2P）→ まな板の作業 → コンロ → Tick を進める。
    /// </summary>
    public sealed class Shift
    {
        public const int OrderPurpose = 1;

        private readonly Chef[] _chefs;
        private readonly Station[] _stations;
        private readonly List<OrderRecord> _history;
        private readonly List<ShiftEvent> _events;
        private readonly ShiftConfig _config;

        private Shift(KitchenLayout layout, RecipeBook book, ShiftConfig config, int seed)
        {
            Layout = layout;
            Book = book;
            _config = config;
            Seed = seed;
            _chefs = new[] { new Chef(0, SpawnBox(layout.Spawn1, config)), new Chef(1, SpawnBox(layout.Spawn2, config)) };
            _stations = new Station[layout.Stations.Count];
            for (var i = 0; i < _stations.Length; i++) { _stations[i] = new Station(i, layout.Stations[i]); }
            _history = new List<OrderRecord>();
            _events = new List<ShiftEvent>();
            Chefs = Array.AsReadOnly(_chefs);
            Stations = Array.AsReadOnly(_stations);
            History = _history.AsReadOnly();
            Events = _events.AsReadOnly();
            var h = TileMotion.StateHash.Start();
            h.Mix(layout.Fingerprint);
            h.Mix(book.Fingerprint);
            h.Mix(config.Fingerprint());
            Fingerprint = h.Value;
        }

        private Shift(Shift other)
        {
            Layout = other.Layout;
            Book = other.Book;
            _config = other._config;
            Seed = other.Seed;
            Fingerprint = other.Fingerprint;
            _chefs = Array.ConvertAll(other._chefs, c => c.Clone());
            _stations = Array.ConvertAll(other._stations, s => s.Clone());
            _history = other._history.ConvertAll(r => r.Clone());
            _events = new List<ShiftEvent>(other._events);
            Chefs = Array.AsReadOnly(_chefs);
            Stations = Array.AsReadOnly(_stations);
            History = _history.AsReadOnly();
            Events = _events.AsReadOnly();
            Tick = other.Tick;
            Score = other.Score;
            NextSpawnTick = other.NextSpawnTick;
            FoodsTaken = other.FoodsTaken;
            FoodsTrashed = other.FoodsTrashed;
            FoodsServed = other.FoodsServed;
        }

        public KitchenLayout Layout { get; }

        public RecipeBook Book { get; }

        public int Seed { get; }

        public uint Fingerprint { get; }

        /// <summary>進めた Tick 数。<see cref="ShiftConfig.DurationTicks"/> に達したら終わり。</summary>
        public int Tick { get; private set; }

        public int DurationTicks => _config.DurationTicks;

        public int RemainingTicks => Math.Max(0, _config.DurationTicks - Tick);

        public bool IsOver => Tick >= _config.DurationTicks;

        public long Score { get; private set; }

        public int TargetScore => _config.TargetScore;

        public int OrderLifetimeTicks => _config.OrderLifetimeTicks;

        public int MaxOrders => _config.MaxOrders;

        public int ChefSpeed => _config.ChefSpeed;

        /// <summary>次に注文を足す Tick。</summary>
        public int NextSpawnTick { get; private set; }

        public long FoodsTaken { get; private set; }

        public long FoodsTrashed { get; private set; }

        public long FoodsServed { get; private set; }

        public ReadOnlyCollection<Chef> Chefs { get; }

        public ReadOnlyCollection<Station> Stations { get; }

        /// <summary>出た全ての注文の記録（出た順）。</summary>
        public ReadOnlyCollection<OrderRecord> History { get; }

        /// <summary>直前の <see cref="Step"/> で起きた出来事。</summary>
        public ReadOnlyCollection<ShiftEvent> Events { get; }

        /// <summary>0〜3（目標に届かなければ 0）。</summary>
        public int Stars => Score >= _config.ThreeStarScore ? 3 : Score >= _config.TwoStarScore ? 2 : Score >= _config.TargetScore ? 1 : 0;

        public bool Succeeded => Score >= _config.TargetScore;

        /// <summary>設定の写しを返す（試合の中の設定は書き換えられない）。</summary>
        public ShiftConfig Config => _config.Copy();

        /// <summary>既定の献立と地図で作る。設定が誤っていれば理由を並べた例外。</summary>
        public static Shift Create(ShiftConfig config, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定の検証に失敗しました：" + string.Join(" / ", errors)); }
            var copy = config.Copy();
            var book = DefaultMenu.Build(copy);
            return new Shift(KitchenLayout.Parse(KitchenLayout.DefaultRows, book), book, copy, seed);
        }

        /// <summary>地図と献立を指定して作る（テスト用）。</summary>
        public static Shift Create(KitchenLayout layout, RecipeBook book, ShiftConfig config, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定の検証に失敗しました：" + string.Join(" / ", errors)); }
            return new Shift(layout, book, config.Copy(), seed);
        }

        public Shift Clone() => new(this);

        /// <summary>待っている注文（出た順）。</summary>
        public IReadOnlyList<OrderRecord> PendingOrders()
        {
            var list = new List<OrderRecord>();
            foreach (var r in _history)
            {
                if (r.Outcome == OrderOutcome.Pending) { list.Add(r); }
            }

            return list.AsReadOnly();
        }

        /// <summary>注文の番号 <paramref name="id"/> のレシピ（シードだけから決まる。袋ごとに 3 レシピを並べ替える）。</summary>
        public int RecipeOfOrder(int id)
        {
            var count = Book.RecipeCount;
            var bag = id / count;
            var order = new int[count];
            for (var i = 0; i < count; i++) { order[i] = i; }
            var random = RandomSeries.Derive(Seed, bag, OrderPurpose);
            for (var i = count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            return order[id % count];
        }

        /// <summary>人物の中心のマス。</summary>
        public Vec CellOf(int chef)
        {
            var b = _chefs[chef].Body;
            return new Vec(Units.FloorDiv(b.X + (b.Width / 2), Units.Tile), Units.FloorDiv(b.Y + (b.Height / 2), Units.Tile));
        }

        /// <summary>
        /// 人物が向いている台（無ければ -1）。中心のマスから向きへ 1 マス先。斜めのときは、中心から近い方の
        /// マスの縁の軸を先に、次にもう一方の軸、最後に斜めのマスを見て、最初に台のあるマスを選ぶ。
        /// </summary>
        public int TargetStation(int chef)
        {
            var c = _chefs[chef];
            var cell = CellOf(chef);
            if (c.FaceX == 0 || c.FaceY == 0) { return Layout.StationAt(cell.X + c.FaceX, cell.Y + c.FaceY); }
            var cx = c.Body.X + (c.Body.Width / 2);
            var cy = c.Body.Y + (c.Body.Height / 2);
            var toX = c.FaceX > 0 ? ((cell.X + 1) * Units.Tile) - cx : cx - (cell.X * Units.Tile);
            var toY = c.FaceY > 0 ? ((cell.Y + 1) * Units.Tile) - cy : cy - (cell.Y * Units.Tile);
            var first = toX <= toY ? Layout.StationAt(cell.X + c.FaceX, cell.Y) : Layout.StationAt(cell.X, cell.Y + c.FaceY);
            if (first >= 0) { return first; }
            var second = toX <= toY ? Layout.StationAt(cell.X, cell.Y + c.FaceY) : Layout.StationAt(cell.X + c.FaceX, cell.Y);
            if (second >= 0) { return second; }
            return Layout.StationAt(cell.X + c.FaceX, cell.Y + c.FaceY);
        }

        /// <summary>今「持つ・置く」を押したら受け付けるか（状態は変えない）。</summary>
        public Refusal CheckGrab(int chef)
        {
            if (IsOver) { return Refusal.Finished; }
            return Interact(chef, false);
        }

        /// <summary>1 Tick 進める。終わった後は何も変えずに false（出来事は消す）。</summary>
        public bool Step(ChefInput first, ChefInput second)
        {
            _events.Clear();
            if (IsOver) { return false; }
            var t = Tick;

            // 期限切れ（期限の Tick からは出せない）
            foreach (var r in _history)
            {
                if (r.Outcome == OrderOutcome.Pending && r.DeadlineTick <= t)
                {
                    r.Outcome = OrderOutcome.Expired;
                    r.ResolvedTick = t;
                    r.Points = -_config.ExpirePenalty;
                    Score -= _config.ExpirePenalty;
                    _events.Add(new ShiftEvent(ShiftEventKind.OrderExpired, order: r.Id, value: r.Points));
                }
            }

            // 注文の追加（待っている注文が無ければすぐ）
            var pending = CountPending();
            if (pending < _config.MaxOrders && (t >= NextSpawnTick || pending == 0))
            {
                var id = _history.Count;
                _history.Add(new OrderRecord(id, RecipeOfOrder(id), t, t + _config.OrderLifetimeTicks));
                NextSpawnTick = t + _config.OrderIntervalTicks;
                _events.Add(new ShiftEvent(ShiftEventKind.OrderAdded, order: id));
            }

            Move(_chefs[0], first, _chefs[1]);
            Move(_chefs[1], second, _chefs[0]);
            if (first.Grab) { Report(0, Interact(0, true)); }
            if (second.Grab) { Report(1, Interact(1, true)); }
            Work(first, second);
            Cook();

            Tick = t + 1;
            if (IsOver)
            {
                foreach (var r in _history)
                {
                    if (r.Outcome == OrderOutcome.Pending)
                    {
                        r.Outcome = OrderOutcome.Unserved;
                        r.ResolvedTick = Tick;
                    }
                }

                _events.Add(new ShiftEvent(ShiftEventKind.ShiftOver, value: Score));
            }

            return true;
        }

        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Fingerprint);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix(Score);
            h.Mix(NextSpawnTick);
            h.Mix(FoodsTaken);
            h.Mix(FoodsTrashed);
            h.Mix(FoodsServed);
            foreach (var c in _chefs)
            {
                h.Mix(c.Body.X);
                h.Mix(c.Body.Y);
                h.Mix(c.FaceX);
                h.Mix(c.FaceY);
                h.Mix((int)c.Work);
                c.Hand.Mix(ref h);
            }

            foreach (var s in _stations)
            {
                h.Mix(s.Worker);
                s.Item.Mix(ref h);
            }

            h.Mix(_history.Count);
            foreach (var r in _history)
            {
                h.Mix(r.Recipe);
                h.Mix(r.IssuedTick);
                h.Mix(r.DeadlineTick);
                h.Mix((int)r.Outcome);
                h.Mix(r.ResolvedTick);
                h.Mix(r.Chef);
                h.Mix(r.Points);
            }

            return h.Value;
        }

        /// <summary>手と台と皿にある食材の数（箱から出した数 − 捨てた数 − 出した数に一致する）。</summary>
        public long FoodsInKitchen()
        {
            long n = 0;
            foreach (var c in _chefs) { n += c.Hand.FoodCount; }
            foreach (var s in _stations) { n += s.Item.FoodCount; }
            return n;
        }

        /// <summary>まな板・コンロの工程の進み具合（0〜1000）。工程がなければ -1。</summary>
        public int ProgressPermille(Held item)
        {
            if (!item.IsFood) { return -1; }
            var p = Book.Next(item.Node);
            if (p == null) { return -1; }
            return (int)Math.Min(1000L, item.Progress * 1000L / p.Value.Ticks);
        }

        private int CountPending()
        {
            var n = 0;
            foreach (var r in _history)
            {
                if (r.Outcome == OrderOutcome.Pending) { n++; }
            }

            return n;
        }

        private void Report(int chef, Refusal refusal)
        {
            if (refusal != Refusal.None) { _events.Add(new ShiftEvent(ShiftEventKind.Refused, chef, TargetStation(chef), refusal: refusal)); }
        }

        private static Box SpawnBox(Vec cell, ShiftConfig config)
        {
            var margin = (Units.Tile - config.ChefSize) / 2;
            return new Box((cell.X * Units.Tile) + margin, (cell.Y * Units.Tile) + margin, config.ChefSize, config.ChefSize);
        }

        private void Move(Chef c, ChefInput input, Chef other)
        {
            if (input.Dx == 0 && input.Dy == 0) { return; }
            c.FaceX = input.Dx;
            c.FaceY = input.Dy;
            var speed = input.Dx != 0 && input.Dy != 0 ? Math.Max(1, _config.ChefSpeed * 181 / 256) : _config.ChefSpeed;
            var box = c.Body;
            if (input.Dx != 0)
            {
                var before = box;
                BodyMotion.MoveX(Layout, ref box, input.Dx * speed);
                if (box.Overlaps(other.Body) && !before.Overlaps(other.Body))
                {
                    box = input.Dx > 0 ? box.At(other.Body.Left - box.Width, box.Y) : box.At(other.Body.Right, box.Y);
                }
            }

            if (input.Dy != 0)
            {
                var before = box;
                BodyMotion.MoveY(Layout, ref box, input.Dy * speed);
                if (box.Overlaps(other.Body) && !before.Overlaps(other.Body))
                {
                    box = input.Dy > 0 ? box.At(box.X, other.Body.Bottom - box.Height) : box.At(box.X, other.Body.Top);
                }
            }

            c.Body = box;
        }

        /// <summary>「持つ・置く」の表。<paramref name="apply"/> が false なら状態を変えずに判定だけ返す。</summary>
        private Refusal Interact(int chefIndex, bool apply)
        {
            var c = _chefs[chefIndex];
            var target = TargetStation(chefIndex);
            if (target < 0) { return Refusal.NoStation; }
            var s = _stations[target];
            var hand = c.Hand;
            switch (s.Kind)
            {
                case StationKind.Crate:
                    {
                        var node = s.Spot.CrateNode;
                        if (hand.IsEmpty)
                        {
                            if (apply)
                            {
                                c.Hand = Held.Food(node);
                                FoodsTaken++;
                                _events.Add(new ShiftEvent(ShiftEventKind.Took, chefIndex, target, value: node));
                            }

                            return Refusal.None;
                        }

                        if (hand.IsPlate)
                        {
                            var r = CheckAdd(hand.Plate, node);
                            if (r != Refusal.None) { return r; }
                            if (apply)
                            {
                                c.Hand = Held.OfPlate(hand.Plate.With(node));
                                FoodsTaken++;
                                _events.Add(new ShiftEvent(ShiftEventKind.Plated, chefIndex, target, value: node));
                            }

                            return Refusal.None;
                        }

                        return Refusal.NotAccepted;
                    }

                case StationKind.PlateRack:
                    if (!hand.IsEmpty) { return Refusal.HandsFull; }
                    if (apply)
                    {
                        c.Hand = Held.OfPlate(PlateItems.Empty);
                        _events.Add(new ShiftEvent(ShiftEventKind.Took, chefIndex, target, value: -1));
                    }

                    return Refusal.None;

                case StationKind.Serve:
                    {
                        if (!hand.IsPlate) { return hand.IsEmpty ? Refusal.NothingToTake : Refusal.NotPlate; }
                        var recipe = Book.Match(hand.Plate);
                        if (recipe < 0) { return Refusal.NoRecipe; }
                        OrderRecord? order = null;
                        foreach (var r in _history)
                        {
                            if (r.Outcome == OrderOutcome.Pending && r.Recipe == recipe)
                            {
                                order = r;
                                break;
                            }
                        }

                        if (order == null) { return Refusal.NoOrder; }
                        if (apply)
                        {
                            var tip = (long)_config.TipMax * (order.DeadlineTick - Tick) / _config.OrderLifetimeTicks;
                            var points = Book.RecipePoints(recipe) + tip;
                            order.Outcome = OrderOutcome.Served;
                            order.ResolvedTick = Tick;
                            order.Chef = chefIndex;
                            order.Points = points;
                            Score += points;
                            FoodsServed += hand.Plate.Count;
                            c.Hand = Held.Nothing;
                            _events.Add(new ShiftEvent(ShiftEventKind.Served, chefIndex, target, order.Id, points));
                        }

                        return Refusal.None;
                    }

                case StationKind.Trash:
                    if (hand.IsFood)
                    {
                        if (apply)
                        {
                            c.Hand = Held.Nothing;
                            FoodsTrashed++;
                            _events.Add(new ShiftEvent(ShiftEventKind.Trashed, chefIndex, target, value: hand.Node));
                        }

                        return Refusal.None;
                    }

                    if (hand.IsPlate && hand.Plate.Count > 0)
                    {
                        if (apply)
                        {
                            c.Hand = Held.OfPlate(PlateItems.Empty);
                            FoodsTrashed += hand.Plate.Count;
                            _events.Add(new ShiftEvent(ShiftEventKind.Trashed, chefIndex, target, value: -1));
                        }

                        return Refusal.None;
                    }

                    return Refusal.NothingToTrash;

                default:
                    return InteractHolder(chefIndex, c, s, apply);
            }
        }

        /// <summary>作業台・まな板・コンロ（物を 1 つ置ける台）。</summary>
        private Refusal InteractHolder(int chefIndex, Chef c, Station s, bool apply)
        {
            var hand = c.Hand;
            var item = s.Item;
            if (hand.IsEmpty)
            {
                if (item.IsEmpty) { return Refusal.NothingToTake; }
                if (apply)
                {
                    c.Hand = item;
                    s.Item = Held.Nothing;
                    s.Worker = -1;
                    _events.Add(new ShiftEvent(ShiftEventKind.Took, chefIndex, s.Index, value: item.IsFood ? item.Node : -1));
                }

                return Refusal.None;
            }

            if (hand.IsFood)
            {
                if (item.IsEmpty)
                {
                    if (!Accepts(s.Kind, hand.Node)) { return Refusal.NotAccepted; }
                    if (apply)
                    {
                        s.Item = hand;
                        c.Hand = Held.Nothing;
                        _events.Add(new ShiftEvent(ShiftEventKind.Placed, chefIndex, s.Index, value: hand.Node));
                    }

                    return Refusal.None;
                }

                if (item.IsPlate)
                {
                    var r = CheckAdd(item.Plate, hand.Node);
                    if (r != Refusal.None) { return r; }
                    if (apply)
                    {
                        s.Item = Held.OfPlate(item.Plate.With(hand.Node));
                        c.Hand = Held.Nothing;
                        _events.Add(new ShiftEvent(ShiftEventKind.Plated, chefIndex, s.Index, value: hand.Node));
                    }

                    return Refusal.None;
                }

                return Refusal.Occupied;
            }

            // 手に皿
            if (item.IsEmpty)
            {
                if (s.Kind != StationKind.Counter) { return Refusal.NotAccepted; }
                if (apply)
                {
                    s.Item = hand;
                    c.Hand = Held.Nothing;
                    _events.Add(new ShiftEvent(ShiftEventKind.Placed, chefIndex, s.Index, value: -1));
                }

                return Refusal.None;
            }

            if (item.IsFood)
            {
                var r = CheckAdd(hand.Plate, item.Node);
                if (r != Refusal.None) { return r; }
                if (apply)
                {
                    c.Hand = Held.OfPlate(hand.Plate.With(item.Node));
                    s.Item = Held.Nothing;
                    s.Worker = -1;
                    _events.Add(new ShiftEvent(ShiftEventKind.Plated, chefIndex, s.Index, value: item.Node));
                }

                return Refusal.None;
            }

            return Refusal.Occupied;
        }

        /// <summary>皿に節点を足せるか。部品でなければ <see cref="Refusal.NotAPart"/>、どのレシピにも合わなくなれば <see cref="Refusal.DoesNotFit"/>。</summary>
        private Refusal CheckAdd(PlateItems plate, int node)
        {
            if (!Book.IsPart(node)) { return Refusal.NotAPart; }
            if (plate.IsFull || !Book.FitsSomeRecipe(plate.With(node))) { return Refusal.DoesNotFit; }
            return Refusal.None;
        }

        private bool Accepts(StationKind kind, int node)
        {
            return kind switch
            {
                StationKind.Counter => true,
                StationKind.Board => Book.Next(node)?.Station == StationKind.Board,
                StationKind.Stove => Book.Next(node)?.Station == StationKind.Stove,
                _ => false,
            };
        }

        /// <summary>
        /// まな板の作業。1 つのまな板で作業できるのは 1 人で、前の Tick から続けている人が優先、
        /// いなければ番号の小さい人。進みは 1 Tick に 1 だけ。
        /// </summary>
        private void Work(ChefInput first, ChefInput second)
        {
            var targets = new int[_chefs.Length];
            for (var i = 0; i < _chefs.Length; i++)
            {
                var input = i == 0 ? first : second;
                _chefs[i].Work = WorkState.Idle;
                targets[i] = -1;
                if (!input.Work) { continue; }
                var t = TargetStation(i);
                if (t >= 0 && _stations[t].Kind == StationKind.Board && _stations[t].Item.IsFood && Book.Next(_stations[t].Item.Node)?.Station == StationKind.Board)
                {
                    targets[i] = t;
                }
                else
                {
                    _chefs[i].Work = WorkState.NothingToWork;
                }
            }

            foreach (var s in _stations)
            {
                if (s.Kind != StationKind.Board) { continue; }
                var worker = -1;
                if (s.Worker >= 0 && targets[s.Worker] == s.Index) { worker = s.Worker; }
                for (var i = 0; i < _chefs.Length && worker < 0; i++)
                {
                    if (targets[i] == s.Index) { worker = i; }
                }

                for (var i = 0; i < _chefs.Length; i++)
                {
                    if (targets[i] == s.Index) { _chefs[i].Work = i == worker ? WorkState.Working : WorkState.BoardBusy; }
                }

                s.Worker = worker;
                if (worker < 0) { continue; }
                var item = s.Item;
                var p = Book.Next(item.Node)!.Value;
                if (item.Progress + 1 >= p.Ticks)
                {
                    s.Item = Held.Food(p.To);
                    s.Worker = -1;
                    _events.Add(new ShiftEvent(ShiftEventKind.Chopped, worker, s.Index, value: p.To));
                }
                else
                {
                    s.Item = Held.Food(item.Node, item.Progress + 1);
                }
            }
        }

        /// <summary>コンロ。焼ける物は毎 Tick 1 進み、焼き上がった後も置いたままなら焦げへ進む。</summary>
        private void Cook()
        {
            foreach (var s in _stations)
            {
                if (s.Kind != StationKind.Stove || !s.Item.IsFood) { continue; }
                var item = s.Item;
                var next = Book.Next(item.Node);
                if (next == null || next.Value.Station != StationKind.Stove) { continue; }
                if (item.Progress + 1 >= next.Value.Ticks)
                {
                    s.Item = Held.Food(next.Value.To);
                    var kind = Book.IsWaste(next.Value.To) ? ShiftEventKind.Burnt : ShiftEventKind.Cooked;
                    _events.Add(new ShiftEvent(kind, station: s.Index, value: next.Value.To));
                }
                else
                {
                    s.Item = Held.Food(item.Node, item.Progress + 1);
                }
            }
        }
    }
}
