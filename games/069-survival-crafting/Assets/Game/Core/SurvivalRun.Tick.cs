using System;
using TileMotion;

namespace Game.Core
{
    public sealed partial class SurvivalRun
    {
        /// <summary>
        /// 1 Tick 進める。順序：出来事を消す → 移動 → 採集 → 環境（火・たいまつ・再生）→ 体（空腹・飢え・闇・回復）→ Tick を進めて勝敗。
        /// 区間はこの Tick（進める前の <see cref="Tick"/>）で決まる。試合が終わっていれば何もせず false（出来事は消す、047）。
        /// </summary>
        public bool Step()
        {
            _events.Clear();
            if (Finished) { return false; }
            var phase = Rules.PhaseAt(Tick);
            if (Tick > 0 && Rules.PhaseAt(Tick - 1) != phase) { Emit(SurvivalEventKind.PhaseChanged, -1, ItemKind.None, (int)phase); }
            MovePhase();
            GatherPhase();
            EnvironmentPhase();
            BodyPhase(phase);
            Tick++;
            if (Result == RunResult.Playing && Tick >= Rules.TotalTicks)
            {
                Result = RunResult.Won;
                _moveX = 0;
                _moveY = 0;
                Emit(SurvivalEventKind.Won, -1, ItemKind.None, Health);
            }

            return true;
        }

        private void MovePhase()
        {
            if (_moveX == 0 && _moveY == 0) { return; }
            StopGather();
            Facing = FaceFor(_moveX, _moveY, Facing);
            var speed = Rules.C.PlayerSpeed;
            if (_moveX != 0 && _moveY != 0) { speed = Math.Max(1, speed * 181 / 256); }
            BodyMotion.MoveX(this, ref _player, _moveX * speed);
            BodyMotion.MoveY(this, ref _player, _moveY * speed);
        }

        /// <summary>向き：横だけ・縦だけならその向き。斜めは今の向きが含まれていれば保ち、なければ横。</summary>
        internal static Facing FaceFor(int dx, int dy, Facing current)
        {
            var h = dx < 0 ? Facing.Left : Facing.Right;
            var v = dy < 0 ? Facing.Down : Facing.Up;
            if (dy == 0) { return h; }
            if (dx == 0) { return v; }
            return current == h || current == v ? current : h;
        }

        private void GatherPhase()
        {
            if (_gatherCell < 0) { return; }
            _gatherProgress++;
            if (_gatherProgress < Rules.GatherTicks(_node[_gatherCell])) { return; }
            var cell = _gatherCell;
            var node = _node[cell];
            var yield = YieldOf(cell);
            if (Inventory.TryApply(yield, Rules) != Reject.None)
            {
                // 採っている間に所持品は変わらない（別の命令は採集を止める）が、入らなければ何も減らさずに止める
                StopGather();
                return;
            }

            _gatherCell = -1;
            _gatherProgress = 0;
            var (item, count) = yield.Adds[0];
            Ledger.Produce(item, count);
            Ledger.Gathers++;
            if (Kinds.Regrows(node))
            {
                _ready[cell] = false;
                _amount[cell] = 0;
                _regrowAt[cell] = Tick + Rules.RegrowTicks(node);
            }
            else
            {
                _node[cell] = NodeKind.None;
                _stump[cell] = node == NodeKind.Tree;
            }

            Emit(SurvivalEventKind.Gathered, cell, item, count);
        }

        private void EnvironmentPhase()
        {
            foreach (var c in _fireCells)
            {
                if (_fuel[c] <= 0) { continue; }
                _fuel[c]--;
                if (_fuel[c] == 0) { Emit(SurvivalEventKind.FireOut, c, ItemKind.None, (int)_fire[c]); }
            }

            if (TorchFuel > 0)
            {
                TorchFuel--;
                if (TorchFuel == 0) { Emit(SurvivalEventKind.TorchOut, -1, ItemKind.Torch, 0); }
            }

            for (var c = 0; c < _regrowAt.Length; c++)
            {
                if (_regrowAt[c] < 0 || Tick < _regrowAt[c]) { continue; }
                _regrowAt[c] = -1;
                _ready[c] = true;
                if (_node[c] == NodeKind.BerryBush) { _amount[c] = NextBerries(); }
            }
        }

        private void BodyPhase(DayPhase phase)
        {
            var c = Rules.C;
            Hunger = Math.Max(0, Hunger - c.HungerDecay);
            if (Hunger == 0)
            {
                _starveTicks++;
                if (_starveTicks % c.StarveInterval == 0)
                {
                    Hurt(c.StarveDamage, LossCause.Starved);
                    Emit(SurvivalEventKind.StarveHurt, -1, ItemKind.None, c.StarveDamage);
                }
            }
            else
            {
                _starveTicks = 0;
            }

            // 闇：夜で明かりの外なら数える。猶予を超えた最初の Tick と、そこから DarkInterval Tick ごとに被害
            if (phase == DayPhase.Night && !IsLit(PlayerCenter))
            {
                DarkTicks++;
                if (DarkTicks > c.DarkGrace && (DarkTicks - c.DarkGrace - 1) % c.DarkInterval == 0)
                {
                    Hurt(c.DarkDamage, LossCause.Darkness);
                    Ledger.DarkDamage += c.DarkDamage;
                    Emit(SurvivalEventKind.DarkHurt, -1, ItemKind.None, c.DarkDamage);
                }
            }
            else
            {
                DarkTicks = 0;
            }

            if (Health > 0 && Health < Rules.HealthMax && Hunger >= c.RegenAbove)
            {
                _regenTicks++;
                if (_regenTicks >= c.RegenInterval)
                {
                    _regenTicks = 0;
                    Health++;
                }
            }
            else
            {
                _regenTicks = 0;
            }

            if (Health <= 0 && Result == RunResult.Playing)
            {
                Result = RunResult.Lost;
                StopGather();
                _moveX = 0;
                _moveY = 0;
                Emit(SurvivalEventKind.Lost, -1, ItemKind.None, (int)Cause);
            }
        }

        private void Hurt(int damage, LossCause cause)
        {
            if (Health <= 0) { return; }
            Health = Math.Max(0, Health - damage);
            if (Health == 0) { Cause = cause; }
        }
    }
}
