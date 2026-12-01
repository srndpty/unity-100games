using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    public enum Reject
    {
        None,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>マップの外を指した。</summary>
        OutOfMap,

        /// <summary>置ける・壊せるマスが 1 つもない。</summary>
        NothingToBuild,

        /// <summary>費用が資金を超える（建設で資金を負にしない）。</summary>
        NoFunds,

        /// <summary>未知の道具。</summary>
        BadTool,
    }

    public enum CityOutcome
    {
        Playing,

        /// <summary>期限内に人口が目標に届いた。</summary>
        Won,

        /// <summary>期限までに目標に届かなかった。</summary>
        TimeUp,

        /// <summary>資金が負のまま決まった月数続いた。</summary>
        Bankrupt,
    }

    /// <summary>命令の受付の結果。拒否した命令は状態・ハッシュを変えない。</summary>
    public readonly struct Outcome : IEquatable<Outcome>
    {
        private Outcome(bool accepted, Reject reason)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public static Outcome Ok { get; } = new(true, Reject.None);

        public bool Accepted { get; }

        public Reject Reason { get; }

        public static Outcome Fail(Reject reason) => new(false, reason);

        public bool Equals(Outcome other) => Accepted == other.Accepted && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode() => ((int)Reason * 2) + (Accepted ? 1 : 0);

        public override string ToString() => Accepted ? "受理" : $"拒否（{Reason}）";

        public static bool operator ==(Outcome left, Outcome right) => left.Equals(right);

        public static bool operator !=(Outcome left, Outcome right) => !left.Equals(right);
    }

    /// <summary>
    /// 1 回のドラッグの建設の見積もり（プレビューと受付で同じものを使う）。道路・電線は L 字（横 → 縦）の線、区画・撤去は矩形、発電所は 2 × 2。
    /// 置けないマスは飛ばし、置けるマスだけの費用を数える。撤去は触れた発電所の 4 マスを全て含める。
    /// </summary>
    public sealed class BuildPlan
    {
        internal BuildPlan(BuildTool tool, Vec2i from, Vec2i to, Reject reason, int[] tiles, long cost)
        {
            Tool = tool;
            From = from;
            To = to;
            Reason = reason;
            Tiles = Array.AsReadOnly(tiles);
            Cost = cost;
        }

        public BuildTool Tool { get; }

        public Vec2i From { get; }

        public Vec2i To { get; }

        /// <summary>見積もりの前の拒否（マップの外・未知の道具）。費用で決まる拒否は受付で決める。</summary>
        public Reject Reason { get; }

        /// <summary>置く（壊す）マスの番号。</summary>
        public IReadOnlyList<int> Tiles { get; }

        public long Cost { get; }

        public bool IsEmpty => Tiles.Count == 0;
    }

    /// <summary>
    /// 1 か月の報告（月の境目で確定する）。保存則：<c>PopulationEnd = PopulationStart + PopulationIn − PopulationOut</c>、
    /// <c>FundsEnd = FundsStart + Tax − Upkeep − Construction</c>。
    /// </summary>
    public readonly struct MonthReport
    {
        public MonthReport(int month, long fundsStart, int tax, int upkeep, long construction, long fundsEnd, int populationStart, int populationIn, int populationOut, int populationEnd, int residential, int commercial, int industrial, int economy, int poweredZones, int zoneCount)
        {
            Month = month;
            FundsStart = fundsStart;
            Tax = tax;
            Upkeep = upkeep;
            Construction = construction;
            FundsEnd = fundsEnd;
            PopulationStart = populationStart;
            PopulationIn = populationIn;
            PopulationOut = populationOut;
            PopulationEnd = populationEnd;
            Residential = residential;
            Commercial = commercial;
            Industrial = industrial;
            Economy = economy;
            PoweredZones = poweredZones;
            ZoneCount = zoneCount;
        }

        /// <summary>1 から数えた月。</summary>
        public int Month { get; }
        public long FundsStart { get; }
        public int Tax { get; }
        public int Upkeep { get; }

        /// <summary>その月の建設・撤去の費用の合計。</summary>
        public long Construction { get; }
        public long FundsEnd { get; }
        public int PopulationStart { get; }

        /// <summary>成長で増えた住人。</summary>
        public int PopulationIn { get; }

        /// <summary>衰退・撤去で減った住人。</summary>
        public int PopulationOut { get; }
        public int PopulationEnd { get; }

        /// <summary>その月の需要（成長に使う前の値、千分率）。</summary>
        public int Residential { get; }
        public int Commercial { get; }
        public int Industrial { get; }
        public int Economy { get; }
        public int PoweredZones { get; }
        public int ZoneCount { get; }

        public int Demand(int kind) => kind switch
        {
            Zones.Residential => Residential,
            Zones.Commercial => Commercial,
            Zones.Industrial => Industrial,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>出来事の累計（Unity 層は前回の描画との差で音を鳴らす、039）。</summary>
    public sealed class CityCounters
    {
        public int Builds { get; internal set; }
        public int Bulldozes { get; internal set; }
        public int Growths { get; internal set; }
        public int Declines { get; internal set; }
        public int Months { get; internal set; }

        public CityCounters Clone() => (CityCounters)MemberwiseClone();
    }

    /// <summary>
    /// 1 試合。Tick ごとに時間が進み、<see cref="CityRules.TicksPerMonth"/> ごとの月の境目で
    /// 外の景気 → 需要 → 成長と衰退 → 税収と維持費 → 報告と履歴 → 勝敗 の順に更新する（固定 Tick の更新）。
    /// 建設は Tick に依らずいつでも受け付け（一時停止中も）、受け付けたら接続を作り直す。
    /// 乱数はシード・月・用途から派生した系列だけを使う（1 試合 = 1 シード、015）。
    /// </summary>
    public sealed class CityRun
    {
        public const int PurposeEconomy = 1;
        public const int PurposeGrowth = 2;
        private const int N = CityConfig.Width * CityConfig.Height;

        private readonly CityTile[] _tiles = new CityTile[N];
        private readonly int[] _tax = new int[N];
        private readonly int[] _demand = new int[Zones.Count];
        private readonly int[] _growthBudget = new int[Zones.Count];
        private readonly int[] _declineBudget = new int[Zones.Count];
        private readonly int[] _order = new int[N];
        private readonly List<MonthReport> _history = new();
        private readonly Connectivity _connectivity = new();

        private long _fundsStart;
        private int _populationStart;
        private long _construction;
        private int _populationIn;
        private int _populationOut;

        public CityRun(CityRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            for (var i = 0; i < N; i++) { _tiles[i] = CityTile.Empty; }
            _tiles[rules.Entrance] = new CityTile(Facility.Road, 0, -1);
            Funds = rules.StartFunds;
            _fundsStart = Funds;
            _connectivity.Compute(_tiles, rules);
            ComputeDemand(_demand);
            History = _history.AsReadOnly();
        }

        private CityRun(CityRun other)
        {
            Rules = other.Rules;
            Seed = other.Seed;
            Array.Copy(other._tiles, _tiles, N);
            Array.Copy(other._tax, _tax, N);
            Array.Copy(other._demand, _demand, Zones.Count);
            _history.AddRange(other._history);
            other._connectivity.CopyTo(_connectivity);
            Ticks = other.Ticks;
            TickInMonth = other.TickInMonth;
            Month = other.Month;
            Funds = other.Funds;
            Economy = other.Economy;
            NegativeMonths = other.NegativeMonths;
            Result = other.Result;
            WinMonth = other.WinMonth;
            Counters = other.Counters.Clone();
            LastBuilt = other.LastBuilt;
            _fundsStart = other._fundsStart;
            _populationStart = other._populationStart;
            _construction = other._construction;
            _populationIn = other._populationIn;
            _populationOut = other._populationOut;
            History = _history.AsReadOnly();
        }

        public CityRules Rules { get; }

        public int Seed { get; }

        /// <summary>はじめからの Tick 数。</summary>
        public long Ticks { get; private set; }

        /// <summary>今の月の中の Tick（0〜TicksPerMonth−1）。</summary>
        public int TickInMonth { get; private set; }

        /// <summary>終わった月の数（今は <c>Month + 1</c> か月目）。</summary>
        public int Month { get; private set; }

        public long Funds { get; private set; }

        /// <summary>外の景気（千分率、月ごとのランダムウォークで、0 へ少し戻る）。</summary>
        public int Economy { get; private set; }

        /// <summary>資金が負のまま続いた月数。</summary>
        public int NegativeMonths { get; private set; }

        public CityOutcome Result { get; private set; }

        /// <summary>勝った月（1 から数える。勝っていなければ 0）。</summary>
        public int WinMonth { get; private set; }

        public bool Finished => Result != CityOutcome.Playing;

        public CityCounters Counters { get; private set; } = new();

        /// <summary>接続（読むだけ。作り直しは建設・撤去のときに Core だけが行う）。</summary>
        public Connectivity Connectivity => _connectivity;

        /// <summary>最後に受け付けた建設の見積もり（実際に置いた・壊したマスと費用。操縦役とテストの照合）。</summary>
        public BuildPlan? LastBuilt { get; private set; }

        public IReadOnlyList<MonthReport> History { get; }

        /// <summary>今月の建設・撤去の費用の合計。</summary>
        public long Construction => _construction;

        /// <summary>今月の始めの資金と人口（月報の保存則の始点）。</summary>
        public long FundsAtMonthStart => _fundsStart;

        public int PopulationAtMonthStart => _populationStart;

        public int PopulationIn => _populationIn;

        public int PopulationOut => _populationOut;

        public CityTile Tile(int index) => _tiles[index];

        public CityTile Tile(int x, int y) => _tiles[CityRules.Index(x, y)];

        /// <summary>
        /// 今ある区画が最後の月の境目で納めた税（住人の税・埋まった仕事の税）。撤去した区画は 0 になるので、
        /// 全てのマスの和が月報の税収と一致するのは月の境目の直後（その月にまだ撤去していない間）だけ。
        /// </summary>
        public int TaxOf(int index) => _tax[index];

        /// <summary>今の需要（千分率、最後の月の境目で決めた値）。</summary>
        public int Demand(int kind) => _demand[kind];

        /// <summary>星（勝った月が早いほど多い。勝っていなければ 0）。</summary>
        public int Stars => Result != CityOutcome.Won ? 0 : WinMonth <= Rules.ThreeStarMonth ? 3 : WinMonth <= Rules.TwoStarMonth ? 2 : 1;

        public int Population
        {
            get
            {
                var p = 0;
                for (var i = 0; i < N; i++)
                {
                    if (_tiles[i].Facility == Facility.Residential) { p += Rules.Residents(_tiles[i].Level); }
                }

                return p;
            }
        }

        /// <summary>種類ごとの区画の住人（住宅）・仕事（商業・工業）。</summary>
        public int Amount(int kind)
        {
            var sum = 0;
            for (var i = 0; i < N; i++)
            {
                var t = _tiles[i];
                if (Zones.KindOf(t.Facility) != kind) { continue; }
                sum += kind == Zones.Residential ? Rules.Residents(t.Level) : Rules.Jobs(t.Level);
            }

            return sum;
        }

        public int Jobs => Amount(Zones.Commercial) + Amount(Zones.Industrial);

        /// <summary>月の維持費（入口の道路は数えない）。</summary>
        public int Upkeep
        {
            get
            {
                int roads = 0, lines = 0, plants = 0;
                for (var i = 0; i < N; i++)
                {
                    var t = _tiles[i];
                    if (t.HasRoad && i != Rules.Entrance) { roads++; }
                    if (t.HasLine) { lines++; }
                    if (t.Facility == Facility.Plant && t.PlantAnchor == i) { plants++; }
                }

                return (roads * Rules.RoadUpkeep) + (lines * Rules.LineUpkeep) + (plants * Rules.PlantUpkeep);
            }
        }

        public CityRun Clone() => new(this);

        /// <summary>テスト用：区画の段階を直接決める（成長と衰退の規則を場面から確かめる）。</summary>
        internal void SetLevel(int index, int level)
        {
            var t = _tiles[index];
            if (!t.IsZone || level < 0 || level >= CityConfig.Levels) { throw new ArgumentOutOfRangeException(nameof(level)); }
            _tiles[index] = new CityTile(t.Facility, level, -1);
        }

        // ---- 建設 ----

        /// <summary>建設の見積もり（状態を変えない）。</summary>
        public BuildPlan Plan(BuildTool tool, Vec2i from, Vec2i to)
        {
            if (tool < BuildTool.Road || tool > BuildTool.Bulldoze) { return new BuildPlan(tool, from, to, Reject.BadTool, Array.Empty<int>(), 0); }
            if (tool == BuildTool.Plant) { to = from; }
            if (!CityRules.Inside(from.X, from.Y) || !CityRules.Inside(to.X, to.Y)) { return new BuildPlan(tool, from, to, Reject.OutOfMap, Array.Empty<int>(), 0); }
            var tiles = new List<int>();
            switch (tool)
            {
                case BuildTool.Road:
                case BuildTool.Line:
                    foreach (var i in LinePath(from, to))
                    {
                        if (CanPlace(tool, i)) { tiles.Add(i); }
                    }

                    break;
                case BuildTool.Residential:
                case BuildTool.Commercial:
                case BuildTool.Industrial:
                    foreach (var i in RectTiles(from, to))
                    {
                        if (CanPlace(tool, i)) { tiles.Add(i); }
                    }

                    break;
                case BuildTool.Plant:
                    if (CityRules.Inside(from.X + 1, from.Y + 1))
                    {
                        var all = true;
                        foreach (var i in PlantTiles(CityRules.Index(from.X, from.Y))) { all &= CanPlace(tool, i); }
                        if (all) { tiles.AddRange(PlantTiles(CityRules.Index(from.X, from.Y))); }
                    }

                    break;
                case BuildTool.Bulldoze:
                    var marked = new HashSet<int>();
                    foreach (var i in RectTiles(from, to))
                    {
                        var t = _tiles[i];
                        if (t.Facility == Facility.None || i == Rules.Entrance) { continue; }
                        if (t.Facility == Facility.Plant)
                        {
                            foreach (var p in PlantTiles(t.PlantAnchor)) { marked.Add(p); }
                        }
                        else
                        {
                            marked.Add(i);
                        }
                    }

                    tiles.AddRange(marked);
                    tiles.Sort();
                    break;
                default:
                    break;
            }

            var unit = Rules.CostOf(tool);
            long cost = tool == BuildTool.Plant ? (tiles.Count > 0 ? unit : 0) : (long)unit * tiles.Count;
            return new BuildPlan(tool, from, to, Reject.None, tiles.ToArray(), cost);
        }

        /// <summary>今の地図で建てられるかを確かめる（状態を変えない）。見積もりは毎回作り直すので、古い見積もりを受け付けることはない。</summary>
        public Outcome CanBuild(BuildTool tool, Vec2i from, Vec2i to) => Check(Plan(tool, from, to));

        /// <summary>建設の受付（いま作った見積もりだけを渡す）。</summary>
        private Outcome Check(BuildPlan plan)
        {
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            if (Finished) { return Outcome.Fail(Reject.Finished); }
            if (plan.Reason != Reject.None) { return Outcome.Fail(plan.Reason); }
            if (plan.IsEmpty) { return Outcome.Fail(Reject.NothingToBuild); }
            return plan.Cost > Funds ? Outcome.Fail(Reject.NoFunds) : Outcome.Ok;
        }

        /// <summary>1 回のドラッグの建設（原子的：全体を受け付けるか、全体を拒否して何も変えない）。</summary>
        public Outcome Build(BuildTool tool, Vec2i from, Vec2i to)
        {
            var plan = Plan(tool, from, to);
            var check = Check(plan);
            if (!check.Accepted) { return check; }
            LastBuilt = plan;
            if (tool == BuildTool.Bulldoze)
            {
                foreach (var i in plan.Tiles)
                {
                    var t = _tiles[i];
                    if (t.Facility == Facility.Residential) { _populationOut += Rules.Residents(t.Level); }
                    _tiles[i] = CityTile.Empty;
                    _tax[i] = 0;
                }

                Counters.Bulldozes++;
            }
            else
            {
                var anchor = plan.Tiles[0];
                foreach (var i in plan.Tiles) { _tiles[i] = Placed(tool, _tiles[i], anchor); }
                Counters.Builds++;
            }

            Funds -= plan.Cost;
            _construction += plan.Cost;
            _connectivity.Compute(_tiles, Rules);
            return Outcome.Ok;
        }

        private bool CanPlace(BuildTool tool, int i)
        {
            if (Rules.GroundAt(i) != Ground.Land) { return false; }
            var s = _tiles[i].Facility;
            return tool switch
            {
                BuildTool.Road => s is Facility.None or Facility.Line,
                BuildTool.Line => s is Facility.None or Facility.Road,
                _ => s == Facility.None,
            };
        }

        private static CityTile Placed(BuildTool tool, CityTile before, int anchor) => tool switch
        {
            BuildTool.Road => new CityTile(before.Facility == Facility.Line ? Facility.RoadLine : Facility.Road, 0, -1),
            BuildTool.Line => new CityTile(before.Facility == Facility.Road ? Facility.RoadLine : Facility.Line, 0, -1),
            BuildTool.Plant => new CityTile(Facility.Plant, 0, anchor),
            _ => new CityTile(Zones.FacilityOf(tool), 0, -1),
        };

        /// <summary>L 字の線（横 → 縦）。始点の行を横に進み、終点の列を縦に進む。2 点ともマップの中であること。</summary>
        public static IEnumerable<int> LinePath(Vec2i from, Vec2i to)
        {
            RequireInside(from);
            RequireInside(to);
            return LinePathInside(from, to);
        }

        private static void RequireInside(Vec2i p)
        {
            if (!CityRules.Inside(p.X, p.Y)) { throw new ArgumentOutOfRangeException(nameof(p), $"マップの外 {p}"); }
        }

        private static IEnumerable<int> LinePathInside(Vec2i from, Vec2i to)
        {
            var dx = Math.Sign(to.X - from.X);
            for (var x = from.X; ; x += dx)
            {
                yield return CityRules.Index(x, from.Y);
                if (x == to.X) { break; }
            }

            var dy = Math.Sign(to.Y - from.Y);
            for (var y = from.Y + dy; dy != 0; y += dy)
            {
                yield return CityRules.Index(to.X, y);
                if (y == to.Y) { break; }
            }
        }

        /// <summary>2 点を角とする四角のマス（2 点ともマップの中であること）。</summary>
        public static IEnumerable<int> RectTiles(Vec2i a, Vec2i b)
        {
            RequireInside(a);
            RequireInside(b);
            return RectTilesInside(a, b);
        }

        private static IEnumerable<int> RectTilesInside(Vec2i a, Vec2i b)
        {
            int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++) { yield return CityRules.Index(x, y); }
            }
        }

        /// <summary>左下 <paramref name="anchor"/> の 2 × 2。</summary>
        public static int[] PlantTiles(int anchor) => new[] { anchor, anchor + 1, anchor + CityConfig.Width, anchor + CityConfig.Width + 1 };

        // ---- 時間 ----

        /// <summary>1 Tick 進める。月の境目なら月の更新をする。試合が終わったら拒否。</summary>
        public Outcome Tick()
        {
            if (Finished) { return Outcome.Fail(Reject.Finished); }
            Ticks++;
            TickInMonth++;
            if (TickInMonth >= Rules.TicksPerMonth)
            {
                TickInMonth = 0;
                EndMonth();
            }

            return Outcome.Ok;
        }

        /// <summary>月の境目の更新（純粋な手順：同じ状態とシードなら同じ結果）。</summary>
        private void EndMonth()
        {
            var economy = RandomSeries.Derive(Seed, Month, PurposeEconomy);
            var revert = Economy * Rules.EconomyRevert / 100;
            Economy = Math.Max(-Rules.EconomyMax, Math.Min(Rules.EconomyMax, Economy - revert + economy.Range(-Rules.EconomyStep, Rules.EconomyStep)));
            ComputeDemand(_demand);
            Grow(_demand, RandomSeries.Derive(Seed, Month, PurposeGrowth));

            var population = Population;
            var remaining = population;
            var tax = 0;
            for (var i = 0; i < N; i++)
            {
                var t = _tiles[i];
                switch (t.Facility)
                {
                    case Facility.Residential:
                        _tax[i] = Rules.Residents(t.Level) * Rules.ResidentTax;
                        break;
                    case Facility.Commercial:
                    case Facility.Industrial:
                        // 埋まった仕事は区画の番号順に配る
                        var filled = Math.Min(Rules.Jobs(t.Level), remaining);
                        remaining -= filled;
                        _tax[i] = filled * Rules.JobTax;
                        break;
                    default:
                        _tax[i] = 0;
                        break;
                }

                tax += _tax[i];
            }

            var upkeep = Upkeep;
            Funds += tax - upkeep;
            Month++;
            _history.Add(new MonthReport(
                Month, _fundsStart, tax, upkeep, _construction, Funds,
                _populationStart, _populationIn, _populationOut, population,
                _demand[Zones.Residential], _demand[Zones.Commercial], _demand[Zones.Industrial], Economy,
                _connectivity.PoweredZones, _connectivity.Zones));
            Counters.Months++;

            NegativeMonths = Funds < 0 ? NegativeMonths + 1 : 0;
            if (population >= Rules.GoalPopulation)
            {
                Result = CityOutcome.Won;
                WinMonth = Month;
            }
            else if (NegativeMonths >= Rules.BankruptMonths)
            {
                Result = CityOutcome.Bankrupt;
            }
            else if (Month >= Rules.Months)
            {
                Result = CityOutcome.TimeUp;
            }

            _fundsStart = Funds;
            _populationStart = population;
            _construction = 0;
            _populationIn = 0;
            _populationOut = 0;
        }

        /// <summary>
        /// 区画を月の乱数で並べた順に見て育てる・衰えさせる。月初の需要から、成長の予算（需要が正の分）と衰退の予算（需要が負の分）を別に作る。
        /// <list type="bullet">
        /// <item>育つ条件（通電 ＆ 道路接続 ＆ 通勤）を欠く区画は、需要に関係なく <see cref="CityRules.DecayPercent"/> で 1 段階衰える（需要の予算は使わない）。
        /// 停電の区画は決して育たない。</item>
        /// <item>条件を満たす区画は、成長の予算が残っていれば <see cref="CityRules.GrowthPercent"/> で 1 段階育ち、予算を <see cref="CityRules.DemandPerGrowth"/> 使う。
        /// 衰退の予算が残っていれば <see cref="CityRules.DeclinePercent"/> で 1 段階衰え、予算を同じだけ使う。</item>
        /// </list>
        /// 2 つの予算は互いに増やし合わない（育った分で衰退が起きず、衰えた分で成長が起きない）。予算が 1 以上残っていれば 1 回は使えるので、
        /// 月に育つ回数は ⌈正の需要 ÷ DemandPerGrowth⌉、衰える回数は ⌈負の需要の大きさ ÷ DemandPerGrowth⌉ まで。
        /// </summary>
        internal void Grow(int[] demand, RandomSeries rng)
        {
            for (var k = 0; k < Zones.Count; k++)
            {
                _growthBudget[k] = Math.Max(0, demand[k]);
                _declineBudget[k] = Math.Max(0, -demand[k]);
            }

            var count = 0;
            for (var i = 0; i < N; i++)
            {
                if (_tiles[i].IsZone) { _order[count++] = i; }
            }

            for (var k = count - 1; k > 0; k--)
            {
                var j = rng.Next(k + 1);
                (_order[k], _order[j]) = (_order[j], _order[k]);
            }

            for (var k = 0; k < count; k++)
            {
                var i = _order[k];
                var t = _tiles[i];
                var kind = Zones.KindOf(t.Facility);
                var level = t.Level;
                var next = level;
                if (!_connectivity.CanGrow(i))
                {
                    if (level > 0 && rng.Chance(Rules.DecayPercent)) { next = level - 1; }
                }
                else if (_growthBudget[kind] > 0)
                {
                    if (level < CityConfig.Levels - 1 && rng.Chance(Rules.GrowthPercent))
                    {
                        next = level + 1;
                        _growthBudget[kind] -= Rules.DemandPerGrowth;
                    }
                }
                else if (_declineBudget[kind] > 0 && level > 0 && rng.Chance(Rules.DeclinePercent))
                {
                    next = level - 1;
                    _declineBudget[kind] -= Rules.DemandPerGrowth;
                }

                if (next == level) { continue; }
                _tiles[i] = new CityTile(t.Facility, next, -1);
                if (next > level) { Counters.Growths++; }
                else { Counters.Declines++; }
                if (t.Facility != Facility.Residential) { continue; }
                var delta = Rules.Residents(next) - Rules.Residents(level);
                if (delta > 0) { _populationIn += delta; }
                else { _populationOut -= delta; }
            }
        }

        /// <summary>
        /// 需要（千分率）。住宅：働き口が呼ぶ住人との差 ＋ 外の景気の一部。商業：住人が求める店の仕事との差。工業：外と住人が求める工場の仕事との差 ＋ 外の景気。
        /// 外の景気は区画がなくても動くので、何もしなくても需要は変動する。
        /// </summary>
        private void ComputeDemand(int[] demand)
        {
            long p = Population;
            long jc = Amount(Zones.Commercial);
            long ji = Amount(Zones.Industrial);
            var targetP = Rules.BaseResidents + ((jc + ji) * Rules.ResidentsPerJob / 1000);
            var targetC = p * Rules.CommercePerResident / 1000;
            var targetI = Rules.BaseIndustry + (p * Rules.IndustryPerResident / 1000);
            demand[Zones.Residential] = Clamp(Ratio(targetP - p, targetP) + ((long)Economy * Rules.EconomyToResidential / 1000));
            demand[Zones.Commercial] = Clamp(Ratio(targetC - jc, targetC));
            demand[Zones.Industrial] = Clamp(Ratio(targetI - ji, targetI) + Economy);
        }

        private long Ratio(long gap, long target) => gap * CityConfig.MaxDemand / Math.Max(target, Rules.DemandScale);

        private static int Clamp(long v) => (int)Math.Max(-CityConfig.MaxDemand, Math.Min(CityConfig.MaxDemand, v));

        // ---- 再現性 ----

        /// <summary>
        /// 以後の動きを決める状態を全て混ぜたハッシュ（022）。規則の指紋も混ぜる（040）。接続（<see cref="Connectivity"/>）は地図と規則から一意に決まる派生の状態で、
        /// 外から書き換えられないので混ぜない。月報の一部と出来事の累計（<see cref="Counters"/>）は以後の動きを決めない観測の記録なので混ぜない。
        /// </summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Ticks);
            h.Mix(TickInMonth);
            h.Mix(Month);
            h.Mix(Funds);
            h.Mix(Economy);
            foreach (var d in _demand) { h.Mix(d); }
            h.Mix(NegativeMonths);
            h.Mix((int)Result);
            h.Mix(WinMonth);
            h.Mix(_fundsStart);
            h.Mix(_populationStart);
            h.Mix(_construction);
            h.Mix(_populationIn);
            h.Mix(_populationOut);
            for (var i = 0; i < N; i++)
            {
                var t = _tiles[i];
                h.Mix((int)t.Facility);
                h.Mix(t.Level);
                h.Mix(t.PlantAnchor);
                h.Mix(_tax[i]);
            }

            h.Mix(_history.Count);
            foreach (var r in _history)
            {
                h.Mix(r.FundsEnd);
                h.Mix(r.PopulationEnd);
                h.Mix(r.Tax);
            }

            return h.Value;
        }
    }
}
