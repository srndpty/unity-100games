using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>プレイヤーから視認可能な敵 1 体の情報。</summary>
    public readonly struct VisibleEnemyView
    {
        public VisibleEnemyView(int id, Vec2i positionXY, int facingYaw, int hp, int maxHp, EnemyTacticState tacticState)
        {
            Id = id;
            PositionXY = positionXY;
            FacingYaw = facingYaw;
            Hp = hp;
            MaxHp = maxHp;
            TacticState = tacticState;
        }

        public int Id { get; }

        public Vec2i PositionXY { get; }

        public int FacingYaw { get; }

        public int Hp { get; }

        public int MaxHp { get; }

        public EnemyTacticState TacticState { get; }

        public Vec3i HeadCenter => new(PositionXY.X, PositionXY.Y, (TargetHitbox.HeadMinZ + TargetHitbox.HeadMaxZ) / 2);

        public Vec3i BodyCenter => new(PositionXY.X, PositionXY.Y, TargetHitbox.BodyMaxZ / 2);
    }

    /// <summary>
    /// プレイヤーに公開される情報窓口。視界外の敵の位置は含めず、
    /// HUD・Unity 描画・自動操縦（TacticalPilot）が同じ情報境界を共有する。
    /// </summary>
    public sealed class PlayerView
    {
        private readonly VisibleEnemyView[] _visibleEnemies;

        public PlayerView(
            int roundNumber,
            RoundPhase phase,
            RoundOutcome lastRoundOutcome,
            int phaseTicksRemaining,
            int playerRoundsWon,
            int enemyRoundsWon,
            int roundsToWin,
            int credits,
            Vec2i playerXY,
            int playerEyeZ,
            int yaw,
            int pitch,
            int hp,
            int maxHp,
            bool isAlive,
            MovementStance stance,
            WeaponId activeWeapon,
            WeaponId? primaryWeapon,
            int ammoInMagazine,
            int magazineSize,
            int reserveAmmo,
            bool infiniteReserve,
            int reloadTicksRemaining,
            int reloadTotalTicks,
            int recoilPitchOffset,
            int recoilYawOffset,
            int currentSpreadAngle,
            SightHit aimSightHit,
            int aliveEnemyCount,
            VisibleEnemyView[] visibleEnemies)
        {
            RoundNumber = roundNumber;
            Phase = phase;
            LastRoundOutcome = lastRoundOutcome;
            PhaseTicksRemaining = phaseTicksRemaining;
            PlayerRoundsWon = playerRoundsWon;
            EnemyRoundsWon = enemyRoundsWon;
            RoundsToWin = roundsToWin;
            Credits = credits;
            PlayerXY = playerXY;
            PlayerEyeZ = playerEyeZ;
            Yaw = yaw;
            Pitch = pitch;
            Hp = hp;
            MaxHp = maxHp;
            IsAlive = isAlive;
            Stance = stance;
            ActiveWeapon = activeWeapon;
            PrimaryWeapon = primaryWeapon;
            AmmoInMagazine = ammoInMagazine;
            MagazineSize = magazineSize;
            ReserveAmmo = reserveAmmo;
            InfiniteReserve = infiniteReserve;
            ReloadTicksRemaining = reloadTicksRemaining;
            ReloadTotalTicks = reloadTotalTicks;
            RecoilPitchOffset = recoilPitchOffset;
            RecoilYawOffset = recoilYawOffset;
            CurrentSpreadAngle = currentSpreadAngle;
            AimSightHit = aimSightHit;
            AliveEnemyCount = aliveEnemyCount;
            _visibleEnemies = visibleEnemies;
            VisibleEnemies = Array.AsReadOnly(_visibleEnemies);
        }

        public int RoundNumber { get; }

        public RoundPhase Phase { get; }

        public RoundOutcome LastRoundOutcome { get; }

        public int PhaseTicksRemaining { get; }

        public int PlayerRoundsWon { get; }

        public int EnemyRoundsWon { get; }

        public int RoundsToWin { get; }

        public int Credits { get; }

        public Vec2i PlayerXY { get; }

        public int PlayerEyeZ { get; }

        public Vec3i EyePos => new(PlayerXY.X, PlayerXY.Y, PlayerEyeZ);

        public int Yaw { get; }

        public int Pitch { get; }

        public int Hp { get; }

        public int MaxHp { get; }

        public bool IsAlive { get; }

        public MovementStance Stance { get; }

        public WeaponId ActiveWeapon { get; }

        public WeaponId? PrimaryWeapon { get; }

        public int AmmoInMagazine { get; }

        public int MagazineSize { get; }

        public int ReserveAmmo { get; }

        public bool InfiniteReserve { get; }

        public int ReloadTicksRemaining { get; }

        public int ReloadTotalTicks { get; }

        public bool IsReloading => ReloadTicksRemaining > 0;

        public int RecoilPitchOffset { get; }

        public int RecoilYawOffset { get; }

        public int CurrentSpreadAngle { get; }

        public SightHit AimSightHit { get; }

        public int AliveEnemyCount { get; }

        public IReadOnlyList<VisibleEnemyView> VisibleEnemies { get; }
    }
}
