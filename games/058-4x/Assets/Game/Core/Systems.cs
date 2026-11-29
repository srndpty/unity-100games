using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 経済：働くマス・収穫・成長・生産。研究と戦闘を呼ばない（技術は文明の研究済みのビットを読むだけ）。
    /// </summary>
    public static class Economy
    {
        /// <summary>マスを使う都市：距離 1 以内の都市のうち最も古い（番号の小さい）都市。無ければ −1。</summary>
        public static int TileOwner(Match match, int tile)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var best = -1;
            foreach (var c in match.Cities)
            {
                if (match.Board.Distance(c.Tile, tile) <= 1 && (best < 0 || c.Id < best)) { best = c.Id; }
            }

            return best;
        }

        /// <summary>働くマスの収穫（採鉱で丘・森の生産 +1）。</summary>
        public static Yield TileYield(Match match, int tile, int civ)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var t = match.TerrainAt(tile);
            var info = Catalog.Of(t);
            var prod = info.Production;
            if ((t == Terrain.Hills || t == Terrain.Forest) && match.Civs[civ].IsKnown(Tech.Mining)) { prod++; }
            return new Yield(info.Food, prod, 0);
        }

        /// <summary>
        /// 都市の収穫と働くマス：中心（食・生は設定の最低（既定 食 3・生 2）、研 1）＋ 人口の数だけ選んだ周りのマス ＋ 人口 × 研究 ＋ 建物。
        /// マスは食 × 3 ＋ 生 × 2 の大きい順（同点は食の多い順、さらにマスの番号の小さい順）。持ち主の技術で数える。
        /// </summary>
        public static (Yield Yield, int[] Worked) Harvest(Match match, City city)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            if (city == null) { throw new ArgumentNullException(nameof(city)); }
            var rules = match.Rules;
            var center = TileYield(match, city.Tile, city.Owner);
            var total = new Yield(Math.Max(rules.CenterFood, center.Food), Math.Max(rules.CenterProduction, center.Production), 1);
            var candidates = new List<(int Tile, Yield Y)>();
            foreach (var nb in match.Board.Neighbors(city.Tile))
            {
                if (TileOwner(match, nb) == city.Id) { candidates.Add((nb, TileYield(match, nb, city.Owner))); }
            }

            candidates.Sort((a, b) =>
            {
                var sa = (a.Y.Food * 3) + (a.Y.Production * 2);
                var sb = (b.Y.Food * 3) + (b.Y.Production * 2);
                if (sa != sb) { return sb.CompareTo(sa); }
                if (a.Y.Food != b.Y.Food) { return b.Y.Food.CompareTo(a.Y.Food); }
                return match.Board.Relative(city.Owner, a.Tile).CompareTo(match.Board.Relative(city.Owner, b.Tile));
            });

            var n = Math.Min(city.Pop, candidates.Count);
            var worked = new int[n];
            for (var i = 0; i < n; i++)
            {
                worked[i] = candidates[i].Tile;
                total += candidates[i].Y;
            }

            var bonus = new Yield(
                city.Has(Item.Granary) ? rules.GranaryFood : 0,
                0,
                (city.Pop * rules.SciencePerPop) + (city.Has(Item.Library) ? rules.LibraryScience : 0));
            return (total + bonus, worked);
        }

        /// <summary>成長：余りの食料を貯え、成長に要る量で人口 +1。足りなければ貯えから引き、0 未満で人口 −1（最低 1）。</summary>
        public static int Grow(GameRules rules, City city, int food)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (city == null) { throw new ArgumentNullException(nameof(city)); }
            var before = city.Pop;
            city.FoodStock += food - (city.Pop * rules.FoodPerPop);
            if (city.FoodStock >= rules.GrowthCost(city.Pop))
            {
                city.FoodStock -= rules.GrowthCost(city.Pop);
                city.Pop++;
            }
            else if (city.FoodStock < 0)
            {
                city.FoodStock = 0;
                if (city.Pop > 1) { city.Pop--; }
            }

            return city.Pop - before;
        }

        /// <summary>作れるか：持ち主が技術を研究済みで、建物ならまだ無い。</summary>
        public static Rejection CanBuild(Match match, City city, Item item)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            if (city == null) { throw new ArgumentNullException(nameof(city)); }
            if (item < Item.None || item > Item.Walls) { return Rejection.InvalidValue; }
            if (item == Item.None) { return Rejection.None; }
            if (!match.Civs[city.Owner].IsKnown(Catalog.Of(item).Requires)) { return Rejection.TechNotKnown; }
            if (Catalog.IsBuilding(item) && city.Has(item)) { return Rejection.AlreadyBuilt; }
            return Rejection.None;
        }
    }

    /// <summary>研究：技術の前提・研究の貯え・完成。経済と戦闘を呼ばない。</summary>
    public static class Science
    {
        public static Rejection CanResearch(Civ civ, Tech tech)
        {
            if (civ == null) { throw new ArgumentNullException(nameof(civ)); }
            if (tech < Tech.Pottery || tech > Tech.Mathematics) { return Rejection.InvalidValue; }
            if (civ.IsKnown(tech)) { return Rejection.AlreadyKnown; }
            return civ.IsKnown(Catalog.Of(tech).Prerequisite) ? Rejection.None : Rejection.PrerequisiteMissing;
        }

        /// <summary>研究を貯え、研究している技術の費用に届いたら完成（費用を引き、余りは持ち越し、研究は未選択に戻る）。完成した技術を返す。</summary>
        public static Tech Advance(Civ civ, int science)
        {
            if (civ == null) { throw new ArgumentNullException(nameof(civ)); }
            civ.ScienceStock += science;
            var t = civ.Research;
            if (t == Tech.None || civ.ScienceStock < Catalog.Of(t).Cost) { return Tech.None; }
            civ.ScienceStock -= Catalog.Of(t).Cost;
            civ.Known |= 1 << (int)t;
            civ.Research = Tech.None;
            return t;
        }
    }

    /// <summary>戦闘の見積もりの結果（<see cref="Combat.Preview"/> と解決は同じ値を使う）。</summary>
    public readonly struct CombatPreview
    {
        public CombatPreview(int toDefender, int toAttacker, bool defenderKilled, bool attackerKilled, bool captures, bool targetIsCity)
        {
            ToDefender = toDefender;
            ToAttacker = toAttacker;
            DefenderKilled = defenderKilled;
            AttackerKilled = attackerKilled;
            Captures = captures;
            TargetIsCity = targetIsCity;
        }

        public int ToDefender { get; }

        public int ToAttacker { get; }

        public bool DefenderKilled { get; }

        public bool AttackerKilled { get; }

        /// <summary>この攻撃で都市を占領する。</summary>
        public bool Captures { get; }

        public bool TargetIsCity { get; }

        public override string ToString() => $"守りへ {ToDefender}・攻めへ {ToAttacker}{(DefenderKilled ? "・倒す" : "")}{(AttackerKilled ? "・倒れる" : "")}{(Captures ? "・占領" : "")}";
    }

    /// <summary>
    /// 戦闘：乱数なし。実効の強さ = 強さ × (50 + 体力 ÷ 2) × (100 + 補正 %)。ダメージ = clamp(基本 × 攻 ÷ 守, 最小, 最大)。
    /// 近接は守りから反撃を受け、遠隔は受けない。経済と研究を呼ばない。
    /// </summary>
    public static class Combat
    {
        public static long Effective(int strength, int hp, int bonusPercent) => (long)strength * (50 + (hp / 2)) * (100 + bonusPercent);

        public static int Damage(GameRules rules, long attack, long defense)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (defense <= 0) { return rules.DamageMax; }
            if (attack <= 0) { return rules.DamageMin; }
            var d = rules.DamageBase * attack / defense;
            return (int)Math.Max(rules.DamageMin, Math.Min(rules.DamageMax, d));
        }

        /// <summary>都市の守りの強さ（人口から）と補正（丘・城壁）。</summary>
        public static (int Strength, int Bonus) CityDefense(Match match, City city)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            if (city == null) { throw new ArgumentNullException(nameof(city)); }
            var r = match.Rules;
            var bonus = Catalog.Of(match.TerrainAt(city.Tile)).DefensePercent + (city.Has(Item.Walls) ? r.WallsPercent : 0);
            return (r.CityStrengthBase + (city.Pop * r.CityStrengthPerPop), bonus);
        }

        /// <summary>攻撃の結果を見積もる（状態は変えない）。攻撃できるかは <see cref="Match.CheckAttack"/> が決める。</summary>
        public static CombatPreview Preview(Match match, Unit attacker, int target)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            if (attacker == null) { throw new ArgumentNullException(nameof(attacker)); }
            var rules = match.Rules;
            var info = attacker.Info;
            var ranged = info.Ranged > 0;
            var defender = match.UnitAt(target);
            var city = match.CityAt(target);
            if (defender != null)
            {
                var bonus = Catalog.Of(match.TerrainAt(target)).DefensePercent + (city != null && city.Has(Item.Walls) ? rules.WallsPercent : 0);
                var dStr = defender.Info.Strength;
                if (dStr <= 0) { return new CombatPreview(defender.Hp, 0, true, false, false, false); }
                var a = Effective(ranged ? info.Ranged : info.Strength, attacker.Hp, 0);
                var d = Effective(dStr, defender.Hp, bonus);
                var toD = Damage(rules, a, d);
                var toA = ranged ? 0 : Damage(rules, d, a);
                return new CombatPreview(toD, toA, toD >= defender.Hp, toA >= attacker.Hp, false, false);
            }

            if (city == null) { throw new InvalidOperationException("攻撃する物がありません。"); }
            var (cs, cb) = CityDefense(match, city);
            var atk = Effective(ranged ? info.Ranged : info.Strength, attacker.Hp, 0) * info.CityPercent / 100;
            var def = Effective(cs, city.Hp, cb);
            var toCity = Damage(rules, atk, def);
            var toAttacker = ranged ? 0 : Damage(rules, def, atk);
            var killed = toAttacker >= attacker.Hp;
            var captures = !ranged && !killed && toCity >= city.Hp;
            return new CombatPreview(Math.Min(toCity, city.Hp), toAttacker, false, killed, captures, true);
        }
    }

    /// <summary>
    /// 移動の探索：残りの移動力が最も多い経路で広げる（足りなくても移動力が残っていれば 1 マスは入れる。支配地域に入ったら止まる）。
    /// 入れるかと費用・支配地域は呼び出し側が決める（試合は本当の状態、<see cref="CivView"/> は見えている物だけで）。
    /// 同点（残りの移動力が同じ）は動かす文明から見たマスの順（<see cref="Board.Relative"/>）で広げるので、点対称の盤で両方の文明の経路が鏡写しになる。
    /// </summary>
    public static class Movement
    {
        /// <param name="cost">マスへ入る費用（0 は入れない）。</param>
        /// <param name="zoc">入ったら止まるマスか（敵の戦える部隊の隣）。</param>
        public static Dictionary<int, (int MovesLeft, int From)> Reachable(Board board, int civ, int start, int moves, Func<int, int> cost, Func<int, bool> zoc)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            if (cost == null) { throw new ArgumentNullException(nameof(cost)); }
            if (zoc == null) { throw new ArgumentNullException(nameof(zoc)); }
            var best = new Dictionary<int, (int MovesLeft, int From)> { [start] = (moves, -1) };
            var open = new List<int> { start };
            while (open.Count > 0)
            {
                // 残りの移動力が最も多いマスから広げる（同点は文明から見たマスの順の小さい方）
                var pick = 0;
                for (var i = 1; i < open.Count; i++)
                {
                    var a = best[open[i]].MovesLeft;
                    var b = best[open[pick]].MovesLeft;
                    if (a > b || (a == b && board.Relative(civ, open[i]) < board.Relative(civ, open[pick]))) { pick = i; }
                }

                var tile = open[pick];
                open.RemoveAt(pick);
                var left0 = best[tile].MovesLeft;
                if (left0 <= 0) { continue; }
                foreach (var nb in board.Neighbors(tile))
                {
                    var c = cost(nb);
                    if (c <= 0) { continue; }
                    var left = zoc(nb) ? 0 : Math.Max(0, left0 - c);
                    if (best.TryGetValue(nb, out var old) && old.MovesLeft >= left) { continue; }
                    best[nb] = (left, tile);
                    if (!open.Contains(nb)) { open.Add(nb); }
                }
            }

            return best;
        }

        /// <summary>移動の探索の結果から、<paramref name="target"/> までの経路（始まりを除く）。</summary>
        public static List<int> Path(Dictionary<int, (int MovesLeft, int From)> reach, int target)
        {
            if (reach == null) { throw new ArgumentNullException(nameof(reach)); }
            var path = new List<int>();
            if (!reach.ContainsKey(target)) { return path; }
            for (var t = target; reach[t].From >= 0; t = reach[t].From) { path.Add(t); }
            path.Reverse();
            return path;
        }
    }

    /// <summary>視界：部隊と都市の周りを見えている・探索済みにする（遮蔽なし）。見えたマスの都市の持ち主と遺跡の有無を覚える。</summary>
    public static class Sight
    {
        public static void Update(Match match, int civ)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var c = match.Civs[civ];
            Array.Clear(c.Visible, 0, c.Visible.Length);
            var board = match.Board;
            foreach (var u in match.Units)
            {
                if (u.Owner == civ) { Mark(board, c, u.Tile, match.Rules.UnitSight); }
            }

            foreach (var city in match.Cities)
            {
                if (city.Owner == civ) { Mark(board, c, city.Tile, match.Rules.CitySight); }
            }

            Observe(match, c);
        }

        /// <summary>今見えているマスの都市の持ち主と遺跡を記録する（霧の中は最後に見た値のまま）。</summary>
        private static void Observe(Match match, Civ c)
        {
            foreach (var city in match.Cities)
            {
                if (c.Visible[city.Tile]) { c.SeenCityOwner[city.Tile] = city.Owner; }
            }

            for (var t = 0; t < c.Visible.Length; t++)
            {
                if (c.Visible[t]) { c.SeenRuins[t] = match.HasRuin(t); }
            }
        }

        private static void Mark(Board board, Civ civ, int center, int radius)
        {
            for (var i = 0; i < board.Count; i++)
            {
                if (board.Distance(i, center) > radius) { continue; }
                civ.Visible[i] = true;
                civ.Explored[i] = true;
            }
        }
    }
}
