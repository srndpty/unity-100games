using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>命令を受け付けない理由。</summary>
    public enum Rejection
    {
        None = 0,
        GameOver,
        NotYourTurn,
        NoSuchUnit,
        NoSuchCity,
        NotYours,
        NoMovesLeft,
        Unreachable,
        InvalidTarget,
        NotVisible,
        OutOfRange,
        AlreadyAttacked,
        CannotAttack,
        NotSettler,
        BadCitySite,
        TooCloseToCity,
        TechNotKnown,
        PrerequisiteMissing,
        AlreadyKnown,
        AlreadyBuilt,
        InvalidValue,
    }

    public enum GameEventKind
    {
        TurnStarted,
        Stage,
        Moved,
        RuinFound,
        CityFounded,
        Attacked,
        UnitKilled,
        CityCaptured,
        TechDiscovered,
        Built,
        ProductionWaiting,
        CityGrew,
        CityShrank,
        Eliminated,
        GameOver,
        Rejected,

        /// <summary>移動が途中で止まった（霧の中の敵に気づいた・支配地域に入った・塞がれた）。Tile は止まったマス。</summary>
        MoveStopped,
    }

    /// <summary>出来事（表示・音・テスト用）。</summary>
    public readonly struct GameEvent
    {
        public GameEvent(GameEventKind kind, int civ, int unit = -1, int city = -1, int tile = -1, int amount = 0, Item item = Item.None, Tech tech = Tech.None, string? stage = null, Rejection rejection = Rejection.None, int other = 0)
        {
            Kind = kind;
            Civ = civ;
            Unit = unit;
            City = city;
            Tile = tile;
            Amount = amount;
            Item = item;
            Tech = tech;
            Stage = stage;
            Rejection = rejection;
            Other = other;
        }

        public GameEventKind Kind { get; }

        public int Civ { get; }

        public int Unit { get; }

        public int City { get; }

        public int Tile { get; }

        public int Amount { get; }

        public Item Item { get; }

        public Tech Tech { get; }

        public string? Stage { get; }

        public Rejection Rejection { get; }

        /// <summary>補足の値（攻撃なら攻めた側が受けたダメージ）。</summary>
        public int Other { get; }

        public override string ToString() => $"{Kind}(文明 {Civ}, 部隊 {Unit}, 都市 {City}, マス {Tile}, {Amount}, {Item}, {Tech}, {Stage}, {Rejection})";
    }

    /// <summary>乱数の用途（試合シード × 番号 × 用途の系列）。</summary>
    public static class RandomPurpose
    {
        public const int Map = 1;
        public const int Ai = 2;
    }

    /// <summary>
    /// 対戦の状態と命令。1 ターン ＝ 文明 0 の手番 → 文明 0 の精算 → 文明 1 の手番 → 文明 1 の精算。
    /// 命令は受付で理由付きで拒否し、拒否は状態を変えない。精算は <see cref="TurnPipeline"/> の段の順に行う。
    /// 経済（<see cref="Economy"/>）・研究（<see cref="Science"/>）・戦闘（<see cref="Combat"/>）は互いを呼ばず、ここと精算だけが組み合わせる。
    /// </summary>
    public sealed class Match
    {
        public const int CivCount = 2;

        private static readonly string[][] _cityNames =
        {
            new[] { "あおば", "みずき", "かえで", "ひなた", "すずな", "もえぎ", "さくら", "ことね" },
            new[] { "くろがね", "いぶき", "あかね", "とばり", "しぐれ", "ほむら", "つばき", "かすみ" },
        };

        private readonly Terrain[] _terrain;
        private readonly bool[] _ruins;
        private readonly Civ[] _civs;
        private readonly List<Unit> _units = new();
        private readonly List<City> _cities = new();
        private readonly List<GameEvent> _events = new();
        private readonly int[] _citiesFounded = new int[CivCount];
        private int _nextUnitId;
        private int _nextCityId;

        private Match(GameRules rules, int seed, Terrain[] terrain, bool[] ruins, TurnPipeline pipeline)
        {
            var missing = TurnPipeline.MissingStages(pipeline.Stages);
            if (missing.Count > 0) { throw new ArgumentException("精算の段が足りません：" + string.Join("・", missing), nameof(pipeline)); }
            Rules = rules;
            Seed = seed;
            Pipeline = pipeline;
            _terrain = terrain;
            _ruins = ruins;
            _civs = new Civ[CivCount];
            for (var i = 0; i < CivCount; i++) { _civs[i] = new Civ(i, rules.Board.Count); }
            Civs = Array.AsReadOnly(_civs);
            Units = _units.AsReadOnly();
            Cities = _cities.AsReadOnly();
            Events = _events.AsReadOnly();
            Turn = 1;
            Winner = -1;
        }

        private Match(Match s)
        {
            Rules = s.Rules;
            Seed = s.Seed;
            Pipeline = s.Pipeline;
            _terrain = s._terrain;
            _ruins = (bool[])s._ruins.Clone();
            _civs = new Civ[CivCount];
            for (var i = 0; i < CivCount; i++) { _civs[i] = s._civs[i].Clone(); }
            foreach (var u in s._units) { _units.Add(u.Clone()); }
            foreach (var c in s._cities) { _cities.Add(c.Clone()); }
            Array.Copy(s._citiesFounded, _citiesFounded, CivCount);
            _nextUnitId = s._nextUnitId;
            _nextCityId = s._nextCityId;
            Civs = Array.AsReadOnly(_civs);
            Units = _units.AsReadOnly();
            Cities = _cities.AsReadOnly();
            Events = _events.AsReadOnly();
            Turn = s.Turn;
            Active = s.Active;
            IsOver = s.IsOver;
            Winner = s.Winner;
        }

        public GameRules Rules { get; }

        public Board Board => Rules.Board;

        public int Seed { get; }

        public TurnPipeline Pipeline { get; }

        public ReadOnlyCollection<Civ> Civs { get; }

        public ReadOnlyCollection<Unit> Units { get; }

        public ReadOnlyCollection<City> Cities { get; }

        /// <summary>直前の命令（手番の終わりなら精算を含む）の出来事。次の命令で消える。</summary>
        public ReadOnlyCollection<GameEvent> Events { get; }

        /// <summary>ターン（1 から <see cref="GameRules.Turns"/>）。</summary>
        public int Turn { get; private set; }

        /// <summary>手番の文明。</summary>
        public int Active { get; private set; }

        public bool IsOver { get; private set; }

        /// <summary>勝った文明。引き分け・進行中は −1。</summary>
        public int Winner { get; private set; }

        /// <summary>滅亡で決着したか（false ならスコア）。</summary>
        public bool ByElimination { get; private set; }

        public Terrain TerrainAt(int tile) => _terrain[tile];

        public bool HasRuin(int tile) => _ruins[tile];

        /// <summary>文明 <paramref name="civ"/> が今見ているマスか。</summary>
        public bool IsVisible(int civ, int tile) => _civs[civ].Visible[tile];

        public bool IsExplored(int civ, int tile) => _civs[civ].Explored[tile];

        public int ExploredCount(int civ)
        {
            var n = 0;
            foreach (var e in _civs[civ].Explored)
            {
                if (e) { n++; }
            }

            return n;
        }

        public Unit? UnitAt(int tile)
        {
            foreach (var u in _units)
            {
                if (u.Tile == tile) { return u; }
            }

            return null;
        }

        public City? CityAt(int tile)
        {
            foreach (var c in _cities)
            {
                if (c.Tile == tile) { return c; }
            }

            return null;
        }

        public Unit? FindUnit(int id)
        {
            foreach (var u in _units)
            {
                if (u.Id == id) { return u; }
            }

            return null;
        }

        public City? FindCity(int id)
        {
            foreach (var c in _cities)
            {
                if (c.Id == id) { return c; }
            }

            return null;
        }

        // ---- 作る ----

        /// <summary>シードから地図を作り、各文明に開拓者と戦士を 1 つずつ置いて、文明 0 の手番から始める。</summary>
        public static Match Create(GameConfig config, int seed, TurnPipeline? pipeline = null)
        {
            var rules = GameRules.From(config);
            var map = MapGen.Generate(rules, RandomSeries.Derive(seed, 0, RandomPurpose.Map));
            var match = new Match(rules, seed, map.Terrain, map.Ruins, pipeline ?? TurnPipeline.Default);
            for (var civ = 0; civ < CivCount; civ++)
            {
                var start = map.Starts[civ];
                match.Place(civ, Item.Settler, start);
                var spot = -1;
                foreach (var nb in rules.Board.Neighbors(start))
                {
                    if (Catalog.Of(map.Terrain[nb]).Passable && (spot < 0 || rules.Board.Relative(civ, nb) < rules.Board.Relative(civ, spot))) { spot = nb; }
                }

                match.Place(civ, Item.Warrior, spot);
            }

            match.BeginCivTurn(0);
            match._events.Clear();
            return match;
        }

        /// <summary>決まった地形から始める（テスト・撮影の場面づくり）。部隊と都市は <see cref="Place"/>・<see cref="PlaceCity"/> で置き、<see cref="Start"/> で始める。</summary>
        public static Match Custom(GameConfig config, Terrain[] terrain, bool[]? ruins = null, int seed = 1, TurnPipeline? pipeline = null)
        {
            if (terrain == null) { throw new ArgumentNullException(nameof(terrain)); }
            var rules = GameRules.From(config);
            if (terrain.Length != rules.Board.Count) { throw new ArgumentException("地形の数が盤と違います。", nameof(terrain)); }
            return new Match(rules, seed, (Terrain[])terrain.Clone(), ruins == null ? new bool[terrain.Length] : (bool[])ruins.Clone(), pipeline ?? TurnPipeline.Default);
        }

        /// <summary>部隊を置く（場面づくり・生産）。</summary>
        public Unit Place(int civ, Item kind, int tile)
        {
            if (civ < 0 || civ >= CivCount) { throw new ArgumentOutOfRangeException(nameof(civ)); }
            if (!Catalog.Of(_terrain[tile]).Passable) { throw new ArgumentException($"マス {tile} は通れません。", nameof(tile)); }
            if (UnitAt(tile) != null) { throw new ArgumentException($"マス {tile} には部隊がいます。", nameof(tile)); }
            var u = new Unit(_nextUnitId++, civ, kind, tile);
            _units.Add(u);
            return u;
        }

        /// <summary>都市を置く（場面づくり）。</summary>
        public City PlaceCity(int civ, int tile, int pop = 1)
        {
            if (civ < 0 || civ >= CivCount) { throw new ArgumentOutOfRangeException(nameof(civ)); }
            if (CityAt(tile) != null) { throw new ArgumentException($"マス {tile} には都市があります。", nameof(tile)); }
            var city = NewCity(civ, tile);
            city.Pop = Math.Max(1, pop);
            return city;
        }

        /// <summary>場面づくりの後に、文明 <paramref name="civ"/> の手番から始める。</summary>
        public void Start(int civ = 0)
        {
            if (civ < 0 || civ >= CivCount) { throw new ArgumentOutOfRangeException(nameof(civ)); }
            for (var c = 0; c < CivCount; c++) { Sight.Update(this, c); }
            BeginCivTurn(civ);
            _events.Clear();
        }

        /// <summary>技術を研究済みにする（場面づくり）。</summary>
        public void Grant(int civ, Tech tech) => _civs[civ].Known |= 1 << (int)tech;

        /// <summary>都市の体力を決める（場面づくり）。</summary>
        public void SetCityHp(City city, int hp)
        {
            if (city == null || !_cities.Contains(city)) { throw new ArgumentException("この試合の都市ではありません。", nameof(city)); }
            city.Hp = Math.Max(0, Math.Min(100, hp));
        }

        /// <summary>都市に建物を建てる（場面づくり）。</summary>
        public void GiveBuilding(City city, Item building)
        {
            if (city == null || !_cities.Contains(city)) { throw new ArgumentException("この試合の都市ではありません。", nameof(city)); }
            city.Buildings |= Catalog.BuildingBit(building);
        }

        public Match Clone() => new(this);

        // ---- 命令 ----

        /// <summary>命令の入口：前の命令の出来事を消してから受け付けられるかを見る。</summary>
        private Rejection Fresh(int civ)
        {
            _events.Clear();
            return TurnState(civ);
        }

        /// <summary>手番の文明か（問い合わせ用。状態も出来事も変えない）。</summary>
        private Rejection TurnState(int civ)
        {
            if (IsOver) { return Rejection.GameOver; }
            return civ != Active ? Rejection.NotYourTurn : Rejection.None;
        }

        private Rejection Reject(int civ, Rejection r, int unit = -1, int city = -1)
        {
            _events.Add(new GameEvent(GameEventKind.Rejected, civ, unit, city, rejection: r));
            return r;
        }

        private Rejection OwnUnit(int civ, int unitId, out Unit unit)
        {
            unit = null!;
            var r = TurnState(civ);
            if (r != Rejection.None) { return r; }
            var u = FindUnit(unitId);
            if (u == null) { return Rejection.NoSuchUnit; }
            if (u.Owner != civ) { return Rejection.NotYours; }
            unit = u;
            return Rejection.None;
        }

        /// <summary>移動できる先と、そこまでの経路（移動力が足りなくても残っていれば 1 マスは入れる。敵の戦える部隊の隣で止まる）。</summary>
        public Dictionary<int, (int MovesLeft, int From)> Reachable(Unit unit)
        {
            if (unit == null) { throw new ArgumentNullException(nameof(unit)); }
            return Movement.Reachable(Board, unit.Owner, unit.Tile, unit.MovesLeft, nb =>
            {
                var info = Catalog.Of(_terrain[nb]);
                if (!info.Passable || UnitAt(nb) != null) { return 0; }
                var city = CityAt(nb);
                return city != null && city.Owner != unit.Owner ? 0 : info.MoveCost;
            }, nb => NextToEnemy(nb, unit.Owner));
        }

        private bool NextToEnemy(int tile, int civ)
        {
            foreach (var nb in Board.Neighbors(tile))
            {
                var u = UnitAt(nb);
                if (u != null && u.Owner != civ && u.Info.Strength > 0) { return true; }
            }

            return false;
        }

        /// <summary>
        /// 動かせるか：行き先は動かす文明に見えている物だけで決めた移動先（<see cref="CivView.Reachable"/>）。
        /// 霧の中の物で答えが変わらないので、問い合わせから見えていない敵の位置は分からない。
        /// </summary>
        public Rejection CheckMove(int civ, int unitId, int target)
        {
            var r = OwnUnit(civ, unitId, out var u);
            if (r != Rejection.None) { return r; }
            if (target < 0 || target >= Board.Count || target == u.Tile) { return Rejection.InvalidTarget; }
            if (u.MovesLeft <= 0) { return Rejection.NoMovesLeft; }
            return new CivView(this, civ).Reachable(unitId).ContainsKey(target) ? Rejection.None : Rejection.Unreachable;
        }

        /// <summary>
        /// 部隊を動かす：見えている物で決めた経路を 1 マスずつ進み、マスごとに視界を広げ（通る途中で見えたマスも探索済み）、遺跡を取る。
        /// 次のマスが塞がれている（霧の中にいた部隊・都市）、支配地域に入った（移動力 0）、新しい敵が見えた、のどれかで止まる。
        /// </summary>
        public Rejection Move(int civ, int unitId, int target)
        {
            _events.Clear();
            var r = CheckMove(civ, unitId, target);
            if (r != Rejection.None) { return Reject(civ, r, unitId); }
            var u = FindUnit(unitId)!;
            var reach = new CivView(this, civ).Reachable(unitId);
            var path = Movement.Path(reach, target);

            // 動かす文明の部隊の視界は 1 以上なので、最初のマスは見えていて塞がれない（念のため、動かす前に確かめる）
            if (path.Count == 0 || Blocked(path[0], civ)) { return Reject(civ, Rejection.Unreachable, unitId); }
            var seen = new HashSet<int>();
            foreach (var e in _units)
            {
                if (e.Owner != civ && _civs[civ].Visible[e.Tile]) { seen.Add(e.Id); }
            }

            var from = u.Tile;
            u.Acted = true;
            var stopped = false;
            foreach (var step in path)
            {
                if (Blocked(step, civ))
                {
                    stopped = true;
                    break;
                }

                u.Tile = step;
                u.MovesLeft = reach[step].MovesLeft;
                if (_ruins[step])
                {
                    _ruins[step] = false;
                    _civs[civ].ScienceStock += Rules.RuinScience;
                    _events.Add(new GameEvent(GameEventKind.RuinFound, civ, u.Id, tile: step, amount: Rules.RuinScience));
                }

                Sight.Update(this, civ);
                if (step == target) { break; }
                if (NextToEnemy(step, civ))
                {
                    u.MovesLeft = 0;
                    stopped = true;
                    break;
                }

                if (NewEnemyInSight(civ, seen))
                {
                    stopped = true;
                    break;
                }
            }

            _events.Add(new GameEvent(GameEventKind.Moved, civ, u.Id, tile: u.Tile, other: from));
            if (stopped) { _events.Add(new GameEvent(GameEventKind.MoveStopped, civ, u.Id, tile: u.Tile)); }
            return Rejection.None;
        }

        /// <summary>入れないマスか（部隊がいる・相手の都市）。</summary>
        private bool Blocked(int tile, int civ)
        {
            if (UnitAt(tile) != null) { return true; }
            var city = CityAt(tile);
            return city != null && city.Owner != civ;
        }

        private bool NewEnemyInSight(int civ, HashSet<int> seen)
        {
            foreach (var e in _units)
            {
                if (e.Owner != civ && _civs[civ].Visible[e.Tile] && !seen.Contains(e.Id)) { return true; }
            }

            return false;
        }

        public Rejection CheckAttack(int civ, int unitId, int target)
        {
            var r = OwnUnit(civ, unitId, out var u);
            if (r != Rejection.None) { return r; }
            if (u.Info.Strength <= 0) { return Rejection.CannotAttack; }
            if (u.Attacked) { return Rejection.AlreadyAttacked; }
            if (u.MovesLeft <= 0) { return Rejection.NoMovesLeft; }
            if (target < 0 || target >= Board.Count) { return Rejection.InvalidTarget; }

            // 見えているかを先に見る（見えていないマスは、敵の有無に依らず同じ答え。問い合わせで霧の中の敵を探せない）
            if (!_civs[civ].Visible[target]) { return Rejection.NotVisible; }
            var defender = UnitAt(target);
            var city = CityAt(target);
            var enemy = (defender != null && defender.Owner != civ) || (defender == null && city != null && city.Owner != civ);
            if (!enemy) { return Rejection.InvalidTarget; }
            var range = u.Info.Ranged > 0 ? u.Info.Range : 1;
            return Board.Distance(u.Tile, target) > range ? Rejection.OutOfRange : Rejection.None;
        }

        /// <summary>攻撃する（<see cref="Combat.Preview"/> と同じ値で解決する）。</summary>
        public Rejection Attack(int civ, int unitId, int target)
        {
            _events.Clear();
            var r = CheckAttack(civ, unitId, target);
            if (r != Rejection.None) { return Reject(civ, r, unitId); }
            var u = FindUnit(unitId)!;
            var p = Combat.Preview(this, u, target);
            var defender = UnitAt(target);
            var city = CityAt(target);
            u.Attacked = true;
            u.Acted = true;
            u.MovesLeft = 0;
            u.Hp = Math.Max(0, u.Hp - p.ToAttacker);
            _events.Add(new GameEvent(GameEventKind.Attacked, civ, u.Id, city?.Id ?? -1, target, p.ToDefender, other: p.ToAttacker));
            if (defender != null)
            {
                defender.Hp = Math.Max(0, defender.Hp - p.ToDefender);
                if (defender.Hp == 0) { Kill(defender); }
            }
            else if (city != null)
            {
                city.Hp = Math.Max(0, city.Hp - p.ToDefender);
            }

            if (u.Hp == 0) { Kill(u); }
            if (p.Captures && city != null) { Capture(city, u); }
            CheckElimination();
            for (var c = 0; c < CivCount; c++) { Sight.Update(this, c); }
            return Rejection.None;
        }

        private void Kill(Unit u)
        {
            _units.Remove(u);
            _events.Add(new GameEvent(GameEventKind.UnitKilled, u.Owner, u.Id, tile: u.Tile, item: u.Kind));
        }

        /// <summary>占領：持ち主を替え、人口 −1（最低 1）、生産の選択と進みを消し、城壁を壊す。食料の貯えと他の建物は残す。攻めた部隊が入る。</summary>
        private void Capture(City city, Unit by)
        {
            var from = city.Owner;
            city.Owner = by.Owner;
            city.Pop = Math.Max(1, city.Pop - 1);
            city.Production = Item.None;
            city.ProductionProgress = 0;
            city.Buildings &= ~Catalog.BuildingBit(Item.Walls);
            city.Hp = Rules.CapturedCityHp;
            by.Tile = city.Tile;
            _events.Add(new GameEvent(GameEventKind.CityCaptured, by.Owner, by.Id, city.Id, city.Tile, other: from));
        }

        private void CheckElimination()
        {
            if (IsOver) { return; }
            for (var c = 0; c < CivCount; c++)
            {
                var alive = false;
                foreach (var city in _cities) { alive |= city.Owner == c; }
                foreach (var u in _units) { alive |= u.Owner == c && u.Kind == Item.Settler; }
                if (alive) { continue; }
                _civs[c].Eliminated = true;
                _events.Add(new GameEvent(GameEventKind.Eliminated, c));
                ByElimination = true;
                Finish(1 - c);
                return;
            }
        }

        public Rejection CheckFound(int civ, int unitId)
        {
            var r = OwnUnit(civ, unitId, out var u);
            if (r != Rejection.None) { return r; }
            if (u.Kind != Item.Settler) { return Rejection.NotSettler; }
            if (u.MovesLeft <= 0) { return Rejection.NoMovesLeft; }
            if (!Catalog.Of(_terrain[u.Tile]).CityOk) { return Rejection.BadCitySite; }
            foreach (var c in _cities)
            {
                if (Board.Distance(c.Tile, u.Tile) < Rules.CityMinDistance) { return Rejection.TooCloseToCity; }
            }

            return Rejection.None;
        }

        /// <summary>開拓者が今のマスに都市を建てる（開拓者は消える）。</summary>
        public Rejection Found(int civ, int unitId)
        {
            _events.Clear();
            var r = CheckFound(civ, unitId);
            if (r != Rejection.None) { return Reject(civ, r, unitId); }
            var u = FindUnit(unitId)!;
            _units.Remove(u);
            var city = NewCity(civ, u.Tile);
            _events.Add(new GameEvent(GameEventKind.CityFounded, civ, u.Id, city.Id, city.Tile));
            Sight.Update(this, civ);
            return Rejection.None;
        }

        private City NewCity(int civ, int tile)
        {
            var names = _cityNames[civ];
            var name = names[_citiesFounded[civ] % names.Length];
            _citiesFounded[civ]++;
            var city = new City(_nextCityId++, civ, tile, name);
            _cities.Add(city);
            return city;
        }

        /// <summary>都市の生産を選ぶ（研究していない技術が要る物・ある建物は拒否）。進みは新しい物の費用までを持ち越す。</summary>
        public Rejection SetProduction(int civ, int cityId, Item item)
        {
            var r = Fresh(civ);
            var city = FindCity(cityId);
            if (r == Rejection.None && city == null) { r = Rejection.NoSuchCity; }
            if (r == Rejection.None && city!.Owner != civ) { r = Rejection.NotYours; }
            if (r == Rejection.None) { r = Economy.CanBuild(this, city!, item); }
            if (r != Rejection.None) { return Reject(civ, r, city: cityId); }
            city!.Production = item;

            // 進みは持ち越すが、新しい物の費用を超えた分は捨てる（安い物へ替えて費用より多い進みを持たない）
            if (item != Item.None) { city.ProductionProgress = Math.Min(city.ProductionProgress, Catalog.Of(item).Cost); }
            return Rejection.None;
        }

        /// <summary>研究する技術を選ぶ（研究済み・前提の無い技術は拒否）。貯えは持ち越す。</summary>
        public Rejection SetResearch(int civ, Tech tech)
        {
            var r = Fresh(civ);
            if (r == Rejection.None) { r = Science.CanResearch(_civs[civ], tech); }
            if (r != Rejection.None) { return Reject(civ, r); }
            _civs[civ].Research = tech;
            return Rejection.None;
        }

        /// <summary>命令を当てる（AI・人間の操作・操縦役の共通の入口）。</summary>
        public Rejection Apply(int civ, Command command) => command.Kind switch
        {
            CommandKind.Move => Move(civ, command.Unit, command.Tile),
            CommandKind.Attack => Attack(civ, command.Unit, command.Tile),
            CommandKind.Found => Found(civ, command.Unit),
            CommandKind.Produce => SetProduction(civ, command.City, command.Item),
            CommandKind.Research => SetResearch(civ, command.Tech),
            CommandKind.EndTurn => EndTurn(civ),
            _ => Reject(civ, Rejection.InvalidValue),
        };

        /// <summary>手番を終える：精算を段の順に行い、次の文明の手番（文明 1 の後なら次のターン、最後のターンならスコアで決着）。</summary>
        public Rejection EndTurn(int civ)
        {
            var r = Fresh(civ);
            if (r != Rejection.None) { return Reject(civ, r); }
            Pipeline.Run(this, civ);
            if (IsOver) { return Rejection.None; }
            if (civ == CivCount - 1)
            {
                if (Turn >= Rules.Turns)
                {
                    FinishByScore();
                    return Rejection.None;
                }

                Turn++;
            }

            BeginCivTurn((civ + 1) % CivCount);
            return Rejection.None;
        }

        private void BeginCivTurn(int civ)
        {
            Active = civ;
            foreach (var u in _units)
            {
                if (u.Owner != civ) { continue; }
                u.MovesLeft = u.Info.Moves;
                u.Acted = false;
                u.Attacked = false;
            }

            Sight.Update(this, civ);
            _events.Add(new GameEvent(GameEventKind.TurnStarted, civ, amount: Turn));
        }

        private void FinishByScore()
        {
            var s0 = ScoreOf(0);
            var s1 = ScoreOf(1);
            _civs[0].Score = s0;
            _civs[1].Score = s1;
            Finish(s0 > s1 ? 0 : s1 > s0 ? 1 : -1);
        }

        private void Finish(int winner)
        {
            IsOver = true;
            Winner = winner;
            _events.Add(new GameEvent(GameEventKind.GameOver, winner));
        }

        /// <summary>スコア：都市 10・人口 3・技術 5・建物 2・探索済みのマス 10 ごとに 1。</summary>
        public int ScoreOf(int civ)
        {
            var score = 0;
            foreach (var c in _cities)
            {
                if (c.Owner != civ) { continue; }
                score += 10 + (c.Pop * 3);
                for (var b = Item.Granary; b <= Item.Walls; b++) { score += c.Has(b) ? 2 : 0; }
            }

            return score + (_civs[civ].KnownCount * 5) + (ExploredCount(civ) / 10);
        }

        // ---- 精算の段（TurnPipeline から呼ぶ。その文明の都市・部隊だけを扱う） ----

        internal void AddStageEvent(int civ, string stage) => _events.Add(new GameEvent(GameEventKind.Stage, civ, stage: stage));

        /// <summary>この精算で収穫した（このターン・この持ち主の）都市か。生産・成長はこの都市だけを扱う。</summary>
        private bool HarvestedNow(City c, int civ) => c.Owner == civ && c.HarvestedBy == civ && c.HarvestedTurn == Turn;

        /// <summary>
        /// 収穫：持っている都市を収穫する。同じターンに前の持ち主の精算で収穫済みの都市（相手の精算の後に占領した都市）は、
        /// このターンは数えない（1 つの都市はターンごとに 1 回だけ収穫する。次のターンから新しい持ち主の分）。
        /// </summary>
        internal void RunHarvest(int civ)
        {
            var income = default(Yield);
            foreach (var c in _cities)
            {
                if (c.Owner != civ || c.HarvestedTurn == Turn) { continue; }
                c.HarvestedTurn = Turn;
                c.HarvestedBy = civ;
                var (y, worked) = Economy.Harvest(this, c);
                c.LastYield = y;
                c.Worked = Array.AsReadOnly(worked);
                income += y;
            }

            _civs[civ].LastIncome = income;
        }

        internal void RunResearch(int civ)
        {
            var done = Science.Advance(_civs[civ], _civs[civ].LastIncome.Science);
            if (done != Tech.None) { _events.Add(new GameEvent(GameEventKind.TechDiscovered, civ, tech: done)); }
        }

        internal void RunProduction(int civ)
        {
            foreach (var c in _cities.ToArray())
            {
                if (!HarvestedNow(c, civ) || c.Production == Item.None) { continue; }
                var cost = Catalog.Of(c.Production).Cost;
                c.ProductionProgress = Math.Min(cost, c.ProductionProgress + c.LastYield.Production);
                if (c.ProductionProgress < cost) { continue; }
                var item = c.Production;
                if (Catalog.IsBuilding(item))
                {
                    c.Buildings |= Catalog.BuildingBit(item);
                    c.Production = Item.None;
                    c.ProductionProgress = 0;
                    _events.Add(new GameEvent(GameEventKind.Built, civ, city: c.Id, tile: c.Tile, item: item));
                    continue;
                }

                // 部隊：開拓者は人口 2 以上が要る。置く所（都市か隣の空いた通れるマス）が無ければ費用で止まって待つ
                var spot = SpawnTile(c);
                if ((item == Item.Settler && c.Pop < 2) || spot < 0)
                {
                    _events.Add(new GameEvent(GameEventKind.ProductionWaiting, civ, city: c.Id, tile: c.Tile, item: item));
                    continue;
                }

                if (item == Item.Settler) { c.Pop--; }
                c.ProductionProgress = 0;
                var u = Place(civ, item, spot);
                _events.Add(new GameEvent(GameEventKind.Built, civ, u.Id, c.Id, spot, item: item));
            }
        }

        private int SpawnTile(City c)
        {
            if (UnitAt(c.Tile) == null) { return c.Tile; }
            var spot = -1;
            foreach (var nb in Board.Neighbors(c.Tile))
            {
                var other = CityAt(nb);
                if (!Catalog.Of(_terrain[nb]).Passable || UnitAt(nb) != null || (other != null && other.Owner != c.Owner)) { continue; }
                if (spot < 0 || Board.Relative(c.Owner, nb) < Board.Relative(c.Owner, spot)) { spot = nb; }
            }

            return spot;
        }

        internal void RunGrowth(int civ)
        {
            foreach (var c in _cities)
            {
                if (!HarvestedNow(c, civ)) { continue; }
                var d = Economy.Grow(Rules, c, c.LastYield.Food);
                if (d > 0) { _events.Add(new GameEvent(GameEventKind.CityGrew, civ, city: c.Id, tile: c.Tile, amount: c.Pop)); }
                if (d < 0) { _events.Add(new GameEvent(GameEventKind.CityShrank, civ, city: c.Id, tile: c.Tile, amount: c.Pop)); }
            }
        }

        internal void RunHealing(int civ)
        {
            foreach (var c in _cities)
            {
                if (c.Owner == civ) { c.Hp = Math.Min(100, c.Hp + Rules.CityHeal); }
            }

            foreach (var u in _units)
            {
                if (u.Owner != civ || u.Acted) { continue; }
                var home = CityAt(u.Tile);
                u.Hp = Math.Min(100, u.Hp + (home != null && home.Owner == civ ? Rules.UnitHealInCity : Rules.UnitHeal));
            }
        }

        internal void RunScore(int civ) => _civs[civ].Score = ScoreOf(civ);

        // ---- ハッシュ ----

        /// <summary>以後の進行を決める状態全てのハッシュ（出来事は含めない）。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            Rules.MixInto(ref h);
            h.Mix(Seed);
            h.Mix(Turn);
            h.Mix(Active);
            h.Mix(IsOver);
            h.Mix(Winner);
            h.Mix(ByElimination);
            h.Mix(_nextUnitId);
            h.Mix(_nextCityId);
            foreach (var t in _terrain) { h.Mix((int)t); }
            foreach (var r in _ruins) { h.Mix(r); }
            foreach (var n in _citiesFounded) { h.Mix(n); }
            foreach (var c in _civs)
            {
                h.Mix(c.Known);
                h.Mix((int)c.Research);
                h.Mix(c.ScienceStock);
                h.Mix(c.LastIncome.Food);
                h.Mix(c.LastIncome.Production);
                h.Mix(c.LastIncome.Science);
                h.Mix(c.Score);
                h.Mix(c.Eliminated);
                foreach (var e in c.Explored) { h.Mix(e); }
                foreach (var v in c.Visible) { h.Mix(v); }
                foreach (var o in c.SeenCityOwner) { h.Mix(o); }
                foreach (var s in c.SeenRuins) { h.Mix(s); }
            }

            foreach (var u in _units)
            {
                h.Mix(u.Id);
                h.Mix(u.Owner);
                h.Mix((int)u.Kind);
                h.Mix(u.Tile);
                h.Mix(u.Hp);
                h.Mix(u.MovesLeft);
                h.Mix(u.Acted);
                h.Mix(u.Attacked);
            }

            foreach (var c in _cities)
            {
                h.Mix(c.Id);
                h.Mix(c.Owner);
                h.Mix(c.Tile);
                h.Mix(c.Pop);
                h.Mix(c.FoodStock);
                h.Mix((int)c.Production);
                h.Mix(c.ProductionProgress);
                h.Mix(c.Buildings);
                h.Mix(c.Hp);
                h.Mix(c.LastYield.Food);
                h.Mix(c.LastYield.Production);
                h.Mix(c.LastYield.Science);
                h.Mix(c.HarvestedTurn);
                h.Mix(c.HarvestedBy);
                h.Mix(c.Worked.Count);
                foreach (var w in c.Worked) { h.Mix(w); }
            }

            return h.Value;
        }
    }
}
