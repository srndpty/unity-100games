using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 対戦の規則の調整値（全て整数。位置と速度は 1 ピクセル = 256 単位、時間は Tick = 1/60 秒）。Unity の設定アセットから写す。
    /// 範囲は <see cref="Validate"/> で検証し、対戦は検証を通った変更できない写し（<see cref="BattleRules"/>）だけを使う。
    /// </summary>
    public sealed class BattleConfig
    {
        public int TeamSize = 3;
        public int MaxHp = 100;

        /// <summary>人物の円の半径（ピクセル）。</summary>
        public int WormRadius = 6;

        /// <summary>重力（単位/Tick²）。</summary>
        public int Gravity = 20;

        /// <summary>歩く速さ（単位/Tick）。</summary>
        public int WalkSpeed = 72;

        /// <summary>歩くときに登れる段の高さ（ピクセル）。</summary>
        public int ClimbStep = 3;

        public int JumpSpeedX = 512;
        public int JumpSpeedY = 900;

        /// <summary>着地でダメージを受けない下向きの速さの上限（単位/Tick）。</summary>
        public int FallSafeSpeed = 1600;

        /// <summary>安全な速さを 256 単位/Tick 超えるごとのダメージ。</summary>
        public int FallDamagePerStep = 4;

        /// <summary>動く物の速さの上限（単位/Tick。1 Tick の歩みの数を抑える）。</summary>
        public int MaxSpeed = 4096;

        /// <summary>強さ 100 の撃ち出しの速さ（単位/Tick）。</summary>
        public int MaxShotSpeed = 2300;

        /// <summary>Space を押してから強さが 100 になるまでの Tick。</summary>
        public int PowerTicks = 60;

        /// <summary>風 1 段あたりの加速（単位/Tick²、バズーカだけ）。</summary>
        public int WindAccel = 1;

        /// <summary>風の段の最大（−〜＋）。</summary>
        public int MaxWind = 10;

        public int ProjectileRadius = 2;

        public int BazookaRadius = 40;
        public int BazookaDamage = 50;
        public int GrenadeRadius = 40;
        public int GrenadeDamage = 50;
        public int GrenadeFuseTicks = 180;

        /// <summary>手榴弾の反発係数（/256）。</summary>
        public int GrenadeRestitution = 128;

        public int ShotgunRadius = 12;
        public int ShotgunDamage = 25;

        /// <summary>ショットガンの届く距離（ピクセル）。</summary>
        public int ShotgunRange = 480;

        public int ShotgunShots = 2;
        public int DynamiteRadius = 60;
        public int DynamiteDamage = 75;
        public int DynamiteFuseTicks = 300;

        /// <summary>爆発の中心での吹き飛ばしの速さ（単位/Tick）。</summary>
        public int KnockSpeed = 1400;

        /// <summary>狙いの角度の範囲（度、水平が 0、上が正）。</summary>
        public int AimMin = -80;

        public int AimMax = 85;

        /// <summary>水面の高さ（ピクセル）。人物の中心がこれより下なら退場。</summary>
        public int WaterLevel = 24;

        /// <summary>構えの時間（Tick、既定 30 秒）。</summary>
        public int TurnTicks = 1800;

        /// <summary>撃った後の退避の時間（Tick）。</summary>
        public int RetreatTicks = 180;

        /// <summary>落ち着き待ちの上限（Tick）。超えたら全員を止めて精算する。</summary>
        public int SettleCapTicks = 600;

        /// <summary>このターン数で、残りの体力の合計で決着する。</summary>
        public int MaxTurns = 60;

        /// <summary>地形の生成：起伏の高さの範囲（ピクセル）。</summary>
        public int HillMin = 120;

        public int HillMax = 360;

        /// <summary>地形の生成：洞穴の数。</summary>
        public int Caves = 3;

        public BattleConfig Copy() => (BattleConfig)MemberwiseClone();

        /// <summary>範囲の外の値を全て挙げる（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(TeamSize), TeamSize, 1, 6);
            Range(nameof(MaxHp), MaxHp, 1, 999);
            Range(nameof(WormRadius), WormRadius, 3, 12);
            Range(nameof(Gravity), Gravity, 1, 256);
            Range(nameof(WalkSpeed), WalkSpeed, 1, 256);
            Range(nameof(ClimbStep), ClimbStep, 0, 8);
            Range(nameof(JumpSpeedX), JumpSpeedX, 0, 2048);
            Range(nameof(JumpSpeedY), JumpSpeedY, 0, 2048);
            Range(nameof(FallSafeSpeed), FallSafeSpeed, 0, 8192);
            Range(nameof(FallDamagePerStep), FallDamagePerStep, 0, 100);
            Range(nameof(MaxSpeed), MaxSpeed, 256, 8192);
            Range(nameof(MaxShotSpeed), MaxShotSpeed, 256, MaxSpeed);
            Range(nameof(PowerTicks), PowerTicks, 1, 600);
            Range(nameof(WindAccel), WindAccel, 0, 16);
            Range(nameof(MaxWind), MaxWind, 0, 20);
            Range(nameof(ProjectileRadius), ProjectileRadius, 1, 8);
            Range(nameof(BazookaRadius), BazookaRadius, 1, 120);
            Range(nameof(BazookaDamage), BazookaDamage, 0, 999);
            Range(nameof(GrenadeRadius), GrenadeRadius, 1, 120);
            Range(nameof(GrenadeDamage), GrenadeDamage, 0, 999);
            Range(nameof(GrenadeFuseTicks), GrenadeFuseTicks, 1, 1200);
            Range(nameof(GrenadeRestitution), GrenadeRestitution, 0, 256);
            Range(nameof(ShotgunRadius), ShotgunRadius, 1, 120);
            Range(nameof(ShotgunDamage), ShotgunDamage, 0, 999);
            Range(nameof(ShotgunRange), ShotgunRange, 1, 2000);
            Range(nameof(ShotgunShots), ShotgunShots, 1, 5);
            Range(nameof(DynamiteRadius), DynamiteRadius, 1, 120);
            Range(nameof(DynamiteDamage), DynamiteDamage, 0, 999);
            Range(nameof(DynamiteFuseTicks), DynamiteFuseTicks, 1, 1200);
            Range(nameof(KnockSpeed), KnockSpeed, 0, MaxSpeed);
            Range(nameof(AimMin), AimMin, -90, 0);
            Range(nameof(AimMax), AimMax, 0, 90);
            Range(nameof(WaterLevel), WaterLevel, 0, Terrain.Height / 4);
            Range(nameof(TurnTicks), TurnTicks, 60, 36000);
            Range(nameof(RetreatTicks), RetreatTicks, 0, 3600);
            Range(nameof(SettleCapTicks), SettleCapTicks, 60, 3600);
            Range(nameof(MaxTurns), MaxTurns, 2, 1000);
            Range(nameof(HillMax), HillMax, 1, Terrain.Height - 80);
            Range(nameof(HillMin), HillMin, WaterLevel + (2 * WormRadius) + 8, HillMax);
            Range(nameof(Caves), Caves, 0, 12);
            return e;
        }
    }

    /// <summary>検証済みの規則の写し（変更できない）。対戦と複製が共有する（056 の知見）。</summary>
    public sealed class BattleRules
    {
        internal BattleRules(BattleConfig c)
        {
            TeamSize = c.TeamSize;
            MaxHp = c.MaxHp;
            WormRadius = c.WormRadius;
            Gravity = c.Gravity;
            WalkSpeed = c.WalkSpeed;
            ClimbStep = c.ClimbStep;
            JumpSpeedX = c.JumpSpeedX;
            JumpSpeedY = c.JumpSpeedY;
            FallSafeSpeed = c.FallSafeSpeed;
            FallDamagePerStep = c.FallDamagePerStep;
            MaxSpeed = c.MaxSpeed;
            MaxShotSpeed = c.MaxShotSpeed;
            PowerTicks = c.PowerTicks;
            WindAccel = c.WindAccel;
            MaxWind = c.MaxWind;
            ProjectileRadius = c.ProjectileRadius;
            BazookaRadius = c.BazookaRadius;
            BazookaDamage = c.BazookaDamage;
            GrenadeRadius = c.GrenadeRadius;
            GrenadeDamage = c.GrenadeDamage;
            GrenadeFuseTicks = c.GrenadeFuseTicks;
            GrenadeRestitution = c.GrenadeRestitution;
            ShotgunRadius = c.ShotgunRadius;
            ShotgunDamage = c.ShotgunDamage;
            ShotgunRange = c.ShotgunRange;
            ShotgunShots = c.ShotgunShots;
            DynamiteRadius = c.DynamiteRadius;
            DynamiteDamage = c.DynamiteDamage;
            DynamiteFuseTicks = c.DynamiteFuseTicks;
            KnockSpeed = c.KnockSpeed;
            AimMin = c.AimMin;
            AimMax = c.AimMax;
            WaterLevel = c.WaterLevel;
            TurnTicks = c.TurnTicks;
            RetreatTicks = c.RetreatTicks;
            SettleCapTicks = c.SettleCapTicks;
            MaxTurns = c.MaxTurns;
            HillMin = c.HillMin;
            HillMax = c.HillMax;
            Caves = c.Caves;
        }

        public int TeamSize { get; }
        public int MaxHp { get; }
        public int WormRadius { get; }
        public int Gravity { get; }
        public int WalkSpeed { get; }
        public int ClimbStep { get; }
        public int JumpSpeedX { get; }
        public int JumpSpeedY { get; }
        public int FallSafeSpeed { get; }
        public int FallDamagePerStep { get; }
        public int MaxSpeed { get; }
        public int MaxShotSpeed { get; }
        public int PowerTicks { get; }
        public int WindAccel { get; }
        public int MaxWind { get; }
        public int ProjectileRadius { get; }
        public int BazookaRadius { get; }
        public int BazookaDamage { get; }
        public int GrenadeRadius { get; }
        public int GrenadeDamage { get; }
        public int GrenadeFuseTicks { get; }
        public int GrenadeRestitution { get; }
        public int ShotgunRadius { get; }
        public int ShotgunDamage { get; }
        public int ShotgunRange { get; }
        public int ShotgunShots { get; }
        public int DynamiteRadius { get; }
        public int DynamiteDamage { get; }
        public int DynamiteFuseTicks { get; }
        public int KnockSpeed { get; }
        public int AimMin { get; }
        public int AimMax { get; }
        public int WaterLevel { get; }
        public int TurnTicks { get; }
        public int RetreatTicks { get; }
        public int SettleCapTicks { get; }
        public int MaxTurns { get; }
        public int HillMin { get; }
        public int HillMax { get; }
        public int Caves { get; }

        /// <summary>検証してから写しを作る。</summary>
        public static BattleRules From(BattleConfig config)
        {
            if (config == null) { throw new System.ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new System.ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new BattleRules(config);
        }

        /// <summary>武器の爆発の半径と最大ダメージ。</summary>
        public (int Radius, int Damage) Blast(Weapon weapon) => weapon switch
        {
            Weapon.Bazooka => (BazookaRadius, BazookaDamage),
            Weapon.Grenade => (GrenadeRadius, GrenadeDamage),
            Weapon.Shotgun => (ShotgunRadius, ShotgunDamage),
            _ => (DynamiteRadius, DynamiteDamage),
        };

        internal void MixInto(ref TileMotion.StateHash h)
        {
            foreach (var v in new[]
            {
                TeamSize, MaxHp, WormRadius, Gravity, WalkSpeed, ClimbStep, JumpSpeedX, JumpSpeedY, FallSafeSpeed, FallDamagePerStep,
                MaxSpeed, MaxShotSpeed, PowerTicks, WindAccel, MaxWind, ProjectileRadius, BazookaRadius, BazookaDamage, GrenadeRadius,
                GrenadeDamage, GrenadeFuseTicks, GrenadeRestitution, ShotgunRadius, ShotgunDamage, ShotgunRange, ShotgunShots,
                DynamiteRadius, DynamiteDamage, DynamiteFuseTicks, KnockSpeed, AimMin, AimMax, WaterLevel, TurnTicks, RetreatTicks,
                SettleCapTicks, MaxTurns, HillMin, HillMax, Caves,
            })
            {
                h.Mix(v);
            }
        }
    }

    /// <summary>武器。</summary>
    public enum Weapon
    {
        Bazooka = 0,
        Grenade,
        Shotgun,
        Dynamite,
    }
}
