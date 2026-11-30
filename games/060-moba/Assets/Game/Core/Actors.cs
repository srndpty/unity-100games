using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    public enum ActorKind
    {
        Hero = 0,
        MeleeMinion = 1,
        RangedMinion = 2,
        OuterTower = 3,
        InnerTower = 4,
        Base = 5,
    }

    /// <summary>ミニオンのレーン FSM の状態（倒れたミニオンはその Tick の終わりに取り除く）。</summary>
    public enum MinionState
    {
        /// <summary>レーンの中心線を敵の基地へ進む。</summary>
        Advance = 0,

        /// <summary>標的が射程内にいて攻撃している。</summary>
        Engage = 1,

        /// <summary>射程外の標的を追っている。</summary>
        Chase = 2,

        /// <summary>持ち場へ戻っている（その間は標的を取らない）。</summary>
        Return = 3,
    }

    public enum OrderKind
    {
        None = 0,
        Move = 1,
        Attack = 2,
        AttackMove = 3,
    }

    /// <summary>
    /// ゴールドの帳簿。増減は <see cref="Earn"/> と <see cref="TrySpend"/> だけ。負にならず、同じ出来事の 2 回目は受け取らない。
    /// 英雄は帳簿を外へ出さず、残高と累計だけを公開する。
    /// </summary>
    public sealed class Purse
    {
        public int Gold { get; private set; }

        public long Earned { get; private set; }

        public long Spent { get; private set; }

        /// <summary>最後に受け取った出来事の番号（番号は試合で増えるだけなので、これ以下は受け取り済み）。</summary>
        public long LastEvent { get; private set; }

        public Purse(int start)
        {
            Gold = start;
            Earned = start;
        }

        public Purse Clone() => (Purse)MemberwiseClone();

        /// <summary>出来事 <paramref name="eventId"/> のゴールドを受け取る。受け取り済みの番号なら何も変えずに false。</summary>
        public bool Earn(int amount, long eventId)
        {
            if (amount < 0) { throw new ArgumentOutOfRangeException(nameof(amount)); }
            if (eventId <= LastEvent) { return false; }
            LastEvent = eventId;
            Gold = (int)Math.Min(int.MaxValue, (long)Gold + amount);
            Earned += amount;
            return true;
        }

        public bool TrySpend(int amount)
        {
            if (amount < 0 || amount > Gold) { return false; }
            Gold -= amount;
            Spent += amount;
            return true;
        }

        public void MixInto(ref StateHash h)
        {
            h.Mix(Gold);
            h.Mix(Earned);
            h.Mix(Spent);
            h.Mix(LastEvent);
        }
    }

    /// <summary>
    /// 英雄・ミニオン・建物。外からは読むだけ（変更は <see cref="Match"/> の命令だけ）。
    /// 体力が 0 以下になった Tick は「倒れかけ」で、以後のダメージ・回復・効果を受けず、Tick の終わり（または命令の後）の死亡の確定で <see cref="Down"/> になる。
    /// </summary>
    public sealed class Actor
    {
        internal Actor(int id, Team team, ActorKind kind, Vec2i position, int radius, int maxHp)
        {
            Id = id;
            Team = team;
            Kind = kind;
            Position = position;
            PreviousPosition = position;
            Radius = radius;
            MaxHp = maxHp;
            Hp = maxHp;
        }

        public int Id { get; }

        public Team Team { get; }

        public ActorKind Kind { get; }

        public Vec2i Position { get; internal set; }

        /// <summary>この Tick の移動の前の位置（弾の掃引と描画の補間に使う）。</summary>
        public Vec2i PreviousPosition { get; internal set; }

        public int Radius { get; }

        public int Hp { get; internal set; }

        public int MaxHp { get; internal set; }

        /// <summary>死亡を確定した（英雄は復活で戻る。ミニオンは取り除かれる。建物は壊れたまま）。</summary>
        public bool Down { get; internal set; }

        public bool Alive => Hp > 0;

        /// <summary>最後にダメージを与えた相手（とどめの判定）。</summary>
        public int LastHitBy { get; internal set; } = -1;

        /// <summary>次に通常攻撃できる Tick。</summary>
        public int AttackReady { get; internal set; }

        /// <summary>今の標的（塔・ミニオン・英雄の通常攻撃の相手。-1 はなし）。</summary>
        public int Target { get; internal set; } = -1;

        // --- ミニオン ---

        public MinionState MinionState { get; internal set; }

        /// <summary>標的を取った位置（追跡の諦めと戻り先）。</summary>
        public Vec2i Anchor { get; internal set; }

        /// <summary>波の強化を当てたミニオンの攻撃。</summary>
        public int MinionDamage { get; internal set; }

        // --- 英雄 ---

        public HeroKind HeroKind { get; internal set; }

        public int Level { get; internal set; } = 1;

        public int Xp { get; internal set; }

        internal Purse? Purse { get; set; }

        /// <summary>英雄のゴールド（英雄でなければ 0）。</summary>
        public int Gold => Purse?.Gold ?? 0;

        public long GoldEarned => Purse?.Earned ?? 0;

        public long GoldSpent => Purse?.Spent ?? 0;

        private int[] _tiers = new int[3];
        private int[] _skillReady = new int[SkillBook.Slots];

        public int Tier(UpgradeKind k) => _tiers[(int)k];

        internal void SetTier(UpgradeKind k, int v) => _tiers[(int)k] = v;

        /// <summary>スキルを次に使える Tick（この Tick 以降）。</summary>
        public int SkillReady(int slot) => _skillReady[slot];

        internal void SetSkillReady(int slot, int tick) => _skillReady[slot] = tick;

        public OrderKind Order { get; internal set; }

        public Vec2i OrderPoint { get; internal set; }

        public int OrderTarget { get; internal set; } = -1;

        public int RespawnTick { get; internal set; }

        public int Shield { get; internal set; }

        public int ShieldUntil { get; internal set; }

        public int StunUntil { get; internal set; }

        public int SlowPercent { get; internal set; }

        public int SlowUntil { get; internal set; }

        /// <summary>敵の英雄を最後に攻撃した Tick（-1 はまだない）。塔とミニオンの優先度に使う。</summary>
        public int AggressionTick { get; internal set; } = -1;

        /// <summary>そのとき攻撃した英雄の位置と半径。</summary>
        public Vec2i AggressionVictimPosition { get; internal set; }

        public int AggressionVictimRadius { get; internal set; }

        public int Kills { get; internal set; }

        public int Deaths { get; internal set; }

        /// <summary>英雄のとどめで取ったミニオンの数。</summary>
        public int LastHits { get; internal set; }

        public bool IsHero => Kind == ActorKind.Hero;

        public bool IsMinion => Kind == ActorKind.MeleeMinion || Kind == ActorKind.RangedMinion;

        public bool IsStructure => Kind == ActorKind.OuterTower || Kind == ActorKind.InnerTower || Kind == ActorKind.Base;

        public bool IsTower => Kind == ActorKind.OuterTower || Kind == ActorKind.InnerTower;

        public MinionKind MinionKind => Kind == ActorKind.MeleeMinion ? MinionKind.Melee : MinionKind.Ranged;

        public bool Stunned(int tick) => StunUntil > tick;

        public int ActiveSlow(int tick) => SlowUntil > tick ? SlowPercent : 0;

        public int ActiveShield(int tick) => ShieldUntil > tick ? Shield : 0;

        internal Actor Clone()
        {
            var c = (Actor)MemberwiseClone();
            c._tiers = (int[])_tiers.Clone();
            c._skillReady = (int[])_skillReady.Clone();
            c.Purse = Purse?.Clone();
            return c;
        }

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix((int)Team);
            h.Mix((int)Kind);
            h.Mix(Position.X);
            h.Mix(Position.Y);
            h.Mix(PreviousPosition.X);
            h.Mix(PreviousPosition.Y);
            h.Mix(Radius);
            h.Mix(Hp);
            h.Mix(MaxHp);
            h.Mix(Down);
            h.Mix(LastHitBy);
            h.Mix(AttackReady);
            h.Mix(Target);
            h.Mix((int)MinionState);
            h.Mix(Anchor.X);
            h.Mix(Anchor.Y);
            h.Mix(MinionDamage);
            h.Mix((int)HeroKind);
            h.Mix(Level);
            h.Mix(Xp);
            Purse?.MixInto(ref h);
            foreach (var t in _tiers) { h.Mix(t); }
            foreach (var t in _skillReady) { h.Mix(t); }
            h.Mix((int)Order);
            h.Mix(OrderPoint.X);
            h.Mix(OrderPoint.Y);
            h.Mix(OrderTarget);
            h.Mix(RespawnTick);
            h.Mix(Shield);
            h.Mix(ShieldUntil);
            h.Mix(StunUntil);
            h.Mix(SlowPercent);
            h.Mix(SlowUntil);
            h.Mix(AggressionTick);
            h.Mix(AggressionVictimPosition.X);
            h.Mix(AggressionVictimPosition.Y);
            h.Mix(AggressionVictimRadius);
            h.Mix(Kills);
            h.Mix(Deaths);
            h.Mix(LastHits);
        }

        public override string ToString() => $"{Kind}#{Id}({Team}, {Position}, HP {Hp}/{MaxHp})";
    }

    /// <summary>飛んでいる弾（方向のスキル）。</summary>
    public sealed class Projectile
    {
        internal Projectile(int id, Actor owner, int slot, Vec2i position, Vec2i direction, int remaining, int level)
        {
            Id = id;
            Owner = owner.Id;
            Team = owner.Team;
            HeroKind = owner.HeroKind;
            Slot = slot;
            Position = position;
            PreviousPosition = position;
            Direction = direction;
            Remaining = remaining;
            Level = level;
            OwnerLife = owner.Deaths;
        }

        public int Id { get; }

        public int Owner { get; }

        public Team Team { get; }

        public HeroKind HeroKind { get; }

        public int Slot { get; }

        public Vec2i Position { get; internal set; }

        public Vec2i PreviousPosition { get; internal set; }

        /// <summary>向き（長さは問わない）。</summary>
        public Vec2i Direction { get; }

        /// <summary>残りの飛ぶ距離。</summary>
        public int Remaining { get; internal set; }

        /// <summary>撃ったときの英雄のレベル（量の計算）。</summary>
        public int Level { get; }

        /// <summary>撃ったときの英雄の倒れた回数（倒れて復活した後の当たりを、前の命の攻撃として扱う）。</summary>
        public int OwnerLife { get; }

        internal int[] Hit = Array.Empty<int>();

        public bool Done { get; internal set; }

        internal Projectile Clone()
        {
            var c = (Projectile)MemberwiseClone();
            c.Hit = (int[])Hit.Clone();
            return c;
        }

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix(Owner);
            h.Mix((int)Team);
            h.Mix((int)HeroKind);
            h.Mix(Slot);
            h.Mix(Position.X);
            h.Mix(Position.Y);
            h.Mix(PreviousPosition.X);
            h.Mix(PreviousPosition.Y);
            h.Mix(Direction.X);
            h.Mix(Direction.Y);
            h.Mix(Remaining);
            h.Mix(Level);
            h.Mix(OwnerLife);
            h.Mix(Done);
            foreach (var x in Hit) { h.Mix(x); }
        }
    }
}
