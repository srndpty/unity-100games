using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役：人間のチームを CPU と同じ撃ち方の選び方（<see cref="ShotPlanner"/>）で動かし、キーの押下・解放の意図に変えて Flow に送る（撮影・テスト用）。
    /// 向きは ←→ を 1 Tick 押し、武器は数字のキー、狙いは ↑↓ を押し続け、強さは Space を押している長さで決める。実際のプレイと同じ入力の経路を通す。
    /// Tick ごとに 1 回 <see cref="Drive"/> を呼ぶ。
    /// </summary>
    public sealed class Pilot
    {
        private readonly CpuSettings _settings;
        private ShotPlanner? _planner;
        private ShotPlan? _plan;
        private int _turn = -1;
        private int _serial = -1;
        private InputButton? _holding;
        private bool _charging;
        private int _shots;

        public Pilot(CpuSettings settings)
        {
            _settings = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
            _settings.AimError = 0;
            _settings.PowerError = 0;
        }

        public void Drive(BattleFlow flow, Action<Intent> send)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (send == null) { throw new ArgumentNullException(nameof(send)); }
            var battle = flow.Battle;
            if (battle == null || !flow.IsHumanTurn)
            {
                Hold(null, send);
                return;
            }

            if (flow.MatchSerial != _serial || battle.Turn != _turn)
            {
                _serial = flow.MatchSerial;
                _turn = battle.Turn;
                _planner = new ShotPlanner(battle, _settings, flow.MatchSeed);
                _plan = null;
                _charging = false;
                _shots = 0;
            }

            if (battle.Phase == TurnPhase.Retreat)
            {
                var away = _plan is { Weapon: Weapon.Dynamite } p ? (p.Facing > 0 ? InputButton.Left : InputButton.Right) : (InputButton?)null;
                Hold(away, send);
                return;
            }

            if (battle.Phase != TurnPhase.Aiming) { return; }
            if (!_planner!.Done)
            {
                _planner.Run(_settings.EvalPerTick);
                return;
            }

            _plan ??= _planner.Best;
            var plan = _plan.Value;
            if (plan.Score < 1)
            {
                send(Intent.Press(InputButton.Skip));
                return;
            }

            var me = battle.World.Worms[battle.ActiveWorm];
            if (me.Facing != plan.Facing)
            {
                // 1 Tick だけ押して向きを変える（歩く量は 1 ピクセルに満たない）
                Hold(plan.Facing > 0 ? InputButton.Right : InputButton.Left, send);
                return;
            }

            if (_holding is InputButton.Left or InputButton.Right)
            {
                Hold(null, send);
                return;
            }

            if (battle.Weapon != plan.Weapon && battle.ShotsFired == 0)
            {
                send(Intent.Press(InputButton.Weapon, (int)plan.Weapon));
                send(Intent.Release(InputButton.Weapon, (int)plan.Weapon));
                return;
            }

            if (battle.Aim != plan.Aim)
            {
                Hold(battle.Aim < plan.Aim ? InputButton.Up : InputButton.Down, send);
                return;
            }

            Hold(null, send);
            if (plan.Weapon is Weapon.Shotgun or Weapon.Dynamite)
            {
                if (_shots < battle.ShotsFired + 1 && battle.ShotsLeft > 0)
                {
                    _shots = battle.ShotsFired + 1;
                    send(Intent.Press(InputButton.Fire));
                    send(Intent.Release(InputButton.Fire));
                }

                return;
            }

            if (!_charging)
            {
                _charging = true;
                send(Intent.Press(InputButton.Fire));
                return;
            }

            if (flow.ChargePower >= plan.Power)
            {
                _charging = false;
                send(Intent.Release(InputButton.Fire));
            }
        }

        private void Hold(InputButton? button, Action<Intent> send)
        {
            if (_holding == button) { return; }
            if (_holding != null) { send(Intent.Release(_holding.Value)); }
            if (button != null) { send(Intent.Press(button.Value)); }
            _holding = button;
        }
    }
}
