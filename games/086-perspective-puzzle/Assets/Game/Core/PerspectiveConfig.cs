using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>規則の数値。長さは整数単位（1 m = 4096）、速さは 1 Tick（1/60 秒）あたり。</summary>
    [Serializable]
    public sealed class PerspectiveConfig
    {
        public const int TickRate = 60;

        /// <summary>座標の絶対値の上限（64 m）。保持の厳密解の積が long に収まる範囲。</summary>
        public const int CoordinateLimit = 64 * Vec3i.Meter;

        /// <summary>歩く速さ（4.6 m/s）。</summary>
        public int WalkSpeed = 314;

        /// <summary>跳ぶ初速（6.9 m/s、高さ約 1.3 m）。</summary>
        public int JumpSpeed = 470;

        /// <summary>重力（18 m/s²）。</summary>
        public int Gravity = 20;

        /// <summary>落ちる速さの上限（30 m/s）。</summary>
        public int MaxFallSpeed = 2048;

        /// <summary>体の半幅（0.3 m）。</summary>
        public int BodyHalfWidth = 1229;

        /// <summary>体の高さ（1.7 m）。</summary>
        public int BodyHeight = 6963;

        /// <summary>目の高さ（1.55 m）。</summary>
        public int EyeHeight = 6349;

        /// <summary>掴める距離（20 m）。</summary>
        public int GrabReach = 20 * Vec3i.Meter;

        /// <summary>保持の手前の限界（0.5 m）。</summary>
        public int NearDistance = 2048;

        /// <summary>保持の奥の限界（40 m）。</summary>
        public int FarDistance = 40 * Vec3i.Meter;

        /// <summary>箱の半辺の下限（0.1 m）。</summary>
        public int MinHalf = 410;

        /// <summary>箱の半辺の上限（2 m）。</summary>
        public int MaxHalf = 2 * Vec3i.Meter;

        public PerspectiveConfig Clone() => (PerspectiveConfig)MemberwiseClone();

        /// <summary>規則として成り立たない値の理由。空なら有効。</summary>
        public IReadOnlyList<string> Validate()
        {
            List<string> errors = new();
            Positive(errors, nameof(WalkSpeed), WalkSpeed);
            Positive(errors, nameof(JumpSpeed), JumpSpeed);
            Positive(errors, nameof(Gravity), Gravity);
            Positive(errors, nameof(MaxFallSpeed), MaxFallSpeed);
            Positive(errors, nameof(BodyHalfWidth), BodyHalfWidth);
            Positive(errors, nameof(BodyHeight), BodyHeight);
            Positive(errors, nameof(EyeHeight), EyeHeight);
            Positive(errors, nameof(GrabReach), GrabReach);
            Positive(errors, nameof(NearDistance), NearDistance);
            Positive(errors, nameof(MinHalf), MinHalf);
            if (WalkSpeed > Vec3i.Meter / 4)
            {
                errors.Add($"{nameof(WalkSpeed)} は 1 Tick あたり 0.25 m 以下にしてください。");
            }

            if (JumpSpeed > Vec3i.Meter / 4 || MaxFallSpeed > Vec3i.Meter)
            {
                errors.Add($"{nameof(JumpSpeed)} は 0.25 m、{nameof(MaxFallSpeed)} は 1 m（1 Tick あたり）以下にしてください。");
            }

            if (EyeHeight >= BodyHeight)
            {
                errors.Add($"{nameof(EyeHeight)} は {nameof(BodyHeight)} より低くしてください。");
            }

            if (BodyHeight > 4 * Vec3i.Meter || BodyHalfWidth > Vec3i.Meter)
            {
                errors.Add("体の大きさが大きすぎます。");
            }

            if (MinHalf >= MaxHalf)
            {
                errors.Add($"{nameof(MinHalf)} は {nameof(MaxHalf)} より小さくしてください。");
            }

            if (MaxHalf > 4 * Vec3i.Meter)
            {
                errors.Add($"{nameof(MaxHalf)} は 4 m 以下にしてください。");
            }

            if (NearDistance >= FarDistance)
            {
                errors.Add($"{nameof(NearDistance)} は {nameof(FarDistance)} より小さくしてください。");
            }

            // 保持の厳密解は N·s0·(座標の差) を long で計算する：2^14 · 2^18 · 2^19 ＜ 2^63。
            if (FarDistance > CoordinateLimit * 4)
            {
                errors.Add($"{nameof(FarDistance)} は 256 m 以下にしてください。");
            }

            if (GrabReach > FarDistance)
            {
                errors.Add($"{nameof(GrabReach)} は {nameof(FarDistance)} 以下にしてください。");
            }

            return errors;
        }

        public void ThrowIfInvalid()
        {
            var errors = Validate();
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" / ", errors));
            }
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(WalkSpeed);
            hash.Mix(JumpSpeed);
            hash.Mix(Gravity);
            hash.Mix(MaxFallSpeed);
            hash.Mix(BodyHalfWidth);
            hash.Mix(BodyHeight);
            hash.Mix(EyeHeight);
            hash.Mix(GrabReach);
            hash.Mix(NearDistance);
            hash.Mix(FarDistance);
            hash.Mix(MinHalf);
            hash.Mix(MaxHalf);
        }

        private static void Positive(List<string> errors, string name, int value)
        {
            if (value <= 0)
            {
                errors.Add($"{name} は正の値にしてください。");
            }
        }
    }
}
