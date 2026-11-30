using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>操作を拒否した理由。</summary>
    public enum Reject
    {
        None,
        Finished,
        WrongDay,
        NoEnergy,
        Nothing,
        AlreadyTilled,
        NotTilled,
        AlreadyWatered,
        HasCrop,
        NotMature,
        NoSeed,
        NoProduce,
        NoMoney,
        StackFull,
        BadArgument,
    }

    public enum CommandKind
    {
        SelectTool,

        /// <summary>まく種を切り替える（引数 +1 / -1）。</summary>
        CycleSeed,

        /// <summary>向いているマス・台・箱・寝床に使う。</summary>
        Use,
    }

    public readonly struct FarmCommand
    {
        public FarmCommand(CommandKind kind, int arg = 0)
        {
            Kind = kind;
            Arg = arg;
        }

        public CommandKind Kind { get; }
        public int Arg { get; }

        public static FarmCommand Use => new(CommandKind.Use);

        public static FarmCommand Select(Tool tool) => new(CommandKind.SelectTool, (int)tool);

        public static FarmCommand Cycle(int delta) => new(CommandKind.CycleSeed, delta);
    }

    public enum EventKind
    {
        Rejected,

        /// <summary>歩いている途中の「使う」を、1 歩が終わったときに使う先行入力として受け付けた。</summary>
        UseQueued,
        Tilled,
        Watered,
        Planted,
        Harvested,
        Shipped,
        Bought,
        ToolChanged,
        SeedChanged,
        OpenShop,
        Slept,
        Sold,
        Grew,
        Matured,
        Rain,
        Finished,
    }

    /// <summary>規則が起こした出来事。画面の報告と効果音はここから作る（039）。</summary>
    public readonly struct FarmEvent
    {
        public FarmEvent(EventKind kind, int x = -1, int y = -1, int crop = -1, long amount = 0, Reject reason = Reject.None)
        {
            Kind = kind;
            X = x;
            Y = y;
            Crop = crop;
            Amount = amount;
            Reason = reason;
        }

        public EventKind Kind { get; }
        public int X { get; }
        public int Y { get; }
        public int Crop { get; }
        public long Amount { get; }
        public Reject Reason { get; }
    }

    /// <summary>操作の受付の結果。</summary>
    public readonly struct Outcome
    {
        private Outcome(EventKind kind, Reject reason)
        {
            Kind = kind;
            Reason = reason;
        }

        public EventKind Kind { get; }
        public Reject Reason { get; }
        public bool Accepted => Reason == Reject.None;

        public static Outcome Ok(EventKind kind) => new(kind, Reject.None);

        public static Outcome No(Reject reason) => new(EventKind.Rejected, reason);
    }

    /// <summary>
    /// 農場の 1 試合（7 日）の状態と規則。整数だけで書くので Mono と .NET で同じ結果になる。
    /// 時間は Tick（歩き）と日（成長）の 2 つ。日は <see cref="DayScheduler"/> の夜の処理だけが進める。
    /// </summary>
    public sealed class FarmState
    {
        internal const int WeatherPurpose = 1;
        internal const int MaxHoldTicks = 1000;

        private Plot[] _plots;
        private int[] _seeds;
        private int[] _produce;
        private int[] _bin;
        private long[] _sales;
        private long[] _seedCost;
        private List<FarmEvent> _events = new();

        public FarmState(FarmRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            Day = 1;
            Money = rules.StartMoney;
            Energy = rules.MaxEnergy;
            Farmer = new Farmer();
            Farmer.PlaceAt(FarmMap.StartX, FarmMap.StartY, Dir.Down);
            _plots = new Plot[FarmMap.Width * FarmMap.Height];
            for (int i = 0; i < _plots.Length; i++) { _plots[i] = Plot.Empty; }
            _seeds = new int[FarmConfig.CropCount];
            _produce = new int[FarmConfig.CropCount];
            _bin = new int[FarmConfig.CropCount];
            _sales = new long[rules.Days];
            _seedCost = new long[rules.Days];
            Events = _events.AsReadOnly();
        }

        public FarmRules Rules { get; }
        public int Seed { get; }

        /// <summary>今日（1〜Days）。最後の夜の後も Days のまま、<see cref="Finished"/> が真になる。</summary>
        public int Day { get; internal set; }

        public bool Finished { get; internal set; }
        public long Money { get; internal set; }
        public int Energy { get; internal set; }
        public long Tick { get; internal set; }
        public Tool Tool { get; internal set; }

        /// <summary>まく種の種類。</summary>
        public int SeedChoice { get; internal set; }

        /// <summary>人物（読み取り専用の窓口）。</summary>
        public Farmer Farmer { get; private set; }

        /// <summary>直前の <see cref="Step"/>・<see cref="Buy"/> の出来事。次の Step の始めに消える。</summary>
        public IReadOnlyList<FarmEvent> Events { get; private set; }

        public bool Succeeded => Finished && Money >= Rules.GoalMoney;

        public bool IsRainToday => Weather.IsRain(Seed, Day, Rules);

        public Plot PlotAt(int x, int y) => FarmMap.InBounds(x, y) ? _plots[FarmMap.Index(x, y)] : Plot.Empty;

        public int SeedCount(int crop) => _seeds[crop];

        public int ProduceCount(int crop) => _produce[crop];

        public int BinCount(int crop) => _bin[crop];

        /// <summary>その日（1 始まり）の夜に精算した売上。</summary>
        public long SalesOn(int day) => _sales[day - 1];

        /// <summary>その日（1 始まり）に払った種代。</summary>
        public long SeedCostOn(int day) => _seedCost[day - 1];

        public long TotalSales
        {
            get
            {
                long t = 0;
                foreach (var s in _sales) { t += s; }
                return t;
            }
        }

        public long TotalSeedCost
        {
            get
            {
                long t = 0;
                foreach (var s in _seedCost) { t += s; }
                return t;
            }
        }

        /// <summary>
        /// 1 Tick 進める。命令（道具の切り替え・使う）を順に当ててから歩きを進める。
        /// 種屋を開く・寝るが成り立ったら、操作の区切りなので、その Tick の残りの命令と歩きは行わない（店は Tick を止めて開き、寝たら翌朝になる）。
        /// </summary>
        /// <param name="held">押している方向（<see cref="Farmer.NoDir"/> なら押していない）。</param>
        public void Step(int held, IReadOnlyList<FarmCommand>? commands = null)
        {
            _events.Clear();
            if (Finished) { return; }
            if (held < Farmer.NoDir || held > (int)Dir.Left) { throw new ArgumentOutOfRangeException(nameof(held)); }
            Tick++;
            var f = Farmer;
            bool wasWalking = f.StepLeft > 0;
            if (wasWalking) { f.StepLeft--; }

            // 1 歩が終わったら、歩いている途中に受け付けた「使う」を着いたマスで使う
            if (f.StepLeft == 0 && f.UseQueued)
            {
                f.UseQueued = false;
                if (Apply(FarmCommand.Use)) { return; }
            }

            if (commands != null)
            {
                foreach (var c in commands)
                {
                    if (Apply(c)) { return; }
                }
            }

            Walk(held, wasWalking);
        }

        /// <summary>命令を受け付けるか（状態は変えない）。</summary>
        public Outcome Check(FarmCommand command)
        {
            if (Finished) { return Outcome.No(Reject.Finished); }
            switch (command.Kind)
            {
                case CommandKind.SelectTool:
                    return command.Arg < 0 || command.Arg > (int)Tool.Seeds ? Outcome.No(Reject.BadArgument) : Outcome.Ok(EventKind.ToolChanged);
                case CommandKind.CycleSeed:
                    return command.Arg == 1 || command.Arg == -1 ? Outcome.Ok(EventKind.SeedChanged) : Outcome.No(Reject.BadArgument);
                case CommandKind.Use:
                    return CheckUse();
                default:
                    return Outcome.No(Reject.BadArgument);
            }
        }

        /// <summary>種を買う（店はモーダルで Tick を止めて開くので、Step の外で即時に効く）。</summary>
        public Outcome Buy(int crop, int count)
        {
            _events.Clear();
            var o = CheckBuy(crop, count);
            if (!o.Accepted)
            {
                _events.Add(new FarmEvent(EventKind.Rejected, crop: crop, reason: o.Reason));
                return o;
            }

            long cost = (long)Rules.Crop(crop).SeedPrice * count;
            Money -= cost;
            _seeds[crop] += count;
            _seedCost[Day - 1] += cost;
            _events.Add(new FarmEvent(EventKind.Bought, crop: crop, amount: count));
            return o;
        }

        public Outcome CheckBuy(int crop, int count)
        {
            if (Finished) { return Outcome.No(Reject.Finished); }
            if (crop < 0 || crop >= FarmConfig.CropCount || count < 1 || count > FarmConfig.MaxStack) { return Outcome.No(Reject.BadArgument); }
            if ((long)_seeds[crop] + count > FarmConfig.MaxStack) { return Outcome.No(Reject.StackFull); }
            if ((long)Rules.Crop(crop).SeedPrice * count > Money) { return Outcome.No(Reject.NoMoney); }
            return Outcome.Ok(EventKind.Bought);
        }

        public FarmState Clone()
        {
            var c = (FarmState)MemberwiseClone();
            c._plots = (Plot[])_plots.Clone();
            c._seeds = (int[])_seeds.Clone();
            c._produce = (int[])_produce.Clone();
            c._bin = (int[])_bin.Clone();
            c._sales = (long[])_sales.Clone();
            c._seedCost = (long[])_seedCost.Clone();
            c.Farmer = Farmer.Clone();
            c._events = new List<FarmEvent>(_events);
            c.Events = c._events.AsReadOnly();
            return c;
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（出来事は含めない）。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Day);
            h.Mix(Finished);
            h.Mix(Money);
            h.Mix(Energy);
            h.Mix(Tick);
            h.Mix((int)Tool);
            h.Mix(SeedChoice);
            var f = Farmer;
            h.Mix(f.X);
            h.Mix(f.Y);
            h.Mix(f.FromX);
            h.Mix(f.FromY);
            h.Mix((int)f.Facing);
            h.Mix(f.StepLeft);
            h.Mix(f.PrevHeld);
            h.Mix(f.HoldTicks);
            h.Mix(f.Committed);
            h.Mix(f.UseQueued);
            for (int i = 0; i < FarmConfig.CropCount; i++)
            {
                h.Mix(_seeds[i]);
                h.Mix(_produce[i]);
                h.Mix(_bin[i]);
            }

            for (int d = 0; d < _sales.Length; d++)
            {
                h.Mix(_sales[d]);
                h.Mix(_seedCost[d]);
            }

            foreach (var p in _plots)
            {
                h.Mix(p.Tilled);
                h.Mix(p.Watered);
                h.Mix(p.Crop);
                h.Mix(p.Growth);
                h.Mix(p.Regrow);
                h.Mix(p.LastGrownDay);
            }

            return h.Value;
        }

        /// <summary>
        /// 歩いている途中に受け付けた「使う」の先行入力を取り消す（一時停止・フォーカス喪失で、押した人がもう見ていない操作を後で実行しない）。
        /// 取り消すものがあれば true。
        /// </summary>
        public bool CancelQueuedUse()
        {
            if (!Farmer.UseQueued) { return false; }
            Farmer.UseQueued = false;
            return true;
        }

        // ---- 夜の処理（DayScheduler）とセーブ（FarmSaveCodec）から使う ----

        internal Plot GetPlot(int index) => _plots[index];

        internal void SetPlot(int index, Plot plot) => _plots[index] = plot;

        internal int PlotCount => _plots.Length;

        internal int[] SeedsArray => _seeds;

        internal int[] ProduceArray => _produce;

        internal int[] BinArray => _bin;

        internal long[] SalesArray => _sales;

        internal long[] SeedCostArray => _seedCost;

        internal void AddEvent(FarmEvent e) => _events.Add(e);

        internal void ClearEvents() => _events.Clear();

        /// <summary>命令を当てる。操作の区切り（種屋を開く・寝る）になったら true。</summary>
        private bool Apply(FarmCommand c)
        {
            var o = Check(c);
            if (!o.Accepted)
            {
                _events.Add(new FarmEvent(EventKind.Rejected, Farmer.TargetX, Farmer.TargetY, reason: o.Reason));
                return false;
            }

            switch (c.Kind)
            {
                case CommandKind.SelectTool:
                    Tool = (Tool)c.Arg;
                    _events.Add(new FarmEvent(EventKind.ToolChanged, amount: c.Arg));
                    return false;
                case CommandKind.CycleSeed:
                    SeedChoice = (SeedChoice + c.Arg + FarmConfig.CropCount) % FarmConfig.CropCount;
                    _events.Add(new FarmEvent(EventKind.SeedChanged, crop: SeedChoice));
                    return false;
                default:
                    if (o.Kind == EventKind.UseQueued)
                    {
                        Farmer.UseQueued = true;
                        _events.Add(new FarmEvent(EventKind.UseQueued));
                        return false;
                    }

                    ApplyUse(o.Kind);
                    return o.Kind == EventKind.OpenShop || o.Kind == EventKind.Slept;
            }
        }

        private Outcome CheckUse()
        {
            if (Farmer.StepLeft > 0) { return Outcome.Ok(EventKind.UseQueued); }
            int x = Farmer.TargetX, y = Farmer.TargetY;
            switch (FarmMap.At(x, y))
            {
                case Ground.Bed:
                    return Outcome.Ok(EventKind.Slept);
                case Ground.Shop:
                    return Outcome.Ok(EventKind.OpenShop);
                case Ground.ShipBox:
                    for (int i = 0; i < FarmConfig.CropCount; i++)
                    {
                        if (_produce[i] > 0) { return CheckBinRoom(); }
                    }

                    return Outcome.No(Reject.NoProduce);
                case Ground.Field:
                    return CheckField(PlotAt(x, y));
                default:
                    return Outcome.No(Reject.Nothing);
            }
        }

        private Outcome CheckBinRoom()
        {
            for (int i = 0; i < FarmConfig.CropCount; i++)
            {
                if ((long)_bin[i] + _produce[i] > FarmConfig.MaxStack) { return Outcome.No(Reject.StackFull); }
            }

            return Outcome.Ok(EventKind.Shipped);
        }

        private Outcome CheckField(Plot p)
        {
            if (p.IsMature(Rules))
            {
                return _produce[p.Crop] >= FarmConfig.MaxStack ? Outcome.No(Reject.StackFull) : Outcome.Ok(EventKind.Harvested);
            }

            switch (Tool)
            {
                case Tool.Hoe:
                    if (p.HasCrop) { return Outcome.No(Reject.NotMature); }
                    if (p.Tilled) { return Outcome.No(Reject.AlreadyTilled); }
                    return Energy < Rules.TillCost ? Outcome.No(Reject.NoEnergy) : Outcome.Ok(EventKind.Tilled);
                case Tool.Can:
                    if (!p.Tilled) { return Outcome.No(Reject.NotTilled); }
                    if (p.Watered) { return Outcome.No(Reject.AlreadyWatered); }
                    return Energy < Rules.WaterCost ? Outcome.No(Reject.NoEnergy) : Outcome.Ok(EventKind.Watered);
                default:
                    if (p.HasCrop) { return Outcome.No(Reject.NotMature); }
                    if (!p.Tilled) { return Outcome.No(Reject.NotTilled); }
                    if (_seeds[SeedChoice] <= 0) { return Outcome.No(Reject.NoSeed); }
                    return Energy < Rules.PlantCost ? Outcome.No(Reject.NoEnergy) : Outcome.Ok(EventKind.Planted);
            }
        }

        private void ApplyUse(EventKind kind)
        {
            int x = Farmer.TargetX, y = Farmer.TargetY;
            int i = FarmMap.Index(x, y);
            var p = PlotAt(x, y);
            switch (kind)
            {
                case EventKind.Slept:
                    _events.Add(new FarmEvent(EventKind.Slept, x, y, amount: Day));
                    DayScheduler.EndDay(this, Day);
                    return;
                case EventKind.OpenShop:
                    _events.Add(new FarmEvent(EventKind.OpenShop, x, y));
                    return;
                case EventKind.Shipped:
                    long n = 0;
                    for (int c = 0; c < FarmConfig.CropCount; c++)
                    {
                        n += _produce[c];
                        _bin[c] += _produce[c];
                        _produce[c] = 0;
                    }

                    _events.Add(new FarmEvent(EventKind.Shipped, x, y, amount: n));
                    return;
                case EventKind.Harvested:
                    var crop = Rules.Crop(p.Crop);
                    _produce[p.Crop]++;
                    _plots[i] = crop.Regrows
                        ? p.With(regrow: crop.RegrowDays)
                        : p.With(crop: Plot.NoCrop, growth: 0, regrow: 0, lastGrownDay: 0);
                    _events.Add(new FarmEvent(EventKind.Harvested, x, y, crop.Id));
                    return;
                case EventKind.Tilled:
                    Energy -= Rules.TillCost;
                    _plots[i] = p.With(tilled: true);
                    _events.Add(new FarmEvent(EventKind.Tilled, x, y));
                    return;
                case EventKind.Watered:
                    Energy -= Rules.WaterCost;
                    _plots[i] = p.With(watered: true);
                    _events.Add(new FarmEvent(EventKind.Watered, x, y));
                    return;
                case EventKind.Planted:
                    Energy -= Rules.PlantCost;
                    _seeds[SeedChoice]--;
                    _plots[i] = p.With(crop: SeedChoice, growth: 0, regrow: 0, lastGrownDay: 0);
                    _events.Add(new FarmEvent(EventKind.Planted, x, y, SeedChoice));
                    return;
                default:
                    throw new InvalidOperationException($"使う操作 {kind} は扱えません");
            }
        }

        /// <summary>
        /// 歩き。押し始めた方向が今の向きと同じか、歩いている途中から続けて押したなら歩く。
        /// 違う方向を短く押しただけなら向くだけ（TurnTicks 押し続けたら歩き始める）。
        /// </summary>
        private void Walk(int held, bool wasWalking)
        {
            var f = Farmer;
            if (held != f.PrevHeld)
            {
                f.HoldTicks = 0;
                f.Committed = held != Farmer.NoDir && (held == (int)f.Facing || wasWalking);
                if (held != Farmer.NoDir && !wasWalking) { f.Facing = (Dir)held; }
            }

            f.PrevHeld = held;
            if (held == Farmer.NoDir) { return; }
            f.HoldTicks = Math.Min(MaxHoldTicks, f.HoldTicks + 1);
            if (f.HoldTicks >= Rules.TurnTicks) { f.Committed = true; }
            if (f.StepLeft > 0 || !f.Committed) { return; }

            f.Facing = (Dir)held;
            int nx = f.X + FarmMap.Dx(f.Facing), ny = f.Y + FarmMap.Dy(f.Facing);
            f.FromX = f.X;
            f.FromY = f.Y;
            if (!FarmMap.Walkable(nx, ny)) { return; }
            f.X = nx;
            f.Y = ny;
            f.StepLeft = Rules.StepTicks;
        }
    }

    /// <summary>天気。試合のシードと日だけから決まる（乱数の状態をセーブに持たない）。</summary>
    public static class Weather
    {
        public static bool IsRain(int seed, int day, FarmRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (day <= 1) { return false; }
            return RandomSeries.Derive(seed, day, FarmState.WeatherPurpose).Chance(rules.RainPercent);
        }
    }
}
