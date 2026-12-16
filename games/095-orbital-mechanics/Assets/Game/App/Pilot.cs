using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役。重力ターン＋遠点での円軌道化噴射という決まった計画で 3 ミッションを達成する。
    /// 入力は通常のキー経路だけを使う。
    /// </summary>
    public sealed class Pilot
    {
        private readonly OrbitFlow _flow;
        private readonly List<string> _failures = new();
        private readonly HashSet<FlowKey> _held = new();

        public Pilot(OrbitFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (flow.Screen != FlowScreen.Title || flow.HasSave)
            {
                throw new InvalidOperationException("操縦役はセーブのないタイトルから始める。");
            }
        }

        public bool Done { get; private set; }

        public IReadOnlyList<string> Failures => _failures;

        public void RunToEnd()
        {
            var guard = 0;
            while (!Done)
            {
                if (++guard > 60 * 900)
                {
                    _failures.Add("操縦が長すぎる");
                    Done = true;
                    break;
                }

                Step();
            }
        }

        public bool Finish()
        {
            if (!_flow.AllCleared)
            {
                _failures.Add("全ミッションを達成していない");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Flight, "飛行に入らない");
                    break;
                case FlowScreen.Flight:
                    FlyTick();
                    break;
                case FlowScreen.Result:
                    Done = true;
                    break;
                default:
                    Tap(FlowKey.Back);
                    break;
            }
        }

        private void FlyTick()
        {
            var ship = _flow.Ship;
            if (ship.Crashed)
            {
                _failures.Add($"ミッション {_flow.Mission + 1} で衝突");
                Done = true;
                return;
            }

            var elements = ship.Elements();
            var prograde = Math.Atan2(
                ship.Vy / (double)Spacecraft.Scale, ship.Vx / (double)Spacecraft.Scale);
            var targetApo = _flow.Mission switch { 0 => 40, 1 => 180, _ => 105 };
            var targetPeri = _flow.Mission == 2 ? 100 : 35;
            double desired;
            bool thrust;
            int throttle;
            if (ship.Altitude < 25 && elements.ApoapsisAlt < targetApo)
            {
                desired = (Math.PI / 2) - (ship.Altitude / 25 * Math.PI / 2.5);
                thrust = true;
                throttle = 1000;
            }
            else if (elements.ApoapsisAlt < targetApo)
            {
                desired = prograde;
                thrust = true;
                throttle = 250;
            }
            else if (elements.PeriapsisAlt < targetPeri)
            {
                desired = prograde;
                thrust = ship.Altitude > elements.ApoapsisAlt - (_flow.Mission == 0 ? 12 : 5);
                throttle = _flow.Mission == 0 ? 220 : 80;
            }
            else
            {
                desired = prograde;
                thrust = false;
                throttle = 250;
            }

            var heading = ship.Heading / 65536.0 * 2 * Math.PI;
            var diff = desired - heading;
            while (diff > Math.PI)
            {
                diff -= 2 * Math.PI;
            }

            while (diff < -Math.PI)
            {
                diff += 2 * Math.PI;
            }

            SetHeld(FlowKey.Left, diff > 0.02);
            SetHeld(FlowKey.Right, diff < -0.02);
            SetHeld(FlowKey.ThrottleUp, _flow.ThrottlePermille < throttle);
            SetHeld(FlowKey.ThrottleDown, _flow.ThrottlePermille > throttle);
            if (thrust != _flow.ThrustOn)
            {
                Tap(FlowKey.ThrustToggle);
            }

            _flow.StepOneTick();
        }

        private void SetHeld(FlowKey key, bool down)
        {
            if (down == _held.Contains(key))
            {
                return;
            }

            if (down)
            {
                _held.Add(key);
            }
            else
            {
                _held.Remove(key);
            }

            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, down, 90 + (int)key);
        }

        private void Tap(FlowKey key)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, true, (int)key + 1);
            _flow.Key(time, key, false, (int)key + 1);
            _flow.StepOneTick();
        }

        private void Expect(bool condition, string message)
        {
            if (!condition)
            {
                _failures.Add(message);
            }
        }
    }

    /// <summary>開始時点で解けるかを見る静的な前提検査。</summary>
    public static class Playability
    {
        public static List<string> Check(OrbitConfig config)
        {
            var failures = new List<string>();
            if (config.MaxThrustAccel * config.PlanetRadius * config.PlanetRadius <= config.Mu)
            {
                failures.Add("推力が地表重力に勝てない");
            }

            return failures;
        }
    }
}
