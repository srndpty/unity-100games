using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 敵 1 種の数値。体力 0 の種類は倒せない（撃たれると怯むだけ）。扉を開ける Tick 数 0 の種類は閉じた扉を通れない。
    /// </summary>
    [Serializable]
    public sealed class EnemyStats
    {
        /// <summary>体力（命中 1 発で 1 減る）。0 なら倒せない。</summary>
        public int Health;

        /// <summary>触れたときにプレイヤーが失う体力。</summary>
        public int Damage = 1;

        public int BodySize = 176;

        public int RoamSpeed = 8;

        public int InvestigateSpeed = 10;

        public int ChaseSpeed = 12;

        public int SearchSpeed = 10;

        /// <summary>視程（単位）。</summary>
        public int SightRange = 3 * Units.Tile;

        /// <summary>半視野角。</summary>
        public int SightHalfAngle = 10923;

        /// <summary>プレイヤーの足音を聞くか（発砲はどの敵も聞く）。</summary>
        public bool HearsSteps = true;

        /// <summary>扉の開閉の音を聞くか。</summary>
        public bool HearsDoors = true;

        /// <summary>撃たれて怯む Tick 数。</summary>
        public int StunTicks = 40;

        /// <summary>プレイヤーに触れた後、その場で止まる Tick 数（逃げる間を作る）。</summary>
        public int RecoverTicks = 120;

        /// <summary>閉じた扉を開ける Tick 数。0 なら開けられない。</summary>
        public int OpenDoorTicks;

        /// <summary>見失ってから捜索を続ける Tick 数。</summary>
        public int SearchTicks = 300;

        /// <summary>歩く足音の届く距離（プレイヤーが聞く）。</summary>
        public int StepNoise = 3;

        public bool Killable => Health > 0;

        public bool OpensDoors => OpenDoorTicks > 0;

        public VisionSpec Sight => new(SightRange, SightHalfAngle);

        public EnemyStats Copy() => (EnemyStats)MemberwiseClone();

        /// <summary>全ての値を混ぜる（試合の指紋）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(Health);
            hash.Mix(Damage);
            hash.Mix(BodySize);
            hash.Mix(RoamSpeed);
            hash.Mix(InvestigateSpeed);
            hash.Mix(ChaseSpeed);
            hash.Mix(SearchSpeed);
            hash.Mix(SightRange);
            hash.Mix(SightHalfAngle);
            hash.Mix(HearsSteps);
            hash.Mix(HearsDoors);
            hash.Mix(StunTicks);
            hash.Mix(RecoverTicks);
            hash.Mix(OpenDoorTicks);
            hash.Mix(SearchTicks);
            hash.Mix(StepNoise);
        }

        internal void Validate(string name, HorrorConfig config)
        {
            HorrorConfig.Require(Health, 0, 99, name + "." + nameof(Health));
            HorrorConfig.Require(Damage, 1, config.MaxHealth, name + "." + nameof(Damage));
            HorrorConfig.Require(BodySize, Units.Tile / 4, Units.Tile - 16, name + "." + nameof(BodySize));
            HorrorConfig.Require(RoamSpeed, 1, HorrorConfig.MaxSpeed, name + "." + nameof(RoamSpeed));
            HorrorConfig.Require(InvestigateSpeed, 1, HorrorConfig.MaxSpeed, name + "." + nameof(InvestigateSpeed));
            HorrorConfig.Require(ChaseSpeed, 1, config.RunSpeed - 1, name + "." + nameof(ChaseSpeed));
            HorrorConfig.Require(SearchSpeed, 1, HorrorConfig.MaxSpeed, name + "." + nameof(SearchSpeed));
            HorrorConfig.Require(SightRange, Units.Tile, HorrorConfig.MaxSightRange, name + "." + nameof(SightRange));
            HorrorConfig.Require(SightHalfAngle, 1, Trig.FullTurn / 2, name + "." + nameof(SightHalfAngle));
            HorrorConfig.Require(StunTicks, 1, HorrorConfig.MaxTicks, name + "." + nameof(StunTicks));
            HorrorConfig.Require(RecoverTicks, 1, HorrorConfig.MaxTicks, name + "." + nameof(RecoverTicks));
            HorrorConfig.Require(OpenDoorTicks, 0, HorrorConfig.MaxTicks, name + "." + nameof(OpenDoorTicks));
            HorrorConfig.Require(SearchTicks, 1, HorrorConfig.MaxTicks, name + "." + nameof(SearchTicks));
            HorrorConfig.Require(StepNoise, 0, HorrorConfig.MaxNoise, name + "." + nameof(StepNoise));
        }
    }

    /// <summary>
    /// 試合の設定。速さは 1 Tick あたりの移動量で、1 マスを <see cref="Units.Tile"/> 等分した整数。時間は Tick 数（60 Tick/秒）、
    /// 角度は <see cref="Trig"/> の角度（1 周 65536）、音の届く距離は経路のマス数。浮動小数点を使わないので Mono と .NET で同じ結果になる。
    /// </summary>
    [Serializable]
    public sealed class HorrorConfig
    {
        /// <summary>1 Tick の移動量の上限。体の大きさの半分未満に抑える（マスを飛び越えず、1 Tick の判定で見逃さない）。</summary>
        public const int MaxSpeed = Units.Tile / 4;

        public const int MaxTicks = 6000;

        /// <summary>制限時間の上限（1 時間）。</summary>
        public const int MaxTimeLimit = 60 * 60 * Units.TickRate;

        public const int MaxSightRange = 16 * Units.Tile;

        /// <summary>音の届く距離の上限（マス）。</summary>
        public const int MaxNoise = 24;

        /// <summary>弾・回復の持てる数の上限。</summary>
        public const int MaxCarry = 99;

        /// <summary>プレイヤーの体の幅と高さ。1 マスの扉を通れる大きさ。</summary>
        public int BodySize = 176;

        /// <summary>歩きの速さ。斜めは各軸 181/256 倍。</summary>
        public int WalkSpeed = 16;

        public int RunSpeed = 28;

        /// <summary>動いている間、何 Tick ごとに足音が出るか。動き始めた Tick に 1 回目が出る。</summary>
        public int StepTicks = 15;

        public int WalkNoise = 3;

        public int RunNoise = 7;

        public int GunNoise = 14;

        public int DoorNoise = 4;

        /// <summary>閉じた扉を音が通るときに足す距離。</summary>
        public int DoorMuffle = 3;

        /// <summary>撃つときの照準の補助：向きからこの角度（片側）以内に見えている敵がいれば、その敵へ向けて撃つ。既定は 22.5°（8 方向の隙間を埋める）。</summary>
        public int AimAssistHalfAngle = 4096;

        /// <summary>撃ってから次を撃てるまでの Tick 数。</summary>
        public int FireIntervalTicks = 30;

        public int ReloadTicks = 90;

        public int MagazineSize = 6;

        public int StartMagazine = 6;

        public int StartReserve;

        /// <summary>予備の弾の持てる数。</summary>
        public int ReserveCap = 24;

        /// <summary>射程（単位）。</summary>
        public int ShotRange = 10 * Units.Tile;

        public int MaxHealth = 5;

        /// <summary>被弾の後、次の被弾を受けない Tick 数。</summary>
        public int InvulnerableTicks = 90;

        /// <summary>被弾で敵から押し離される Tick 数（その間は操作で動けず、撃てない）。</summary>
        public int KnockbackTicks = 10;

        /// <summary>ノックバックの 1 Tick の移動量。</summary>
        public int KnockbackSpeed = 28;

        /// <summary>回復の品 1 つで戻る体力。</summary>
        public int HerbHeal = 2;

        public int HerbCap = 3;

        public int StartHerbs;

        /// <summary>明かりの外でも見える周りの距離（全周、単位）。</summary>
        public int AmbientSight = 640;

        /// <summary>懐中電灯の届く距離（単位）。</summary>
        public int LightRange = 7 * Units.Tile;

        /// <summary>懐中電灯の半分の角度。既定は 30°。</summary>
        public int LightHalfAngle = 5461;

        /// <summary>制限時間（15 分 = 54000 Tick）。</summary>
        public int TimeLimitTicks = 15 * 60 * Units.TickRate;

        /// <summary>捜索で巡るマスの範囲（見失った位置から歩いて何マスまで）。</summary>
        public int SearchRadius = 5;

        /// <summary>敵が 1 Tick に向きを変えられる角度。</summary>
        public int EnemyTurnSpeed = 1024;

        /// <summary>敵が見回すときに向きを振る角度（片側）。既定は 50°。</summary>
        public int LookSweep = 9102;

        /// <summary>見回しの 1 往復の Tick 数（4 の倍数）。</summary>
        public int LookPeriodTicks = 160;

        /// <summary>調査で目標に着いてから見回す Tick 数。</summary>
        public int InvestigateLookTicks = 120;

        /// <summary>捜索で 1 か所に着いてから見回す Tick 数。</summary>
        public int SearchLookTicks = 40;

        /// <summary>倒せる敵（遅く、音に寄る）。</summary>
        public EnemyStats Wanderer = new()
        {
            Health = 3,
            Damage = 1,
            RoamSpeed = 6,
            InvestigateSpeed = 8,
            ChaseSpeed = 10,
            SearchSpeed = 8,
            SightRange = 3 * Units.Tile,
            SightHalfAngle = 10923,
            HearsSteps = true,
            HearsDoors = true,
            StunTicks = 40,
            RecoverTicks = 120,
            OpenDoorTicks = 0,
            SearchTicks = 300,
            StepNoise = 3,
        };

        /// <summary>倒せない追跡者（速く、目で追う。発砲だけ聞く。扉を開ける）。</summary>
        public EnemyStats Stalker = new()
        {
            Health = 0,
            Damage = 2,
            RoamSpeed = 12,
            InvestigateSpeed = 16,
            ChaseSpeed = 22,
            SearchSpeed = 14,
            SightRange = 8 * Units.Tile,
            SightHalfAngle = 8192,
            HearsSteps = false,
            HearsDoors = false,
            StunTicks = 150,
            RecoverTicks = 180,
            OpenDoorTicks = 60,
            SearchTicks = 600,
            StepNoise = 6,
        };

        /// <summary>斜めの移動量。各軸を 1/√2 倍（181/256）にした整数。正の速さは最低 1 にする。</summary>
        public static int DiagonalOf(int speed) => speed <= 0 ? 0 : Math.Max(1, speed * 181 / 256);

        public EnemyStats StatsOf(EnemyKind kind) => kind switch
        {
            EnemyKind.Wanderer => Wanderer,
            EnemyKind.Stalker => Stalker,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未定義の敵です。"),
        };

        /// <summary>プレイヤーの懐中電灯の視界。</summary>
        public VisionSpec Light => new(LightRange, LightHalfAngle);

        /// <summary>プレイヤーの周りの視界（全周）。</summary>
        public VisionSpec Ambient => new(AmbientSight, Trig.FullTurn / 2);

        /// <summary>範囲と組み合わせを確かめる。範囲外なら例外（fail-closed）。</summary>
        public void Validate()
        {
            Require(BodySize, Units.Tile / 4, Units.Tile - 16, nameof(BodySize));
            Require(WalkSpeed, 1, MaxSpeed, nameof(WalkSpeed));
            Require(RunSpeed, WalkSpeed + 1, MaxSpeed, nameof(RunSpeed));
            if (RunSpeed * 2 >= BodySize) { throw new ArgumentOutOfRangeException(nameof(RunSpeed), RunSpeed, "走りの 1 Tick の移動量は体の大きさの半分未満にしてください。"); }
            Require(StepTicks, 1, MaxTicks, nameof(StepTicks));
            Require(WalkNoise, 0, MaxNoise, nameof(WalkNoise));
            Require(RunNoise, WalkNoise, MaxNoise, nameof(RunNoise));
            Require(GunNoise, 1, MaxNoise, nameof(GunNoise));
            Require(DoorNoise, 0, MaxNoise, nameof(DoorNoise));
            Require(DoorMuffle, 0, MaxNoise, nameof(DoorMuffle));
            Require(AimAssistHalfAngle, 0, Trig.FullTurn / 8, nameof(AimAssistHalfAngle));
            Require(FireIntervalTicks, 1, MaxTicks, nameof(FireIntervalTicks));
            Require(ReloadTicks, 1, MaxTicks, nameof(ReloadTicks));
            Require(MagazineSize, 1, MaxCarry, nameof(MagazineSize));
            Require(StartMagazine, 0, MagazineSize, nameof(StartMagazine));
            Require(ReserveCap, 0, MaxCarry, nameof(ReserveCap));
            Require(StartReserve, 0, ReserveCap, nameof(StartReserve));
            Require(ShotRange, Units.Tile, MaxSightRange, nameof(ShotRange));
            Require(MaxHealth, 1, MaxCarry, nameof(MaxHealth));
            Require(InvulnerableTicks, 1, MaxTicks, nameof(InvulnerableTicks));
            Require(KnockbackTicks, 0, InvulnerableTicks, nameof(KnockbackTicks));
            Require(KnockbackSpeed, 1, MaxSpeed, nameof(KnockbackSpeed));
            if (KnockbackSpeed * 2 >= BodySize) { throw new ArgumentOutOfRangeException(nameof(KnockbackSpeed), KnockbackSpeed, "ノックバックの 1 Tick の移動量は体の大きさの半分未満にしてください。"); }
            Require(HerbHeal, 1, MaxHealth, nameof(HerbHeal));
            Require(HerbCap, 0, MaxCarry, nameof(HerbCap));
            Require(StartHerbs, 0, HerbCap, nameof(StartHerbs));
            Require(AmbientSight, 0, MaxSightRange, nameof(AmbientSight));
            Require(LightRange, AmbientSight, MaxSightRange, nameof(LightRange));
            Require(LightHalfAngle, 1, Trig.FullTurn / 2, nameof(LightHalfAngle));
            Require(TimeLimitTicks, 1, MaxTimeLimit, nameof(TimeLimitTicks));
            Require(SearchRadius, 0, MaxNoise, nameof(SearchRadius));
            Require(EnemyTurnSpeed, 1, Trig.FullTurn / 2, nameof(EnemyTurnSpeed));
            Require(LookSweep, 0, Trig.FullTurn / 2, nameof(LookSweep));
            Require(LookPeriodTicks, 4, MaxTicks, nameof(LookPeriodTicks));
            if (LookPeriodTicks % 4 != 0) { throw new ArgumentOutOfRangeException(nameof(LookPeriodTicks), LookPeriodTicks, "見回しの周期は 4 の倍数にしてください。"); }
            Require(InvestigateLookTicks, 1, MaxTicks, nameof(InvestigateLookTicks));
            Require(SearchLookTicks, 1, MaxTicks, nameof(SearchLookTicks));
            if (Wanderer == null) { throw new ArgumentException("徘徊者の設定がありません。", nameof(Wanderer)); }
            if (Stalker == null) { throw new ArgumentException("追跡者の設定がありません。", nameof(Stalker)); }
            Wanderer.Validate(nameof(Wanderer), this);
            Stalker.Validate(nameof(Stalker), this);
            if (!Wanderer.Killable) { throw new ArgumentOutOfRangeException(nameof(Wanderer), "徘徊者は倒せる（体力 1 以上）ようにしてください。"); }
            if (Stalker.Killable) { throw new ArgumentOutOfRangeException(nameof(Stalker), "追跡者は倒せない（体力 0）ようにしてください。"); }
            if (Wanderer.ChaseSpeed >= WalkSpeed) { throw new ArgumentOutOfRangeException(nameof(Wanderer), Wanderer.ChaseSpeed, "徘徊者の追う速さは歩きより遅くしてください（歩いて離れられる）。"); }
            if (Stalker.ChaseSpeed <= WalkSpeed) { throw new ArgumentOutOfRangeException(nameof(Stalker), Stalker.ChaseSpeed, "追跡者の追う速さは歩きより速くしてください（走らないと離れられない）。"); }
            if (Wanderer.RecoverTicks < InvulnerableTicks) { throw new ArgumentOutOfRangeException(nameof(Wanderer), Wanderer.RecoverTicks, "徘徊者が触れた後に止まる Tick 数は、無敵の Tick 数以上にしてください（無敵が明けた直後に同じ敵に続けて触れない）。"); }
            if (Stalker.RecoverTicks < InvulnerableTicks) { throw new ArgumentOutOfRangeException(nameof(Stalker), Stalker.RecoverTicks, "追跡者が触れた後に止まる Tick 数は、無敵の Tick 数以上にしてください（無敵が明けた直後に同じ敵に続けて触れない）。"); }
            if (!Stalker.OpensDoors) { throw new ArgumentOutOfRangeException(nameof(Stalker), "追跡者は扉を開けられる（開ける Tick 数 1 以上）ようにしてください。"); }
        }

        /// <summary>進行中の試合が設定の書き換えの影響を受けないよう、敵の設定まで複製する。</summary>
        /// <summary>全ての値を混ぜる（試合の指紋）。項目を足したら、ここにも足す（全ての項目が指紋を変えることをテストで確かめる）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(BodySize);
            hash.Mix(WalkSpeed);
            hash.Mix(RunSpeed);
            hash.Mix(StepTicks);
            hash.Mix(WalkNoise);
            hash.Mix(RunNoise);
            hash.Mix(GunNoise);
            hash.Mix(DoorNoise);
            hash.Mix(DoorMuffle);
            hash.Mix(AimAssistHalfAngle);
            hash.Mix(FireIntervalTicks);
            hash.Mix(ReloadTicks);
            hash.Mix(MagazineSize);
            hash.Mix(StartMagazine);
            hash.Mix(StartReserve);
            hash.Mix(ReserveCap);
            hash.Mix(ShotRange);
            hash.Mix(MaxHealth);
            hash.Mix(InvulnerableTicks);
            hash.Mix(KnockbackTicks);
            hash.Mix(KnockbackSpeed);
            hash.Mix(HerbHeal);
            hash.Mix(HerbCap);
            hash.Mix(StartHerbs);
            hash.Mix(AmbientSight);
            hash.Mix(LightRange);
            hash.Mix(LightHalfAngle);
            hash.Mix(TimeLimitTicks);
            hash.Mix(SearchRadius);
            hash.Mix(EnemyTurnSpeed);
            hash.Mix(LookSweep);
            hash.Mix(LookPeriodTicks);
            hash.Mix(InvestigateLookTicks);
            hash.Mix(SearchLookTicks);
            Wanderer.MixInto(ref hash);
            Stalker.MixInto(ref hash);
        }

        public HorrorConfig Copy()
        {
            var copy = (HorrorConfig)MemberwiseClone();
            copy.Wanderer = Wanderer?.Copy()!;
            copy.Stalker = Stalker?.Copy()!;
            return copy;
        }

        internal static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max) { throw new ArgumentOutOfRangeException(name, value, $"{min}〜{max} の範囲で指定してください。"); }
        }
    }
}
