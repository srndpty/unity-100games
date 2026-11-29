using System;
using System.Collections.Generic;
using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// コードレビューで勧められた比較実験（調整用。普段は流さない）。CPU は Core へ直接命令し（操縦役の入力の変換を通さない）、
    /// 同じシード・同じ英雄で座席（陣営）を入れ替えて比べる。
    /// </summary>
    public sealed class ReviewProbes
    {
        /// <summary>1 試合の集計（陣営ごと）。</summary>
        private sealed class Result
        {
            public Team? Winner;
            public EndReason Reason;
            public int Ticks;
            public Team? FirstTower;
            public int FirstTowerTick = -1;
            public readonly int[] Deaths = new int[2];
            public readonly int[] LastHits = new int[2];
            public readonly long[] Gold = new long[2];
            public readonly int[] Tiers = new int[2];
            public readonly int[] Casts = new int[2];
            public readonly int[] Rejects = new int[2];
            public readonly int[] Issued = new int[2];
            public readonly int[] SkillHits = new int[2];
            public readonly long[] HeroDamage = new long[2];
            public readonly long[] TowerDamageTaken = new long[2];
        }

        private static Result Play(GameRules rules, CpuSettings blue, CpuSettings red, int seed, HeroKind blueHero, HeroKind redHero, bool redFirst)
        {
            var m = new Match(rules, seed, new MatchSetup { BlueHero = blueHero, RedHero = redHero });
            var cpus = new[] { new CpuHero(Team.Blue, blue, seed), new CpuHero(Team.Red, red, seed) };
            var r = new Result();
            void Count(int from)
            {
                for (var i = from; i < m.Events.Count; i++)
                {
                    var e = m.Events[i];
                    var a = m.Find(e.Actor);
                    var o = m.Find(e.Other);
                    switch (e.Kind)
                    {
                        case GameEventKind.SkillHit:
                            r.SkillHits[(int)e.Team]++;
                            break;
                        case GameEventKind.Damaged when a != null && o != null && o.IsHero:
                            if (a.IsHero) { r.HeroDamage[(int)a.Team] += e.Amount; }
                            if (a.IsTower) { r.TowerDamageTaken[(int)o.Team] += e.Amount; }
                            break;
                        case GameEventKind.Died when a != null && a.IsTower && r.FirstTower == null:
                            r.FirstTower = Lane.Other(a.Team);
                            r.FirstTowerTick = m.Tick;
                            break;
                    }
                }
            }

            while (m.Status == MatchStatus.Running)
            {
                foreach (var cpu in redFirst ? new[] { cpus[1], cpus[0] } : cpus)
                {
                    foreach (var c in cpu.Think(m))
                    {
                        var start = m.Events.Count;
                        var res = m.Issue(cpu.Team, c);
                        Count(start);
                        r.Issued[(int)cpu.Team]++;
                        if (res != Rejection.None) { r.Rejects[(int)cpu.Team]++; }
                        else if (c.Kind == CommandKind.Cast) { r.Casts[(int)cpu.Team]++; }
                    }
                }

                m.Step();
                Count(0);
            }

            r.Winner = m.Winner;
            r.Reason = m.EndReason;
            r.Ticks = m.Tick;
            foreach (Team t in new[] { Team.Blue, Team.Red })
            {
                var h = m.Hero(t)!;
                r.Deaths[(int)t] = h.Deaths;
                r.LastHits[(int)t] = h.LastHits;
                r.Gold[(int)t] = h.GoldEarned;
                r.Tiers[(int)t] = h.Tier(UpgradeKind.Attack) + h.Tier(UpgradeKind.Health) + h.Tier(UpgradeKind.Speed);
            }

            return r;
        }

        private static readonly HeroKind[] _heroes = { HeroKind.Blade, HeroKind.Mage };

        /// <summary>P2-3：同じ試合で、命令を出す陣営の順（青 → 赤／赤 → 青）を入れ替えると勝敗が変わるか。</summary>
        [Test]
        [Explicit("調整用の統計")]
        public void SeatOrder()
        {
            var sb = new StringBuilder();
            int same = 0, changed = 0;
            var wins = new int[2, 3];
            foreach (var bh in _heroes)
            {
                foreach (var rh in _heroes)
                {
                    for (var seed = 1; seed <= 10; seed++)
                    {
                        for (var o = 0; o < 2; o++)
                        {
                            var r = Play(GameRules.Default, new CpuSettings(), new CpuSettings(), seed, bh, rh, o == 1);
                            wins[o, r.Winner == null ? 2 : (int)r.Winner.Value]++;
                        }

                        var a = Play(GameRules.Default, new CpuSettings(), new CpuSettings(), seed, bh, rh, false);
                        var b = Play(GameRules.Default, new CpuSettings(), new CpuSettings(), seed, bh, rh, true);
                        if (a.Winner == b.Winner) { same++; }
                        else { changed++; }
                    }
                }
            }

            sb.AppendLine($"[SeatOrder] 青 → 赤：青 {wins[0, 0]}・赤 {wins[0, 1]}・引き分け {wins[0, 2]}　赤 → 青：青 {wins[1, 0]}・赤 {wins[1, 1]}・引き分け {wins[1, 2]}　勝敗が同じ {same}・変わった {changed}（40 試合）");
            TestContext.WriteLine(sb.ToString());
        }

        private static CpuSettings Variant(string name) => name switch
        {
            "A 既定" => new CpuSettings(),
            "B 判断間隔" => new CpuSettings { ThinkInterval = 6 },
            "C 狙い" => new CpuSettings { AimError = 384 },
            "D スキル確率" => new CpuSettings { SkillChance = 70 },
            "E 仕掛ける差" => new CpuSettings { EngageMargin = 10 },
            "F Sharp" => CpuSettings.Sharp(),
            "H 撤退のスキルなし" => new CpuSettings { RetreatSkills = false },
            _ => throw new ArgumentException(name),
        };

        /// <summary>
        /// Sharp の分解：既定の CPU を相手に、1 つずつ変えた CPU（と現行の Sharp・撤退のスキルなし）が勝つ割合。
        /// 英雄の組 2 通り（剣士 − 術士・術士 − 剣士）× 座席 2 通り × シード 1〜5 の 20 試合ずつ。
        /// </summary>
        [Test]
        [Explicit("調整用の統計")]
        public void SharpAblation()
        {
            var sb = new StringBuilder();
            foreach (var name in new[] { "A 既定", "B 判断間隔", "C 狙い", "D スキル確率", "E 仕掛ける差", "F Sharp", "H 撤退のスキルなし" })
            {
                int win = 0, loss = 0, draw = 0, baseKills = 0, deaths = 0, lastHits = 0, casts = 0, rejects = 0, issued = 0, hits = 0, tiers = 0;
                long gold = 0, heroDamage = 0, towerDamage = 0;
                var n = 0;
                foreach (var mine in _heroes)
                {
                    foreach (var seat in new[] { Team.Blue, Team.Red })
                    {
                        for (var seed = 1; seed <= 5; seed++)
                        {
                            var other = MobaFlow.Opponent(mine);
                            var v = Variant(name);
                            var r = seat == Team.Blue
                                ? Play(GameRules.Default, v, new CpuSettings(), seed, mine, other, false)
                                : Play(GameRules.Default, new CpuSettings(), v, seed, other, mine, false);
                            var s = (int)seat;
                            n++;
                            if (r.Winner == seat) { win++; }
                            else if (r.Winner == null) { draw++; }
                            else { loss++; }
                            if (r.Winner == seat && r.Reason == EndReason.BaseDestroyed) { baseKills++; }
                            deaths += r.Deaths[s];
                            lastHits += r.LastHits[s];
                            casts += r.Casts[s];
                            rejects += r.Rejects[s];
                            issued += r.Issued[s];
                            hits += r.SkillHits[s];
                            tiers += r.Tiers[s];
                            gold += r.Gold[s];
                            heroDamage += r.HeroDamage[s];
                            towerDamage += r.TowerDamageTaken[s];
                        }
                    }
                }

                sb.AppendLine($"[Ablation] {name}：{win} 勝 {loss} 敗 {draw} 分（基地の破壊 {baseKills}）／1 試合あたり 倒れた {deaths / (double)n:F1}・とどめ {lastHits / (double)n:F1}・スキル {casts / (double)n:F1}（当たり {hits / (double)n:F1}）・拒否 {rejects}/{issued}・ゴールド {gold / n}・強化 {tiers / (double)n:F1}・英雄へのダメージ {heroDamage / n}・塔から受けたダメージ {towerDamage / n}");
            }

            TestContext.WriteLine(sb.ToString());
        }

        /// <summary>6.1：敵の塔を壊したときのミニオンの強化（0・10・20・30%）で、最初に塔を壊した陣営の勝率・基地の破壊の率・最初の塔から決着までの時間。</summary>
        [Test]
        [Explicit("調整用の統計")]
        public void TowerFeedback()
        {
            var sb = new StringBuilder();
            foreach (var bonus in new[] { 0, 10, 20, 30 })
            {
                var c = GameRules.Default.ToConfig();
                c.TowerBonusPercent = bonus;
                var rules = GameRules.From(c);
                int n = 0, firstWins = 0, firstTowers = 0, baseKills = 0, decided = 0;
                long afterFirst = 0;
                foreach (var bh in _heroes)
                {
                    foreach (var rh in _heroes)
                    {
                        for (var seed = 1; seed <= 5; seed++)
                        {
                            var r = Play(rules, new CpuSettings(), new CpuSettings(), seed, bh, rh, false);
                            n++;
                            if (r.Reason == EndReason.BaseDestroyed) { baseKills++; }
                            if (r.Winner != null) { decided++; }
                            if (r.FirstTower == null) { continue; }
                            firstTowers++;
                            if (r.Winner == r.FirstTower) { firstWins++; }
                            afterFirst += r.Ticks - r.FirstTowerTick;
                        }
                    }
                }

                sb.AppendLine($"[Feedback] 塔 1 本 +{bonus}%：{n} 試合、決着 {decided}（基地の破壊 {baseKills}）、塔が壊れた試合 {firstTowers}・そのうち最初に壊した陣営の勝ち {firstWins}、最初の塔から終わりまで平均 {(firstTowers == 0 ? 0 : afterFirst / firstTowers / Lane.TicksPerSecond)} 秒");
            }

            TestContext.WriteLine(sb.ToString());
        }
    }
}
