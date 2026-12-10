using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// タクティカル FPS の設定一式。Unity のシリアライズに対応するため公開フィールドで保持し、
    /// <see cref="Validate"/> で全値域・不変条件を検証してから <see cref="TacticalRules"/> を構築する。
    /// </summary>
    [Serializable]
    public sealed class TacticalConfig
    {
        public int TicksPerSecond = 60;

        public int RoundsToWin = 2;

        public int BuyPhaseTicks = 480; // 8 秒

        public int CombatTimeLimitTicks = 3600; // 60 秒

        public int RoundEndTicks = 120; // 2 秒

        public int StartingCredits = 800;

        public int WinRoundReward = 1500;

        public int LoseRoundReward = 1100;

        public int KillReward = 200;

        public int MaxCredits = 10000;

        public int PlayerMaxHp = 100;

        public int PlayerMoveSpeedUnitsPerTick = 18; // 約 4.2 m/s

        public int PlayerWalkSpeedUnitsPerTick = 10; // 約 2.3 m/s

        public int PlayerBodyHalfWidth = 64; // 0.25m

        public int PlayerEyeHeight = 410; // 1.60m

        public int EnemyMaxHp = 100;

        public int EnemyMoveSpeedUnitsPerTick = 13; // 約 3.0 m/s

        public int EnemyVisionRangeUnits = 3584; // 14m

        public int EnemyVisionHalfAngle = 10012; // 約 55 度（全角 110 度）

        public int EnemyReactionTicks = 18; // 0.30 秒

        public int EnemyFireIntervalTicks = 16;

        public int EnemyBurstLength = 3;

        public int EnemyBurstCooldownTicks = 28;

        public int EnemyShotDamage = 14;

        public int EnemyShotSpreadAngle = 520; // 約 2.8 度

        public int EnemyMagazineSize = 18;

        public int EnemyReloadTicks = 110;

        public int GunshotHearingRangeUnits = 3840; // 15m

        public int FootstepHearingRangeUnits = 1280; // 5m

        // 武器 3 種の主要パラメータ（Inspector から調整可能）
        public int PistolPrice;

        public int PistolBodyDamage = 28;

        public int PistolHeadDamage = 70;

        public int PistolFireIntervalTicks = 14;

        public int PistolMagazineSize = 12;

        public int PistolReloadTicks = 75;

        public int SmgPrice = 1000;

        public int SmgBodyDamage = 20;

        public int SmgHeadDamage = 48;

        public int SmgFireIntervalTicks = 6;

        public int SmgMagazineSize = 24;

        public int SmgReserveAmmo = 72;

        public int SmgReloadTicks = 105;

        public int RiflePrice = 2200;

        public int RifleBodyDamage = 36;

        public int RifleHeadDamage = 100;

        public int RifleFireIntervalTicks = 8;

        public int RifleMagazineSize = 20;

        public int RifleReserveAmmo = 60;

        public int RifleReloadTicks = 120;

        public static TacticalConfig CreateDefault() => new();

        public TacticalConfig Clone() => (TacticalConfig)MemberwiseClone();

        public TacticalRules BuildRules()
        {
            Validate();
            var weapons = new[]
            {
                new WeaponSpec(
                    WeaponId.Pistol,
                    PistolPrice,
                    fullAuto: false,
                    PistolFireIntervalTicks,
                    PistolMagazineSize,
                    initialReserveAmmo: 0,
                    infiniteReserve: true,
                    PistolReloadTicks,
                    PistolBodyDamage,
                    PistolHeadDamage,
                    maxRangeUnits: 6144,
                    baseSpreadAngle: 90,
                    moveSpreadPenaltyAngle: 280,
                    walkSpreadPenaltyAngle: 90,
                    recoilRecoveryPerTick: 65,
                    maxRecoilPitch: 700,
                    maxRecoilYaw: 280,
                    new[]
                    {
                        new RecoilKick(110, 0),
                        new RecoilKick(125, 30),
                        new RecoilKick(135, -35),
                        new RecoilKick(140, 40),
                    }),
                new WeaponSpec(
                    WeaponId.Smg,
                    SmgPrice,
                    fullAuto: true,
                    SmgFireIntervalTicks,
                    SmgMagazineSize,
                    SmgReserveAmmo,
                    infiniteReserve: false,
                    SmgReloadTicks,
                    SmgBodyDamage,
                    SmgHeadDamage,
                    maxRangeUnits: 5120,
                    baseSpreadAngle: 180,
                    moveSpreadPenaltyAngle: 340,
                    walkSpreadPenaltyAngle: 130,
                    recoilRecoveryPerTick: 48,
                    maxRecoilPitch: 1800,
                    maxRecoilYaw: 1400,
                    new[]
                    {
                        new RecoilKick(150, 0),
                        new RecoilKick(170, 120),
                        new RecoilKick(190, -180),
                        new RecoilKick(200, 220),
                        new RecoilKick(180, -240),
                        new RecoilKick(170, 260),
                        new RecoilKick(160, -250),
                        new RecoilKick(160, 230),
                    }),
                new WeaponSpec(
                    WeaponId.Rifle,
                    RiflePrice,
                    fullAuto: true,
                    RifleFireIntervalTicks,
                    RifleMagazineSize,
                    RifleReserveAmmo,
                    infiniteReserve: false,
                    RifleReloadTicks,
                    RifleBodyDamage,
                    RifleHeadDamage,
                    maxRangeUnits: 7168,
                    baseSpreadAngle: 45,
                    moveSpreadPenaltyAngle: 820,
                    walkSpreadPenaltyAngle: 180,
                    recoilRecoveryPerTick: 40,
                    maxRecoilPitch: 3200,
                    maxRecoilYaw: 1600,
                    new[]
                    {
                        new RecoilKick(260, 0),
                        new RecoilKick(340, 40),
                        new RecoilKick(410, 90),
                        new RecoilKick(440, -140),
                        new RecoilKick(420, -200),
                        new RecoilKick(360, 240),
                        new RecoilKick(320, 260),
                        new RecoilKick(290, -220),
                    }),
            };

            return new(this, weapons);
        }

        public void Validate()
        {
            RequireRange(TicksPerSecond, 30, 120, nameof(TicksPerSecond));
            RequireRange(RoundsToWin, 1, 7, nameof(RoundsToWin));
            RequireRange(BuyPhaseTicks, 60, 3600, nameof(BuyPhaseTicks));
            RequireRange(CombatTimeLimitTicks, 600, 36000, nameof(CombatTimeLimitTicks));
            RequireRange(RoundEndTicks, 30, 600, nameof(RoundEndTicks));

            RequireRange(StartingCredits, 0, 50000, nameof(StartingCredits));
            RequireRange(WinRoundReward, 0, 50000, nameof(WinRoundReward));
            RequireRange(LoseRoundReward, 0, 50000, nameof(LoseRoundReward));
            RequireRange(KillReward, 0, 10000, nameof(KillReward));
            RequireRange(MaxCredits, Math.Max(1000, StartingCredits), 100000, nameof(MaxCredits));

            RequireRange(PlayerMaxHp, 10, 500, nameof(PlayerMaxHp));
            RequireRange(PlayerMoveSpeedUnitsPerTick, 4, 64, nameof(PlayerMoveSpeedUnitsPerTick));
            RequireRange(PlayerWalkSpeedUnitsPerTick, 2, PlayerMoveSpeedUnitsPerTick, nameof(PlayerWalkSpeedUnitsPerTick));
            RequireRange(PlayerBodyHalfWidth, 32, 100, nameof(PlayerBodyHalfWidth));
            RequireRange(PlayerEyeHeight, 300, 500, nameof(PlayerEyeHeight));

            RequireRange(EnemyMaxHp, 10, 500, nameof(EnemyMaxHp));
            RequireRange(EnemyMoveSpeedUnitsPerTick, 2, 48, nameof(EnemyMoveSpeedUnitsPerTick));
            RequireRange(EnemyVisionRangeUnits, 512, 10240, nameof(EnemyVisionRangeUnits));
            RequireRange(EnemyVisionHalfAngle, 1024, 32768, nameof(EnemyVisionHalfAngle));
            RequireRange(EnemyReactionTicks, 1, 180, nameof(EnemyReactionTicks));
            RequireRange(EnemyFireIntervalTicks, 4, 120, nameof(EnemyFireIntervalTicks));
            RequireRange(EnemyBurstLength, 1, 10, nameof(EnemyBurstLength));
            RequireRange(EnemyBurstCooldownTicks, 6, 180, nameof(EnemyBurstCooldownTicks));
            RequireRange(EnemyShotDamage, 1, 100, nameof(EnemyShotDamage));
            RequireRange(EnemyShotSpreadAngle, 0, 4096, nameof(EnemyShotSpreadAngle));
            RequireRange(EnemyMagazineSize, 4, 60, nameof(EnemyMagazineSize));
            RequireRange(EnemyReloadTicks, 15, 300, nameof(EnemyReloadTicks));

            RequireRange(GunshotHearingRangeUnits, 256, 10240, nameof(GunshotHearingRangeUnits));
            RequireRange(FootstepHearingRangeUnits, 0, GunshotHearingRangeUnits, nameof(FootstepHearingRangeUnits));

            RequireRange(PistolPrice, 0, 0, nameof(PistolPrice));
            ValidateWeapon(PistolBodyDamage, PistolHeadDamage, PistolFireIntervalTicks, PistolMagazineSize, PistolReloadTicks, "Pistol");

            RequireRange(SmgPrice, 100, MaxCredits, nameof(SmgPrice));
            RequireRange(SmgReserveAmmo, SmgMagazineSize, 500, nameof(SmgReserveAmmo));
            ValidateWeapon(SmgBodyDamage, SmgHeadDamage, SmgFireIntervalTicks, SmgMagazineSize, SmgReloadTicks, "Smg");

            RequireRange(RiflePrice, SmgPrice, MaxCredits, nameof(RiflePrice));
            RequireRange(RifleReserveAmmo, RifleMagazineSize, 500, nameof(RifleReserveAmmo));
            ValidateWeapon(RifleBodyDamage, RifleHeadDamage, RifleFireIntervalTicks, RifleMagazineSize, RifleReloadTicks, "Rifle");
        }

        private static void ValidateWeapon(int bodyDamage, int headDamage, int interval, int mag, int reload, string name)
        {
            RequireRange(bodyDamage, 1, 200, name + "BodyDamage");
            RequireRange(headDamage, bodyDamage, 300, name + "HeadDamage");
            RequireRange(interval, 2, 120, name + "FireIntervalTicks");
            RequireRange(mag, 1, 100, name + "MagazineSize");
            RequireRange(reload, 10, 360, name + "ReloadTicks");
        }

        private static void RequireRange(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"{name} は {min}〜{max} の範囲にしてください。");
            }
        }
    }

    /// <summary>検証済み・不変のルール定義。すべての設定値を指紋に混ぜて <see cref="StateHash"/> へ反映する。</summary>
    public sealed class TacticalRules
    {
        private readonly WeaponSpec[] _weapons;

        internal TacticalRules(TacticalConfig source, WeaponSpec[] weapons)
        {
            TicksPerSecond = source.TicksPerSecond;
            RoundsToWin = source.RoundsToWin;
            BuyPhaseTicks = source.BuyPhaseTicks;
            CombatTimeLimitTicks = source.CombatTimeLimitTicks;
            RoundEndTicks = source.RoundEndTicks;
            StartingCredits = source.StartingCredits;
            WinRoundReward = source.WinRoundReward;
            LoseRoundReward = source.LoseRoundReward;
            KillReward = source.KillReward;
            MaxCredits = source.MaxCredits;
            PlayerMaxHp = source.PlayerMaxHp;
            PlayerMoveSpeedUnitsPerTick = source.PlayerMoveSpeedUnitsPerTick;
            PlayerWalkSpeedUnitsPerTick = source.PlayerWalkSpeedUnitsPerTick;
            PlayerBodyHalfWidth = source.PlayerBodyHalfWidth;
            PlayerEyeHeight = source.PlayerEyeHeight;
            EnemyMaxHp = source.EnemyMaxHp;
            EnemyMoveSpeedUnitsPerTick = source.EnemyMoveSpeedUnitsPerTick;
            EnemyVisionRangeUnits = source.EnemyVisionRangeUnits;
            EnemyVisionHalfAngle = source.EnemyVisionHalfAngle;
            EnemyReactionTicks = source.EnemyReactionTicks;
            EnemyFireIntervalTicks = source.EnemyFireIntervalTicks;
            EnemyBurstLength = source.EnemyBurstLength;
            EnemyBurstCooldownTicks = source.EnemyBurstCooldownTicks;
            EnemyShotDamage = source.EnemyShotDamage;
            EnemyShotSpreadAngle = source.EnemyShotSpreadAngle;
            EnemyMagazineSize = source.EnemyMagazineSize;
            EnemyReloadTicks = source.EnemyReloadTicks;
            GunshotHearingRangeUnits = source.GunshotHearingRangeUnits;
            FootstepHearingRangeUnits = source.FootstepHearingRangeUnits;
            _weapons = weapons;
            Fingerprint = ComputeFingerprint();
        }

        public int TicksPerSecond { get; }

        public int RoundsToWin { get; }

        public int BuyPhaseTicks { get; }

        public int CombatTimeLimitTicks { get; }

        public int RoundEndTicks { get; }

        public int StartingCredits { get; }

        public int WinRoundReward { get; }

        public int LoseRoundReward { get; }

        public int KillReward { get; }

        public int MaxCredits { get; }

        public int PlayerMaxHp { get; }

        public int PlayerMoveSpeedUnitsPerTick { get; }

        public int PlayerWalkSpeedUnitsPerTick { get; }

        public int PlayerBodyHalfWidth { get; }

        public int PlayerEyeHeight { get; }

        public int EnemyMaxHp { get; }

        public int EnemyMoveSpeedUnitsPerTick { get; }

        public int EnemyVisionRangeUnits { get; }

        public int EnemyVisionHalfAngle { get; }

        public int EnemyReactionTicks { get; }

        public int EnemyFireIntervalTicks { get; }

        public int EnemyBurstLength { get; }

        public int EnemyBurstCooldownTicks { get; }

        public int EnemyShotDamage { get; }

        public int EnemyShotSpreadAngle { get; }

        public int EnemyMagazineSize { get; }

        public int EnemyReloadTicks { get; }

        public int GunshotHearingRangeUnits { get; }

        public int FootstepHearingRangeUnits { get; }

        public uint Fingerprint { get; }

        public WeaponSpec GetWeapon(WeaponId id) => _weapons[(int)id];

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(TicksPerSecond);
            hash.Mix(RoundsToWin);
            hash.Mix(BuyPhaseTicks);
            hash.Mix(CombatTimeLimitTicks);
            hash.Mix(RoundEndTicks);
            hash.Mix(StartingCredits);
            hash.Mix(WinRoundReward);
            hash.Mix(LoseRoundReward);
            hash.Mix(KillReward);
            hash.Mix(MaxCredits);
            hash.Mix(PlayerMaxHp);
            hash.Mix(PlayerMoveSpeedUnitsPerTick);
            hash.Mix(PlayerWalkSpeedUnitsPerTick);
            hash.Mix(PlayerBodyHalfWidth);
            hash.Mix(PlayerEyeHeight);
            hash.Mix(EnemyMaxHp);
            hash.Mix(EnemyMoveSpeedUnitsPerTick);
            hash.Mix(EnemyVisionRangeUnits);
            hash.Mix(EnemyVisionHalfAngle);
            hash.Mix(EnemyReactionTicks);
            hash.Mix(EnemyFireIntervalTicks);
            hash.Mix(EnemyBurstLength);
            hash.Mix(EnemyBurstCooldownTicks);
            hash.Mix(EnemyShotDamage);
            hash.Mix(EnemyShotSpreadAngle);
            hash.Mix(EnemyMagazineSize);
            hash.Mix(EnemyReloadTicks);
            hash.Mix(GunshotHearingRangeUnits);
            hash.Mix(FootstepHearingRangeUnits);
            for (var i = 0; i < _weapons.Length; i++)
            {
                _weapons[i].MixInto(ref hash);
            }

            return hash.Value;
        }
    }
}
