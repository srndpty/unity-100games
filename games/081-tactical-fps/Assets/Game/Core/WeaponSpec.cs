using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>武器 3 種の識別子。</summary>
    public enum WeaponId
    {
        Pistol = 0,
        Smg = 1,
        Rifle = 2,
    }

    /// <summary>反動パターンの 1 発あたりのピッチ（上向き正）・ヨー（左向き正）キック量（Trig 角度単位）。</summary>
    public readonly struct RecoilKick : IEquatable<RecoilKick>
    {
        public RecoilKick(int pitchKick, int yawKick)
        {
            PitchKick = pitchKick;
            YawKick = yawKick;
        }

        public int PitchKick { get; }

        public int YawKick { get; }

        public static bool operator ==(RecoilKick left, RecoilKick right) => left.Equals(right);

        public static bool operator !=(RecoilKick left, RecoilKick right) => !left.Equals(right);

        public bool Equals(RecoilKick other) => PitchKick == other.PitchKick && YawKick == other.YawKick;

        public override bool Equals(object? obj) => obj is RecoilKick other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PitchKick, YawKick);
    }

    /// <summary>1 種類の銃の静的仕様。設定検証後に不変データとして扱う。</summary>
    public sealed class WeaponSpec
    {
        private readonly RecoilKick[] _pattern;

        public WeaponSpec(
            WeaponId id,
            int price,
            bool fullAuto,
            int fireIntervalTicks,
            int magazineSize,
            int initialReserveAmmo,
            bool infiniteReserve,
            int reloadTicks,
            int bodyDamage,
            int headDamage,
            int maxRangeUnits,
            int baseSpreadAngle,
            int moveSpreadPenaltyAngle,
            int walkSpreadPenaltyAngle,
            int recoilRecoveryPerTick,
            int maxRecoilPitch,
            int maxRecoilYaw,
            RecoilKick[] recoilPattern)
        {
            Id = id;
            Price = price;
            FullAuto = fullAuto;
            FireIntervalTicks = fireIntervalTicks;
            MagazineSize = magazineSize;
            InitialReserveAmmo = initialReserveAmmo;
            InfiniteReserve = infiniteReserve;
            ReloadTicks = reloadTicks;
            BodyDamage = bodyDamage;
            HeadDamage = headDamage;
            MaxRangeUnits = maxRangeUnits;
            BaseSpreadAngle = baseSpreadAngle;
            MoveSpreadPenaltyAngle = moveSpreadPenaltyAngle;
            WalkSpreadPenaltyAngle = walkSpreadPenaltyAngle;
            RecoilRecoveryPerTick = recoilRecoveryPerTick;
            MaxRecoilPitch = maxRecoilPitch;
            MaxRecoilYaw = maxRecoilYaw;
            _pattern = recoilPattern ?? throw new ArgumentNullException(nameof(recoilPattern));
            RecoilPattern = Array.AsReadOnly(_pattern);
        }

        public WeaponId Id { get; }

        public int Price { get; }

        public bool FullAuto { get; }

        public int FireIntervalTicks { get; }

        public int MagazineSize { get; }

        public int InitialReserveAmmo { get; }

        public bool InfiniteReserve { get; }

        public int ReloadTicks { get; }

        public int BodyDamage { get; }

        public int HeadDamage { get; }

        public int MaxRangeUnits { get; }

        public int BaseSpreadAngle { get; }

        public int MoveSpreadPenaltyAngle { get; }

        public int WalkSpreadPenaltyAngle { get; }

        public int RecoilRecoveryPerTick { get; }

        public int MaxRecoilPitch { get; }

        public int MaxRecoilYaw { get; }

        public IReadOnlyList<RecoilKick> RecoilPattern { get; }

        public RecoilKick KickForShot(int consecutiveShotIndex)
        {
            if (_pattern.Length == 0) { return default; }
            var clamped = consecutiveShotIndex < 0 ? 0 : Math.Min(consecutiveShotIndex, _pattern.Length - 1);
            return _pattern[clamped];
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix((int)Id);
            hash.Mix(Price);
            hash.Mix(FullAuto);
            hash.Mix(FireIntervalTicks);
            hash.Mix(MagazineSize);
            hash.Mix(InitialReserveAmmo);
            hash.Mix(InfiniteReserve);
            hash.Mix(ReloadTicks);
            hash.Mix(BodyDamage);
            hash.Mix(HeadDamage);
            hash.Mix(MaxRangeUnits);
            hash.Mix(BaseSpreadAngle);
            hash.Mix(MoveSpreadPenaltyAngle);
            hash.Mix(WalkSpreadPenaltyAngle);
            hash.Mix(RecoilRecoveryPerTick);
            hash.Mix(MaxRecoilPitch);
            hash.Mix(MaxRecoilYaw);
            hash.Mix(_pattern.Length);
            for (var i = 0; i < _pattern.Length; i++)
            {
                hash.Mix(_pattern[i].PitchKick);
                hash.Mix(_pattern[i].YawKick);
            }
        }
    }

    /// <summary>射撃時の反動蓄積状態。連射で積み上がり、毎 Tick 減衰して 0 へ戻る。</summary>
    public struct RecoilState
    {
        public int PitchOffset { get; private set; }

        public int YawOffset { get; private set; }

        public int ConsecutiveShots { get; private set; }

        public int DecayDelayTicks { get; private set; }

        public void Reset()
        {
            PitchOffset = 0;
            YawOffset = 0;
            ConsecutiveShots = 0;
            DecayDelayTicks = 0;
        }

        /// <summary>1 発撃った後の反動を蓄積する。</summary>
        public void ApplyShot(WeaponSpec spec)
        {
            if (spec == null) { throw new ArgumentNullException(nameof(spec)); }
            var kick = spec.KickForShot(ConsecutiveShots);
            PitchOffset = Clamp(PitchOffset + kick.PitchKick, -spec.MaxRecoilPitch, spec.MaxRecoilPitch);
            YawOffset = Clamp(YawOffset + kick.YawKick, -spec.MaxRecoilYaw, spec.MaxRecoilYaw);
            ConsecutiveShots = Math.Min(ConsecutiveShots + 1, 64);
            DecayDelayTicks = Math.Max(spec.FireIntervalTicks + 2, 6);
        }

        /// <summary>1 Tick 分の反動回復を進める。</summary>
        public void Tick(WeaponSpec spec)
        {
            if (spec == null) { throw new ArgumentNullException(nameof(spec)); }
            if (DecayDelayTicks > 0)
            {
                DecayDelayTicks--;
                return;
            }

            PitchOffset = MoveTowardZero(PitchOffset, spec.RecoilRecoveryPerTick);
            YawOffset = MoveTowardZero(YawOffset, spec.RecoilRecoveryPerTick);
            if (PitchOffset == 0 && YawOffset == 0)
            {
                ConsecutiveShots = 0;
            }
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(PitchOffset);
            hash.Mix(YawOffset);
            hash.Mix(ConsecutiveShots);
            hash.Mix(DecayDelayTicks);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) { return min; }
            if (value > max) { return max; }
            return value;
        }

        private static int MoveTowardZero(int value, int step)
        {
            if (value > 0) { return Math.Max(0, value - step); }
            if (value < 0) { return Math.Min(0, value + step); }
            return 0;
        }
    }
}
