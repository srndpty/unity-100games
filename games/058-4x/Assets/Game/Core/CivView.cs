using System;
using System.Collections.Generic;

namespace Game.Core
{
    public enum CommandKind
    {
        Move,
        Attack,
        Found,
        Produce,
        Research,
        EndTurn,
    }

    /// <summary>手番の命令（AI・人間の操作・操縦役が作り、<see cref="Match.Apply"/> で当てる）。</summary>
    public readonly struct Command : IEquatable<Command>
    {
        private Command(CommandKind kind, int unit = -1, int tile = -1, int city = -1, Item item = Item.None, Tech tech = Tech.None)
        {
            Kind = kind;
            Unit = unit;
            Tile = tile;
            City = city;
            Item = item;
            Tech = tech;
        }

        public CommandKind Kind { get; }

        public int Unit { get; }

        public int Tile { get; }

        public int City { get; }

        public Item Item { get; }

        public Tech Tech { get; }

        public static Command Move(int unit, int tile) => new(CommandKind.Move, unit, tile);

        public static Command Attack(int unit, int tile) => new(CommandKind.Attack, unit, tile);

        public static Command Found(int unit) => new(CommandKind.Found, unit);

        public static Command Produce(int city, Item item) => new(CommandKind.Produce, city: city, item: item);

        public static Command Research(Tech tech) => new(CommandKind.Research, tech: tech);

        public static Command EndTurn() => new(CommandKind.EndTurn);

        public bool Equals(Command other) => Kind == other.Kind && Unit == other.Unit && Tile == other.Tile && City == other.City && Item == other.Item && Tech == other.Tech;

        public override bool Equals(object? obj) => obj is Command c && Equals(c);

        public override int GetHashCode() => ((int)Kind * 7919) ^ (Unit * 131) ^ (Tile * 31) ^ City ^ ((int)Item << 16) ^ ((int)Tech << 20);

        public static bool operator ==(Command a, Command b) => a.Equals(b);

        public static bool operator !=(Command a, Command b) => !a.Equals(b);

        public override string ToString() => $"{Kind}(部隊 {Unit}, マス {Tile}, 都市 {City}, {Item}, {Tech})";
    }

    /// <summary>部隊（画面に出してよい値の写し）。相手の部隊は位置・種類・体力だけで、残りの移動力と攻撃済みは出さない。</summary>
    public readonly struct UnitView
    {
        public UnitView(Unit u, bool own)
        {
            if (u == null) { throw new ArgumentNullException(nameof(u)); }
            Id = u.Id;
            Owner = u.Owner;
            Kind = u.Kind;
            Tile = u.Tile;
            Hp = u.Hp;
            MovesLeft = own ? u.MovesLeft : 0;
            Attacked = own && u.Attacked;
        }

        public int Id { get; }

        public int Owner { get; }

        public Item Kind { get; }

        public int Tile { get; }

        public int Hp { get; }

        /// <summary>自分の部隊だけ正しい値（相手の部隊は 0）。</summary>
        public int MovesLeft { get; }

        /// <summary>自分の部隊だけ正しい値（相手の部隊は false）。</summary>
        public bool Attacked { get; }

        public ItemInfo Info => Catalog.Of(Kind);
    }

    /// <summary>都市（自分の都市は全て、相手の都市は今見えていれば人口・体力・城壁、見えていなければ位置と最後に見た持ち主だけ）。</summary>
    public readonly struct CityView
    {
        public CityView(City c, bool full)
        {
            Id = c.Id;
            Owner = c.Owner;
            Tile = c.Tile;
            Name = c.Name;
            Visible = full;
            Pop = full ? c.Pop : 0;
            Hp = full ? c.Hp : 0;
            Buildings = full ? c.Buildings : 0;
        }

        public CityView(int tile, int owner)
        {
            Id = -1;
            Owner = owner;
            Tile = tile;
            Name = "";
            Visible = false;
            Pop = 0;
            Hp = 0;
            Buildings = 0;
        }

        /// <summary>見えている都市の番号（見えていない相手の都市は −1）。</summary>
        public int Id { get; }

        public int Owner { get; }

        public int Tile { get; }

        public string Name { get; }

        /// <summary>今見えている（人口などが正しい）。</summary>
        public bool Visible { get; }

        public int Pop { get; }

        public int Hp { get; }

        public int Buildings { get; }

        public bool Has(Item building) => (Buildings & Catalog.BuildingBit(building)) != 0;
    }

