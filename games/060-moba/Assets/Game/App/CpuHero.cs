using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>CPU の英雄の調整値（試遊で決める）。</summary>
    public sealed class CpuSettings
    {
        /// <summary>考え直す間隔（Tick）と、その揺らぎ（0〜この値の Tick を足す）。</summary>
        public int ThinkInterval { get; set; } = 10;

        public int ThinkJitter { get; set; } = 3;

        /// <summary>体力がこの割合（%）を切ったら泉へ退く。</summary>
        public int RetreatHpPercent { get; set; } = 35;

        /// <summary>退いた後、泉でこの割合まで回復したら戻る。</summary>
        public int ReturnHpPercent { get; set; } = 90;

        /// <summary>敵の英雄より有利と見る差（体力の割合の差 ＋ レベルの差 × 10、%）。</summary>
        public int EngageMargin { get; set; } = 20;

        /// <summary>敵の英雄に仕掛ける距離（中心どうし）。</summary>
        public int EngageRange { get; set; } = 7 * Lane.Cell;

        /// <summary>この額を貯めたら泉へ戻って強化を買う。</summary>
        public int RecallGold { get; set; } = 800;

        /// <summary>スキルの狙いのずれ（各軸 ± この値まで）。</summary>
        public int AimError { get; set; } = 640;

        /// <summary>使えるスキルを実際に使う確率（%）。</summary>
        public int SkillChance { get; set; } = 50;

        /// <summary>味方の先頭のミニオンから下がって立つ距離。</summary>
        public int FarmDistance { get; set; } = 2 * Lane.Cell;

        /// <summary>退くとき、家へ近づく移動のスキル（敵への効果があっても）と守りのスキル（盾・回復）を使うか。</summary>
        public bool RetreatSkills { get; set; } = true;

        public CpuSettings Copy() => (CpuSettings)MemberwiseClone();

        /// <summary>操縦役（人間の席）の設定：既定の CPU より反応が速く狙いが正確（遊ぶ相手の CPU は既定の値）。</summary>
        public static CpuSettings Sharp() => new() { ThinkInterval = 6, AimError = 384, SkillChance = 70, EngageMargin = 10 };

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(ThinkInterval), ThinkInterval, 1, 60);
            Range(nameof(ThinkJitter), ThinkJitter, 0, 60);
            Range(nameof(RetreatHpPercent), RetreatHpPercent, 0, 100);
            Range(nameof(ReturnHpPercent), ReturnHpPercent, RetreatHpPercent, 100);
            Range(nameof(EngageMargin), EngageMargin, -100, 100);
            Range(nameof(EngageRange), EngageRange, 0, 20 * Lane.Cell);
            Range(nameof(RecallGold), RecallGold, 0, 100000);
            Range(nameof(AimError), AimError, 0, 4 * Lane.Cell);
            Range(nameof(SkillChance), SkillChance, 0, 100);
            Range(nameof(FarmDistance), FarmDistance, 0, 8 * Lane.Cell);
            return e;
        }
    }

    public enum CpuMode
    {
        /// <summary>味方のミニオンの後ろでとどめを狙う。</summary>
        Farm,

        /// <summary>敵の英雄に仕掛ける。</summary>
        Fight,

        /// <summary>泉へ退いて回復する。</summary>
        Retreat,

        /// <summary>泉へ戻って強化を買う。</summary>
        Shop,
    }

    /// <summary>
    /// CPU の英雄の判断（状態機械：稼ぐ・仕掛ける・退く・買う）。人間と同じ <see cref="Command"/> だけを出し、試合の中身は読むだけ。
    /// 揺らぎは（試合シード × 陣営 × 用途）の乱数系列で決める（同じシードなら同じ判断）。
    /// </summary>
    public sealed class CpuHero
    {
        private readonly CpuSettings _s;
        private readonly RandomSeries _rng;
        private readonly List<Command> _out = new();
        private int _nextThink;

        public CpuHero(Team team, CpuSettings settings, int matchSeed)
        {
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var errors = settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException(string.Join("、", errors), nameof(settings)); }
            Team = team;
            _s = settings.Copy();
            _rng = RandomSeries.Derive(matchSeed, (int)team, 60);
        }

        public Team Team { get; }

        public CpuMode Mode { get; private set; }

        /// <summary>この Tick に出す命令（考え直す Tick でなければ空）。出した順に <see cref="Match.Issue"/> へ渡す。</summary>
        public IReadOnlyList<Command> Think(Match m)
        {
            if (m == null) { throw new ArgumentNullException(nameof(m)); }
            _out.Clear();
            var me = m.Hero(Team);
            if (me == null || m.Status != MatchStatus.Running) { return _out; }
            if (!me.Alive)
            {
                Mode = CpuMode.Shop;
                return _out;
            }

            if (m.Tick < _nextThink) { return _out; }
            _nextThink = m.Tick + _s.ThinkInterval + (_s.ThinkJitter > 0 ? _rng.Next(_s.ThinkJitter + 1) : 0);

            var enemy = m.Hero(Lane.Other(Team));
            var hp = Percent(me);
            var bought = m.InFountain(me) && Shop(m, me);

            Mode = ChooseMode(m, me, enemy, hp);

            // 買った強化はこの判断の能力値に入っていないので、同じ判断では仕掛けない（次の判断で、買った後の能力値で決める）。
            if (bought && Mode == CpuMode.Fight) { Mode = CpuMode.Farm; }
            switch (Mode)
            {
                case CpuMode.Retreat:
                    Retreat(m, me, enemy);
                    break;
                case CpuMode.Shop:
                    MoveTo(me, Lane.HeroSpawn(Team), Lane.Cell);
                    break;
                case CpuMode.Fight:
                    Fight(m, me, enemy!, hp);
                    break;
                default:
                    Farm(m, me, enemy, hp);
                    break;
            }

            return _out;
        }

        private static int Percent(Actor a) => a.MaxHp <= 0 ? 0 : (int)((long)a.Hp * 100 / a.MaxHp);

        private CpuMode ChooseMode(Match m, Actor me, Actor? enemy, int hp)
        {
            if (Mode == CpuMode.Retreat && hp < _s.ReturnHpPercent) { return CpuMode.Retreat; }
            if (hp < _s.RetreatHpPercent) { return CpuMode.Retreat; }
            if (Mode == CpuMode.Shop && !m.InFountain(me)) { return CpuMode.Shop; }
            var enemyNear = enemy != null && enemy.Alive && Lane.Within(me.Position, enemy.Position, _s.EngageRange);
            if (!m.InFountain(me) && me.Gold >= _s.RecallGold && !enemyNear && CheapestPrice(m, me) <= me.Gold) { return CpuMode.Shop; }
            if (enemyNear && Advantage(me, enemy!) >= _s.EngageMargin && !UnderEnemyTower(m, enemy!)) { return CpuMode.Fight; }
            return CpuMode.Farm;
        }

        private static int Advantage(Actor me, Actor enemy) => Percent(me) - Percent(enemy) + ((me.Level - enemy.Level) * 10);

        private static int CheapestPrice(Match m, Actor me)
        {
            var best = int.MaxValue;
            foreach (UpgradeKind k in Enum.GetValues(typeof(UpgradeKind)))
            {
                var tier = me.Tier(k);
                if (tier < m.Rules.UpgradeTiers) { best = Math.Min(best, m.Rules.UpgradePrice(tier)); }
            }

            return best;
        }

        /// <summary>買える強化を 攻撃 → 体力 → 速さ の順に、安い段から買う。1 つでも買えば true。</summary>
        private bool Shop(Match m, Actor me)
        {
            var any = false;
            var gold = me.Gold;
            var tiers = new int[3];
            foreach (UpgradeKind k in Enum.GetValues(typeof(UpgradeKind))) { tiers[(int)k] = me.Tier(k); }
            var bought = true;
            while (bought)
            {
                bought = false;
                var pick = -1;
                foreach (UpgradeKind k in Enum.GetValues(typeof(UpgradeKind)))
                {
                    var t = tiers[(int)k];
                    if (t >= m.Rules.UpgradeTiers || m.Rules.UpgradePrice(t) > gold) { continue; }
                    if (pick < 0 || t < tiers[pick]) { pick = (int)k; }
                }

                if (pick < 0) { break; }
                gold -= m.Rules.UpgradePrice(tiers[pick]);
                tiers[pick]++;
                _out.Add(Command.Buy((UpgradeKind)pick));
                bought = true;
                any = true;
            }

            return any;
        }

        /// <summary><paramref name="hero"/> が、その敵の塔（<paramref name="hero"/> の陣営から見た相手の塔）の射程の中か（本番と同じ体の縁どうしの判定）。</summary>
        private static bool UnderTowerOf(Match m, Actor hero, Team towers)
        {
            foreach (var kind in new[] { ActorKind.OuterTower, ActorKind.InnerTower })
            {
                var t = m.Structure(towers, kind);
                if (t.Alive && !t.Down && Match.InReach(t, hero, m.Rules.Range(kind))) { return true; }
            }

            return false;
        }

        /// <summary>敵の英雄が、その陣営の塔（自分を撃つ塔）の射程の中か。</summary>
        private bool UnderEnemyTower(Match m, Actor enemy) => UnderTowerOf(m, enemy, Lane.Other(Team));

        /// <summary>
        /// 敵の塔に撃たれる所にいるか。塔の標的は Core の本番の選び方（<see cref="Match.ChooseTowerTarget"/>）で調べる：
        /// 今の標的が自分か、射程の少し外にいて塔に他の標的が無い（踏み込めば自分が撃たれる）なら危ない。
        /// </summary>
        private bool Exposed(Match m, Actor me)
        {
            var other = Lane.Other(Team);
            foreach (var kind in new[] { ActorKind.OuterTower, ActorKind.InnerTower })
            {
                var t = m.Structure(other, kind);
                if (!t.Alive || t.Down || !Match.InReach(t, me, m.Rules.Range(kind) + (Lane.Cell / 2))) { continue; }
                var target = m.ChooseTowerTarget(t);
                if (target == me.Id || target < 0) { return true; }
            }

            return false;
        }

        private void Retreat(Match m, Actor me, Actor? enemy)
        {
            var home = Lane.HeroSpawn(Team);
            if (m.InFountain(me))
            {
                if (me.Order != OrderKind.None) { _out.Add(Command.Stop()); }
                return;
            }

            // 追われているときは、家へ近づける移動のスキル（敵への効果があってもよい。突進斬りを家の方向へ）と、
            // 生き残りやすくなる守りのスキル（盾・回復）を使う。移動のスキルは 1 つだけ（位置が変わると後のスキルの判断が変わる）。
            if (enemy != null && enemy.Alive && Lane.Within(me.Position, enemy.Position, 6 * Lane.Cell))
            {
                var dashed = false;
                for (var slot = 0; slot < SkillBook.Slots; slot++)
                {
                    var s = m.Rules.Skill(me.HeroKind, slot);
                    var dash = s.Has(EffectKind.Dash);
                    var guard = s.Targeting == Targeting.Self && (s.Has(EffectKind.Shield) || s.Has(EffectKind.Heal));
                    if (dash && (dashed || (!_s.RetreatSkills && HasEnemyEffect(s)))) { continue; }
                    if (!dash && !(guard && _s.RetreatSkills)) { continue; }
                    Vec2i point;
                    if (dash)
                    {
                        var reach = s.Targeting == Targeting.Point ? s.Range - (Lane.Cell / 4) : s.Range;
                        point = me.Position + IntMath.Scale(home - me.Position, Math.Max(1, reach));
                    }
                    else
                    {
                        point = me.Position;
                    }

                    if (m.CanCast(Team, slot, point) != Rejection.None) { continue; }
                    _out.Add(Command.Cast(slot, point));
                    dashed |= dash;
                }
            }

            MoveTo(me, home, Lane.Cell / 2);
        }

        private static bool HasEnemyEffect(SkillDef s)
        {
            foreach (var e in s.Effects)
            {
                if (Effect.OnEnemy(e.Kind)) { return true; }
            }

            return false;
        }

        private Vec2i Aim(Vec2i p) =>
            _s.AimError <= 0 ? p : Lane.Clamp(p + new Vec2i(_rng.Range(-_s.AimError, _s.AimError + 1), _rng.Range(-_s.AimError, _s.AimError + 1)), 0);

        /// <summary>敵の英雄へ：敵への効果のあるスキルを狙って使い、守りのスキルは体力が減っていれば使い、通常攻撃で追う。</summary>
        private void Fight(Match m, Actor me, Actor enemy, int hp)
        {
            for (var slot = 0; slot < SkillBook.Slots; slot++)
            {
                var s = m.Rules.Skill(me.HeroKind, slot);
                Vec2i point;
                if (HasEnemyEffect(s)) { point = s.Targeting == Targeting.Self ? me.Position : Aim(enemy.Position); }
                else if (s.Has(EffectKind.Shield) || s.Has(EffectKind.Heal))
                {
                    if (hp >= 80) { continue; }
                    point = me.Position;
                }
                else
                {
                    continue;
                }

                if (m.CanCast(Team, slot, point) != Rejection.None || !_rng.Chance(_s.SkillChance)) { continue; }
                _out.Add(Command.Cast(slot, point));

                // 位置を変えるスキルの後は、残りのスキルの射程と狙いが今の位置では決まらないので、次の判断へ回す。
                if (s.Has(EffectKind.Dash)) { break; }
            }

            if (me.Order != OrderKind.Attack || me.OrderTarget != enemy.Id) { _out.Add(Command.Attack(enemy.Id)); }
        }

        private void Farm(Match m, Actor me, Actor? enemy, int hp)
        {
            var forward = Lane.Forward(Team);
            var damage = m.HeroDamage(me);
            var range = m.AttackRange(me);

            if (Exposed(m, me))
            {
                MoveTo(me, me.Position - new Vec2i(forward * 3 * Lane.Cell, 0), Lane.Cell / 2);
                return;
            }

            // とどめを刺せる敵ミニオン。
            Actor? lastHit = null;
            Actor? weakest = null;
            Actor? front = null;
            foreach (var a in m.Actors)
            {
                if (!a.IsMinion || !a.Alive) { continue; }
                if (a.Team == Team)
                {
                    if (front == null || ((long)a.Position.X * forward) > ((long)front.Position.X * forward)) { front = a; }
                    continue;
                }

                // 近接の英雄は射程が短いので、少し離れたとどめも歩いて取りに行く。
                if (!Match.InReach(me, a, Math.Max(range + (Lane.Cell / 2), 3 * Lane.Cell))) { continue; }
                if (a.Hp <= damage && (lastHit == null || a.Hp < lastHit.Hp)) { lastHit = a; }
                if (weakest == null || a.Hp < weakest.Hp) { weakest = a; }
            }

            if (lastHit != null)
            {
                AttackTarget(me, lastHit);
                return;
            }

            // 敵の塔が味方のミニオンを狙っている間は、塔を攻める（塔は英雄より先にミニオンを撃つ）。
            foreach (var kind in new[] { ActorKind.OuterTower, ActorKind.InnerTower, ActorKind.Base })
            {
                var t = m.Structure(Lane.Other(Team), kind);
                if (!m.Targetable(t, Team) || !Match.InReach(me, t, range + ((kind == ActorKind.Base ? 6 : 2) * Lane.Cell))) { continue; }
                var shot = m.Find(t.Target);
                // 基地は撃ってこないので、敵の英雄が近くにいなければいつでも攻める。
                var tanked = kind == ActorKind.Base
                    ? enemy == null || !enemy.Alive || !Lane.Within(enemy.Position, me.Position, 5 * Lane.Cell)
                    : shot != null && shot.IsMinion && shot.Team == Team;
                if (tanked)
                {
                    AttackTarget(me, t);
                    return;
                }
            }

            // 敵の英雄が攻撃のスキルの届く所にいて塔の下でなければ、スキルで削る（当たる見込みのない所へは撃たない）。
            if (enemy != null && enemy.Alive && hp >= 50 && !UnderEnemyTower(m, enemy))
            {
                Poke(m, me, enemy);
            }

            // 敵の英雄が射程にいて塔の下でなければ、通常攻撃で削る。
            if (enemy != null && enemy.Alive && hp >= 60 && Match.InReach(me, enemy, range) && !UnderEnemyTower(m, enemy))
            {
                AttackTarget(me, enemy);
                return;
            }

            if (weakest != null && front != null)
            {
                AttackTarget(me, weakest);
                return;
            }

            // 味方の先頭の少し後ろ（いなければ自陣の残っている塔の前）に立つ。
            Vec2i stand;
            if (front != null)
            {
                var back = range >= 3 * Lane.Cell ? _s.FarmDistance : _s.FarmDistance / 4;
                stand = new Vec2i(front.Position.X - (forward * back), Lane.CenterY + (((me.Id % 3) - 1) * (Lane.Cell / 2)));
            }
            else
            {
                var outer = m.Structure(Team, ActorKind.OuterTower);
                var anchor = outer.Alive ? outer.Position : m.Structure(Team, ActorKind.InnerTower).Alive ? m.Structure(Team, ActorKind.InnerTower).Position : Lane.BasePosition(Team);
                stand = new Vec2i(anchor.X + (forward * 2 * Lane.Cell), Lane.CenterY);
            }

            MoveTo(me, Lane.Clamp(stand, me.Radius), Lane.Cell);
        }

        private void Poke(Match m, Actor me, Actor enemy)
        {
            for (var slot = 0; slot < SkillBook.Slots; slot++)
            {
                var s = m.Rules.Skill(me.HeroKind, slot);
                if (!HasEnemyEffect(s) || s.Targeting == Targeting.Self || s.Has(EffectKind.Dash)) { continue; }
                if (!Lane.Within(me.Position, enemy.Position, s.Range + enemy.Radius)) { continue; }
                var point = Aim(enemy.Position);
                if (m.CanCast(Team, slot, point) != Rejection.None || !_rng.Chance(_s.SkillChance / 2)) { continue; }
                _out.Add(Command.Cast(slot, point));
            }
        }

        private void AttackTarget(Actor me, Actor t)
        {
            if (me.Order == OrderKind.Attack && me.OrderTarget == t.Id) { return; }
            _out.Add(Command.Attack(t.Id));
        }

        /// <summary>
        /// 移動の命令（既に近い所へ向かっていれば出さない）。もう近くにいるなら、前の命令（追って殴る・別の所への移動）を止める
        /// （CPU の状態が替わったのに、Core では前の状態の命令が続かないようにする。止まった後も射程の中の敵は自動で殴る）。
        /// </summary>
        private void MoveTo(Actor me, Vec2i p, int slack)
        {
            if (Lane.Within(me.Position, p, slack))
            {
                if (me.Order != OrderKind.None) { _out.Add(Command.Stop()); }
                return;
            }

            if (me.Order == OrderKind.Move && Lane.Within(me.OrderPoint, p, slack)) { return; }
            _out.Add(Command.Move(p));
        }
    }
}
