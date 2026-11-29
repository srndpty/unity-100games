using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>スキルの発動（対象の選び方 → クールダウン → 効果の列を書いた順に）と弾。</summary>
    public sealed partial class Match
    {
        /// <summary>スキルの当たる相手か（生きている敵の英雄とミニオン。建物には当たらない）。</summary>
        private static bool SkillTarget(Actor a, Team team) => (a.IsHero || a.IsMinion) && a.Alive && !a.Down && a.Team != team;

        /// <summary>
        /// 英雄 <paramref name="h"/> がスロット <paramref name="slot"/> のスキルを <paramref name="point"/> へ使えるか（状態を変えない）。
        /// 受け付けるなら当たる敵を <see cref="_hits"/> に入れる（方向の弾は空）。
        /// </summary>
        private Rejection CheckCast(Actor h, int slot, Vec2i point, SkillDef s)
        {
            _hits.Clear();
            if (h.Stunned(Tick)) { return Rejection.Stunned; }
            if (Tick < h.SkillReady(slot)) { return Rejection.OnCooldown; }
            if (!Lane.Inside(point)) { return Rejection.OutsideMap; }
            switch (s.Targeting)
            {
                case Targeting.Self:
                    if (s.Radius > 0) { Collect(h.Team, h.Position, s.Radius); }
                    return Rejection.None;
                case Targeting.Point:
                    if (!Lane.Within(h.Position, point, s.Range)) { return Rejection.OutOfRange; }
                    if (s.Radius > 0) { Collect(h.Team, point, s.Radius); }
                    return Rejection.None;
                case Targeting.Direction:
                    {
                        var d = point - h.Position;
                        if (d.IsZero) { return Rejection.InvalidTarget; }
                        if (s.Speed > 0) { return Rejection.None; }
                        var end = h.Position + IntMath.Scale(d, s.Range);
                        Actor? first = null;
                        long firstAlong = 0;
                        foreach (var a in _actors)
                        {
                            if (!SkillTarget(a, h.Team) || !Lane.SegmentWithin(h.Position, end, a.Position, s.Radius + a.Radius, out var along)) { continue; }
                            if (s.Pierce) { _hits.Add(a); }
                            else if (first == null || along < firstAlong || (along == firstAlong && a.Id < first.Id))
                            {
                                first = a;
                                firstAlong = along;
                            }
                        }

                        if (first != null) { _hits.Add(first); }
                        return Rejection.None;
                    }

                case Targeting.Unit:
                    {
                        Actor? best = null;
                        foreach (var a in _actors)
                        {
                            if (!SkillTarget(a, h.Team) || !Lane.Within(point, a.Position, (long)s.Radius + a.Radius)) { continue; }
                            if (Better(a, best, point)) { best = a; }
                        }

                        if (best == null) { return Rejection.NoTarget; }
                        if (!InReach(h, best, s.Range)) { return Rejection.OutOfRange; }
                        _hits.Add(best);
                        return Rejection.None;
                    }

                default:
                    return Rejection.InvalidSlot;
            }
        }

        private void Collect(Team team, Vec2i center, int radius)
        {
            foreach (var a in _actors)
            {
                if (SkillTarget(a, team) && Lane.Within(center, a.Position, (long)radius + a.Radius)) { _hits.Add(a); }
            }
        }

        /// <summary>スキル <paramref name="slot"/> を使えるか（状態を変えない。HUD と CPU 用）。</summary>
        public Rejection CanCast(Team team, int slot, Vec2i point)
        {
            if (Status != MatchStatus.Running) { return Rejection.NotRunning; }
            var h = _heroes[(int)team];
            if (h == null) { return Rejection.NoHero; }
            if (!h.Alive) { return Rejection.Dead; }
            if (slot < 0 || slot >= SkillBook.Slots) { return Rejection.InvalidSlot; }
            var r = CheckCast(h, slot, point, Rules.SkillRef(h.HeroKind, slot));
            _hits.Clear();
            return r;
        }

        private Rejection Cast(Actor h, int slot, Vec2i point)
        {
            if (slot < 0 || slot >= SkillBook.Slots) { return Rejection.InvalidSlot; }
            var s = Rules.SkillRef(h.HeroKind, slot);
            var r = CheckCast(h, slot, point, s);
            if (r != Rejection.None)
            {
                _hits.Clear();
                return r;
            }

            h.SetSkillReady(slot, Tick + s.Cooldown);
            _events.Add(new GameEvent(GameEventKind.SkillCast, h.Team, h.Id, amount: slot));
            var direction = point - h.Position;
            if (s.Targeting == Targeting.Direction && s.Speed > 0)
            {
                _projectiles.Add(new Projectile(_nextId++, h, slot, h.Position, direction, s.Range, h.Level));
            }

            // 当たる相手は効果の前に決める（移動の効果の後の位置では選び直さない）。
            var targets = _hits.ToArray();
            _hits.Clear();
            foreach (var t in targets) { _events.Add(new GameEvent(GameEventKind.SkillHit, h.Team, h.Id, t.Id, slot)); }
            foreach (var e in s.Effects)
            {
                if (Effect.OnEnemy(e.Kind))
                {
                    foreach (var t in targets) { ApplyEnemy(h, t, e, h.Level); }
                }
                else
                {
                    ApplySelf(h, e, s, point, direction);
                }
            }

            return Rejection.None;
        }

        private void ApplySelf(Actor h, Effect e, SkillDef s, Vec2i point, Vec2i direction)
        {
            switch (e.Kind)
            {
                case EffectKind.Heal:
                    Heal(h, e.AmountAt(h.Level));
                    break;
                case EffectKind.Shield:
                    h.Shield = Math.Max(h.ActiveShield(Tick), e.AmountAt(h.Level));
                    h.ShieldUntil = Tick + e.Ticks;
                    break;
                case EffectKind.Dash:
                    var dest = s.Targeting == Targeting.Point ? point : h.Position + IntMath.Scale(direction, e.Distance);
                    h.Position = Lane.Clamp(dest, h.Radius);
                    break;
            }
        }

        /// <summary>敵への効果。倒れかけの相手には何もしない。減速は強い方の割合と長い方の期限、気絶は長い方の期限を取る。</summary>
        private void ApplyEnemy(Actor source, Actor target, Effect e, int level)
        {
            if (!target.Alive || target.Down) { return; }
            switch (e.Kind)
            {
                case EffectKind.Damage:
                    Deal(source, target, e.AmountAt(level), false);
                    break;
                case EffectKind.Slow:
                    target.SlowPercent = Math.Max(target.ActiveSlow(Tick), e.Percent);
                    target.SlowUntil = Math.Max(target.SlowUntil, Tick + e.Ticks);
                    break;
                case EffectKind.Stun:
                    target.StunUntil = Math.Max(target.StunUntil, Tick + e.Ticks);
                    break;
            }
        }

        /// <summary>
        /// 弾を 1 Tick 進める。弾と相手の Tick の中の軌跡どうしを掃引し（速い弾のすり抜け・かすりを見逃さない）、貫通しなければ最初に触れた 1 体だけに当てる。
        /// 撃った英雄が倒れていても弾は飛び続ける。
        /// </summary>
        private void AdvanceProjectiles()
        {
            foreach (var p in _projectiles)
            {
                var s = Rules.SkillRef(p.HeroKind, p.Slot);
                var travel = Math.Min(s.Speed, p.Remaining);
                var start = p.Position;
                var end = start + IntMath.Scale(p.Direction, travel);
                p.PreviousPosition = start;
                _hits.Clear();
                Actor? first = null;
                var firstTouch = Touch.None;
                foreach (var a in _actors)
                {
                    if (!SkillTarget(a, p.Team) || Array.IndexOf(p.Hit, a.Id) >= 0) { continue; }
                    var touch = Sweep.First(start, end, a.PreviousPosition, a.Position, s.Radius + a.Radius);
                    if (!touch.Hit) { continue; }
                    if (s.Pierce) { _hits.Add(a); }
                    else if (first == null || touch.IsEarlierThan(firstTouch))
                    {
                        first = a;
                        firstTouch = touch;
                    }
                }

                if (first != null) { _hits.Add(first); }
                var owner = Find(p.Owner);
                foreach (var t in _hits)
                {
                    p.Hit = Append(p.Hit, t.Id);
                    _events.Add(new GameEvent(GameEventKind.SkillHit, p.Team, p.Owner, t.Id, p.Slot));
                    if (owner == null) { continue; }
                    foreach (var e in s.Effects)
                    {
                        if (Effect.OnEnemy(e.Kind)) { ApplyEnemy(owner, t, e, p.Level); }
                    }
                }

                p.Position = end;
                p.Remaining -= travel;
                if (p.Remaining <= 0 || (!s.Pierce && first != null)) { p.Done = true; }
            }

            _hits.Clear();
            _projectiles.RemoveAll(p => p.Done);
        }

        private static int[] Append(int[] a, int v)
        {
            var r = new int[a.Length + 1];
            Array.Copy(a, r, a.Length);
            r[a.Length] = v;
            return r;
        }
    }
}
