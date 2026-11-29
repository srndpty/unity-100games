using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>スキルの対象の選び方。</summary>
    public enum Targeting
    {
        /// <summary>自分。敵への効果は自分の周り（<see cref="SkillDef.Radius"/>）の敵に当てる。</summary>
        Self = 0,

        /// <summary>射程内の指定した位置。敵への効果はその位置の周り（半径）の敵に当てる。</summary>
        Point = 1,

        /// <summary>指定した向き。弾の速さが 0 なら射程までの線（幅は半径）に即時に、正なら弾が飛んで当たる。貫通しなければ最初の 1 体だけ。</summary>
        Direction = 2,

        /// <summary>指定した位置に最も近い敵 1 体（位置から半径の中、自分から射程の中）。</summary>
        Unit = 3,
    }

    public enum EffectKind
    {
        /// <summary>敵へのダメージ（量 ＋ レベルごと）。</summary>
        Damage = 0,

        /// <summary>自分の回復。</summary>
        Heal = 1,

        /// <summary>自分の移動（方向：距離だけ、位置：その位置まで）。</summary>
        Dash = 2,

        /// <summary>敵の速さを割合（%）だけ下げる（Tick の間）。</summary>
        Slow = 3,

        /// <summary>敵を動けなくする（Tick の間）。</summary>
        Stun = 4,

        /// <summary>自分にダメージを先に受ける盾（量 ＋ レベルごと、Tick の間）。</summary>
        Shield = 5,
    }

    [Serializable]
    public sealed class Effect
    {
        public EffectKind Kind;
        public int Amount;
        public int PerLevel;
        public int Ticks;
        public int Percent;
        public int Distance;

        public Effect Copy() => (Effect)MemberwiseClone();

        /// <summary>敵に当てる効果か（それ以外は使った英雄自身に当てる）。</summary>
        public static bool OnEnemy(EffectKind k) => k == EffectKind.Damage || k == EffectKind.Slow || k == EffectKind.Stun;

        public int AmountAt(int level) => Amount + (PerLevel * (level - 1));
    }

    /// <summary>スキル 1 つ：対象・効果の列・クールダウン。効果は書いた順に当てる。スキルは英雄とミニオンにだけ当たる（建物には当たらない）。</summary>
    [Serializable]
    public sealed class SkillDef
    {
        public string Name = "";
        public Targeting Targeting;

        /// <summary>射程（位置・単体は使う英雄の中心から、方向は線・弾の届く長さ）。</summary>
        public int Range;

        /// <summary>範囲の半径（自分・位置）、線と弾の太さ（方向）、選ぶ範囲（単体）。</summary>
        public int Radius;

        /// <summary>弾の 1 Tick の速さ（方向だけ。0 なら即時の線）。</summary>
        public int Speed;

        /// <summary>貫通するか（方向だけ）。</summary>
        public bool Pierce;

        /// <summary>クールダウン（Tick）。発動した Tick からこの Tick 数の間は使えない。</summary>
        public int Cooldown;

        public Effect[] Effects = Array.Empty<Effect>();

        public SkillDef Copy()
        {
            var c = (SkillDef)MemberwiseClone();
            c.Effects = Array.ConvertAll(Effects ?? Array.Empty<Effect>(), x => x?.Copy()!);
            return c;
        }

        public bool Has(EffectKind kind)
        {
            foreach (var e in Effects) { if (e.Kind == kind) { return true; } }
            return false;
        }

        public void MixInto(ref StateHash h)
        {
            h.Mix((int)Targeting);
            h.Mix(Range);
            h.Mix(Radius);
            h.Mix(Speed);
            h.Mix(Pierce);
            h.Mix(Cooldown);
            h.Mix(Effects.Length);
            foreach (var e in Effects)
            {
                h.Mix((int)e.Kind);
                h.Mix(e.Amount);
                h.Mix(e.PerLevel);
                h.Mix(e.Ticks);
                h.Mix(e.Percent);
                h.Mix(e.Distance);
            }
        }
    }

    /// <summary>英雄 2 種のスキルの既定値と、スキルのデータの検証。</summary>
    public static class SkillBook
    {
        public const int Slots = 3;
        public const int MaxEffects = 4;
        public const int MaxRange = 12 * Lane.Cell;
        public const int MaxRadius = 4 * Lane.Cell;
        public const int MaxProjectileSpeed = 2 * Lane.Cell;

        /// <summary>方向のスキルの射程 ＋ 半径の上限（相手の半径を足しても掃引 <c>Sweep.First</c> の扱える範囲に収まる）。</summary>
        public const int MaxDirectionReach = 12 * Lane.Cell;

        public static HeroStats DefaultBlade() => new()
        {
            MaxHp = 700,
            HpPerLevel = 95,
            Damage = 66,
            DamagePerLevel = 5,
            Range = 1229,
            Cooldown = 20,
            Speed = 184,
            Radius = 410,
            Armor = 40,
            Skills = new[]
            {
                new SkillDef
                {
                    Name = "突進斬り", Targeting = Targeting.Direction, Range = 4 * Lane.Cell, Radius = 717, Pierce = true, Cooldown = 7 * Lane.TicksPerSecond,
                    Effects = new[]
                    {
                        new Effect { Kind = EffectKind.Damage, Amount = 70, PerLevel = 25 },
                        new Effect { Kind = EffectKind.Dash, Distance = 4 * Lane.Cell },
                    },
                },
                new SkillDef
                {
                    Name = "構え", Targeting = Targeting.Self, Cooldown = 12 * Lane.TicksPerSecond,
                    Effects = new[]
                    {
                        new Effect { Kind = EffectKind.Shield, Amount = 100, PerLevel = 25, Ticks = 3 * Lane.TicksPerSecond },
                        new Effect { Kind = EffectKind.Heal, Amount = 40, PerLevel = 10 },
                    },
                },
                new SkillDef
                {
                    Name = "断ち切り", Targeting = Targeting.Unit, Range = 1843, Radius = 1536, Cooldown = 14 * Lane.TicksPerSecond,
                    Effects = new[]
                    {
                        new Effect { Kind = EffectKind.Damage, Amount = 60, PerLevel = 20 },
                        new Effect { Kind = EffectKind.Stun, Ticks = Lane.TicksPerSecond },
                    },
                },
            },
        };

        public static HeroStats DefaultMage() => new()
        {
            MaxHp = 540,
            HpPerLevel = 80,
            Damage = 52,
            DamagePerLevel = 3,
            Range = 5632,
            Cooldown = 22,
            Speed = 169,
            Radius = 410,
            Armor = 15,
            Skills = new[]
            {
                new SkillDef
                {
                    Name = "光弾", Targeting = Targeting.Direction, Range = 9 * Lane.Cell, Radius = 358, Speed = 768, Cooldown = 5 * Lane.TicksPerSecond,
                    Effects = new[] { new Effect { Kind = EffectKind.Damage, Amount = 75, PerLevel = 25 } },
                },
                new SkillDef
                {
                    Name = "凍土", Targeting = Targeting.Point, Range = 7 * Lane.Cell, Radius = 2 * Lane.Cell, Cooldown = 10 * Lane.TicksPerSecond,
                    Effects = new[]
                    {
                        new Effect { Kind = EffectKind.Damage, Amount = 45, PerLevel = 15 },
                        new Effect { Kind = EffectKind.Slow, Percent = 40, Ticks = 2 * Lane.TicksPerSecond },
                    },
                },
                new SkillDef
                {
                    Name = "転移", Targeting = Targeting.Point, Range = 5 * Lane.Cell, Cooldown = 16 * Lane.TicksPerSecond,
                    Effects = new[] { new Effect { Kind = EffectKind.Dash } },
                },
            },
        };

        /// <summary>スキル 1 つの誤りを全て挙げる（空なら使える）。対象と効果の組み合わせ・値の範囲・最大レベルでの量。</summary>
        public static List<string> Validate(SkillDef? s, int maxLevel)
        {
            var e = new List<string>();
            if (s == null) { e.Add("がない"); return e; }
            void Range(string field, long v, long min, long max)
            {
                if (v < min || v > max) { e.Add($"{field} は {min}〜{max}（{v}）"); }
            }

            if (string.IsNullOrWhiteSpace(s.Name)) { e.Add("Name が空"); }
            if (!Enum.IsDefined(typeof(Targeting), s.Targeting)) { e.Add($"Targeting が不明（{(int)s.Targeting}）"); return e; }
            Range(nameof(s.Cooldown), s.Cooldown, 1, 120 * Lane.TicksPerSecond);
            if (s.Effects == null || s.Effects.Length < 1 || s.Effects.Length > MaxEffects)
            {
                e.Add($"Effects は 1〜{MaxEffects} 個");
                return e;
            }

            var enemyEffects = false;
            foreach (var x in s.Effects)
            {
                if (x == null) { e.Add("Effects に空がある"); return e; }
                if (Effect.OnEnemy(x.Kind)) { enemyEffects = true; }
            }

            switch (s.Targeting)
            {
                case Targeting.Self:
                    Range(nameof(s.Range), s.Range, 0, 0);
                    Range(nameof(s.Radius), s.Radius, enemyEffects ? 1 : 0, MaxRadius);
                    break;
                case Targeting.Point:
                    Range(nameof(s.Range), s.Range, 1, MaxRange);
                    Range(nameof(s.Radius), s.Radius, enemyEffects ? 1 : 0, MaxRadius);
                    break;
                case Targeting.Direction:
                    Range(nameof(s.Range), s.Range, 1, MaxDirectionReach);
                    Range(nameof(s.Radius), s.Radius, 1, MaxRadius);
                    Range("Range + Radius", (long)s.Range + s.Radius, 2, MaxDirectionReach);
                    Range(nameof(s.Speed), s.Speed, 0, MaxProjectileSpeed);
                    break;
                case Targeting.Unit:
                    Range(nameof(s.Range), s.Range, 1, MaxRange);
                    Range(nameof(s.Radius), s.Radius, 1, MaxRadius);
                    break;
            }

            if (s.Targeting != Targeting.Direction)
            {
                if (s.Speed != 0) { e.Add("Speed は方向のスキルだけ"); }
                if (s.Pierce) { e.Add("Pierce は方向のスキルだけ"); }
            }

            for (var i = 0; i < s.Effects.Length; i++)
            {
                var x = s.Effects[i];
                var p = $"Effects[{i}]（{x.Kind}）の";
                void R(string field, long v, long min, long max)
                {
                    if (v < min || v > max) { e.Add($"{p}{field} は {min}〜{max}（{v}）"); }
                }

                switch (x.Kind)
                {
                    case EffectKind.Damage:
                    case EffectKind.Heal:
                    case EffectKind.Shield:
                        R(nameof(x.Amount), x.Amount, 1, 10000);
                        R(nameof(x.PerLevel), x.PerLevel, 0, 10000);
                        R("最大レベルの量", x.Amount + ((long)x.PerLevel * (maxLevel - 1)), 1, 100000);
                        R(nameof(x.Ticks), x.Ticks, x.Kind == EffectKind.Shield ? 1 : 0, x.Kind == EffectKind.Shield ? 30 * Lane.TicksPerSecond : 0);
                        R(nameof(x.Percent), x.Percent, 0, 0);
                        R(nameof(x.Distance), x.Distance, 0, 0);
                        break;
                    case EffectKind.Slow:
                        R(nameof(x.Percent), x.Percent, 1, 90);
                        R(nameof(x.Ticks), x.Ticks, 1, 10 * Lane.TicksPerSecond);
                        R(nameof(x.Amount), x.Amount, 0, 0);
                        R(nameof(x.PerLevel), x.PerLevel, 0, 0);
                        R(nameof(x.Distance), x.Distance, 0, 0);
                        break;
                    case EffectKind.Stun:
                        R(nameof(x.Ticks), x.Ticks, 1, 5 * Lane.TicksPerSecond);
                        R(nameof(x.Amount), x.Amount, 0, 0);
                        R(nameof(x.PerLevel), x.PerLevel, 0, 0);
                        R(nameof(x.Percent), x.Percent, 0, 0);
                        R(nameof(x.Distance), x.Distance, 0, 0);
                        break;
                    case EffectKind.Dash:
                        R(nameof(x.Amount), x.Amount, 0, 0);
                        R(nameof(x.PerLevel), x.PerLevel, 0, 0);
                        R(nameof(x.Ticks), x.Ticks, 0, 0);
                        R(nameof(x.Percent), x.Percent, 0, 0);
                        if (s.Targeting == Targeting.Direction)
                        {
                            if (s.Speed != 0) { e.Add($"{p}移動は弾のスキルに使えない"); }
                            R(nameof(x.Distance), x.Distance, 1, s.Range);
                        }
                        else if (s.Targeting == Targeting.Point)
                        {
                            R(nameof(x.Distance), x.Distance, 0, 0);
                        }
                        else
                        {
                            e.Add($"{p}移動は方向か位置のスキルだけ");
                        }

                        break;
                    default:
                        e.Add($"Effects[{i}] の種類が不明（{(int)x.Kind}）");
                        break;
                }
            }

            return e;
        }
    }
}
