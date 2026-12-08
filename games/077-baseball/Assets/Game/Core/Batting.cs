using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>打球の種類（上下の角度で分ける）。</summary>
    public enum BattedKind
    {
        /// <summary>角度 <see cref="SwingJudge.LinerFrom"/> 度より下：地面を転がる。</summary>
        Grounder,

        /// <summary><see cref="SwingJudge.LinerFrom"/> 度以上 <see cref="SwingJudge.FlyFrom"/> 度より下：低い弾道。</summary>
        Liner,

        /// <summary><see cref="SwingJudge.FlyFrom"/> 度以上：高く上がる。</summary>
        Fly,
    }

    /// <summary>スイングの判定の結果。当たらなければ <see cref="Hit"/> が false。</summary>
    public readonly struct SwingResult
    {
        public SwingResult(bool hit, int timing, long distance, int launch, int spray, int quality, int exitSpeed)
        {
            Hit = hit;
            Timing = timing;
            Distance = distance;
            Launch = launch;
            Spray = spray;
            Quality = quality;
            ExitSpeed = exitSpeed;
        }

        public bool Hit { get; }

        /// <summary>時機のずれ（当たる Tick − 通過の Tick。負なら早い）。</summary>
        public int Timing { get; }

        /// <summary>通過点とカーソルの中心の距離（mm、切り上げ）。</summary>
        public long Distance { get; }

        /// <summary>上下の角度（度、ばらつきの前）。</summary>
        public int Launch { get; }

        /// <summary>左右の角度（度、+Y から +X へ。負なら三塁側、ばらつきの前）。</summary>
        public int Spray { get; }

        /// <summary>当たりのよさ（0〜1000）。</summary>
        public int Quality { get; }

        /// <summary>打球の速さ（mm/Tick）。</summary>
        public int ExitSpeed { get; }

        public BattedKind Kind => SwingJudge.KindOf(Launch);

        public override string ToString() => Hit ? $"当たり 時機 {Timing} 距離 {Distance} 角度 {Launch} 向き {Spray} 質 {Quality} 速さ {ExitSpeed}" : $"空振り 時機 {Timing} 距離 {Distance}";
    }

    /// <summary>
    /// 打撃の判定（純粋関数）。当たるのは、時機のずれが窓の中（|ずれ| ≤ <see cref="BallConfig.TimingWindow"/>）で、
    /// 通過点とカーソルの中心の距離がカーソルの半径以下（ちょうど端は当たり）のとき。
    /// 上下のずれ（通過点 − カーソルの中心、+なら球が上）で上下の角度、時機のずれで左右の角度（早い ＝ 三塁側へ引っ張る）、
    /// 両方の小ささとパワーで打球の速さが決まる。
    /// </summary>
    public static class SwingJudge
    {
        public const int LinerFrom = 8;

        public const int FlyFrom = 25;

        public static BattedKind KindOf(int launch) => launch < LinerFrom ? BattedKind.Grounder : launch < FlyFrom ? BattedKind.Liner : BattedKind.Fly;

        public static SwingResult Judge(BallConfig config, BatterData batter, Vec2i arrival, Vec2i cursor, int timing)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var radius = config.CursorRadius(batter.Meet);
            var distance = IntMath.SqrtCeiling(Vec2i.DistanceSquared(arrival, cursor));
            var absTiming = Math.Abs((long)timing);
            if (absTiming > config.TimingWindow || distance > radius) { return new SwingResult(false, timing, distance, 0, 0, 0, 0); }

            // 中心・ちょうどの時機に近いほど寛容に（2 乗で減る）。
            var placeQuality = 1000 - (distance * distance * 1000 / ((radius + 1L) * (radius + 1L)));
            var timeQuality = 1000 - (absTiming * absTiming * 1000 / ((config.TimingWindow + 1L) * (config.TimingWindow + 1L)));
            var quality = (int)(placeQuality * timeQuality / 1000);
            var launch = config.LaunchBase + (int)((arrival.Y - (long)cursor.Y) * config.LaunchPerRadius / radius);
            var spray = (int)(timing * (long)config.SprayPerTick);
            var max = config.ExitSpeedMax(batter.Power);
            var exit = config.ExitSpeedMin + (int)((long)(max - config.ExitSpeedMin) * quality / 1000);
            return new SwingResult(true, timing, distance, launch, spray, quality, exit);
        }
    }

    /// <summary>
    /// 打球の軌跡（Tick ごとの地面の点と高さ）。本塁から高さ <see cref="FieldLayout.ContactHeight"/> で、向き <see cref="Spray"/> の直線の上を進む。
    /// 空中は半陰的オイラー（速さに重力を足してから位置）で、高さが 0 以下になった Tick に地面に着く（ちょうど 0 も着地、024）。
    /// 着いたら（フライ・ライナーは横の速さを <see cref="BallConfig.BouncePercent"/> ％にして）転がり、減速して止まる。
    /// 空中で柵を越えたとき柵より高ければ本塁打、低ければ柵で止まる。転がって柵に着いても止まる。
    /// 長さは 1 mm の 1000 分の 1 で計算する（Mono と .NET で同じ値）。ファウルは <see cref="BallConfig.FoulShowTicks"/> まで。
    /// </summary>
    public sealed class BattedBall
    {
        /// <summary>軌跡の長さの上限（Tick）。止まらなくてもここで止まったとみなす。</summary>
        public const int MaxTicks = 900;

        private readonly Vec2i[] _ground;
        private readonly int[] _height;

        private BattedBall(int exitSpeed, int launch, int spray, bool fair, Vec2i[] ground, int[] height, int landTick, bool homeRun)
        {
            ExitSpeed = exitSpeed;
            Launch = launch;
            Spray = spray;
            Fair = fair;
            _ground = ground;
            _height = height;
            LandTick = landTick;
            HomeRun = homeRun;
        }

        public int ExitSpeed { get; }

        public int Launch { get; }

        public int Spray { get; }

        public BattedKind Kind => SwingJudge.KindOf(Launch);

        public bool Fair { get; }

        /// <summary>最初に地面に着いた Tick（着かなければ -1）。</summary>
        public int LandTick { get; }

        /// <summary>柵を越えた（軌跡は越えた Tick で終わる）。</summary>
        public bool HomeRun { get; }

        /// <summary>軌跡の Tick の数（最後の点で止まる・柵を越える）。</summary>
        public int Length => _ground.Length;

        public Vec2i GroundAt(int tick) => _ground[Math.Min(tick, _ground.Length - 1)];

        public int HeightAt(int tick) => _height[Math.Min(tick, _height.Length - 1)];

        /// <summary>その Tick に空中にいるか（着地の前）。</summary>
        public bool Airborne(int tick) => LandTick < 0 || tick < LandTick;

        public static BattedBall Fly(BallConfig config, int exitSpeed, int launch, int spray)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (exitSpeed < 0 || exitSpeed > BallConfig.MaxSpeed) { throw new ArgumentOutOfRangeException(nameof(exitSpeed)); }
            const long Milli = 1000;
            var launchAngle = Degrees(launch);
            var sprayAngle = Degrees(spray);
            long vh = (long)exitSpeed * Trig.Cos(launchAngle) * Milli / Trig.One;
            long vz = (long)exitSpeed * Trig.Sin(launchAngle) * Milli / Trig.One;
            long dirX = Trig.Sin(sprayAngle);
            long dirY = Trig.Cos(sprayAngle);
            if (vh < 0) { vh = 0; }
            var fair = Math.Abs(dirX) <= dirY;
            var limit = fair ? MaxTicks : Math.Max(1, config.FoulShowTicks + 1);
            long distance = 0;
            long height = FieldLayout.ContactHeight * Milli;
            long fence = FieldLayout.FenceDistance * Milli;
            var airborne = true;
            var landTick = -1;
            var homeRun = false;
            var ground = new List<Vec2i>();
            var heights = new List<int>();

            Vec2i Point(long d) => new((int)(d * dirX / Trig.One / Milli), (int)(d * dirY / Trig.One / Milli));
            void Record(long d, long h)
            {
                ground.Add(Point(d));
                heights.Add((int)(h / Milli));
            }

            Record(distance, height);
            for (var tick = 1; tick < limit; tick++)
            {
                if (airborne)
                {
                    vz -= config.GravityMilli;
                    distance += vh;
                    height += vz;
                    if (fair && distance >= fence)
                    {
                        // 柵の位置での高さ：この Tick の中を直線で補間する。
                        var over = height - ((distance - fence) * vz / Math.Max(1, vh));
                        if (over > FieldLayout.FenceHeight * Milli)
                        {
                            Record(distance, Math.Max(0, height));
                            homeRun = true;
                            break;
                        }

                        Record(fence - Milli, 0);
                        landTick = landTick < 0 ? tick : landTick;
                        break;
                    }

                    if (height <= 0)
                    {
                        height = 0;
                        airborne = false;
                        landTick = tick;
                        if (SwingJudge.KindOf(launch) != BattedKind.Grounder) { vh = vh * config.BouncePercent / 100; }
                    }

                    Record(distance, height);
                    continue;
                }

                if (vh <= 0) { break; }
                distance += vh;
                vh -= config.RollDecelMilli;
                if (fair && distance >= fence)
                {
                    Record(fence - Milli, 0);
                    break;
                }

                Record(distance, 0);
            }

            return new BattedBall(exitSpeed, launch, spray, fair, ground.ToArray(), heights.ToArray(), landTick, homeRun);
        }

        private static int Degrees(int degrees) => (int)((long)degrees * Trig.FullTurn / 360);
    }
}
