using System;

namespace Game.Core
{
    /// <summary>ラウンドのフェーズ。</summary>
    public enum RoundPhase
    {
        BuyPhase = 0,
        Combat = 1,
        RoundEnd = 2,
        MatchEnd = 3,
    }

    /// <summary>ラウンド・試合の勝敗結果。</summary>
    public enum RoundOutcome
    {
        None = 0,
        PlayerWin = 1,
        PlayerEliminated = 2,
        TimeExpired = 3,
    }

    /// <summary>コマンド受理・拒否の理由。</summary>
    public enum ActionRejectReason
    {
        None = 0,
        WrongPhase = 1,
        PlayerDead = 2,
        FireCooldown = 3,
        EmptyMagazine = 4,
        AlreadyReloading = 5,
        MagazineFull = 6,
        NoReserveAmmo = 7,
        InsufficientCredits = 8,
        AlreadyOwned = 9,
        NoPrimaryWeapon = 10,
        SemiAutoRequiresRelease = 11,
        FocusLost = 12,
    }

    public readonly struct ActionResult
    {
        public ActionResult(bool accepted, ActionRejectReason reason = ActionRejectReason.None)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public bool Accepted { get; }

        public ActionRejectReason Reason { get; }

        public static ActionResult Ok => new(true, ActionRejectReason.None);

        public static ActionResult Reject(ActionRejectReason reason) => new(false, reason);
    }

    /// <summary>1 Tick 内に発生した射撃トレーサー・命中イベント（描画と効果音に使用）。</summary>
    public readonly struct ShotTraceEvent
    {
        public ShotTraceEvent(
            bool fromPlayer,
            int shooterId,
            WeaponId weaponId,
            Vec3i origin,
            Vec3i impactPoint,
            HitZone zone,
            int targetId,
            int damage,
            bool targetKilled)
        {
            FromPlayer = fromPlayer;
            ShooterId = shooterId;
            WeaponId = weaponId;
            Origin = origin;
            ImpactPoint = impactPoint;
            Zone = zone;
            TargetId = targetId;
            Damage = damage;
            TargetKilled = targetKilled;
        }

        public bool FromPlayer { get; }

        public int ShooterId { get; }

        public WeaponId WeaponId { get; }

        public Vec3i Origin { get; }

        public Vec3i ImpactPoint { get; }

        public HitZone Zone { get; }

        public int TargetId { get; }

        public int Damage { get; }

        public bool TargetKilled { get; }
    }

    /// <summary>プレイヤーが被弾した方向イベント（HUD の被弾方向インジケータ用）。</summary>
    public readonly struct PlayerDamagedEvent
    {
        public PlayerDamagedEvent(int attackerId, Vec3i attackerPos, int damage, int remainingHp)
        {
            AttackerId = attackerId;
            AttackerPos = attackerPos;
            Damage = damage;
            RemainingHp = remainingHp;
        }

        public int AttackerId { get; }

        public Vec3i AttackerPos { get; }

        public int Damage { get; }

        public int RemainingHp { get; }
    }

    /// <summary>1 Tick のプレイヤー入力スナップショット。</summary>
    public readonly struct TickInput
    {
        public TickInput(
            int moveForward,
            int moveRight,
            bool walk,
            int yawDelta,
            int pitchDelta,
            bool fireHeld,
            bool firePressed)
        {
            MoveForward = Math.Clamp(moveForward, -1, 1);
            MoveRight = Math.Clamp(moveRight, -1, 1);
            Walk = walk;
            YawDelta = yawDelta;
            PitchDelta = pitchDelta;
            FireHeld = fireHeld;
            FirePressed = firePressed;
        }

        public int MoveForward { get; }

        public int MoveRight { get; }

        public bool Walk { get; }

        public int YawDelta { get; }

        public int PitchDelta { get; }

        public bool FireHeld { get; }

        public bool FirePressed { get; }

        public static TickInput None => default;
    }
}
