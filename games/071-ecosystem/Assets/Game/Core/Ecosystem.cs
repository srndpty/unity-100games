using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    public enum Outcome
    {
        Running = 0,

        /// <summary>3 種が全て生き残ったまま期限を越えた。</summary>
        Won = 1,

        /// <summary>どれか 1 種が絶滅した。</summary>
        Lost = 2,
    }

    /// <summary>当てる時点で拒否された介入（予定に積んだ後に状況が変わった）。</summary>
    public readonly struct LateRefusal
    {
        public LateRefusal(Intervention intervention, Refusal reason)
        {
            Intervention = intervention;
            Reason = reason;
        }

        public Intervention Intervention { get; }

        public Refusal Reason { get; }
    }

    /// <summary>
    /// 生態系の 1 試合。固定 Tick で 6 段（介入 → 草の再生 → 草食 → 肉食 → 後始末 → 統計）を順に進める（<see cref="Step"/>）。
    /// 乱数は <see cref="Rng.For"/> で「シード × Tick × 番号 × 用途」から毎回作り、状態として持たない。
    /// </summary>
    public sealed partial class Ecosystem
    {
        /// <summary>個体の番号の上限。これを超える番号は作らない（生まれない・放てない）。</summary>
        public const long MaxId = int.MaxValue;

        private readonly EcoConfig _config;
        private readonly int[] _grass;
        private readonly int[] _burn;
        private readonly List<Creature> _creatures;
        private readonly List<Creature> _newborns = new();
        private readonly Creature?[] _herbAt;
        private readonly Creature?[] _carnAt;
        private readonly int[] _usesLeft;
        private readonly List<Intervention> _pending;
        private readonly List<LateRefusal> _lateRefusals = new();

        // 予定の番号（1 から、試合ごと）と、当てた結果（null はまだ当てていない、None は当たった、それ以外は当てる時点の拒否）
        private readonly List<int> _pendingTickets = new();
        private readonly List<Refusal?> _resolutions = new();
        private readonly long[] _extinctAt;
        private readonly uint _fingerprint;

        private Ecosystem(EcoConfig config, EcoMap map, EcoSetup setup, uint fingerprint)
        {
            _config = config;
            Map = map;
            Setup = setup;
            _fingerprint = fingerprint;
            _grass = new int[map.CellCount];
            _burn = new int[map.CellCount];
            _creatures = new List<Creature>();
            _herbAt = new Creature?[map.CellCount];
            _carnAt = new Creature?[map.CellCount];
            _usesLeft = (int[])config.InterventionUses.Clone();
            _pending = new List<Intervention>();
            _extinctAt = new long[] { -1, -1, -1 };
            Log = new PopulationLog();
            Tally = new Tally();
            Creatures = new ReadOnlyCollection<Creature>(_creatures);
            Pending = new ReadOnlyCollection<Intervention>(_pending);
            LateRefusals = new ReadOnlyCollection<LateRefusal>(_lateRefusals);
        }

        public EcoMap Map { get; }

        public EcoSetup Setup { get; }

        /// <summary>終えた Tick の数（開始時は 0）。</summary>
        public long Tick { get; private set; }

        /// <summary>期限の Tick（<c>Days × DayTicks</c>）。</summary>
        public long EndTick => (long)_config.Days * _config.DayTicks;

        /// <summary>今の日（1 から）。期限の Tick では最後の日。</summary>
        public int Day => (int)Math.Min(_config.Days, (Tick / _config.DayTicks) + 1);

        public Outcome Outcome { get; private set; }

        public bool IsFinished => Outcome != Outcome.Running;

        /// <summary>試合が終わった Tick（終わっていなければ -1）。</summary>
        public long FinishedAt { get; private set; } = -1;

        /// <summary>生きている個体（番号の順）。</summary>
        public IReadOnlyList<Creature> Creatures { get; }

        public int HerbivoreCount { get; private set; }

        public int CarnivoreCount { get; private set; }

        public long GrassTotal { get; private set; }

        /// <summary>草が 1 以上あるマスの数。0 になったら植物は絶滅。</summary>
        public int GrassCells { get; private set; }

        public PopulationLog Log { get; }

        public Tally Tally { get; }

        /// <summary>次の Tick の始めに当てる介入（積んだ順）。</summary>
        public IReadOnlyList<Intervention> Pending { get; }

        /// <summary>直前の Tick で、当てる時点で拒否された介入。</summary>
        public IReadOnlyList<LateRefusal> LateRefusals { get; }

        /// <summary>次に使う個体の番号（テストで上限の境界を作るため internal に set できる、070）。</summary>
        internal long NextId { get; set; } = 1;

        public int MaxAreaSide => _config.MaxAreaSide;

        public int GrassMax => _config.GrassMax;

        /// <summary>規則の設定の深い複製（中の設定は書き換えられない、043）。</summary>
        public EcoConfig Config => _config.Copy();

        public static Ecosystem Create(EcoConfig config, EcoSetup setup)
        {
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が正しくありません：" + string.Join("、", errors)); }
            var setupError = setup.Validate(config);
            if (setupError != null) { throw new ArgumentException(setupError); }

            var copy = config.Copy();
            var eco = new Ecosystem(copy, EcoMap.Parse(copy.MapRows), setup, Fingerprint(copy, setup));
            eco.Populate();
            return eco;
        }

        public int GrassAt(int index) => _grass[index];

        public int GrassAt(Vec2i p) => _grass[Map.IndexOf(p)];

        /// <summary>焼けて再生しない残りの Tick。</summary>
        public int BurnLeft(int index) => _burn[index];

        public Creature? HerbivoreAt(Vec2i p) => Map.Contains(p) ? _herbAt[Map.IndexOf(p)] : null;

        public Creature? CarnivoreAt(Vec2i p) => Map.Contains(p) ? _carnAt[Map.IndexOf(p)] : null;

        public int CountOf(Animal animal) => animal == Animal.Herbivore ? HerbivoreCount : CarnivoreCount;

        /// <summary>種が絶滅した Tick（していなければ -1）。<see cref="EcoSetup.Sandbox"/> でも記録する。</summary>
        public long ExtinctAt(Species species) => _extinctAt[(int)species];

        /// <summary>当て終えた分を引いた残りの回数（予定の分は引かない）。</summary>
        public int UsesLeft(InterventionKind kind) => _usesLeft[(int)kind];

        /// <summary>予定の分も引いた、これから積める回数。</summary>
        public int UsesAvailable(InterventionKind kind)
        {
            var n = _usesLeft[(int)kind];
            foreach (var p in _pending)
            {
                if (p.Kind == kind) { n--; }
            }

            return n;
        }

        /// <summary>介入を積めるか。予定の介入も数に入れる（同じマスへ 2 回放つ・回数を超えて積むを拒否）。</summary>
        public Refusal Check(Intervention intervention) => CheckCore(intervention, true);

        /// <summary>
        /// 介入を次の Tick の始めに当てる予定に積む。拒否は状態・乱数・ハッシュを変えない（045）。一時停止中も積める。
        /// 積めたら予定の番号は <see cref="Queued"/>（積んだ数）で、当てた結果は <see cref="Resolution"/> で読む。
        /// </summary>
        public Refusal Enqueue(Intervention intervention)
        {
            var r = CheckCore(intervention, true);
            if (r != Refusal.None) { return r; }
            _pending.Add(intervention);
            _resolutions.Add(null);
            _pendingTickets.Add(_resolutions.Count);
            return r;
        }

        /// <summary>この試合で予定に積めた介入の数（最後に積んだ介入の予定の番号）。</summary>
        public int Queued => _resolutions.Count;

        /// <summary>
        /// 予定の番号 <paramref name="ticket"/>（1 から）の介入を当てた結果：まだ当てていなければ null、当たったら <see cref="Refusal.None"/>、
        /// 当てる時点で拒否されたらその理由。積めた予定と、実際に効いたかを分けて照合する。
        /// </summary>
        public Refusal? Resolution(int ticket)
        {
            if (ticket < 1 || ticket > _resolutions.Count) { throw new ArgumentOutOfRangeException(nameof(ticket)); }
            return _resolutions[ticket - 1];
        }

        /// <summary>まだ当てていない予定を全て取り消す（その番号の結果は null のまま残る）。</summary>
        public void ClearPending()
        {
            _pending.Clear();
            _pendingTickets.Clear();
        }

        public Ecosystem Clone()
        {
            var c = new Ecosystem(_config, Map, Setup, _fingerprint)
            {
                Tick = Tick,
                Outcome = Outcome,
                FinishedAt = FinishedAt,
                HerbivoreCount = HerbivoreCount,
                CarnivoreCount = CarnivoreCount,
                GrassTotal = GrassTotal,
                GrassCells = GrassCells,
                NextId = NextId,
            };
            Array.Copy(_grass, c._grass, _grass.Length);
            Array.Copy(_burn, c._burn, _burn.Length);
            Array.Copy(_usesLeft, c._usesLeft, _usesLeft.Length);
            Array.Copy(_extinctAt, c._extinctAt, _extinctAt.Length);
            foreach (var cr in _creatures)
            {
                var copy = cr.Clone();
                c._creatures.Add(copy);
                c.Occupy(copy);
            }

            c._pending.AddRange(_pending);
            c._pendingTickets.AddRange(_pendingTickets);
            c._resolutions.AddRange(_resolutions);
            c._lateRefusals.AddRange(_lateRefusals);
            c.Log.CopyFrom(Log);
            c.Tally.CopyFrom(Tally);
            return c;
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（022）。規則と開始前の設定の指紋も混ぜる（040）。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(_fingerprint);
            h.Mix(Tick);
            h.Mix((int)Outcome);
            h.Mix(FinishedAt);
            h.Mix(NextId);
            foreach (var g in _grass) { h.Mix(g); }
            foreach (var b in _burn) { h.Mix(b); }
            h.Mix(_creatures.Count);
            foreach (var c in _creatures)
            {
                h.Mix(c.Id);
                h.Mix((int)c.Animal);
                h.Mix(c.Position.X);
                h.Mix(c.Position.Y);
                h.Mix(c.Energy);
                h.Mix(c.Age);
                h.Mix(c.Lifespan);
                h.Mix(c.Cooldown);
            }

            foreach (var u in _usesLeft) { h.Mix(u); }
            h.Mix(_pending.Count);
            foreach (var p in _pending)
            {
                h.Mix((int)p.Kind);
                h.Mix((int)p.Target);
                h.Mix(p.Area.MinX);
                h.Mix(p.Area.MinY);
                h.Mix(p.Area.MaxX);
                h.Mix(p.Area.MaxY);
            }

            foreach (var e in _extinctAt) { h.Mix(e); }
            return h.Value;
        }

        /// <summary>統計の系列だけのハッシュ（「同シードで統計系列再現」の照合）。</summary>
        public uint SeriesHash()
        {
            var h = TileMotion.StateHash.Start();
            foreach (var s in Log.Samples)
            {
                h.Mix(s.Tick);
                h.Mix(s.Herbivores);
                h.Mix(s.Carnivores);
                h.Mix(s.GrassTotal);
                h.Mix(s.GrassCells);
            }

            return h.Value;
        }

        /// <summary>テスト用：指定のマスに個体を置く（番号は通常どおり進める）。同じ種のいるマスには置けない。</summary>
        internal Creature Put(Animal animal, Vec2i at, int energy, int age, int lifespan = 100_000)
        {
            if (!Map.IsMeadow(at) || (animal == Animal.Herbivore ? _herbAt : _carnAt)[Map.IndexOf(at)] != null) { throw new ArgumentException($"{at} には置けません"); }
            var c = new Creature((int)NextId++, animal, at, energy, age, lifespan);
            _creatures.Add(c);
            Occupy(c);
            RecountGrass();
            return c;
        }

        /// <summary>テスト用：マスの草の量を変える。</summary>
        internal void SetGrass(Vec2i at, int amount)
        {
            _grass[Map.IndexOf(at)] = amount;
            RecountGrass();
        }

        private static uint Fingerprint(EcoConfig c, EcoSetup setup)
        {
            var h = TileMotion.StateHash.Start();
            foreach (var row in c.MapRows)
            {
                foreach (var ch in row) { h.Mix(ch); }
                h.Mix(-1);
            }

            long[] values =
            {
                c.DayTicks, c.Days, c.GrassMax, c.WaterBonus, c.SproutPermille, c.SproutAmount, c.InitialGrassMin, c.InitialGrassMax,
                c.HerbivoreBite, c.HerbivoreStayGrass, c.FleePermille, c.HuntPermille, c.PreyEnergy, c.SenseRadius, c.MaxAreaSide, c.PlantAmount, c.BurnTicks,
            };
            foreach (var v in values) { h.Mix(v); }
            foreach (var v in c.RegrowRates) { h.Mix(v); }
            foreach (var v in c.InterventionUses) { h.Mix(v); }
            foreach (var r in new[] { c.Herbivore, c.Carnivore })
            {
                long[] rv = { r.EnergyMax, r.Metabolism, r.BreedEnergy, r.BreedPermille, r.BreedCooldown, r.MatureTicks, r.Lifespan, r.LifespanJitter, r.InitialEnergyMin, r.InitialEnergyMax };
                foreach (var v in rv) { h.Mix(v); }
            }

            h.Mix(setup.Herbivores);
            h.Mix(setup.Carnivores);
            h.Mix(setup.RegrowLevel);
            h.Mix(setup.Seed);
            h.Mix(setup.Sandbox);
            return h.Value;
        }

        /// <summary>開始時の草と個体。配置は 1 系列、個体の値は番号ごとの系列から決める。</summary>
        private void Populate()
        {
            var seed = Setup.Seed;
            for (var i = 0; i < Map.CellCount; i++)
            {
                if (Map.GroundAt(i) != Ground.Meadow) { continue; }
                _grass[i] = Rng.For(seed, 0, i, Purpose.InitialGrass).Range(_config.InitialGrassMin, _config.InitialGrassMax);
            }

            var meadows = new List<int>();
            for (var i = 0; i < Map.CellCount; i++)
            {
                if (Map.GroundAt(i) == Ground.Meadow) { meadows.Add(i); }
            }

            var placement = Rng.For(seed, 0, 0, Purpose.Placement);
            PlaceInitial(Animal.Herbivore, Setup.Herbivores, meadows, placement);
            PlaceInitial(Animal.Carnivore, Setup.Carnivores, meadows, placement);
            RecountGrass();
            Log.Add(SampleNow());
            RecordExtinctions();
        }

        private void PlaceInitial(Animal animal, int count, List<int> meadows, RandomSeries placement)
        {
            var cells = new List<int>(meadows);
            for (var n = 0; n < count; n++)
            {
                // 残りから 1 つ選んで末尾と入れ替える（部分的なフィッシャー＝イェーツ）。同じ種は同じマスに置かない。
                var k = n + placement.Next(cells.Count - n);
                (cells[n], cells[k]) = (cells[k], cells[n]);
                var rules = _config.RulesOf(animal);
                var id = (int)NextId++;
                var rng = Rng.For(Setup.Seed, 0, id, Purpose.Birth);
                var lifespan = rng.Range(rules.Lifespan - rules.LifespanJitter, rules.Lifespan + rules.LifespanJitter);
                var energy = rng.Range(rules.InitialEnergyMin, rules.InitialEnergyMax);
                var age = rng.Range(0, Math.Min(rules.MatureTicks, lifespan - 1));
                var c = new Creature(id, animal, Map.PointOf(cells[n]), energy, age, lifespan);
                _creatures.Add(c);
                Occupy(c);
            }
        }

        private Refusal CheckCore(Intervention iv, bool withPending)
        {
            if (IsFinished) { return Refusal.Finished; }
            if (!Interventions.IsValid(iv.Kind)) { return Refusal.Unknown; }
            var a = iv.Area;
            if (a.MinX > a.MaxX || a.MinY > a.MaxY) { return Refusal.OutOfMap; }
            if (!Map.Contains(new Vec2i(a.MinX, a.MinY)) || !Map.Contains(new Vec2i(a.MaxX, a.MaxY))) { return Refusal.OutOfMap; }
            if (iv.IsRelease ? (a.Columns != 1 || a.Rows != 1) : (a.Columns > _config.MaxAreaSide || a.Rows > _config.MaxAreaSide)) { return Refusal.TooLarge; }
            if ((withPending ? UsesAvailable(iv.Kind) : _usesLeft[(int)iv.Kind]) <= 0) { return Refusal.NoUsesLeft; }

            switch (iv.Kind)
            {
                case InterventionKind.ReleaseHerbivore:
                case InterventionKind.ReleaseCarnivore:
                    {
                        var p = new Vec2i(a.MinX, a.MinY);
                        if (!Map.IsMeadow(p)) { return Refusal.Blocked; }
                        var at = iv.Target == Animal.Herbivore ? _herbAt : _carnAt;
                        if (at[Map.IndexOf(p)] != null) { return Refusal.Occupied; }
                        var releases = 0;
                        if (withPending)
                        {
                            foreach (var q in _pending)
                            {
                                if (!q.IsRelease) { continue; }
                                releases++;
                                if (q.Kind == iv.Kind && q.Area.Equals(a)) { return Refusal.Occupied; }
                            }
                        }

                        if (NextId + releases > MaxId) { return Refusal.NoMoreIds; }
                        return Refusal.None;
                    }

                case InterventionKind.Cull:
                    foreach (var c in _creatures)
                    {
                        if (!c.Gone && c.Animal == iv.Target && a.Contains(c.Position)) { return Refusal.None; }
                    }

                    return Refusal.Nothing;

                case InterventionKind.Plant:
                    return AnyMeadow(a, i => _grass[i] < _config.PlantAmount || _burn[i] > 0) ? Refusal.None : Refusal.Nothing;

                default:
                    return AnyMeadow(a, i => _grass[i] > 0) ? Refusal.None : Refusal.Nothing;
            }
        }

        private bool AnyMeadow(Area a, Func<int, bool> pred)
        {
            for (var y = a.MinY; y <= a.MaxY; y++)
            {
                for (var x = a.MinX; x <= a.MaxX; x++)
                {
                    var i = Map.IndexOf(new Vec2i(x, y));
                    if (Map.GroundAt(i) == Ground.Meadow && pred(i)) { return true; }
                }
            }

            return false;
        }

        private void Occupy(Creature c)
        {
            var at = c.Animal == Animal.Herbivore ? _herbAt : _carnAt;
            at[Map.IndexOf(c.Position)] = c;
        }

        private void Vacate(Creature c)
        {
            var at = c.Animal == Animal.Herbivore ? _herbAt : _carnAt;
            var i = Map.IndexOf(c.Position);
            if (at[i] == c) { at[i] = null; }
        }

        private void RecountGrass()
        {
            long total = 0;
            var cells = 0;
            foreach (var g in _grass)
            {
                total += g;
                if (g > 0) { cells++; }
            }

            GrassTotal = total;
            GrassCells = cells;
            var herb = 0;
            var carn = 0;
            foreach (var c in _creatures)
            {
                if (c.Gone) { continue; }
                if (c.Animal == Animal.Herbivore) { herb++; } else { carn++; }
            }

            HerbivoreCount = herb;
            CarnivoreCount = carn;
        }

        private Sample SampleNow() => new(Tick, HerbivoreCount, CarnivoreCount, GrassTotal, GrassCells);

        private void RecordExtinctions()
        {
            if (GrassCells == 0 && _extinctAt[(int)Species.Grass] < 0) { _extinctAt[(int)Species.Grass] = Tick; }
            if (HerbivoreCount == 0 && _extinctAt[(int)Species.Herbivore] < 0) { _extinctAt[(int)Species.Herbivore] = Tick; }
            if (CarnivoreCount == 0 && _extinctAt[(int)Species.Carnivore] < 0) { _extinctAt[(int)Species.Carnivore] = Tick; }
        }
    }
}
