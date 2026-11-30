using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>Tick の中の判断（塔・ミニオン・英雄）と移動・押し合い。</summary>
    public sealed partial class Match
    {
        private void Decide()
        {
            _attacks.Clear();
            EnsureBuffers(_actors.Count);
            for (var i = 0; i < _actors.Count; i++)
            {
                var a = _actors[i];
                _dest[i] = a.Position;
                _moving[i] = false;
                _speed[i] = 0;
                if (!a.Alive || a.Down) { continue; }
                if (a.IsTower) { DecideTower(a); }
                else if (a.IsMinion) { DecideMinion(a, i); }
                else if (a.IsHero) { DecideHero(a, i); }
            }
        }

        private void EnsureBuffers(int n)
        {
            if (_dest.Length >= n) { return; }
            var size = Math.Max(n, _dest.Length * 2);
            Array.Resize(ref _dest, size);
            Array.Resize(ref _push, size);
            Array.Resize(ref _speed, size);
            Array.Resize(ref _moving, size);
        }

        private void TryAttack(Actor a, Actor target, int damage, int cooldown)
        {
            a.Target = target.Id;
            if (a.AttackReady > Tick) { return; }
            a.AttackReady = Tick + cooldown;
            _attacks.Add((a, target, damage));
            _events.Add(new GameEvent(GameEventKind.Attacked, a.Team, a.Id, target.Id));
        }

        private void MoveTo(int i, Vec2i dest, int speed)
        {
            _dest[i] = dest;
            _speed[i] = speed;
            _moving[i] = speed > 0 && dest != _actors[i].Position;
        }

        /// <summary>同じ順位なら <paramref name="from"/> に近い方、同じ距離は番号の小さい方（青 → 赤の組で振るので点対称）。</summary>
        private static bool Better(Actor candidate, Actor? best, Vec2i from)
        {
            if (best == null) { return true; }
            var dc = Vec2i.DistanceSquared(from, candidate.Position);
            var db = Vec2i.DistanceSquared(from, best.Position);
            return dc < db || (dc == db && candidate.Id < best.Id);
        }

        /// <summary>
        /// 英雄 <paramref name="attacker"/> が直近（<see cref="GameRules.CallForHelpTicks"/> 以内、ちょうどを含む）に敵の英雄を攻撃し、
        /// そのときの相手の体が <paramref name="center"/> から <paramref name="reach"/> 以内にいたか。
        /// </summary>
        private bool CalledForHelp(Actor attacker, Vec2i center, long reach) =>
            attacker.AggressionTick >= 0 && Tick - attacker.AggressionTick <= Rules.CallForHelpTicks
            && Lane.Within(center, attacker.AggressionVictimPosition, reach + attacker.AggressionVictimRadius);

        /// <summary>
        /// 塔の標的（番号、なければ -1）。状態を変えない。優先度：
        /// ① 射程内の味方の英雄を直近に攻撃した、射程内の敵の英雄 ② 今の標的（射程内で生きていれば）③ 最も近い敵ミニオン ④ 最も近い敵の英雄。
        /// </summary>
        public int ChooseTowerTarget(Actor tower)
        {
            if (tower == null || !tower.IsTower) { throw new ArgumentException("塔ではない", nameof(tower)); }
            var range = Rules.Range(tower.Kind);
            Actor? best = null;
            foreach (var a in _actors)
            {
                if (!a.IsHero || !Targetable(a, tower.Team) || !InReach(tower, a, range)) { continue; }
                if (CalledForHelp(a, tower.Position, (long)range + tower.Radius) && Better(a, best, tower.Position)) { best = a; }
            }

            if (best != null) { return best.Id; }

            var current = Find(tower.Target);
            if (current != null && !current.IsStructure && Targetable(current, tower.Team) && InReach(tower, current, range)) { return current.Id; }

            foreach (var heroes in new[] { false, true })
            {
                foreach (var a in _actors)
                {
                    if (a.IsHero != heroes || !(a.IsHero || a.IsMinion)) { continue; }
                    if (Targetable(a, tower.Team) && InReach(tower, a, range) && Better(a, best, tower.Position)) { best = a; }
                }

                if (best != null) { return best.Id; }
            }

            return -1;
        }

        private void DecideTower(Actor t)
        {
            var id = ChooseTowerTarget(t);
            t.Target = id;
            if (id < 0) { return; }
            TryAttack(t, _byId[id], Rules.Damage(t.Kind), Rules.Cooldown(t.Kind));
        }

        /// <summary>ミニオンの新しい標的（状態を変えない）：最も近い敵ミニオン → 塔 → 敵の英雄 → 基地（どれも感知の中）。</summary>
        private Actor? ChooseMinionTarget(Actor m)
        {
            var sense = Rules.MinionSense;
            foreach (var pass in new[] { 0, 1, 2, 3 })
            {
                Actor? best = null;
                foreach (var a in _actors)
                {
                    var match = pass switch
                    {
                        0 => a.IsMinion,
                        1 => a.IsTower,
                        2 => a.IsHero,
                        _ => a.Kind == ActorKind.Base,
                    };
                    if (!match || !Targetable(a, m.Team) || !Lane.Within(m.Position, a.Position, (long)sense + a.Radius)) { continue; }
                    if (Better(a, best, m.Position)) { best = a; }
                }

                if (best != null) { return best; }
            }

            return null;
        }

        /// <summary>
        /// レーン FSM：戻り → 持ち場へ（標的を取らない）。それ以外は、味方の英雄を攻撃した敵の英雄 → 今の標的 → 新しい標的の順に選び、
        /// 持ち場から離れすぎたら戻り、射程内なら交戦、射程外なら追跡、標的がなければ前進。
        /// </summary>
        private void DecideMinion(Actor m, int i)
        {
            if (m.Stunned(Tick)) { return; }
            var kind = m.MinionKind;
            var speed = SpeedOf(m);
            if (m.MinionState == MinionState.Return)
            {
                MoveTo(i, m.Anchor, speed);
                if (Lane.Within(m.Position, m.Anchor, speed)) { m.MinionState = MinionState.Advance; }
                return;
            }

            var sense = Rules.MinionSense;
            Actor? target = null;
            foreach (var a in _actors)
            {
                if (!a.IsHero || !Targetable(a, m.Team) || !Lane.Within(m.Position, a.Position, sense)) { continue; }
                if (CalledForHelp(a, m.Position, sense) && Better(a, target, m.Position)) { target = a; }
            }

            if (target == null)
            {
                var current = Find(m.Target);
                target = current != null && Targetable(current, m.Team) && Lane.Within(m.Position, current.Position, (long)sense + current.Radius)
                    ? current
                    : ChooseMinionTarget(m);
            }

            if (target == null)
            {
                m.Target = -1;
                m.MinionState = MinionState.Advance;
                var enemyBase = Lane.BasePosition(Lane.Other(m.Team));
                MoveTo(i, new Vec2i(enemyBase.X, Lane.CenterY), speed);
                return;
            }

            if (m.MinionState == MinionState.Advance) { m.Anchor = m.Position; }
            if (!Lane.Within(m.Position, m.Anchor, Rules.LeashRange))
            {
                m.Target = -1;
                m.MinionState = MinionState.Return;
                MoveTo(i, m.Anchor, speed);
                return;
            }

            if (InReach(m, target, Rules.Range(kind)))
            {
                m.MinionState = MinionState.Engage;
                var damage = target.IsStructure ? (int)Math.Min(int.MaxValue, (long)m.MinionDamage * Rules.MinionStructurePercent / 100) : m.MinionDamage;
                TryAttack(m, target, damage, Rules.Cooldown(kind));
                return;
            }

            m.MinionState = MinionState.Chase;
            m.Target = target.Id;
            MoveTo(i, target.Position, speed);
        }

        /// <summary>英雄の命令：なし（射程内の敵を自動で攻撃、動かない）・移動・攻撃（追って殴る）・攻撃移動（途中の敵を攻撃）。</summary>
        private void DecideHero(Actor h, int i)
        {
            if (h.Stunned(Tick)) { return; }
            var speed = SpeedOf(h);
            var range = Rules.Range(h.HeroKind);
            var damage = HeroDamage(h);
            var cooldown = Rules.Cooldown(h.HeroKind);
            switch (h.Order)
            {
                case OrderKind.None:
                    {
                        var t = NearestEnemy(h, range, true);
                        h.Target = t?.Id ?? -1;
                        if (t != null) { TryAttack(h, t, damage, cooldown); }
                        break;
                    }

                case OrderKind.Move:
                    h.Target = -1;
                    MoveTo(i, h.OrderPoint, speed);
                    break;
                case OrderKind.Attack:
                    {
                        var t = Find(h.OrderTarget);
                        if (t == null || !Targetable(t, h.Team))
                        {
                            h.Order = OrderKind.None;
                            h.OrderTarget = -1;
                            h.Target = -1;
                            break;
                        }

                        if (InReach(h, t, range)) { TryAttack(h, t, damage, cooldown); }
                        else
                        {
                            h.Target = t.Id;
                            MoveTo(i, t.Position, speed);
                        }

                        break;
                    }

                case OrderKind.AttackMove:
                    {
                        var t = NearestEnemy(h, Rules.HeroAcquireRange, false);
                        if (t == null)
                        {
                            h.Target = -1;
                            MoveTo(i, h.OrderPoint, speed);
                        }
                        else if (InReach(h, t, range)) { TryAttack(h, t, damage, cooldown); }
                        else
                        {
                            h.Target = t.Id;
                            MoveTo(i, t.Position, speed);
                        }

                        break;
                    }
            }
        }

        /// <summary>
        /// 英雄から体の縁どうしで <paramref name="reach"/> 以内の敵。<paramref name="minionsFirst"/> ならミニオン → 英雄 → 建物の順、そうでなければ種類を問わず最も近いもの。
        /// </summary>
        private Actor? NearestEnemy(Actor h, int reach, bool minionsFirst)
        {
            Actor? best = null;
            var passes = minionsFirst ? 3 : 1;
            for (var pass = 0; pass < passes; pass++)
            {
                foreach (var a in _actors)
                {
                    if (minionsFirst && (pass == 0 ? !a.IsMinion : pass == 1 ? !a.IsHero : !a.IsStructure)) { continue; }
                    if (!Targetable(a, h.Team) || !InReach(h, a, reach)) { continue; }
                    if (Better(a, best, h.Position)) { best = a; }
                }

                if (best != null) { return best; }
            }

            return best;
        }

        /// <summary>
        /// 移動と押し合い：目標へ進み、重なった英雄・ミニオンを重なりの分だけ押し離す（動いている方を多く押す）。全ての押しを集めてから一度に当てるので順序に依らない。
        /// 建物からは押し出し、最後に地図の中へ寄せる。
        /// </summary>
        private void MoveAll()
        {
            var n = _actors.Count;
            for (var i = 0; i < n; i++)
            {
                var a = _actors[i];
                a.PreviousPosition = a.Position;
                _push[i] = Vec2i.Zero;
                if (_moving[i]) { a.Position = Lane.Toward(a.Position, _dest[i], _speed[i]); }
            }

            for (var i = 0; i < n; i++)
            {
                var a = _actors[i];
                if (!Mobile(a)) { continue; }
                for (var j = i + 1; j < n; j++)
                {
                    var b = _actors[j];
                    if (!Mobile(b)) { continue; }
                    var d = b.Position - a.Position;
                    var reach = a.Radius + b.Radius;
                    var dist2 = d.LengthSquared;
                    if (dist2 >= (long)reach * reach) { continue; }
                    if (dist2 == 0)
                    {
                        // 同じ位置：番号の小さい方を自分の基地の側へ、もう一方を反対へ（違う陣営なら、どちらも自分の基地の側へ分かれる）。
                        d = new Vec2i(Lane.Forward(a.Team), 0);
                    }

                    // 押す量は組の並びに依らないよう、それぞれ切り上げで決める（点対称の組で、青と赤のどちらの番号が小さくても鏡写しになる）。
                    var overlap = reach - (int)IntMath.Sqrt(dist2);
                    var wa = _moving[i] ? 2 : 1;
                    var wb = _moving[j] ? 2 : 1;
                    var pa = ((overlap * wa) + wa + wb - 1) / (wa + wb);
                    var pb = ((overlap * wb) + wa + wb - 1) / (wa + wb);
                    _push[i] -= IntMath.Scale(d, pa);
                    _push[j] += IntMath.Scale(d, pb);
                }
            }

            for (var i = 0; i < n; i++)
            {
                var a = _actors[i];
                if (!Mobile(a)) { continue; }
                var push = _push[i];
                if (push.LengthSquared > (long)a.Radius * a.Radius) { push = IntMath.Scale(push, a.Radius); }
                var p = a.Position + push;

                // 建物からの押し出しと壁への寄せは 2 回まで繰り返す（ある建物から押し出した先が壁や別の建物に重なる場合）。
                // 建物どうしは十分離れているので 2 回で解ける。残った重なりは次の Tick に解く。
                for (var pass = 0; pass < 2; pass++)
                {
                    foreach (var s in _actors)
                    {
                        if (!s.IsStructure || s.Down) { continue; }
                        var d = p - s.Position;
                        var reach = s.Radius + a.Radius;
                        if (d.LengthSquared >= (long)reach * reach) { continue; }
                        if (d.IsZero) { d = new Vec2i(Lane.Forward(a.Team), 0); }
                        p = s.Position + IntMath.Scale(d, reach);
                    }

                    p = Lane.Clamp(p, a.Radius);
                }

                a.Position = p;
            }

            // 移動の命令の完了は、押し合いの後の位置で決める（押し戻されて着いていなければ命令を続ける）。
            foreach (var h in _heroes)
            {
                if (h == null || h.Down || (h.Order != OrderKind.Move && h.Order != OrderKind.AttackMove)) { continue; }
                if (h.Order == OrderKind.AttackMove && h.Target >= 0) { continue; }
                if (Lane.Within(h.Position, h.OrderPoint, ArriveSlack)) { h.Order = OrderKind.None; }
            }
        }

        /// <summary>移動の命令を「着いた」とみなす距離。</summary>
        public const int ArriveSlack = Lane.Cell / 8;

        private static bool Mobile(Actor a) => (a.IsHero || a.IsMinion) && a.Alive && !a.Down;
    }
}
