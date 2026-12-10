using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 整数解析ハイトフィールド。
    /// 任意のコース座標 (x, z) に対する雪面高さと正規化法線（Q14）を決定論的に評価する。
    /// Unity の 3D コースメッシュも同一の <see cref="SampleHeight"/> から生成する。
    /// </summary>
    public sealed class SlopeSurface
    {
        private const int GradientStep = 128; // 約 3.1cm
        private const int BankCurvaturePermille = 220; // 端で滑らかにせり上がる係数
        private const int KickerSideTaper = Vec3i.Meter; // キッカー横端の 1m テーパー

        // 勾配（千分率、負が下り）。Z の各区間境界（メートル）。
        private static readonly int[] _sectionEndMeters = { 60, 160, 280, 400, 480, 560 };
        private static readonly int[] _sectionSlopePermille = { -180, -260, -340, -280, -140, -40 };

        private readonly SnowboardRules _rules;
        private readonly int[] _sectionStartZ;
        private readonly int[] _sectionStartHeight;

        public SlopeSurface(SnowboardRules rules)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));

            _sectionStartZ = new int[_sectionEndMeters.Length];
            _sectionStartHeight = new int[_sectionEndMeters.Length];

            var z = 0;
            var h = 0;
            for (var i = 0; i < _sectionEndMeters.Length; i++)
            {
                _sectionStartZ[i] = z;
                _sectionStartHeight[i] = h;
                var nextZ = _sectionEndMeters[i] * Vec3i.Meter;
                var dz = nextZ - z;
                h += IntMath.RoundDiv((long)dz * _sectionSlopePermille[i], 1000);
                z = nextZ;
            }
        }

        /// <summary>指定座標 (x, z) の雪面高さを返す（<see cref="Vec3i.Meter"/> = 4096 単位）。</summary>
        public int SampleHeight(int x, int z) =>
            SampleBaseHeight(z) + SampleBankHeight(x) + SampleKickerHeight(x, z);

        /// <summary>キッカーを除くベース雪面＋バンクの高さ。</summary>
        public int SampleBaseAndBankHeight(int x, int z) =>
            SampleBaseHeight(z) + SampleBankHeight(x);

        /// <summary>指定座標がキッカー上（ランプ範囲内）にあるか。</summary>
        public bool IsOnKicker(int x, int z) => FindKickerIndex(x, z) >= 0;

        /// <summary>指定座標がキッカーのリップ付近（終端 2.5m 以内）にあるか。</summary>
        public bool IsNearKickerLip(int x, int z)
        {
            var idx = FindKickerIndex(x, z);
            if (idx < 0)
            {
                return false;
            }

            var kicker = _rules.Kickers[idx];
            return z >= kicker.LipZ - (Vec3i.Meter * 3);
        }

        /// <summary>
        /// 指定座標 (x, z) における雪面の正規化法線ベクトル（Q14、長さ 16384）を返す。
        /// キッカーのリップ段差を跨ぐ場合は片側差分を用い、崖を法線に混ぜない。
        /// </summary>
        public Vec3i SampleNormal(int x, int z)
        {
            var hx0 = SampleHeight(x - GradientStep, z);
            var hx1 = SampleHeight(x + GradientStep, z);
            long dhDxNum = hx1 - hx0;
            long dhDxDen = GradientStep * 2L;

            long dhDzNum;
            long dhDzDen;
            var onKicker = FindKickerIndex(x, z);
            if (onKicker >= 0)
            {
                var kicker = _rules.Kickers[onKicker];
                if (z + GradientStep > kicker.LipZ)
                {
                    // リップ直前：後ろ側（ランプ側）の片側差分
                    var hz0 = SampleHeight(x, z - GradientStep);
                    var hz1 = SampleHeight(x, z);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep;
                }
                else if (z - GradientStep < kicker.StartZ)
                {
                    // ランプ入口：前側の片側差分
                    var hz0 = SampleHeight(x, z);
                    var hz1 = SampleHeight(x, z + GradientStep);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep;
                }
                else
                {
                    var hz0 = SampleHeight(x, z - GradientStep);
                    var hz1 = SampleHeight(x, z + GradientStep);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep * 2L;
                }
            }
            else
            {
                // リップ直後で後ろがキッカーだった場合は前側の片側差分を使う
                if (FindKickerIndex(x, z - GradientStep) >= 0)
                {
                    var hz0 = SampleHeight(x, z);
                    var hz1 = SampleHeight(x, z + GradientStep);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep;
                }
                else if (FindKickerIndex(x, z + GradientStep) >= 0)
                {
                    var hz0 = SampleHeight(x, z - GradientStep);
                    var hz1 = SampleHeight(x, z);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep;
                }
                else
                {
                    var hz0 = SampleHeight(x, z - GradientStep);
                    var hz1 = SampleHeight(x, z + GradientStep);
                    dhDzNum = hz1 - hz0;
                    dhDzDen = GradientStep * 2L;
                }
            }

            // 勾配 (gx, gz) を Q14 に換算して (-gx, NormalOne, -gz) を正規化
            var gx = IntMath.RoundDiv(dhDxNum * Vec3i.NormalOne, dhDxDen);
            var gz = IntMath.RoundDiv(dhDzNum * Vec3i.NormalOne, dhDzDen);
            return Vec3i.NormalizeQ14(-gx, Vec3i.NormalOne, -gz, Vec3i.UpNormal);
        }

        /// <summary>
        /// 斜面法線 <paramref name="normal"/>（Q14）から重力推進力ベクトル（斜面接線射影）を近似算出する。
        /// <c>g_parallel = g - (g · n) n</c>。
        /// </summary>
        public static Vec3i ComputeSlopeGravityForce(Vec3i normal, int gravityPerTick)
        {
            const long q = Vec3i.NormalOne;
            const long q2 = q * q;

            // g = (0, -g, 0), g · n = -g * ny
            // g_parallel = (g * ny * nx / Q^2, g * (ny^2 - Q^2) / Q^2, g * ny * nz / Q^2)
            long g = gravityPerTick;
            long nx = normal.X;
            long ny = normal.Y;
            long nz = normal.Z;

            var fx = IntMath.RoundDiv(g * ny * nx, q2);
            var fy = IntMath.RoundDiv(g * ((ny * ny) - q2), q2);
            var fz = IntMath.RoundDiv(g * ny * nz, q2);
            return new Vec3i(fx, fy, fz);
        }

        private int SampleBaseHeight(int z)
        {
            if (z <= 0)
            {
                return IntMath.RoundDiv((long)z * _sectionSlopePermille[0], 1000);
            }

            for (var i = 0; i < _sectionEndMeters.Length; i++)
            {
                var endZ = _sectionEndMeters[i] * Vec3i.Meter;
                if (z <= endZ || i == _sectionEndMeters.Length - 1)
                {
                    var dz = z - _sectionStartZ[i];
                    return _sectionStartHeight[i] + IntMath.RoundDiv((long)dz * _sectionSlopePermille[i], 1000);
                }
            }

            return 0;
        }

        private int SampleBankHeight(int x)
        {
            var absX = Math.Abs(x);
            if (absX <= _rules.FlatHalfWidth)
            {
                return 0;
            }

            long d = absX - _rules.FlatHalfWidth;
            // h = BankCurvaturePermille / 1000 * d^2 / Meter
            return IntMath.RoundDiv(d * d * BankCurvaturePermille, (long)Vec3i.Meter * 1000);
        }

        private int SampleKickerHeight(int x, int z)
        {
            var idx = FindKickerIndex(x, z);
            if (idx < 0)
            {
                return 0;
            }

            var kicker = _rules.Kickers[idx];
            long len = kicker.LipZ - kicker.StartZ;
            if (len <= 0)
            {
                return 0;
            }

            long dz = z - kicker.StartZ;
            // 二次曲線ランプ：Height * (dz / len)^2
            var rampHeight = IntMath.RoundDiv((long)kicker.Height * dz * dz, len * len);

            // 横端のテーパー
            var distFromCenter = Math.Abs(x - kicker.CenterX);
            var flatHalf = kicker.HalfWidth - KickerSideTaper;
            if (distFromCenter <= flatHalf || KickerSideTaper <= 0)
            {
                return rampHeight;
            }

            var remain = kicker.HalfWidth - distFromCenter;
            return remain <= 0 ? 0 : IntMath.RoundDiv((long)rampHeight * remain, KickerSideTaper);
        }

        private int FindKickerIndex(int x, int z)
        {
            var kickers = _rules.Kickers;
            for (var i = 0; i < kickers.Count; i++)
            {
                var k = kickers[i];
                if (z >= k.StartZ && z <= k.LipZ && Math.Abs(x - k.CenterX) <= k.HalfWidth)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
