using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>AI の調整値（遊んで決める値。Unity 側は設定アセットから渡す）。</summary>
    public sealed class AiSettings
    {
        /// <summary>目指す都市の数（都市 ＋ 開拓者がこれ未満なら開拓者を作る）。</summary>
        public int CityTarget { get; set; } = 4;

        /// <summary>都市 1 つあたりに持つ軍の数（敵を見た後）。</summary>
        public int ArmyPerCity { get; set; } = 2;

        /// <summary>敵の都市へ攻め込む軍の数（守りと探索を除く）。</summary>
        public int AttackArmy { get; set; } = 3;

        /// <summary>このターン以後は、軍の数に依らず知っている敵の都市へ向かう。</summary>
        public int AttackTurn { get; set; } = 14;

        /// <summary>1 つの部隊が 1 手番に出す命令の上限（終わらない往復を防ぐ）。</summary>
        public int ActionsPerUnit { get; set; } = 3;

        public AiSettings Copy() => (AiSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(CityTarget), CityTarget, 1, 12);
            Range(nameof(ArmyPerCity), ArmyPerCity, 0, 6);
            Range(nameof(AttackArmy), AttackArmy, 1, 12);
            Range(nameof(AttackTurn), AttackTurn, 1, 200);
            Range(nameof(ActionsPerUnit), ActionsPerUnit, 1, 10);
            return e;
        }
    }

    /// <summary>
    /// AI（1 段階）：<see cref="CivView"/>（自分に見えている物）だけから、命令を 1 つずつ作る。
    /// 研究 → 都市の生産 → 部隊（遠隔の部隊を先に。開拓者は良い候補地へ行って都市を建て、軍は役割（守り・探索・攻め）ごとに動く）→ 手番を終える、の順。
    /// 目的地へは、探索済みの地形で求めた経路の費用（ダイクストラ法の距離場）を減らす方へ進むので、山や海を回り込める。
    /// 攻撃の良し悪しは本番と同じ <see cref="Combat.Preview"/>（<see cref="CivView.PreviewAttack"/>）で見積もる。
    /// 同点は（試合シード × ターン × AI）の系列で決めた揺らぎで決める。
    /// </summary>
    public sealed class AiPlayer
    {
        /// <summary>経路の費用で、届かないこと。</summary>
        public const int NoPath = int.MaxValue;

        private static readonly Tech[] _peaceTechs = { Tech.Archery, Tech.Pottery, Tech.Writing, Tech.Mining, Tech.Bronze, Tech.Riding, Tech.Mathematics };
        private static readonly Tech[] _warTechs = { Tech.Archery, Tech.Mining, Tech.Bronze, Tech.Riding, Tech.Mathematics, Tech.Pottery, Tech.Writing };
        private static readonly Item[] _strongest = { Item.Swordsman, Item.Horseman, Item.Archer, Item.Warrior };

        private readonly AiSettings _settings;
        private readonly Dictionary<int, int> _actions = new();
        private readonly HashSet<int> _done = new();
        private readonly HashSet<int> _citiesChecked = new();
        private readonly Dictionary<int, (Role Role, int Tile)> _roles = new();
        private int[] _jitter = Array.Empty<int>();
        private int _turn = -1;
        private bool _researchChecked;
        private long _rolesKey = -1;

        public AiPlayer(AiSettings settings)
        {
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var errors = settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException("AI の設定が範囲の外です：" + string.Join("、", errors), nameof(settings)); }
            _settings = settings.Copy();
        }

        /// <summary>軍の役割（手番の中で、部隊と都市の顔ぶれが替わったら決め直す）。</summary>
        public enum Role
        {
            /// <summary>都市を 1 つ守る（都市ごとに 1 部隊）。</summary>
            Defend,

            /// <summary>探索していない所と遺跡へ（1 部隊）。</summary>
            Explore,

            /// <summary>敵の部隊と都市を攻める。</summary>
            Attack,
        }

        /// <summary>相手の部隊か都市を一度でも見たか。</summary>
        public bool EnemySeen { get; private set; }

        /// <summary>これまでに出した攻撃の数（統計用）。</summary>
        public int Attacks { get; private set; }

        /// <summary>次の命令（手番の文明の窓口を渡す）。出す物が無ければ手番を終える。</summary>
        public Command Next(CivView view)
        {
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            if (!view.IsMyTurn) { throw new InvalidOperationException("この文明の手番ではありません。"); }
            if (view.Turn != _turn) { BeginTurn(view); }
            if (view.VisibleEnemies().Count > 0) { EnemySeen = true; }
            foreach (var c in view.KnownCities()) { EnemySeen |= c.Owner != view.Civ; }

            if (!_researchChecked)
            {
                _researchChecked = true;
                if (view.Research == Tech.None)
                {
                    foreach (var t in EnemySeen ? _warTechs : _peaceTechs)
                    {
                        if (view.CanResearch(t) == Rejection.None) { return Command.Research(t); }
                    }
                }
            }

            var cities = view.MyCities();
            cities.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var city in cities)
            {
                if (!_citiesChecked.Add(city.Id)) { continue; }
                var want = PickProduction(view, city, cities.Count);
                if (want != city.Production && view.CanBuild(city.Id, want) == Rejection.None) { return Command.Produce(city.Id, want); }
            }

            // 遠隔の部隊を先に動かす（遠隔で都市の体力を減らしてから、近接の部隊が占領する）
            var units = view.MyUnits();
            units.Sort((a, b) =>
            {
                var ra = a.Info.Ranged > 0 ? 0 : 1;
                var rb = b.Info.Ranged > 0 ? 0 : 1;
                return ra != rb ? ra.CompareTo(rb) : a.Id.CompareTo(b.Id);
            });
            AssignRoles(view, units, cities);
            foreach (var u in units)
            {
                if (_done.Contains(u.Id)) { continue; }
                _actions.TryGetValue(u.Id, out var n);
                if (n >= _settings.ActionsPerUnit) { continue; }
                var cmd = u.Kind == Item.Settler ? SettlerCommand(view, u) : MilitaryCommand(view, u);
                if (cmd == null)
                {
                    _done.Add(u.Id);
                    continue;
                }

                _actions[u.Id] = n + 1;
                if (cmd.Value.Kind == CommandKind.Attack) { Attacks++; }
                return cmd.Value;
            }

            return Command.EndTurn();
        }

        /// <summary>命令が拒否されたことを伝える（その部隊・都市はこの手番は諦める）。</summary>
        public void Rejected(Command command)
        {
            if (command.Kind is CommandKind.Move or CommandKind.Attack or CommandKind.Found) { _done.Add(command.Unit); }
            if (command.Kind == CommandKind.Attack) { Attacks--; }
        }

        /// <summary>部隊の役割（テスト用。決めていなければ null）。</summary>
        public (Role Role, int Tile)? RoleOf(int unitId) => _roles.TryGetValue(unitId, out var r) ? r : null;

        private void BeginTurn(CivView view)
        {
            _turn = view.Turn;
            _actions.Clear();
            _done.Clear();
            _citiesChecked.Clear();
            _researchChecked = false;
            _rolesKey = -1;
            // 揺らぎは（試合シード × ターン × AI）の系列を、文明から見たマスの順に割り当てる（点対称の地図で両方の AI が鏡写しに決める）
            var random = RandomSeries.Derive(view.Seed, view.Turn, RandomPurpose.Ai);
            var board = view.Board;
            _jitter = new int[board.Count];
            for (var k = 0; k < _jitter.Length; k++) { _jitter[board.Relative(view.Civ, k)] = random.Next(4); }
        }

        // ---- 経路の費用 ----

        /// <summary>マスに入る費用（通れない・知っている相手の都市は 0、探索していないマスは 1 と見なす）。</summary>
        private static int EnterCost(CivView view, int tile, List<CityView> known)
        {
            var t = view.TerrainAt(tile);
            if (t == null) { return 1; }
            var info = Catalog.Of(t.Value);
            if (!info.Passable) { return 0; }
            foreach (var c in known)
            {
                if (c.Tile == tile && c.Owner != view.Civ) { return 0; }
            }

            return info.MoveCost;
        }

        /// <summary>
        /// 経路の費用の距離場（ダイクストラ法、入るマスの費用の和）。<paramref name="toGoals"/> なら各マスから目的地のどれかまで、
        /// そうでなければ出発点（<paramref name="sources"/>）から各マスまで。部隊は動くので数えない。届かなければ <see cref="NoPath"/>。
        /// </summary>
        public static int[] CostField(CivView view, IReadOnlyList<int> sources, bool toGoals)
        {
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            if (sources == null) { throw new ArgumentNullException(nameof(sources)); }
            var board = view.Board;
            var known = view.KnownCities();
            var enter = new int[board.Count];
            for (var t = 0; t < enter.Length; t++) { enter[t] = EnterCost(view, t, known); }
            var dist = new int[board.Count];
            var done = new bool[board.Count];
            for (var t = 0; t < dist.Length; t++) { dist[t] = NoPath; }
            foreach (var s in sources)
            {
                if (s >= 0 && s < dist.Length) { dist[s] = 0; }
            }

            while (true)
            {
                var x = -1;
                for (var k = 0; k < dist.Length; k++)
                {
                    var t = board.Relative(view.Civ, k);
                    if (!done[t] && dist[t] != NoPath && (x < 0 || dist[t] < dist[x])) { x = t; }
                }

                if (x < 0) { return dist; }
                done[x] = true;
                foreach (var y in board.Neighbors(x))
                {
                    if (done[y] || enter[y] == 0) { continue; }
                    var step = toGoals ? enter[x] : enter[y];
                    if (step == 0) { continue; }
                    var d = dist[x] + step;
                    if (d < dist[y]) { dist[y] = d; }
                }
            }
        }

        /// <summary>行ける所で、目的地のどれかまでの経路の費用が今より小さいマスへ（近づけなければ null）。</summary>
        private Command? MoveToward(CivView view, UnitView u, IReadOnlyList<int> goals)
        {
            if (goals.Count == 0) { return null; }
            var field = CostField(view, goals, true);
            var here = field[u.Tile];
            if (here == NoPath || here == 0) { return null; }
            var reach = view.Reachable(u.Id);
            var best = -1;
            var bestValue = int.MaxValue;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                if (t == u.Tile || !reach.TryGetValue(t, out var r) || field[t] >= here) { continue; }
                var value = (field[t] * 16) - (r.MovesLeft * 4) + _jitter[t];
                if (value < bestValue)
                {
                    bestValue = value;
                    best = t;
                }
            }

            return best >= 0 ? Command.Move(u.Id, best) : (Command?)null;
        }

        private Command? MoveToward(CivView view, UnitView u, int target) => MoveToward(view, u, new[] { target });

        /// <summary>相手（都市・部隊）を攻撃できるマス：射程の中の、探索済みで通れるマス（相手のマス自体は除く）。</summary>
        private static List<int> AttackSpots(CivView view, int target, int range)
        {
            var spots = new List<int>();
            for (var t = 0; t < view.Board.Count; t++)
            {
                if (t == target || view.Board.Distance(t, target) > range) { continue; }
                var terrain = view.TerrainAt(t);
                if (terrain == null || !Catalog.Of(terrain.Value).Passable) { continue; }
                var city = view.CityAt(t);
                if (city == null || city.Value.Owner == view.Civ) { spots.Add(t); }
            }

            return spots;
        }

        // ---- 生産 ----

        private static bool IsMilitary(Item item) => item != Item.None && item != Item.Settler && !Catalog.IsBuilding(item);

        private Item PickProduction(CivView view, City city, int cityCount)
        {
            var units = view.MyUnits();
            int settlers = 0, military = 0, defenders = 0;
            foreach (var u in units)
            {
                if (u.Kind == Item.Settler) { settlers++; continue; }
                military++;
                if (view.Board.Distance(u.Tile, city.Tile) <= 1) { defenders++; }
            }

            // 他の都市で作っている物も数える（軍が目標に 1 つ足りないとき、全ての都市が同時に軍を作り始めないように）
            var settlerQueued = false;
            var militaryQueued = 0;
            foreach (var c in view.MyCities())
            {
                if (c.Id == city.Id) { continue; }
                settlerQueued |= c.Production == Item.Settler;
                if (IsMilitary(c.Production)) { militaryQueued++; }
            }

            var planned = military + militaryQueued;
            bool Can(Item i) => view.CanBuild(city.Id, i) == Rejection.None;
            var defender = Can(Item.Archer) ? Item.Archer : Item.Warrior;

            // 作りかけの物は替えない（替えると進みが新しい費用で切り詰められ、開拓者が何度も作り直しになった）
            if (city.Production != Item.None && city.ProductionProgress > 0) { return city.Production; }

            if (defenders == 0) { return defender; }
            if (planned < 2) { return Item.Warrior; }
            // 開拓者は人口 1 でも選ぶ（費用で止まって待ち、人口 2 になった精算で完成する。待つ間の生産を開拓者に貯める）
            if (cityCount + settlers < _settings.CityTarget && !settlerQueued && BestSite(view, city.Tile) >= 0) { return Item.Settler; }
            if (EnemySeen && planned < (cityCount * _settings.ArmyPerCity) + 2) { return Strongest(view, city); }
            foreach (var b in new[] { Item.Library, Item.Granary })
            {
                if (Can(b)) { return b; }
            }

            if (EnemySeen && Can(Item.Walls)) { return Item.Walls; }
            if (EnemySeen && Can(Item.Catapult) && KnowsEnemyCity(view)) { return Item.Catapult; }
            return Strongest(view, city);
        }

        private static Item Strongest(CivView view, City city)
        {
            foreach (var i in _strongest)
            {
                if (view.CanBuild(city.Id, i) == Rejection.None) { return i; }
            }

            return Item.Warrior;
        }

        private static bool KnowsEnemyCity(CivView view)
        {
            foreach (var c in view.KnownCities())
            {
                if (c.Owner != view.Civ) { return true; }
            }

            return false;
        }

        // ---- 開拓者 ----

        /// <summary>候補地の良さ：中心と周りの探索済みのマスの「食 × 3 ＋ 生 × 2」（探索していないマスは 2）。建てられなければ −1。</summary>
        private static int SiteScore(CivView view, int tile, List<CityView> known)
        {
            var t = view.TerrainAt(tile);
            if (t == null || !Catalog.Of(t.Value).CityOk) { return -1; }
            foreach (var c in known)
            {
                if (view.Board.Distance(c.Tile, tile) < view.Rules.CityMinDistance) { return -1; }
            }

            foreach (var e in view.VisibleEnemies())
            {
                if (view.Board.Distance(e.Tile, tile) <= 1) { return -1; }
            }

            var score = 0;
            foreach (var nb in view.Board.Neighbors(tile))
            {
                var nt = view.TerrainAt(nb);
                score += nt == null ? 2 : (Catalog.Of(nt.Value).Food * 3) + (Catalog.Of(nt.Value).Production * 2);
            }

            return score + 6;
        }

        /// <summary>今の位置から見て一番良い候補地（無ければ −1）。</summary>
        private int BestSite(CivView view, int from) => BestSiteValue(view, from).Tile;

        /// <summary>候補地の中で価値が最も高い所。遠さは地形を考えた経路の費用で数え、行けない候補地は選ばない。</summary>
        private (int Tile, int Value) BestSiteValue(CivView view, int from)
        {
            var known = view.KnownCities();
            var mine = view.MyCities();
            var travel = CostField(view, new[] { from }, false);
            var best = -1;
            var bestValue = int.MinValue;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                if (travel[t] == NoPath) { continue; }
                var v = SiteValue(view, t, travel[t], known, mine);
                if (v > bestValue)
                {
                    bestValue = v;
                    best = t;
                }
            }

            return (best, bestValue);
        }

        /// <summary>候補地の価値（建てられない・自分の都市から 5 より遠ければ int.MinValue）。<paramref name="travel"/> は候補地までの経路の費用。</summary>
        private int SiteValue(CivView view, int t, int travel, List<CityView> known, List<City> mine)
        {
            var s = SiteScore(view, t, known);
            if (s < 0) { return int.MinValue; }
            var home = int.MaxValue;
            foreach (var c in mine) { home = Math.Min(home, view.Board.Distance(c.Tile, t)); }
            if (mine.Count > 0 && home > 5) { return int.MinValue; }
            return (s * 4) - (travel * 6) + _jitter[t];
        }

        private Command? SettlerCommand(CivView view, UnitView u)
        {
            if (u.MovesLeft <= 0) { return null; }
            var canFound = view.CheckFound(u.Id) == Rejection.None;
            if (canFound && view.MyCities().Count == 0) { return Command.Found(u.Id); }
            var (target, value) = BestSiteValue(view, u.Tile);

            // 今のマスが一番良い候補地に近い価値なら、ここに建てる（揺らぎで目的地が替わり続けて建てないのを防ぐ）
            if (canFound && (target < 0 || SiteValue(view, u.Tile, 0, view.KnownCities(), view.MyCities()) >= value - 12)) { return Command.Found(u.Id); }
            if (target < 0) { return canFound ? Command.Found(u.Id) : null; }
            var move = MoveToward(view, u, target);
            if (move != null) { return move; }

            // 目的地へ近づけない（部隊に塞がれた）：ここに建てられれば建て、無理なら今行ける所で一番良い候補地へ
            if (canFound) { return Command.Found(u.Id); }
            var known = view.KnownCities();
            var mine = view.MyCities();
            var best = -1;
            var bestValue = int.MinValue;
            foreach (var t in view.Reachable(u.Id).Keys)
            {
                var v = SiteValue(view, t, 0, known, mine);
                if (t != u.Tile && v > bestValue)
                {
                    bestValue = v;
                    best = t;
                }
            }

            return best >= 0 ? Command.Move(u.Id, best) : (Command?)null;
        }

        // ---- 軍 ----

        /// <summary>
        /// 役割を決める（部隊と都市の顔ぶれが替わったときだけ）：探索する所があれば、都市の上にいない部隊から探索を 1 つ（騎兵を先に、遠隔は除く。
        /// 序盤は守りより探索を先にする。都市の守りは最初の生産で作る）、都市ごとに守りを 1 つ（都市の上 → 隣 → 動ける部隊で経路の費用が最も小さい物）、残りは攻め。
        /// </summary>
        private void AssignRoles(CivView view, List<UnitView> units, List<City> cities)
        {
            long key = 17;
            foreach (var u in units) { key = (key * 31) + u.Id + 1; }
            foreach (var c in cities) { key = (key * 37) + c.Id + 1; }
            if (key == _rolesKey) { return; }
            _rolesKey = key;
            _roles.Clear();
            var free = new List<UnitView>();
            foreach (var u in units)
            {
                if (u.Kind != Item.Settler) { free.Add(u); }
            }

            free.Sort((a, b) => a.Id.CompareTo(b.Id));
            if (ExploreGoal(view, -1) >= 0)
            {
                var explorer = -1;
                for (var i = 0; i < free.Count; i++)
                {
                    if (free[i].Info.Ranged > 0 || view.CityAt(free[i].Tile) != null) { continue; }
                    if (explorer < 0 || (free[i].Kind == Item.Horseman && free[explorer].Kind != Item.Horseman)) { explorer = i; }
                }

                if (explorer >= 0)
                {
                    _roles[free[explorer].Id] = (Role.Explore, -1);
                    free.RemoveAt(explorer);
                }
            }

            foreach (var c in cities)
            {
                var pick = -1;
                for (var i = 0; i < free.Count && pick < 0; i++) { pick = free[i].Tile == c.Tile ? i : -1; }
                if (pick < 0)
                {
                    var field = CostField(view, new[] { c.Tile }, true);
                    var best = int.MaxValue;
                    for (var i = 0; i < free.Count; i++)
                    {
                        var x = free[i];
                        var adjacent = view.Board.Distance(x.Tile, c.Tile) <= 1;
                        if (!adjacent && x.MovesLeft <= 0) { continue; }
                        var cost = adjacent ? 0 : field[x.Tile];
                        if (cost < best)
                        {
                            best = cost;
                            pick = i;
                        }
                    }
                }

                if (pick < 0) { continue; }
                _roles[free[pick].Id] = (Role.Defend, c.Tile);
                free.RemoveAt(pick);
            }

            foreach (var u in free) { _roles[u.Id] = (Role.Attack, -1); }
        }

        private Command? MilitaryCommand(CivView view, UnitView u)
        {
            if (u.MovesLeft <= 0) { return null; }
            var attack = BestAttack(view, u);
            if (attack != null) { return attack; }
            var (role, tile) = _roles.TryGetValue(u.Id, out var r) ? r : (Role.Attack, -1);
            switch (role)
            {
                case Role.Defend:
                    return u.Tile == tile ? null : MoveToward(view, u, tile);
                case Role.Explore:
                    var goal = ExploreGoal(view, u.Tile);
                    if (goal >= 0) { return MoveToward(view, u, goal); }
                    break;
            }

            // 攻め：攻めの軍が揃うか後半になったら、知っている敵の都市を攻撃できる所へ。届く所で、有利になるまで待つ
            var attackers = 0;
            foreach (var kv in _roles) { attackers += kv.Value.Role == Role.Attack ? 1 : 0; }
            var range = u.Info.Ranged > 0 ? u.Info.Range : 1;
            if (attackers >= _settings.AttackArmy || view.Turn >= _settings.AttackTurn)
            {
                var city = NearestEnemyCity(view, u.Tile, range);
                if (city >= 0) { return view.Board.Distance(u.Tile, city) <= range ? null : MoveToward(view, u, AttackSpots(view, city, range)); }
            }

            // 近くに見えている敵へ
            var near = -1;
            var nearD = 5;
            foreach (var e in view.VisibleEnemies())
            {
                var d = view.Board.Distance(u.Tile, e.Tile);
                if (d < nearD)
                {
                    nearD = d;
                    near = e.Tile;
                }
            }

            if (near >= 0) { return MoveToward(view, u, AttackSpots(view, near, range)); }

            // 攻める相手を知らない攻めの軍は、攻める時機になったら探して回る（敵の都市は霧の中にあることが多い）
            if (attackers >= _settings.AttackArmy || view.Turn >= _settings.AttackTurn)
            {
                var goal = ExploreGoal(view, u.Tile);
                if (goal >= 0) { return MoveToward(view, u, goal); }
            }

            return null;
        }

        /// <summary>有利な攻撃：占領 ＞ 倒す ＞ 遠隔のダメージ ＞ 近接で与える方が多い（倒されない）。何も起きない攻撃（体力 0 の都市への遠隔）はしない。</summary>
        private Command? BestAttack(CivView view, UnitView u)
        {
            if (u.Attacked) { return null; }
            var best = int.MinValue;
            var target = -1;
            var range = u.Info.Ranged > 0 ? u.Info.Range : 1;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                if (view.Board.Distance(u.Tile, t) > range) { continue; }
                var p = view.PreviewAttack(u.Id, t);
                if (p == null) { continue; }
                var v = p.Value;
                if (v.AttackerKilled || (v.ToDefender <= 0 && !v.Captures)) { continue; }
                int score;
                if (v.Captures) { score = 1000; }
                else if (v.DefenderKilled) { score = 500 + v.ToDefender; }
                else if (u.Info.Ranged > 0) { score = 100 + v.ToDefender; }
                else if (v.ToDefender >= v.ToAttacker && u.Hp - v.ToAttacker >= 30) { score = 100 + v.ToDefender - v.ToAttacker; }
                else { continue; }
                score = (score * 4) + _jitter[t];
                if (score > best)
                {
                    best = score;
                    target = t;
                }
            }

            return target >= 0 ? Command.Attack(u.Id, target) : null;
        }

        /// <summary>
        /// 探索の目的地：知っている遺跡か「探索していないマスの隣の探索済みで通れるマス」のうち、経路の費用が最も小さい所（行けない所は除く）。
        /// <paramref name="from"/> が −1 なら、目的地が 1 つでもあるかだけを見る。
        /// </summary>
        private int ExploreGoal(CivView view, int from)
        {
            var travel = from >= 0 ? CostField(view, new[] { from }, false) : null;
            var best = -1;
            var bestValue = int.MaxValue;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                var terrain = view.TerrainAt(t);
                if (terrain == null || !Catalog.Of(terrain.Value).Passable || t == from) { continue; }
                var frontier = view.HasRuin(t);
                foreach (var nb in view.Board.Neighbors(t)) { frontier |= !view.IsExplored(nb); }
                if (!frontier) { continue; }
                if (travel == null) { return t; }
                if (travel[t] == NoPath) { continue; }
                var value = (travel[t] * 4) - (view.HasRuin(t) ? 12 : 0) + _jitter[t];
                if (value < bestValue)
                {
                    bestValue = value;
                    best = t;
                }
            }

            return best;
        }

        /// <summary>経路の費用で最も近い、攻撃できる所に行ける敵の都市（無ければ −1）。</summary>
        private static int NearestEnemyCity(CivView view, int from, int range)
        {
            var best = -1;
            var bestCost = NoPath;
            foreach (var c in view.KnownCities())
            {
                if (c.Owner == view.Civ) { continue; }
                var cost = view.Board.Distance(from, c.Tile) <= range ? 0 : CostField(view, AttackSpots(view, c.Tile, range), true)[from];
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = c.Tile;
                }
            }

            return best;
        }
    }
}
