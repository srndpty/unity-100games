using System;
using System.Collections.Generic;
using System.Numerics;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>規則の数値。距離の単位は任意（惑星半径 100）、固定小数点は 1048576 で 1。</summary>
    [Serializable]
    public sealed class OrbitConfig
    {
        public int MissionCount = Missions.Count;

        /// <summary>惑星半径。</summary>
        public int PlanetRadius = 100;

        /// <summary>重力定数 μ（距離³/秒²）。地表重力は μ/r² = 9.8。</summary>
        public int Mu = 98000;

        /// <summary>最大推力加速度（距離/秒²）。</summary>
        public int MaxThrustAccel = 14;

        /// <summary>燃料（Δv 予算、距離/秒）。</summary>
        public int FuelDeltaV = 90;

        /// <summary>姿勢回転速度（角度単位/秒。65536 で 1 回転）。</summary>
        public int TurnRate = 8192;

        public OrbitConfig Copy() => (OrbitConfig)MemberwiseClone();

        public void Validate()
        {
            Check(MissionCount == Missions.Count, nameof(MissionCount));
            Check(PlanetRadius is >= 10 and <= 1000, nameof(PlanetRadius));
            Check(Mu is >= 1000 and <= 10000000, nameof(Mu));
            Check(MaxThrustAccel is >= 1 and <= 200, nameof(MaxThrustAccel));
            Check(FuelDeltaV is >= 10 and <= 10000, nameof(FuelDeltaV));
            Check(TurnRate is >= 256 and <= 65536, nameof(TurnRate));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(MissionCount);
            hash.Mix(PlanetRadius);
            hash.Mix(Mu);
            hash.Mix(MaxThrustAccel);
            hash.Mix(FuelDeltaV);
            hash.Mix(TurnRate);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    /// <summary>軌道要素（表示と判定用）。高度は地表から。</summary>
    public readonly struct OrbitalElements
    {
        public OrbitalElements(double periapsisAlt, double apoapsisAlt, double eccentricity, double periodSeconds)
        {
            PeriapsisAlt = periapsisAlt;
            ApoapsisAlt = apoapsisAlt;
            Eccentricity = eccentricity;
            PeriodSeconds = periodSeconds;
        }

        public double PeriapsisAlt { get; }

        public double ApoapsisAlt { get; }

        public double Eccentricity { get; }

        public double PeriodSeconds { get; }
    }

    public static class Missions
    {
        public const int Count = 3;

        public static string Name(int mission) => mission switch
        {
            0 => "低軌道投入",
            1 => "高軌道へ遷移",
            2 => "円軌道化",
            _ => throw new ArgumentOutOfRangeException(nameof(mission)),
        };

        public static string Condition(int mission) => mission switch
        {
            0 => "近点高度 20〜80、遠点高度 20〜90",
            1 => "近点高度 20 以上、遠点高度 150 以上",
            2 => "近点高度 80 以上、遠点高度 170 以下、離心率 0.05 以下",
            _ => throw new ArgumentOutOfRangeException(nameof(mission)),
        };

        public static (bool Periapsis, bool Apoapsis, bool? Eccentricity) Evaluate(
            int mission, OrbitalElements elements) => mission switch
            {
                0 => (elements.PeriapsisAlt is >= 20 and <= 80, elements.ApoapsisAlt is >= 20 and <= 90, null),
                1 => (elements.PeriapsisAlt >= 20, elements.ApoapsisAlt >= 150 && double.IsFinite(elements.ApoapsisAlt), null),
                2 => (elements.PeriapsisAlt >= 80, elements.ApoapsisAlt <= 170, elements.Eccentricity <= 0.05),
                _ => throw new ArgumentOutOfRangeException(nameof(mission)),
            };

        public static bool Satisfied(int mission, OrbitalElements elements)
        {
            var status = Evaluate(mission, elements);
            return status.Periapsis && status.Apoapsis && status.Eccentricity != false;
        }
    }

    /// <summary>1 Tick の入力意図。</summary>
    public readonly struct FlightIntent
    {
        public FlightIntent(int turn, int throttlePermille, bool thrust)
        {
            Turn = turn;
            ThrottlePermille = throttlePermille;
            Thrust = thrust;
        }

        /// <summary>-1 / 0 / 1。</summary>
        public int Turn { get; }

        public int ThrottlePermille { get; }

        public bool Thrust { get; }
    }

    /// <summary>
    /// 二体問題の数値積分。状態は固定小数点（1048576 で 1）で持ち、
    /// 速度 Verlet（シンプレクティック）で進め、誤差は軌道と時間を指定して計測する。
    /// </summary>
    public sealed class Spacecraft
    {
        public const int Scale = 1048576;
        public const int MaxRadius = 1_000_000;
        public const int MaxSpeed = 32768;
        public const int MaxTicks = int.MaxValue;

        private const int TicksPerSecond = 60;

        private readonly OrbitConfig _config;

        public Spacecraft(OrbitConfig config)
        {
            config.Validate();
            _config = config.Copy();
            X = 0;
            Y = (long)(config.PlanetRadius + 1) * Scale;
            Heading = Trig.FullTurn / 4;
            Fuel = (long)config.FuelDeltaV * Scale;
        }

        private Spacecraft(OrbitConfig config, long x, long y, long vx, long vy, int heading, long fuel, long tick)
        {
            _config = config.Copy();
            X = x;
            Y = y;
            Vx = vx;
            Vy = vy;
            Heading = heading;
            Fuel = fuel;
            Tick = tick;
        }

        public OrbitConfig Config => _config.Copy();

        public long X { get; private set; }

        public long Y { get; private set; }

        public long Vx { get; private set; }

        public long Vy { get; private set; }

        /// <summary>姿勢（65536 で 1 回転、0 = +X、反時計回り）。</summary>
        public int Heading { get; private set; }

        /// <summary>残燃料（Δv、固定小数点）。</summary>
        public long Fuel { get; private set; }

        public long Tick { get; private set; }

        public bool Crashed { get; private set; }

        public bool LimitReached { get; private set; }

        public bool Stopped => Crashed || LimitReached;

        public bool Thrusting { get; private set; }

        public double Altitude => Radius() - _config.PlanetRadius;

        public double Speed => Math.Sqrt(
            (Vx / (double)Scale * (Vx / (double)Scale)) +
            (Vy / (double)Scale * (Vy / (double)Scale)));

        public double Radius()
        {
            var x = X / (double)Scale;
            var y = Y / (double)Scale;
            return Math.Sqrt((x * x) + (y * y));
        }

        /// <summary>比エネルギー（運動＋位置）。積分の誤差計測に使う。</summary>
        public double SpecificEnergy()
        {
            var speed = Speed;
            return (speed * speed / 2) - (_config.Mu / Radius());
        }

        public OrbitalElements Elements()
        {
            var x = X / (double)Scale;
            var y = Y / (double)Scale;
            var vx = Vx / (double)Scale;
            var vy = Vy / (double)Scale;
            var r = Math.Sqrt((x * x) + (y * y));
            var energy = SpecificEnergy();
            var angularMomentum = (x * vy) - (y * vx);
            // 離心率ベクトル e = (v × h)/μ - r̂
            var ex = (vy * angularMomentum / _config.Mu) - (x / r);
            var ey = (-vx * angularMomentum / _config.Mu) - (y / r);
            var eccentricity = Math.Sqrt((ex * ex) + (ey * ey));
            if (energy >= 0)
            {
                return new OrbitalElements(-_config.PlanetRadius, double.PositiveInfinity, eccentricity, 0);
            }

            var semiMajor = -_config.Mu / (2 * energy);
            var periapsis = semiMajor * (1 - eccentricity) - _config.PlanetRadius;
            var apoapsis = semiMajor * (1 + eccentricity) - _config.PlanetRadius;
            var period = 2 * Math.PI * Math.Sqrt(
                semiMajor * semiMajor * semiMajor / _config.Mu);
            return new OrbitalElements(periapsis, apoapsis, eccentricity, period);
        }

        public void Step(FlightIntent intent)
        {
            if (Stopped)
            {
                return;
            }

            Tick++;
            Heading = Trig.Normalize(Heading + (intent.Turn * _config.TurnRate / TicksPerSecond));
            var throttle = Math.Clamp(intent.ThrottlePermille, 0, 1000);
            Thrusting = intent.Thrust && throttle > 0 && Fuel > 0;
            var thrustAccel = Thrusting
                ? (long)_config.MaxThrustAccel * Scale * throttle / 1000
                : 0;
            if (Thrusting)
            {
                var consumption = thrustAccel / TicksPerSecond;
                if (consumption > Fuel)
                {
                    thrustAccel = Fuel * TicksPerSecond;
                    consumption = Fuel;
                }

                Fuel -= consumption;
            }

            for (var sub = 0; sub < 4; sub++)
            {
                var startX = X;
                var startY = Y;
                SubStep(thrustAccel);
                if (HitSurface(startX, startY))
                {
                    Crashed = true;
                    return;
                }

                if (Radius() > MaxRadius || Speed > MaxSpeed || Tick >= MaxTicks)
                {
                    LimitReached = true;
                    return;
                }
            }
        }

        // Verlet の各更新点を結ぶ線分が地表の内側に入る最初の位置で止める。
        private bool HitSurface(long startX, long startY)
        {
            var radius = (long)_config.PlanetRadius * Scale;
            if (Math.Min(startX, X) >= radius || Math.Max(startX, X) <= -radius ||
                Math.Min(startY, Y) >= radius || Math.Max(startY, Y) <= -radius)
            {
                return false;
            }

            // ここでは各座標の絶対値は (惑星半径 + 最大移動 138) × Scale 以下。
            var dx = X - startX;
            var dy = Y - startY;
            var approach = -((startX * dx) + (startY * dy));
            if (approach <= 0)
            {
                return false;
            }

            var lengthSquared = (dx * dx) + (dy * dy);
            var radiusSquared = radius * radius;
            if (approach >= lengthSquared && (X * X) + (Y * Y) >= radiusSquared)
            {
                return false;
            }

            // 二次式の判別は整数で厳密に行う。接するだけで内側に入らない場合は飛行を続ける。
            var outside = (startX * startX) + (startY * startY) - radiusSquared;
            var discriminant = ((BigInteger)approach * approach) - ((BigInteger)lengthSquared * outside);
            if (discriminant <= 0)
            {
                return false;
            }

            var time = outside / (approach + Math.Sqrt((double)discriminant));
            X = startX + (long)Math.Round(dx * time);
            Y = startY + (long)Math.Round(dy * time);
            return true;
        }

        private void SubStep(long thrustAccel)
        {
            var (ax, ay) = Acceleration(X, Y, thrustAccel);
            var dt = Scale / (TicksPerSecond * 4);
            X += (Vx * dt / Scale) + (ax * dt * dt / (2L * Scale * Scale));
            Y += (Vy * dt / Scale) + (ay * dt * dt / (2L * Scale * Scale));
            var (ax2, ay2) = Acceleration(X, Y, thrustAccel);
            Vx += (ax + ax2) * dt / (2L * Scale);
            Vy += (ay + ay2) * dt / (2L * Scale);
        }

        /// <summary>推力なしで先読みした予測軌道の点列（表示用）。</summary>
        public List<(double X, double Y)> Predict(int steps, int sampleEvery)
        {
            var ghost = Clone();
            var points = new List<(double, double)>();
            for (var i = 0; i < steps; i++)
            {
                ghost.Step(new FlightIntent(0, 0, false));
                if (i % sampleEvery == 0 || ghost.Stopped)
                {
                    points.Add((ghost.X / (double)Scale, ghost.Y / (double)Scale));
                }

                if (ghost.Stopped)
                {
                    break;
                }
            }

            return points;
        }

        public Spacecraft Clone() =>
            new(_config, X, Y, Vx, Vy, Heading, Fuel, Tick) { Crashed = Crashed, LimitReached = LimitReached, Thrusting = Thrusting };

        public static Spacecraft Restore(
            OrbitConfig config, long x, long y, long vx, long vy, int heading, long fuel, long tick)
        {
            config.Validate();
            if (fuel < 0 || fuel > (long)config.FuelDeltaV * Scale)
            {
                throw new ArgumentOutOfRangeException(nameof(fuel));
            }

            if (tick < 0 || tick >= MaxTicks)
            {
                throw new ArgumentOutOfRangeException(nameof(tick));
            }

            if (heading < 0 || heading >= Trig.FullTurn)
            {
                throw new ArgumentOutOfRangeException(nameof(heading));
            }

            var ship = new Spacecraft(config, x, y, vx, vy, heading, fuel, tick);
            if (ship.Radius() < config.PlanetRadius || ship.Radius() > MaxRadius)
            {
                throw new ArgumentOutOfRangeException(nameof(x));
            }

            if (ship.Speed > MaxSpeed)
            {
                throw new ArgumentOutOfRangeException(nameof(vx));
            }

            if (tick == 0 && !ship.SameState(new Spacecraft(config)))
            {
                throw new ArgumentOutOfRangeException(nameof(tick));
            }

            return ship;
        }

        // Thrusting は直前の噴射の表示専用。次 Tick の計算・保存照合には使わない。
        public bool SameState(Spacecraft other) =>
            other != null && X == other.X && Y == other.Y && Vx == other.Vx && Vy == other.Vy &&
            Heading == other.Heading && Fuel == other.Fuel && Tick == other.Tick &&
            Crashed == other.Crashed && LimitReached == other.LimitReached;

        internal (long Ax, long Ay) Gravity() => Acceleration(X, Y, 0);

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Tick);
            hash.Mix(X);
            hash.Mix(Y);
            hash.Mix(Vx);
            hash.Mix(Vy);
            hash.Mix(Heading);
            hash.Mix(Fuel);
            // 停止していない機体の保存ハッシュは変えない。
            if (Stopped)
            {
                hash.Mix(Crashed ? 1 : 2);
            }

            return hash.Value;
        }

        private (long Ax, long Ay) Acceleration(long x, long y, long thrustAccel)
        {
            var r2 = checked(((x / 4096) * (x / 4096)) + ((y / 4096) * (y / 4096)));
            // q は距離の 2^8 倍。地表を通過したサブステップの終点でも中心特異点を避ける。
            // μ * 2^40 / (r² / 2^20) = μ * 2^36 / q²。分子は最大 6.88e17。
            var q = Math.Max(_config.PlanetRadius * 256L, IntegerSqrt(r2));
            var r = q * 4096;
            var gravity = checked((long)_config.Mu * (1L << 36) / (q * q));
            var ax = checked(-gravity * x / r);
            var ay = checked(-gravity * y / r);
            if (thrustAccel > 0)
            {
                ax += thrustAccel * Trig.Cos(Heading) / Trig.One;
                ay += thrustAccel * Trig.Sin(Heading) / Trig.One;
            }

            return (ax, ay);
        }

        internal static long IntegerSqrt(long value)
        {
            if (value <= 0)
            {
                return 0;
            }

            var root = (long)Math.Sqrt((double)value);
            while ((root + 1) * (root + 1) <= value)
            {
                root++;
            }

            while (root * root > value)
            {
                root--;
            }

            return root;
        }
    }
}
