using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>名前と行動根拠の文。</summary>
    public sealed class TextsTests
    {
        [Test]
        public void EveryKindHasItsOwnName()
        {
            AssertDistinct<FurnitureKind>(k => Texts.FurnitureName(k));
            AssertDistinct<NeedKind>(k => Texts.NeedName(k));
            AssertDistinct<ActionKind>(k => Texts.ActionName(k));
            AssertDistinct<Refusal>(k => Texts.RejectText(k), Refusal.None);
        }

        private static void AssertDistinct<T>(Func<T, string> name, params T[] skip)
            where T : struct, Enum
        {
            // Enum.GetValues<T> は Unity の Mono にないので、0 から続く値を定義の尽きるまで数える
            var seen = new HashSet<string>();
            for (var i = 0; Enum.IsDefined(typeof(T), i); i++)
            {
                var k = (T)(object)i;
                if (Array.IndexOf(skip, k) >= 0) { continue; }
                var text = name(k);
                Assert.That(text, Is.Not.Empty, k.ToString());
                Assert.That(seen.Add(text), Is.True, $"{k} の名前が重なる（{text}）");
            }
        }

        [Test]
        public void ReasonsHaveTextsOnBothEnds()
        {
            var starts = new[] { ReasonKind.Need, ReasonKind.Goal, ReasonKind.Starving, ReasonKind.Exhausted, ReasonKind.Queued, ReasonKind.WorkTime, ReasonKind.Idle };
            var ends = new[]
            {
                ReasonKind.Completed, ReasonKind.CancelledByPlayer, ReasonKind.StarvingInterrupt, ReasonKind.ExhaustedInterrupt,
                ReasonKind.WorkInterrupt, ReasonKind.Superseded, ReasonKind.TooLate, ReasonKind.DayEnded,
            };
            var seen = new HashSet<string>();
            foreach (var r in starts) { Assert.That(seen.Add(Texts.StartReason(r)), Is.True, r.ToString()); }
            seen.Clear();
            foreach (var r in ends) { Assert.That(seen.Add(Texts.EndReason(r)), Is.True, r.ToString()); }
        }

        [Test]
        public void ClockWritesMinutes()
        {
            Assert.That(Texts.Clock(360), Is.EqualTo("6:00"));
            Assert.That(Texts.Clock(425), Is.EqualTo("7:05"));
            Assert.That(Texts.Clock(1440), Is.EqualTo("24:00"));
        }

        [Test]
        public void TheBedtimeGoalIsJudgedAtTheEndAndNotShownAsDoneDuringTheDay()
        {
            var bed = new GoalSpec(GoalKind.Bedtime, 1);
            Assert.That(bed.IsFinalState, Is.True);
            Assert.That(new GoalSpec(GoalKind.Cook, 1).IsFinalState, Is.False);
            var run = new LifeRun(LifeRules.Default, 2);
            var r = run.ResidentAt(1);
            var slept = false;
            while (run.Step())
            {
                var met = r.IsGoalMet(bed);
                var text = Texts.GoalProgress(r, bed, run.Finished);
                if (run.Finished) { break; }
                Assert.That(text, Is.EqualTo(met ? "眠っている（24:00 に判定）" : "24:00 に判定"));
                slept |= met;
            }

            Assert.That(slept, Is.True, "日中に眠る場面を通った");
            Assert.That(Texts.GoalProgress(r, bed, true), Is.EqualTo(r.IsGoalMet(bed) ? "済" : "まだ"));
        }

        [Test]
        public void EveryLogEntryOfADayBecomesALine()
        {
            var run = new LifeRun(LifeRules.Default, 2);
            while (run.Step()) { }
            for (var r = 0; r < run.ResidentCount; r++)
            {
                foreach (var e in run.ResidentAt(r).Log)
                {
                    var line = Texts.DecisionLine(run.Rules, e);
                    Assert.That(line, Does.StartWith(Texts.Clock(run.Rules.StartMinute + (int)e.Tick) + " "));
                    Assert.That(line.Contains(Texts.ActionName(e.Action), StringComparison.Ordinal), Is.True, line);
                    foreach (var c in e.Candidates)
                    {
                        var text = Texts.CandidateLine(c);
                        Assert.That(text.Contains(c.Utility.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), Is.True, text);
                        Assert.That(text.EndsWith("（予約済み）", StringComparison.Ordinal), Is.EqualTo(c.Status == CandidateStatus.ReservedByOther));
                        Assert.That(text[0] == '［', Is.EqualTo(c.Priority != PriorityClass.Normal));
                    }
                }
            }
        }

        [Test]
        public void ANeedLineQuotesTheValueAtTheTimeOfChoosing()
        {
            var run = new LifeRun(LifeRules.Default, 2);
            while (run.Step()) { }
            foreach (var e in run.ResidentAt(1).Log)
            {
                if (e.IsEnd || e.Reason != ReasonKind.Need || !Actions.UsesFurniture(e.Action)) { continue; }
                var need = Kinds.NeedOf(Actions.FurnitureOf(e.Action));
                var line = Texts.DecisionLine(run.Rules, e);
                Assert.That(line.Contains($"{Texts.NeedName(need)} {e.NeedAt(need) * 100 / run.Rules.NeedMax}%", StringComparison.Ordinal), Is.True, line);
                return;
            }

            Assert.Fail("欲求で選んだ記録がない");
        }
    }
}
