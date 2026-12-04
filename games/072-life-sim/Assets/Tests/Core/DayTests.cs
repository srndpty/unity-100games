using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>完了判定：1 日通して自律行動／住人の行動根拠ログが残る。再現性と勝敗。</summary>
    public sealed class DayTests
    {
        /// <summary>行動のない Tick（選び直しの段の後に行動がない）がこれを超えて続かない。</summary>
        private const int MaxIdleGap = 1;

        [Test]
        public void TheDayRunsAutonomouslyWithoutInput([Range(1, 24)] int seed)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            var gap = new int[run.ResidentCount];
            var used = new HashSet<ActionKind>();
            while (!run.Finished)
            {
                Lab.Step(run);
                for (var r = 0; r < run.ResidentCount; r++)
                {
                    var res = run.ResidentAt(r);
                    gap[r] = res.HasActivity ? 0 : gap[r] + 1;
                    Assert.That(gap[r], Is.LessThanOrEqualTo(MaxIdleGap), $"住人 {r} が Tick {run.Tick} で止まっている");
                    if (res.Using) { used.Add(res.Action); }
                }
            }

            Assert.That(run.Tick, Is.EqualTo(run.Rules.DayTicks));
            foreach (var a in new[] { ActionKind.Cook, ActionKind.Sleep, ActionKind.Shower })
            {
                Assert.That(used.Contains(a), Is.True, $"{a} が 1 日に一度も使われない");
            }

            Assert.That(used.Contains(ActionKind.Watch) || used.Contains(ActionKind.Read), Is.True, "楽しみの家具が使われない");
        }

        [Test]
        public void EveryDecisionIsLoggedWithItsUtilityBreakdown([Values(1, 2, 3)] int seed)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            var rules = run.Rules;
            while (!run.Finished) { run.Step(); }

            for (var r = 0; r < run.ResidentCount; r++)
            {
                var res = run.ResidentAt(r);
                Assert.That(res.Log.Count, Is.GreaterThan(4));
                var open = false;
                foreach (var e in res.Log)
                {
                    // 選んだ・終えたが交互に並ぶ（終えずに次を選ばない）
                    Assert.That(e.IsEnd, Is.EqualTo(open), $"住人 {r} の記録の並び（{e}）");
                    open = !e.IsEnd;
                    if (e.IsEnd) { continue; }

                    // 候補は効用の高い順で、効用は記録した欲求から計算した値と一致する
                    var prev = int.MaxValue;
                    foreach (var c in e.Candidates)
                    {
                        Assert.That(c.Utility, Is.LessThanOrEqualTo(prev));
                        prev = c.Utility;
                        Assert.That(c.Parts.Distance, Is.LessThanOrEqualTo(0));
                        Assert.That(c.Utility, Is.EqualTo(c.Parts.Need + c.Parts.Distance + c.Parts.Goal + c.Parts.Queue + c.Parts.Bonus));
                        if (c.Action == ActionKind.Work)
                        {
                            Assert.That(c.Parts.Need, Is.EqualTo(rules.WorkUtility));
                            continue;
                        }

                        var kind = rules.Map.Furniture[c.Furniture].Kind;
                        var starving = e.NeedAt(NeedKind.Hunger) < rules.StarvingBelow;
                        var expected = starving && kind == FurnitureKind.Stove
                            ? rules.StarvingUtility
                            : rules.Curve(e.NeedAt(Kinds.NeedOf(kind))) * rules.AdvertOf(kind) / 100;
                        Assert.That(c.Parts.Need, Is.EqualTo(expected), $"{e} の {c}");
                    }

                    // 選んだ行動は、始められる効用正の最初の候補（眠り込む・うろうろは除く）
                    if (e.Action == ActionKind.Idle || e.Action == ActionKind.Nap) { continue; }
                    Candidate? chosen = null;
                    foreach (var c in e.Candidates)
                    {
                        if (c.Status == CandidateStatus.Available && c.Utility > 0)
                        {
                            chosen = c;
                            break;
                        }
                    }

                    Assert.That(chosen.HasValue, Is.True, $"{e}");
                    Assert.That(chosen!.Value.Action, Is.EqualTo(e.Action), $"{e}");
                    Assert.That(chosen.Value.Furniture, Is.EqualTo(e.Furniture), $"{e}");
                }
            }
        }

        [Test]
        public void SameSeedAndInputsGiveTheSameDay()
        {
            var a = Play(11, withInput: true);
            var b = Play(11, withInput: true);
            Assert.That(b.StateHash(), Is.EqualTo(a.StateHash()));
            Assert.That(b.ResidentAt(0).Log.Count, Is.EqualTo(a.ResidentAt(0).Log.Count));
            Assert.That(Play(12, withInput: true).StateHash(), Is.Not.EqualTo(a.StateHash()));
            Assert.That(Play(11, withInput: false).StateHash(), Is.Not.EqualTo(a.StateHash()));
        }

        [Test]
        public void ACloneContinuesIdentically()
        {
            var run = new LifeRun(LifeRules.Default, 4);
            for (var i = 0; i < 300; i++) { run.Step(); }
            var copy = run.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
            while (!run.Finished)
            {
                run.Step();
                copy.Step();
                Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()), $"Tick {run.Tick}");
            }

            // 複製は元の状態を共有しない
            var fresh = new LifeRun(LifeRules.Default, 4);
            for (var i = 0; i < 300; i++) { fresh.Step(); }
            var other = fresh.Clone();
            fresh.Apply(LifeCommand.Queue(0, 0));
            Assert.That(other.ResidentAt(0).Queue, Is.Empty);
        }

        [Test]
        public void FinalHashIsFixedOnMonoAndDotNet()
        {
            // 整数だけの規則なので、Mono（Unity）と .NET で同じ値になる（013）
            Assert.That(Play(1, withInput: false).StateHash(), Is.EqualTo(1918800700u));
            Assert.That(Play(7, withInput: true).StateHash(), Is.EqualTo(2576201974u));
        }

        [Test]
        public void EasyGoalsWinAndImpossibleGoalsLose()
        {
            var easy = new LifeConfig { Goals = new[] { "cook:1", "cook:1" }, ZeroLimit = 1080 * 8 };
            var won = Lab.Create(easy, 2);
            while (won.Step()) { }
            Assert.That(won.AllGoalsMet, Is.True);
            Assert.That(won.Outcome, Is.EqualTo(DayOutcome.Won));
            Assert.That(won.Stars, Is.GreaterThanOrEqualTo(2));

            var hard = new LifeConfig { Goals = new[] { "cook:20", "cook:1" }, ZeroLimit = 1080 * 8 };
            var lost = Lab.Create(hard, 2);
            while (lost.Step()) { }
            Assert.That(lost.ResidentAt(0).CooksDone, Is.LessThan(20));
            Assert.That(lost.Outcome, Is.EqualTo(DayOutcome.Lost));
            Assert.That(lost.Stars, Is.LessThanOrEqualTo(2));
        }

        [Test]
        public void TooManyZeroTicksLoseEvenWithGoalsMet()
        {
            var c = new LifeConfig { Goals = new[] { "cook:1", "cook:1" }, ZeroLimit = 0 };
            c.Decay = new[] { 16, 10, 8, 200, 12, 12, 10, 16 };
            var run = Lab.Create(c, 2);
            while (run.Step()) { }
            Assert.That(run.ZeroTicksTotal, Is.GreaterThan(0));
            Assert.That(run.Outcome, Is.EqualTo(DayOutcome.Lost));
        }

        [Test]
        public void SeedsVaryTheStartingNeedsAndReadGoal()
        {
            var seen = new HashSet<int>();
            var reads = new HashSet<int>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var run = new LifeRun(LifeRules.Default, seed);
                var r = run.ResidentAt(1);
                seen.Add(r.Need(NeedKind.Hunger));
                foreach (var g in r.Goals)
                {
                    if (g.Kind == GoalKind.Read) { reads.Add(g.Amount); }
                }

                for (var n = 0; n < Kinds.NeedCount; n++)
                {
                    Assert.That(r.Need((NeedKind)n), Is.InRange(run.Rules.InitialNeedMin, run.Rules.InitialNeedMax));
                }
            }

            Assert.That(seen.Count, Is.GreaterThan(10));
            Assert.That(reads.Count, Is.GreaterThan(5));
        }

        /// <summary>1 日を通す。入力ありなら決まった Tick に積む・取り消す。</summary>
        private static LifeRun Play(int seed, bool withInput)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            while (!run.Finished)
            {
                if (withInput)
                {
                    if (run.Tick == 30) { run.Apply(LifeCommand.Queue(1, Lab.FirstFurniture(run, FurnitureKind.Tv))); }
                    if (run.Tick == 600) { run.Apply(LifeCommand.Queue(0, Lab.FirstFurniture(run, FurnitureKind.Bookshelf))); }
                    if (run.Tick == 610 && run.ResidentAt(0).Queue.Count > 0) { run.Apply(LifeCommand.Cancel(0, run.ResidentAt(0).Queue[0].Id)); }
                }

                run.Step();
            }

            return run;
        }
    }
}
