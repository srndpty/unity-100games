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

        /// <summary>敵の都市へ攻め込む軍の数（守りを除く）。</summary>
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
    /// 研究 → 都市の生産 → 部隊（開拓者は良い候補地へ行って都市を建て、軍は有利な攻撃・探索・守り・攻め込み）→ 手番を終える、の順。
    /// 攻撃の良し悪しは本番と同じ <see cref="Combat.Preview"/>（<see cref="CivView.PreviewAttack"/>）で見積もる。
    /// 同点は（試合シード × ターン × 文明 × AI）の系列で決めた揺らぎで決める。
    /// </summary>
    public sealed class AiPlayer
    {
        private static readonly Tech[] _peaceTechs = { Tech.Archery, Tech.Pottery, Tech.Writing, Tech.Mining, Tech.Bronze, Tech.Riding, Tech.Mathematics };
        private static readonly Tech[] _warTechs = { Tech.Archery, Tech.Mining, Tech.Bronze, Tech.Riding, Tech.Mathematics, Tech.Pottery, Tech.Writing };
        private static readonly Item[] _strongest = { Item.Swordsman, Item.Horseman, Item.Archer, Item.Warrior };

        private readonly AiSettings _settings;
        private readonly Dictionary<int, int> _actions = new();
        private readonly HashSet<int> _done = new();
        private readonly HashSet<int> _citiesChecked = new();
        private int[] _jitter = Array.Empty<int>();
        private int _turn = -1;
        private bool _researchChecked;

        public AiPlayer(AiSettings settings)
        {
            _settings = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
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

            var units = view.MyUnits();
            units.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var u in units)
            {
                if (_done.Contains(u.Id)) { continue; }
                _actions.TryGetValue(u.Id, out var n);
                if (n >= _settings.ActionsPerUnit) { continue; }
                var cmd = u.Kind == Item.Settler ? SettlerCommand(view, u) : MilitaryCommand(view, u, units, cities);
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

        private void BeginTurn(CivView view)
        {
            _turn = view.Turn;
            _actions.Clear();
            _done.Clear();
            _citiesChecked.Clear();
            _researchChecked = false;
            // 揺らぎは（試合シード × ターン × AI）の系列を、文明から見たマスの順に割り当てる（点対称の地図で両方の AI が鏡写しに決める）
            var random = RandomSeries.Derive(view.Seed, view.Turn, RandomPurpose.Ai);
            var board = view.Board;
            _jitter = new int[board.Count];
            for (var k = 0; k < _jitter.Length; k++) { _jitter[board.Relative(view.Civ, k)] = random.Next(4); }
        }

        // ---- 生産 ----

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

            var settlerQueued = false;
            foreach (var c in view.MyCities()) { settlerQueued |= c.Id != city.Id && c.Production == Item.Settler; }

            bool Can(Item i) => view.CanBuild(city.Id, i) == Rejection.None;
            var defender = Can(Item.Archer) ? Item.Archer : Item.Warrior;

            // 作りかけの物は替えない（替えると進みが新しい費用で切り詰められ、開拓者が何度も作り直しになった）
            if (city.Production != Item.None && city.ProductionProgress > 0) { return city.Production; }

            if (defenders == 0) { return defender; }
            if (military < 2) { return Item.Warrior; }
            // 開拓者は人口 1 でも選ぶ（費用で止まって待ち、人口 2 になった精算で完成する。待つ間の生産を開拓者に貯める）
            if (cityCount + settlers < _settings.CityTarget && !settlerQueued && BestSite(view, city.Tile) >= 0) { return Item.Settler; }
            if (EnemySeen && military < (cityCount * _settings.ArmyPerCity) + 2) { return Strongest(view, city); }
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

        /// <summary>今の位置から見て一番良い候補地（無ければ −1）。遠いほど減点、自分の都市から遠すぎる所は選ばない。</summary>
        private int BestSite(CivView view, int from) => BestSiteValue(view, from).Tile;

        private (int Tile, int Value) BestSiteValue(CivView view, int from)
        {
            var known = view.KnownCities();
            var mine = view.MyCities();
            var best = -1;
            var bestValue = int.MinValue;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                var v = SiteValue(view, from, t, known, mine);
                if (v > bestValue)
                {
                    bestValue = v;
                    best = t;
                }
            }

            return (best, bestValue);
        }

        /// <summary>候補地の価値（建てられない・自分の都市から 5 より遠ければ int.MinValue）。</summary>
        private int SiteValue(CivView view, int from, int t, List<CityView> known, List<City> mine)
        {
            var s = SiteScore(view, t, known);
            if (s < 0) { return int.MinValue; }
            var home = int.MaxValue;
            foreach (var c in mine) { home = Math.Min(home, view.Board.Distance(c.Tile, t)); }
            if (mine.Count > 0 && home > 5) { return int.MinValue; }
            return (s * 4) - (view.Board.Distance(from, t) * 6) + _jitter[t];
        }

        private Command? SettlerCommand(CivView view, UnitView u)
        {
            if (u.MovesLeft <= 0) { return null; }
            var canFound = view.CheckFound(u.Id) == Rejection.None;
            if (canFound && view.MyCities().Count == 0) { return Command.Found(u.Id); }
            var (target, value) = BestSiteValue(view, u.Tile);

            // 今のマスが一番良い候補地に近い価値なら、ここに建てる（揺らぎで目的地が替わり続けて建てないのを防ぐ）
            if (canFound && (target < 0 || SiteValue(view, u.Tile, u.Tile, view.KnownCities(), view.MyCities()) >= value - 12)) { return Command.Found(u.Id); }
            if (target < 0) { return canFound ? Command.Found(u.Id) : null; }
            var move = MoveToward(view, u, target);
            if (move != null) { return move; }

            // 目的地へ近づけない（海や部隊に塞がれた）：ここに建てられれば建て、無理なら今行ける所で一番良い候補地へ
            if (canFound) { return Command.Found(u.Id); }
            var known = view.KnownCities();
            var mine = view.MyCities();
            var best = -1;
            var bestValue = int.MinValue;
            foreach (var t in view.Reachable(u.Id).Keys)
            {
                var v = SiteValue(view, t, t, known, mine);
                if (t != u.Tile && v > bestValue)
                {
                    bestValue = v;
                    best = t;
                }
            }

            return best >= 0 ? Command.Move(u.Id, best) : (Command?)null;
        }

        // ---- 軍 ----

        private Command? MilitaryCommand(CivView view, UnitView u, List<UnitView> units, List<City> cities)
        {
            if (u.MovesLeft <= 0) { return null; }
            var attack = BestAttack(view, u);
            if (attack != null) { return attack; }

            // 守り：都市に守りが自分だけなら留まる。守りの無い都市があれば、最も近い軍が向かう
            foreach (var c in cities)
            {
                if (c.Tile == u.Tile && Defenders(view, units, c.Tile) <= 1) { return null; }
            }

            foreach (var c in cities)
            {
                if (Defenders(view, units, c.Tile) > 0 || Nearest(view, units, c.Tile) != u.Id) { continue; }
                return MoveToward(view, u, c.Tile);
            }

            // 探索：最も番号の小さい軍は、探索していないマスの境か遺跡へ
            if (IsExplorer(units, u))
            {
                var goal = ExploreGoal(view, u.Tile);
                if (goal >= 0) { return MoveToward(view, u, goal); }
            }

            // 攻め込み：知っている敵の都市へ（軍が揃うか、後半）。隣まで行き、有利になるまで待つ
            var army = 0;
            foreach (var x in units) { army += x.Kind != Item.Settler ? 1 : 0; }
            if (army - cities.Count >= _settings.AttackArmy || view.Turn >= _settings.AttackTurn)
            {
                var city = NearestEnemyCity(view, u.Tile);
                if (city >= 0)
                {
                    var range = u.Info.Ranged > 0 ? u.Info.Range : 1;
                    return view.Board.Distance(u.Tile, city) <= range ? null : MoveToward(view, u, city);
                }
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

            return near >= 0 ? MoveToward(view, u, near) : null;
        }

        private static int Defenders(CivView view, List<UnitView> units, int cityTile)
        {
            var n = 0;
            foreach (var x in units)
            {
                if (x.Kind != Item.Settler && view.Board.Distance(x.Tile, cityTile) <= 1) { n++; }
            }

            return n;
        }

        private static int Nearest(CivView view, List<UnitView> units, int tile)
        {
            var best = -1;
            var bestD = int.MaxValue;
            foreach (var x in units)
            {
                if (x.Kind == Item.Settler) { continue; }
                var d = view.Board.Distance(x.Tile, tile);
                if (d < bestD)
                {
                    bestD = d;
                    best = x.Id;
                }
            }

            return best;
        }

        private static bool IsExplorer(List<UnitView> units, UnitView u)
        {
            foreach (var x in units)
            {
                if (x.Kind != Item.Settler) { return x.Id == u.Id; }
            }

            return false;
        }

        /// <summary>有利な攻撃：占領 ＞ 倒す ＞ 遠隔のダメージ ＞ 近接で与える方が多い（倒されない）。</summary>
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
                if (v.AttackerKilled) { continue; }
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

        /// <summary>探索の目的地：知っている遺跡、無ければ最も近い「探索していないマスの隣の探索済みで通れるマス」。</summary>
        private int ExploreGoal(CivView view, int from)
        {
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
                var value = (view.Board.Distance(from, t) * 4) - (view.HasRuin(t) ? 12 : 0) + _jitter[t];
                if (value < bestValue)
                {
                    bestValue = value;
                    best = t;
                }
            }

            return best;
        }

        private static int NearestEnemyCity(CivView view, int from)
        {
            var best = -1;
            var bestD = int.MaxValue;
            foreach (var c in view.KnownCities())
            {
                if (c.Owner == view.Civ) { continue; }
                var d = view.Board.Distance(from, c.Tile);
                if (d < bestD)
                {
                    bestD = d;
                    best = c.Tile;
                }
            }

            return best;
        }

        /// <summary>行ける所で目的地に最も近づくマスへ（今より近づけなければ null）。</summary>
        private Command? MoveToward(CivView view, UnitView u, int target)
        {
            var reach = view.Reachable(u.Id);
            var here = view.Board.Distance(u.Tile, target);
            var best = -1;
            var bestValue = int.MaxValue;
            for (var k = 0; k < view.Board.Count; k++)
            {
                var t = view.Board.Relative(view.Civ, k);
                if (t == u.Tile || !reach.TryGetValue(t, out var r)) { continue; }
                var d = view.Board.Distance(t, target);
                if (d >= here) { continue; }
                var value = (d * 16) - (r.MovesLeft * 4) + _jitter[t];
                if (value < bestValue)
                {
                    bestValue = value;
                    best = t;
                }
            }

            return best >= 0 ? Command.Move(u.Id, best) : (Command?)null;
        }
    }
}
