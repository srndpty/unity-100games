using IntGeometry;

namespace Game.Core
{
    /// <summary>命令を受け付けなかった理由（受け付けたら <see cref="None"/>）。拒否は状態を変えない。</summary>
    public enum Rejection
    {
        None = 0,
        NotRunning,
        NoHero,
        Dead,
        Stunned,
        OnCooldown,
        OutOfRange,
        NoTarget,
        InvalidTarget,
        Invulnerable,
        OutsideMap,
        InvalidSlot,
        NotInFountain,
        MaxTier,
        NotEnoughGold,
    }

    public enum CommandKind
    {
        Move = 0,
        Attack = 1,
        AttackMove = 2,
        Stop = 3,
        Cast = 4,
        Buy = 5,
    }

    /// <summary>英雄への命令（人間と CPU で同じ）。</summary>
    public readonly struct Command
    {
        private Command(CommandKind kind, Vec2i point, int target, int slot, UpgradeKind upgrade)
        {
            Kind = kind;
            Point = point;
            Target = target;
            Slot = slot;
            Upgrade = upgrade;
        }

        public CommandKind Kind { get; }

        public Vec2i Point { get; }

        public int Target { get; }

        public int Slot { get; }

        public UpgradeKind Upgrade { get; }

        public static Command Move(Vec2i point) => new(CommandKind.Move, point, -1, -1, default);

        public static Command Attack(int target) => new(CommandKind.Attack, default, target, -1, default);

        public static Command AttackMove(Vec2i point) => new(CommandKind.AttackMove, point, -1, -1, default);

        public static Command Stop() => new(CommandKind.Stop, default, -1, -1, default);

        /// <summary>スキル（0〜2 が Q・W・E）を位置 <paramref name="point"/> へ使う。</summary>
        public static Command Cast(int slot, Vec2i point) => new(CommandKind.Cast, point, -1, slot, default);

        public static Command Buy(UpgradeKind upgrade) => new(CommandKind.Buy, default, -1, -1, upgrade);

        public override string ToString() => $"{Kind}({Point}, {Target}, {Slot}, {Upgrade})";
    }

    public enum GameEventKind
    {
        /// <summary>通常攻撃（Actor が攻め手、Other が相手）。</summary>
        Attacked,

        /// <summary>ダメージ（Actor が与えた側、Other が受けた側、Amount が量。盾で防いだ分は含まない）。</summary>
        Damaged,

        Healed,

        /// <summary>スキルを使った（Actor、Amount はスロット）。</summary>
        SkillCast,

        /// <summary>弾やスキルが当たった（Actor が使った英雄、Other が相手、Amount がスロット）。</summary>
        SkillHit,

        /// <summary>死亡を確定した（Actor、Other がとどめを刺した相手）。</summary>
        Died,

        Respawned,

        /// <summary>ゴールドを得た（Team、Amount、Other は <see cref="GoldReason"/>）。</summary>
        GoldEarned,

        /// <summary>受け取り済みの出来事のゴールドを拒否した（二重の更新の防止）。</summary>
        GoldDuplicate,

        LevelUp,

        /// <summary>強化を買った（Amount は <see cref="UpgradeKind"/>、Other は新しい段）。</summary>
        Upgraded,

        WaveSpawned,

        /// <summary>無敵の建物への攻撃（効かない）。</summary>
        Blocked,

        GameOver,
    }

    public enum GoldReason
    {
        Passive = 0,
        MinionKill = 1,
        HeroKill = 2,
        Tower = 3,
    }

    /// <summary>出来事（表示・音・テスト用）。</summary>
    public readonly struct GameEvent
    {
        public GameEvent(GameEventKind kind, Team team, int actor = -1, int other = -1, int amount = 0)
        {
            Kind = kind;
            Team = team;
            Actor = actor;
            Other = other;
            Amount = amount;
        }

        public GameEventKind Kind { get; }

        public Team Team { get; }

        public int Actor { get; }

        public int Other { get; }

        public int Amount { get; }

        public override string ToString() => $"{Kind}({Team}, {Actor}, {Other}, {Amount})";
    }

    public enum MatchStatus
    {
        Running = 0,
        Finished = 1,
    }

    public enum EndReason
    {
        None = 0,
        BaseDestroyed = 1,
        TimeUp = 2,
    }
}
