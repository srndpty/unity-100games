using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum Team
    {
        Blue = 0,
        Red = 1,
    }

    public enum HeroKind
    {
        /// <summary>剣士（近接）。</summary>
        Blade = 0,

        /// <summary>術士（遠隔）。</summary>
        Mage = 1,
    }

    public enum MinionKind
    {
        Melee = 0,
        Ranged = 1,
    }

    public enum UpgradeKind
    {
        Attack = 0,
        Health = 1,
        Speed = 2,
    }

    /// <summary>英雄の数値（距離は 1 マス ＝ <see cref="Lane.Cell"/> 単位、時間は Tick）。</summary>
    [Serializable]
    public sealed class HeroStats
    {
        public int MaxHp;
        public int HpPerLevel;
        public int Damage;
        public int DamagePerLevel;

        /// <summary>通常攻撃の射程（体の縁から相手の体の縁まで）。</summary>
        public int Range;

        /// <summary>通常攻撃の間隔（Tick）。</summary>
        public int Cooldown;

        /// <summary>1 Tick に進む距離。</summary>
        public int Speed;

        public int Radius;

        /// <summary>防御。被ダメージ × 100 / (100 + 防御)。</summary>
        public int Armor;

        /// <summary>Q・W・E の 3 つ。</summary>
        public SkillDef[] Skills = Array.Empty<SkillDef>();

        public HeroStats Copy()
        {
            var c = (HeroStats)MemberwiseClone();
            c.Skills = Array.ConvertAll(Skills ?? Array.Empty<SkillDef>(), s => s?.Copy()!);
            return c;
        }
    }

    [Serializable]
    public sealed class MinionStats
    {
        public int MaxHp;
        public int Damage;
        public int Range;
        public int Cooldown;
        public int Speed;
        public int Radius;

        /// <summary>英雄がとどめを刺したときのゴールド。</summary>
        public int Gold;

        public int Xp;

        public MinionStats Copy() => (MinionStats)MemberwiseClone();
    }

    [Serializable]
    public sealed class StructureStats
    {
        public int MaxHp;

        /// <summary>塔の 1 回の攻撃（基地は 0）。</summary>
        public int Damage;

        public int Range;
        public int Cooldown;
        public int Radius;

        public StructureStats Copy() => (StructureStats)MemberwiseClone();
    }

    /// <summary>
    /// 試合の規則の数値。Inspector で編集できるよう公開フィールドで持ち、<see cref="GameRules.From"/> で検証してから使う。
    /// 既定値は試遊の初期値。
    /// </summary>
    [Serializable]
    public sealed class GameConfig
    {
        /// <summary>制限時間（Tick）。</summary>
        public int TimeLimitTicks = 15 * 60 * Lane.TicksPerSecond;

        public int FirstWaveTick = 10 * Lane.TicksPerSecond;
        public int WaveInterval = 30 * Lane.TicksPerSecond;
        public int WaveMelee = 3;
        public int WaveRanged = 2;

        /// <summary>この波の数ごとに、ミニオンの体力と攻撃を <see cref="WaveGrowthPercent"/> % 増やす。</summary>
        public int WaveGrowthEvery = 5;

        public int WaveGrowthPercent = 10;

        /// <summary>敵の塔を 1 本壊すごとに、その陣営の以後のミニオンの体力と攻撃を増やす割合（%）。押し始めた側が押し切れるようにする。</summary>
        public int TowerBonusPercent = 20;

        /// <summary>ミニオンの建物への攻撃の倍率（%）。</summary>
        public int MinionStructurePercent = 200;

        /// <summary>ミニオンが標的を探す距離（中心どうし）。</summary>
        public int MinionSense = 6 * Lane.Cell;

        /// <summary>持ち場からこの距離を超えて追ったら諦めて戻る。</summary>
        public int LeashRange = 8 * Lane.Cell;

        /// <summary>味方の英雄を攻撃した敵の英雄を、塔とミニオンが優先して狙う期間（Tick、ちょうどを含む）。</summary>
        public int CallForHelpTicks = 2 * Lane.TicksPerSecond;

        /// <summary>英雄の攻撃移動で敵を探す距離（体の縁どうし）。</summary>
        public int HeroAcquireRange = 6 * Lane.Cell;

        public MinionStats Melee = new() { MaxHp = 450, Damage = 12, Range = 820, Cooldown = 25, Speed = 128, Radius = 358, Gold = 20, Xp = 30 };
        public MinionStats Ranged = new() { MaxHp = 300, Damage = 22, Range = 5 * Lane.Cell, Cooldown = 32, Speed = 128, Radius = 358, Gold = 15, Xp = 30 };

        public StructureStats OuterTower = new() { MaxHp = 1500, Damage = 120, Range = 7 * Lane.Cell, Cooldown = 20, Radius = 920 };
        public StructureStats InnerTower = new() { MaxHp = 1800, Damage = 150, Range = 7 * Lane.Cell, Cooldown = 20, Radius = 920 };
        public StructureStats Base = new() { MaxHp = 2500, Radius = 1640 };

        /// <summary>塔を壊した陣営の英雄に渡るゴールド。</summary>
        public int TowerGold = 150;

        public HeroStats Blade = SkillBook.DefaultBlade();
        public HeroStats Mage = SkillBook.DefaultMage();

        public int HeroBounty = 300;
        public int HeroXpBase = 120;
        public int HeroXpPerLevel = 30;

        /// <summary>敵が倒れたとき、この距離（中心どうし）の中にいる英雄が経験値を得る。</summary>
        public int XpRange = 9 * Lane.Cell;

        /// <summary>レベル 1〜N に必要な累計の経験値（先頭は 0、長さが最大レベル）。</summary>
        public int[] LevelXp = { 0, 100, 240, 420, 640, 900 };

        public int RespawnBaseTicks = 6 * Lane.TicksPerSecond;
        public int RespawnPerLevelTicks = 2 * Lane.TicksPerSecond;

        /// <summary>泉の半径（<see cref="Lane.FountainCenter"/> から）。</summary>
        public int FountainRadius = 5 * Lane.Cell / 2;

        /// <summary>泉で 1 秒ごとに回復する最大体力の割合（%）。</summary>
        public int FountainHealPercent = 10;

        /// <summary>泉に入った敵の英雄が 1 秒ごとに受ける固定ダメージ。</summary>
        public int FountainDamage = 200;

        /// <summary>1 秒ごとの自動のゴールド。</summary>
        public int PassiveGold = 2;

        public int StartGold;

        public int UpgradeAttack = 12;
        public int UpgradeHealth = 150;

        /// <summary>速さの強化 1 段で 1 Tick に増える距離。</summary>
        public int UpgradeSpeed = 15;

        /// <summary>強化の各段の価格（長さが段の上限）。</summary>
        public int[] UpgradePrices = { 300, 500, 800 };

        public HeroStats Of(HeroKind k) => k == HeroKind.Blade ? Blade : Mage;

        public MinionStats Of(MinionKind k) => k == MinionKind.Melee ? Melee : Ranged;

        public GameConfig Copy()
        {
            var c = (GameConfig)MemberwiseClone();
            c.Melee = Melee?.Copy()!;
            c.Ranged = Ranged?.Copy()!;
            c.OuterTower = OuterTower?.Copy()!;
            c.InnerTower = InnerTower?.Copy()!;
            c.Base = Base?.Copy()!;
            c.Blade = Blade?.Copy()!;
            c.Mage = Mage?.Copy()!;
            c.LevelXp = (int[])(LevelXp ?? Array.Empty<int>()).Clone();
            c.UpgradePrices = (int[])(UpgradePrices ?? Array.Empty<int>()).Clone();
            return c;
        }

        /// <summary>範囲の外の値を全て挙げる（空なら使える）。</summary>
        public List<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long v, long min, long max)
            {
                if (v < min || v > max) { e.Add($"{name} は {min}〜{max}（{v}）"); }
            }

            Range(nameof(TimeLimitTicks), TimeLimitTicks, 60 * Lane.TicksPerSecond, 60 * 60 * Lane.TicksPerSecond);
            Range(nameof(FirstWaveTick), FirstWaveTick, 1, 120 * Lane.TicksPerSecond);
            Range(nameof(WaveInterval), WaveInterval, 5 * Lane.TicksPerSecond, 120 * Lane.TicksPerSecond);
            Range(nameof(WaveMelee), WaveMelee, 0, 6);
            Range(nameof(WaveRanged), WaveRanged, 0, 6);
            Range("WaveMelee + WaveRanged", (long)WaveMelee + WaveRanged, 1, 8);
            Range(nameof(WaveGrowthEvery), WaveGrowthEvery, 1, 100);
            Range(nameof(WaveGrowthPercent), WaveGrowthPercent, 0, 100);
            Range(nameof(TowerBonusPercent), TowerBonusPercent, 0, 200);
            Range(nameof(MinionStructurePercent), MinionStructurePercent, 0, 1000);
            Range(nameof(MinionSense), MinionSense, Lane.Cell, 12 * Lane.Cell);
            Range(nameof(LeashRange), LeashRange, MinionSense, 20 * Lane.Cell);
            Range(nameof(CallForHelpTicks), CallForHelpTicks, 0, 10 * Lane.TicksPerSecond);
            Range(nameof(HeroAcquireRange), HeroAcquireRange, 0, 12 * Lane.Cell);
            Range(nameof(TowerGold), TowerGold, 0, 10000);
            Range(nameof(HeroBounty), HeroBounty, 0, 10000);
            Range(nameof(HeroXpBase), HeroXpBase, 0, 10000);
            Range(nameof(HeroXpPerLevel), HeroXpPerLevel, 0, 10000);
            Range(nameof(XpRange), XpRange, 0, 30 * Lane.Cell);
            Range(nameof(RespawnBaseTicks), RespawnBaseTicks, 1, 120 * Lane.TicksPerSecond);
            Range(nameof(RespawnPerLevelTicks), RespawnPerLevelTicks, 0, 30 * Lane.TicksPerSecond);
            // 泉は英雄の生まれる位置を含み、基地の正面・上下で殴る英雄に届かない大きさ（地図の置き場所から）。
            Range(nameof(FountainRadius), FountainRadius, 2 * Lane.Cell, 3 * Lane.Cell);
            Range(nameof(FountainHealPercent), FountainHealPercent, 0, 100);
            Range(nameof(FountainDamage), FountainDamage, 0, 10000);
            Range(nameof(PassiveGold), PassiveGold, 0, 100);
            Range(nameof(StartGold), StartGold, 0, 100000);
            Range(nameof(UpgradeAttack), UpgradeAttack, 0, 1000);
            Range(nameof(UpgradeHealth), UpgradeHealth, 0, 10000);
            Range(nameof(UpgradeSpeed), UpgradeSpeed, 0, 100);

            ValidateMinion(e, nameof(Melee), Melee);
            ValidateMinion(e, nameof(Ranged), Ranged);
            ValidateStructure(e, nameof(OuterTower), OuterTower, true);
            ValidateStructure(e, nameof(InnerTower), InnerTower, true);
            ValidateStructure(e, nameof(Base), Base, false);

            if (LevelXp == null || LevelXp.Length < 1 || LevelXp.Length > 18) { e.Add("LevelXp は 1〜18 個"); }
            else
            {
                if (LevelXp[0] != 0) { e.Add("LevelXp の先頭は 0"); }
                for (var i = 1; i < LevelXp.Length; i++)
                {
                    if (LevelXp[i] <= LevelXp[i - 1] || LevelXp[i] > 1_000_000) { e.Add($"LevelXp[{i}] は前より大きく 1000000 以下（{LevelXp[i]}）"); }
                }
            }

            if (UpgradePrices == null || UpgradePrices.Length < 1 || UpgradePrices.Length > 5) { e.Add("UpgradePrices は 1〜5 個"); }
            else
            {
                for (var i = 0; i < UpgradePrices.Length; i++) { Range($"UpgradePrices[{i}]", UpgradePrices[i], 1, 100000); }
            }

            var maxLevel = LevelXp?.Length ?? 1;
            var tiers = UpgradePrices?.Length ?? 0;
            foreach (HeroKind k in Enum.GetValues(typeof(HeroKind)))
            {
                var h = Of(k);
                if (h == null) { e.Add($"{k} がない"); continue; }
                ValidateHero(e, k.ToString(), h, maxLevel, tiers);
            }

            return e;
        }

        private void ValidateHero(List<string> e, string name, HeroStats h, int maxLevel, int tiers)
        {
            void Range(string field, long v, long min, long max)
            {
                if (v < min || v > max) { e.Add($"{name}.{field} は {min}〜{max}（{v}）"); }
            }

            Range(nameof(h.MaxHp), h.MaxHp, 1, 100000);
            Range(nameof(h.HpPerLevel), h.HpPerLevel, 0, 10000);
            Range(nameof(h.Damage), h.Damage, 1, 10000);
            Range(nameof(h.DamagePerLevel), h.DamagePerLevel, 0, 1000);
            Range(nameof(h.Range), h.Range, 0, 12 * Lane.Cell);
            Range(nameof(h.Cooldown), h.Cooldown, 1, 10 * Lane.TicksPerSecond);
            Range(nameof(h.Radius), h.Radius, Lane.Cell / 8, Lane.Cell / 2);
            Range(nameof(h.Armor), h.Armor, 0, 1000);

            // 押し合いと掃引の前提：強化を全て買っても 1 Tick の移動は半径以下。
            Range(nameof(h.Speed), h.Speed, 1, h.Radius);
            Range("Speed（強化の上限まで）", h.Speed + ((long)UpgradeSpeed * tiers), 1, h.Radius);

            // 最大レベル・強化の上限で体力と攻撃が int に収まる（041・043）。
            Range("MaxHp（最大レベルと強化）", h.MaxHp + ((long)h.HpPerLevel * (maxLevel - 1)) + ((long)UpgradeHealth * tiers), 1, 1_000_000);
            Range("Damage（最大レベルと強化）", h.Damage + ((long)h.DamagePerLevel * (maxLevel - 1)) + ((long)UpgradeAttack * tiers), 1, 1_000_000);

            if (h.Skills == null || h.Skills.Length != SkillBook.Slots)
            {
                e.Add($"{name}.Skills は {SkillBook.Slots} つ");
                return;
            }

            for (var i = 0; i < h.Skills.Length; i++)
            {
                foreach (var m in SkillBook.Validate(h.Skills[i], maxLevel)) { e.Add($"{name}.Skills[{i}] {m}"); }
            }
        }

        private static void ValidateMinion(List<string> e, string name, MinionStats? m)
        {
            if (m == null) { e.Add($"{name} がない"); return; }
            void Range(string field, long v, long min, long max)
            {
                if (v < min || v > max) { e.Add($"{name}.{field} は {min}〜{max}（{v}）"); }
            }

            Range(nameof(m.MaxHp), m.MaxHp, 1, 100000);
            Range(nameof(m.Damage), m.Damage, 1, 10000);
            Range(nameof(m.Range), m.Range, 0, 10 * Lane.Cell);
            Range(nameof(m.Cooldown), m.Cooldown, 1, 10 * Lane.TicksPerSecond);
            Range(nameof(m.Radius), m.Radius, Lane.Cell / 8, Lane.Cell / 2);
            Range(nameof(m.Speed), m.Speed, 1, m.Radius);
            Range(nameof(m.Gold), m.Gold, 0, 10000);
            Range(nameof(m.Xp), m.Xp, 0, 10000);
        }

        private static void ValidateStructure(List<string> e, string name, StructureStats? s, bool tower)
        {
            if (s == null) { e.Add($"{name} がない"); return; }
            void Range(string field, long v, long min, long max)
            {
                if (v < min || v > max) { e.Add($"{name}.{field} は {min}〜{max}（{v}）"); }
            }

            Range(nameof(s.MaxHp), s.MaxHp, 1, 1_000_000);

            // 置き場（レーンの縁）に収まる大きさ。
            Range(nameof(s.Radius), s.Radius, Lane.Cell / 2, 2 * Lane.Cell);
            if (tower)
            {
                Range(nameof(s.Damage), s.Damage, 1, 100000);
                Range(nameof(s.Range), s.Range, Lane.Cell, 12 * Lane.Cell);
                Range(nameof(s.Cooldown), s.Cooldown, 1, 10 * Lane.TicksPerSecond);
            }
        }
    }

    /// <summary>検証済みの規則の写し（変更できない。試合・CPU で共有してよい）。</summary>
    public sealed class GameRules
    {
        private readonly GameConfig _c;

        private GameRules(GameConfig c)
        {
            _c = c;
            var h = StateHash.Start();
            MixAll(ref h);
            Fingerprint = h.Value;
        }

        public static GameRules From(GameConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors), nameof(config)); }
            return new GameRules(config.Copy());
        }

        public static GameRules Default { get; } = From(new GameConfig());

        /// <summary>中の設定の複製（書き換えても規則は変わらない）。</summary>
        public GameConfig ToConfig() => _c.Copy();

        /// <summary>規則の指紋（作ったときに 1 回だけ計算する）。</summary>
        public uint Fingerprint { get; }

        public int TimeLimitTicks => _c.TimeLimitTicks;
        public int FirstWaveTick => _c.FirstWaveTick;
        public int WaveInterval => _c.WaveInterval;
        public int WaveMelee => _c.WaveMelee;
        public int WaveRanged => _c.WaveRanged;
        public int WaveGrowthEvery => _c.WaveGrowthEvery;
        public int WaveGrowthPercent => _c.WaveGrowthPercent;
        public int TowerBonusPercent => _c.TowerBonusPercent;
        public int MinionStructurePercent => _c.MinionStructurePercent;
        public int MinionSense => _c.MinionSense;
        public int LeashRange => _c.LeashRange;
        public int CallForHelpTicks => _c.CallForHelpTicks;
        public int HeroAcquireRange => _c.HeroAcquireRange;
        public int TowerGold => _c.TowerGold;
        public int HeroBounty => _c.HeroBounty;
        public int HeroXpBase => _c.HeroXpBase;
        public int HeroXpPerLevel => _c.HeroXpPerLevel;
        public int XpRange => _c.XpRange;
        public int MaxLevel => _c.LevelXp.Length;
        public int RespawnBaseTicks => _c.RespawnBaseTicks;
        public int RespawnPerLevelTicks => _c.RespawnPerLevelTicks;
        public int FountainRadius => _c.FountainRadius;
        public int FountainHealPercent => _c.FountainHealPercent;
        public int FountainDamage => _c.FountainDamage;
        public int PassiveGold => _c.PassiveGold;
        public int StartGold => _c.StartGold;
        public int UpgradeAttack => _c.UpgradeAttack;
        public int UpgradeHealth => _c.UpgradeHealth;
        public int UpgradeSpeed => _c.UpgradeSpeed;
        public int UpgradeTiers => _c.UpgradePrices.Length;

        /// <summary>レベル <paramref name="level"/> に必要な累計の経験値。</summary>
        public int LevelXp(int level) => _c.LevelXp[level - 1];

        /// <summary>段 <paramref name="tier"/>（0 始まり）の価格。</summary>
        public int UpgradePrice(int tier) => _c.UpgradePrices[tier];

        public int MaxHp(HeroKind k) => _c.Of(k).MaxHp;
        public int HpPerLevel(HeroKind k) => _c.Of(k).HpPerLevel;
        public int Damage(HeroKind k) => _c.Of(k).Damage;
        public int DamagePerLevel(HeroKind k) => _c.Of(k).DamagePerLevel;
        public int Range(HeroKind k) => _c.Of(k).Range;
        public int Cooldown(HeroKind k) => _c.Of(k).Cooldown;
        public int Speed(HeroKind k) => _c.Of(k).Speed;
        public int Radius(HeroKind k) => _c.Of(k).Radius;
        public int Armor(HeroKind k) => _c.Of(k).Armor;

        /// <summary>スキルの複製（書き換えても規則は変わらない）。</summary>
        public SkillDef Skill(HeroKind k, int slot) => _c.Of(k).Skills[slot].Copy();

        internal SkillDef SkillRef(HeroKind k, int slot) => _c.Of(k).Skills[slot];

        public int MaxHp(MinionKind k) => _c.Of(k).MaxHp;
        public int Damage(MinionKind k) => _c.Of(k).Damage;
        public int Range(MinionKind k) => _c.Of(k).Range;
        public int Cooldown(MinionKind k) => _c.Of(k).Cooldown;
        public int Speed(MinionKind k) => _c.Of(k).Speed;
        public int Radius(MinionKind k) => _c.Of(k).Radius;
        public int Gold(MinionKind k) => _c.Of(k).Gold;
        public int Xp(MinionKind k) => _c.Of(k).Xp;

        public int MaxHp(ActorKind k) => Structure(k).MaxHp;
        public int Damage(ActorKind k) => Structure(k).Damage;
        public int Range(ActorKind k) => Structure(k).Range;
        public int Cooldown(ActorKind k) => Structure(k).Cooldown;
        public int Radius(ActorKind k) => Structure(k).Radius;

        private StructureStats Structure(ActorKind k) => k switch
        {
            ActorKind.OuterTower => _c.OuterTower,
            ActorKind.InnerTower => _c.InnerTower,
            ActorKind.Base => _c.Base,
            _ => throw new ArgumentOutOfRangeException(nameof(k), k, "建物ではない"),
        };

        private void MixAll(ref StateHash h)
        {
            foreach (var v in new long[]
            {
                _c.TimeLimitTicks, _c.FirstWaveTick, _c.WaveInterval, _c.WaveMelee, _c.WaveRanged, _c.WaveGrowthEvery, _c.WaveGrowthPercent, _c.TowerBonusPercent, _c.MinionStructurePercent, _c.MinionSense,
                _c.LeashRange, _c.CallForHelpTicks, _c.HeroAcquireRange, _c.TowerGold, _c.HeroBounty, _c.HeroXpBase, _c.HeroXpPerLevel, _c.XpRange,
                _c.RespawnBaseTicks, _c.RespawnPerLevelTicks, _c.FountainRadius, _c.FountainHealPercent, _c.FountainDamage, _c.PassiveGold, _c.StartGold,
                _c.UpgradeAttack, _c.UpgradeHealth, _c.UpgradeSpeed,
            })
            {
                h.Mix(v);
            }

            foreach (var v in _c.LevelXp) { h.Mix(v); }
            foreach (var v in _c.UpgradePrices) { h.Mix(v); }
            foreach (var m in new[] { _c.Melee, _c.Ranged })
            {
                foreach (var v in new[] { m.MaxHp, m.Damage, m.Range, m.Cooldown, m.Speed, m.Radius, m.Gold, m.Xp }) { h.Mix(v); }
            }

            foreach (var s in new[] { _c.OuterTower, _c.InnerTower, _c.Base })
            {
                foreach (var v in new[] { s.MaxHp, s.Damage, s.Range, s.Cooldown, s.Radius }) { h.Mix(v); }
            }

            foreach (var hero in new[] { _c.Blade, _c.Mage })
            {
                foreach (var v in new[] { hero.MaxHp, hero.HpPerLevel, hero.Damage, hero.DamagePerLevel, hero.Range, hero.Cooldown, hero.Speed, hero.Radius, hero.Armor }) { h.Mix(v); }
                foreach (var s in hero.Skills) { s.MixInto(ref h); }
            }
        }
    }
}