    /// <summary>
    /// 1 つの文明に見えている試合の窓口（043 の PlayerView）。探索済みの地形・今見えている相手の部隊と都市・覚えている都市の位置と、
    /// 自分の部隊・都市・研究だけを出す。AI と画面はこの窓口だけを読むので、霧の中の物を型の上で読めない。
    /// 命令は試合（本当の状態）が受け付けるので、霧の中の部隊に塞がれた移動は拒否されうる。
    /// </summary>
    public sealed class CivView
    {
        private readonly Match _match;

        public CivView(Match match, int civ)
            : this(match, civ, false)
        {
        }

        private CivView(Match match, int civ, bool omniscient)
        {
            _match = match ?? throw new ArgumentNullException(nameof(match));
            if (civ < 0 || civ >= Match.CivCount) { throw new ArgumentOutOfRangeException(nameof(civ)); }
            Civ = civ;
            Omniscient = omniscient;
        }

        /// <summary>
        /// 観戦の画面用：<paramref name="civ"/> の立場で、霧を除いて全てのマスを探索済み・見えているとする窓口。
        /// AI には渡さない（AI は Flow が作る通常の窓口だけを受け取る）。
        /// </summary>
        public static CivView Observer(Match match, int civ) => new(match, civ, true);

        public int Civ { get; }

        /// <summary>霧を除いた観戦用の窓口か。</summary>
        public bool Omniscient { get; }

        public GameRules Rules => _match.Rules;

        public Board Board => _match.Board;

        public int Seed => _match.Seed;

        public int Turn => _match.Turn;

        public int Active => _match.Active;

        public bool IsMyTurn => !_match.IsOver && _match.Active == Civ;

        public bool IsOver => _match.IsOver;

        public int Winner => _match.Winner;

        public bool ByElimination => _match.ByElimination;

        public bool IsExplored(int tile) => Omniscient ? (uint)tile < (uint)_match.Board.Count : _match.IsExplored(Civ, tile);

        public bool IsVisible(int tile) => Omniscient ? (uint)tile < (uint)_match.Board.Count : _match.IsVisible(Civ, tile);

        /// <summary>探索済みのマスの地形（探索していなければ null）。</summary>
        public Terrain? TerrainAt(int tile) => IsExplored(tile) ? _match.TerrainAt(tile) : null;

        /// <summary>遺跡（今見えているマスは今の値、見えていないマスは最後に見た値。霧の中で取られても分からない）。</summary>
        public bool HasRuin(int tile)
        {
            if (Omniscient) { return (uint)tile < (uint)Board.Count && _match.HasRuin(tile); }
            return (uint)tile < (uint)Board.Count && _match.Civs[Civ].SeenRuins[tile];
        }

        public int ExploredCount => _match.ExploredCount(Civ);

        // ---- 自分 ----

        public Tech Research => _match.Civs[Civ].Research;

        public int ScienceStock => _match.Civs[Civ].ScienceStock;

        public Yield LastIncome => _match.Civs[Civ].LastIncome;

        public bool IsKnown(Tech t) => _match.Civs[Civ].IsKnown(t);

        public int KnownCount => _match.Civs[Civ].KnownCount;

        /// <summary>両方のスコア（公開の値）。</summary>
        public int Score(int civ) => _match.ScoreOf(civ);

        public List<UnitView> MyUnits()
        {
            var list = new List<UnitView>();
            foreach (var u in _match.Units)
            {
                if (u.Owner == Civ) { list.Add(new UnitView(u, true)); }
            }

            return list;
        }

        /// <summary>自分の都市の本体（生産・収穫などを読む。変更は命令で）。</summary>
        public List<City> MyCities()
        {
            var list = new List<City>();
            foreach (var c in _match.Cities)
            {
                if (c.Owner == Civ) { list.Add(c); }
            }

            return list;
        }

        // ---- 相手（見えている物だけ） ----

        /// <summary>今見えているマスにいる相手の部隊。</summary>
        public List<UnitView> VisibleEnemies()
        {
            var list = new List<UnitView>();
            foreach (var u in _match.Units)
            {
                if (u.Owner != Civ && IsVisible(u.Tile)) { list.Add(new UnitView(u, false)); }
            }

            return list;
        }

        /// <summary>見えている部隊（自分のもの、相手は見えているマスだけ）。</summary>
        public UnitView? UnitAt(int tile)
        {
            var u = _match.UnitAt(tile);
            return u != null && (u.Owner == Civ || IsVisible(tile)) ? new UnitView(u, u.Owner == Civ) : (UnitView?)null;
        }

