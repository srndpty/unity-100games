using System;
using Game.Core;

namespace Game.App
{
    /// <summary>達成瞬間の楕円を離心近点角でたどる。演出の周回速度は実際の公転周期と独立。</summary>
    public sealed class VictoryLap
    {
        private readonly double _x;
        private readonly double _y;
        private readonly double _ax;
        private readonly double _ay;
        private readonly double _bx;
        private readonly double _by;
        private readonly int _duration;
        private int _elapsed;

        internal VictoryLap(Spacecraft ship, int duration)
        {
            _duration = duration;
            _x = ship.X / (double)Spacecraft.Scale;
            _y = ship.Y / (double)Spacecraft.Scale;
            var vx = ship.Vx / (double)Spacecraft.Scale;
            var vy = ship.Vy / (double)Spacecraft.Scale;
            var radius = ship.Radius();
            var speedSquared = -2 * ship.SpecificEnergy();
            var semiMajor = ship.Config.Mu / speedSquared;
            // 達成位置を角度の原点に取る。B は接線方向、A は楕円中心から達成位置へのベクトル。
            var radial = ((_x * vx) + (_y * vy)) / speedSquared;
            _ax = (_x * semiMajor / radius) - (vx * radial);
            _ay = (_y * semiMajor / radius) - (vy * radial);
            _bx = vx * radius / Math.Sqrt(speedSquared);
            _by = vy * radius / Math.Sqrt(speedSquared);
        }

        public bool Complete { get; private set; }

        public double Phase => _elapsed / (double)_duration;

        public (double X, double Y) Point(double phase)
        {
            var angle = phase * 2 * Math.PI;
            var c = Math.Cos(angle) - 1;
            var s = Math.Sin(angle);
            return (_x + (_ax * c) + (_bx * s), _y + (_ay * c) + (_by * s));
        }

        internal void Advance()
        {
            if (++_elapsed == _duration)
            {
                _elapsed = 0;
                Complete = true;
            }
        }
    }
}
