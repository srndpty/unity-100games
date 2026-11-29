using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 調整用の集計（明示的に実行する）：CPU の設定の組を替えた戦略どうしを、座席を入れ替えて対戦させ、
    /// 勝敗・時間に加えて、経済（兵舎の完成・最初の攻撃・収入・人口で止まった時間・作業員の稼働）と失敗（拒否・建設の失敗・行けない仕事）を数える。
    /// </summary>
    public sealed class StrategyProbe
    {
        private static readonly (string Name, CpuSettings S)[] _profiles =
        {
            ("現行", new CpuSettings()),
            ("早期攻撃", CpuSettings.EarlyAttack()),
            ("経済", CpuSettings.Economy()),
        };

        private sealed class Tally
        {
            public int Games;
            public int Wins;
            public int Undecided;
            public long Ticks;
            public long FirstBarracks;
            public int FirstBarracksCount;
            public long FirstAttack;
            public int FirstAttackCount;
            public long Income;
            public long SupplyBlockedTicks;
            public long Mining;
            public long Walking;
            public long Building;
            public long IdleTicks;
            public int Rejected;
            public int BuildFailed;
            public int JobFailed;
        }

        private static void Play(int seed, CpuSettings a, CpuSettings b, Tally ta, Tally tb)
        {
            var m = Match.Create(AppLab.Rules, seed);
            var cpus = new[] { new CpuPlayer(0, a, seed), new CpuPlayer(1, b, seed) };
            var tallies = new[] { ta, tb };
            var barracks = new int[2] { -1, -1 };
            var attack = new int[2] { -1, -1 };
            while (!m.IsOver && m.Tick < 36000)
            {
                for (var s = 0; s < 2; s++)
                {
                    foreach (var c in cpus[s].Think(m)) { cpus[s].Report(c, m.Issue(s, c)); }
                }

                m.Step();
                foreach (var e in m.Events)
                {
                    if (e.Side is < 0 or > 1) { continue; }
                    if (e.Kind == GameEventKind.BuildFailed) { tallies[e.Side].BuildFailed++; }
                    if (e.Kind == GameEventKind.JobFailed) { tallies[e.Side].JobFailed++; }
                    if (e.Kind == GameEventKind.Completed && (BuildingKind)e.Amount == BuildingKind.Barracks && barracks[e.Side] < 0) { barracks[e.Side] = m.Tick; }
                }

                for (var s = 0; s < 2; s++)
                {
                    if (attack[s] < 0 && cpus[s].Waves > 0) { attack[s] = m.Tick; }
                    var t = tallies[s];
                    foreach (var bld in m.Buildings)
                    {
                        if (bld.Side == s && bld.Queue.Blocked == QueueBlock.Supply) { t.SupplyBlockedTicks++; }
                    }

                    foreach (var u in m.Units)
                    {
                        if (u.Side != s || u.Kind != UnitKind.Worker) { continue; }
                        switch (u.Phase)
                        {
                            case JobPhase.Mining: t.Mining++; break;
                            case JobPhase.ToNode or JobPhase.ToDrop or JobPhase.ToSite or JobPhase.Moving: t.Walking++; break;
                            case JobPhase.Constructing: t.Building++; break;
                            default: t.IdleTicks++; break;
                        }
                    }
                }
            }

            for (var s = 0; s < 2; s++)
            {
                var t = tallies[s];
                t.Games++;
                if (!m.IsOver) { t.Undecided++; }
                else if (m.Winner == s) { t.Wins++; }
                t.Ticks += m.Tick;
                if (barracks[s] >= 0)
                {
                    t.FirstBarracks += barracks[s];
                    t.FirstBarracksCount++;
                }

                if (attack[s] >= 0)
                {
                    t.FirstAttack += attack[s];
                    t.FirstAttackCount++;
                }

                var tr = m.TreasuryOf(s);
                t.Income += (tr.IncomeOre + tr.IncomeWood) * Match.TicksPerSecond * 60 / System.Math.Max(1, m.Tick);
                t.Rejected += cpus[s].Rejected;
            }
        }

        private static string Sec(long ticks, int n) => n == 0 ? "—" : (ticks / n / Match.TicksPerSecond).ToString(CultureInfo.InvariantCulture) + " 秒";

        [Test]
        [Explicit("調整用の集計")]
        public void CompareStrategies()
        {
            foreach (var (name, s) in _profiles.Skip(1))
            {
                var me = new Tally();
                var base0 = new Tally();
                for (var seed = 1; seed <= 6; seed++)
                {
                    Play(seed, s, _profiles[0].S, me, base0);
                    Play(seed, _profiles[0].S, s, base0, me);
                }

                foreach (var (label, t) in new[] { (name, me), ("現行", base0) })
                {
                    var work = (double)(t.Mining + t.Walking + t.Building + t.IdleTicks);
                    TestContext.WriteLine(
                        $"{name} 対 現行｜{label}：勝ち {t.Wins}/{t.Games}（未決着 {t.Undecided}）・平均 {Sec(t.Ticks, t.Games)}・兵舎 {Sec(t.FirstBarracks, t.FirstBarracksCount)}・最初の攻撃 {Sec(t.FirstAttack, t.FirstAttackCount)}・" +
                        $"収入 {t.Income / t.Games}/分・人口で止まった {t.SupplyBlockedTicks / t.Games / Match.TicksPerSecond} 秒・作業員 掘る {t.Mining * 100 / work:F0}% 歩く {t.Walking * 100 / work:F0}% 建てる {t.Building * 100 / work:F0}% 待つ {t.IdleTicks * 100 / work:F0}%・" +
                        $"拒否 {t.Rejected}・建設の失敗 {t.BuildFailed}・行けない仕事 {t.JobFailed}");
                }
            }
        }
    }
}