        /// <summary>知っている都市：自分の都市と、今見えている相手の都市（全て）と、見えていない所で最後に見た都市（位置と持ち主だけ）。</summary>
        public List<CityView> KnownCities()
        {
            var list = new List<CityView>();
            var seen = _match.Civs[Civ].SeenCityOwner;
            foreach (var c in _match.Cities)
            {
                if (c.Owner == Civ || IsVisible(c.Tile)) { list.Add(new CityView(c, true)); }
            }

            for (var t = 0; t < seen.Length; t++)
            {
                if (seen[t] < 0 || IsVisible(t)) { continue; }
                var mine = false;
                foreach (var v in list) { mine |= v.Tile == t; }
                if (!mine) { list.Add(new CityView(t, seen[t])); }
            }

            return list;
        }

        public CityView? CityAt(int tile)
        {
            foreach (var c in KnownCities())
            {
                if (c.Tile == tile) { return c; }
            }

            return null;
        }

        // ---- 見えている物だけでの見積もり ----

        /// <summary>
        /// 自分の部隊の移動先（見えている物だけで：探索していないマス・見えている部隊・知っている相手の都市には入れない、見えている敵の隣で止まる）。
        /// </summary>
        public Dictionary<int, (int MovesLeft, int From)> Reachable(int unitId)
        {
            var u = _match.FindUnit(unitId);
            if (u == null || u.Owner != Civ) { return new Dictionary<int, (int, int)>(); }
            var enemies = VisibleEnemies();
            var cities = KnownCities();
            return Movement.Reachable(Board, Civ, u.Tile, u.MovesLeft, nb =>
            {
                var t = TerrainAt(nb);
                if (t == null || !Catalog.Of(t.Value).Passable || UnitAt(nb) != null) { return 0; }
                foreach (var c in cities)
                {
                    if (c.Tile == nb && c.Owner != Civ) { return 0; }
                }

                return Catalog.Of(t.Value).MoveCost;
            }, nb =>
            {
                foreach (var e in enemies)
                {
                    if (e.Info.Strength > 0 && Board.Distance(e.Tile, nb) == 1) { return true; }
                }

                return false;
            });
        }

        /// <summary>攻撃の見積もり（今見えている相手だけ。攻撃できなければ null）。</summary>
        public CombatPreview? PreviewAttack(int unitId, int tile)
        {
            if (_match.CheckAttack(Civ, unitId, tile) != Rejection.None) { return null; }
            return Combat.Preview(_match, _match.FindUnit(unitId)!, tile);
        }

        /// <summary>攻撃できるか。見えていないマスは敵の有無に依らず <see cref="Rejection.NotVisible"/>（見えているマスの答えは見えている物だけで決まる）。</summary>
        public Rejection CheckAttack(int unitId, int tile) => _match.CheckAttack(Civ, unitId, tile);

        /// <summary>
        /// 都市を建てられるか（自分の部隊・探索済みの地形・知っている都市の位置だけで決める）。
        /// 見えていない所の都市に近すぎれば、命令（<see cref="Match.Found"/>）は本当の状態で拒否されうる。
        /// </summary>
        public Rejection CheckFound(int unitId)
        {
            if (_match.IsOver) { return Rejection.GameOver; }
            if (_match.Active != Civ) { return Rejection.NotYourTurn; }
            var u = _match.FindUnit(unitId);
            if (u == null) { return Rejection.NoSuchUnit; }
            if (u.Owner != Civ) { return Rejection.NotYours; }
            if (u.Kind != Item.Settler) { return Rejection.NotSettler; }
            if (u.MovesLeft <= 0) { return Rejection.NoMovesLeft; }
            var t = TerrainAt(u.Tile);
            if (t == null || !Catalog.Of(t.Value).CityOk) { return Rejection.BadCitySite; }
            foreach (var c in KnownCities())
            {
                if (Board.Distance(c.Tile, u.Tile) < Rules.CityMinDistance) { return Rejection.TooCloseToCity; }
            }

            return Rejection.None;
        }

        /// <summary>都市の生産に選べるか（自分の都市だけ）。</summary>
        public Rejection CanBuild(int cityId, Item item)
        {
            var c = _match.FindCity(cityId);
            if (c == null) { return Rejection.NoSuchCity; }
            return c.Owner != Civ ? Rejection.NotYours : Economy.CanBuild(_match, c, item);
        }

        public Rejection CanResearch(Tech tech) => Science.CanResearch(_match.Civs[Civ], tech);

        /// <summary>自分の都市の、今の働き方での収穫の見込み（表示用）。</summary>
        public Yield ExpectedYield(int cityId)
        {
            var c = _match.FindCity(cityId);
            return c == null || c.Owner != Civ ? default : Economy.Harvest(_match, c).Yield;
        }
    }
}
