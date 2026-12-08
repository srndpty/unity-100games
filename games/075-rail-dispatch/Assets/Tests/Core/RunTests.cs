using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>時刻表の完走・遅れと採点・乱れと再現性・終わりの判定。</summary>
    public sealed class RunTests
    {
        [Test]
        public void StandardTimetableCanBeCompletedWithoutAccident()
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                var run = new RailRun(new RailConfig(), TestKit.Layout, seed);
                TestKit.PlaySafely(run);
                Assert.That(run.Status, Is.EqualTo(RunStatus.Won), $"シード {seed}");
                for (var t = 0; t < run.TrainCount; t++)
                {
                    var view = run.TrainAt(t);
                    Assert.That(view.Phase, Is.EqualTo(TrainPhase.Exited));
                    Assert.That(view.DepartTicks.All(d => d >= 0), Is.True, "全ての停車で発った");
                    var schedule = run.Schedule(t);
                    for (var i = 0; i < schedule.Stops.Length; i++)
                    {
                        Assert.That(view.DepartTicks[i], Is.GreaterThanOrEqualTo(schedule.Stops[i].Depart), "予定より早く発たない");
                        Assert.That(view.DepartTicks[i], Is.GreaterThanOrEqualTo(view.ArriveTicks[i] + run.Config.MinDwell + run.DwellExtra(t, i)), "最低の停車と延び");
                    }
                }
            }
        }

        [Test]
        public void TrainsArriveAndDepartAtTheirScheduledStations()
        {
            var run = new RailRun(TestKit.Config(), TestKit.Layout, 3);
            var arrivals = new List<(int Train, int Station)>();
            for (var tick = 0; tick < 5000 && run.Status == RunStatus.Running; tick++)
            {
                TestKit.DispatchSafely(run);
                run.Step();
                arrivals.AddRange(run.Events.Where(e => e.Kind == RailEventKind.Arrived).Select(e => (e.Train, e.Value)));
            }

            Assert.That(run.Status, Is.EqualTo(RunStatus.Won));
            for (var t = 0; t < run.TrainCount; t++)
            {
                var expected = run.Schedule(t).Stops.Select(s => s.Station).ToArray();
                Assert.That(arrivals.Where(a => a.Train == t).Select(a => a.Station).ToArray(), Is.EqualTo(expected), $"列車 {t} は時刻表の駅に順に止まる");
            }
        }

        [Test]
        public void DelayCountsOnlyLateDeparturesAndExits()
        {
            var run = new RailRun(TestKit.Config(), TestKit.Layout, 3);
            TestKit.PlaySafely(run);
            long expected = 0;
            for (var t = 0; t < run.TrainCount; t++)
            {
                var view = run.TrainAt(t);
                var schedule = run.Schedule(t);
                for (var i = 0; i < schedule.Stops.Length; i++) { expected += Math.Max(0, view.DepartTicks[i] - schedule.Stops[i].Depart); }
                expected += Math.Max(0, view.ExitTick - schedule.ExitTime);
            }

            Assert.That(run.TotalDelay(), Is.EqualTo(expected));
            var grade = Grade.Of(run);
            Assert.That(grade.Won, Is.True);
            Assert.That(grade.Stars, Is.EqualTo(Grade.StarsFor(expected, run.Config)));
            TestContext.WriteLine($"遅れの合計 {expected} 秒・星 {grade.Stars}");
        }

        [Test]
        public void PendingDelayIsALowerBoundOfTheFinalDelay()
        {
            // 360 秒まで誰にも指示しない：列車 1 は A の発（60）を 300 秒過ぎても発てず、まだ数えていない遅れとして見える
            var run = new RailRun(TestKit.Config(), TestKit.Layout, 3);
            var bounds = new List<(int Tick, long Bound)>();
            while (run.Status == RunStatus.Running && run.Tick < 5000)
            {
                if (run.Tick >= 360) { TestKit.DispatchSafely(run); }
                run.Step();
                bounds.Add((run.Tick, run.TotalDelay() + run.PendingDelay()));
                if (run.Tick == 360)
                {
                    Assert.That(run.TotalDelay(), Is.EqualTo(0), "まだ誰も発っていない");
                    Assert.That(run.PendingDelay(), Is.GreaterThanOrEqualTo(300));
                }
            }

            Assert.That(run.Status, Is.EqualTo(RunStatus.Won));
            Assert.That(run.PendingDelay(), Is.EqualTo(0), "全て退場したら残りはない");
            foreach (var (tick, bound) in bounds) { Assert.That(bound, Is.LessThanOrEqualTo(run.TotalDelay()), $"Tick {tick} の見込みは最後の遅れを超えない"); }
        }

        [TestCase(0, 3)]
        [TestCase(60, 3)]
        [TestCase(61, 2)]
        [TestCase(240, 2)]
        [TestCase(241, 1)]
        [TestCase(600, 1)]
        [TestCase(601, 0)]
        public void StarsFollowTheDelayThresholds(long delay, int stars) => Assert.That(Grade.StarsFor(delay, new RailConfig()), Is.EqualTo(stars));

        [Test]
        public void LostGameHasNoStars()
        {
            var config = TestKit.Config(TestKit.Eastbound("1"));
            config.GraceTicks = 0;
            var run = new RailRun(config, TestKit.Layout, 1);
            while (run.Status == RunStatus.Running) { run.Step(); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Timeout), "進路を設定しなければ打ち切り時刻を過ぎる");
            Assert.That(run.Tick, Is.EqualTo(run.Deadline + 1));
            Assert.That(run.Events.Single().Kind, Is.EqualTo(RailEventKind.Timeout));
            Assert.That(Grade.Of(run).Stars, Is.Zero);
            Assert.That(Grade.Of(run).Won, Is.False);
        }

        [Test]
        public void SameSeedAndInputsGiveTheSameHashAndItIsFixed()
        {
            var first = new RailRun(new RailConfig(), TestKit.Layout, 7);
            var second = new RailRun(new RailConfig(), TestKit.Layout, 7);
            TestKit.PlaySafely(first);
            TestKit.PlaySafely(second);
            Assert.That(first.Hash(), Is.EqualTo(second.Hash()));
            TestContext.WriteLine($"最終ハッシュ {first.Hash()}・Tick {first.Tick}・遅れ {first.TotalDelay()}");

            // 整数だけで計算するので Mono と .NET で同じ値になる。
            Assert.That(first.Hash(), Is.EqualTo(FixedHash));
        }

        [Test]
        public void SeedChangesTheDisturbance()
        {
            var config = new RailConfig();
            var entries = new HashSet<string>();
            var dwells = new HashSet<string>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var run = new RailRun(config, TestKit.Layout, seed);
                entries.Add(string.Join(",", Enumerable.Range(0, run.TrainCount).Select(run.EntryDelay)));
                dwells.Add(string.Join(",", Enumerable.Range(0, run.Schedule(0).Stops.Length).Select(i => run.DwellExtra(0, i))));
                for (var t = 0; t < run.TrainCount; t++)
                {
                    Assert.That(run.EntryDelay(t), Is.InRange(0, config.EntryDelayMax));
                    for (var i = 0; i < run.Schedule(t).Stops.Length; i++) { Assert.That(run.DwellExtra(t, i), Is.InRange(0, config.DwellExtraMax)); }
                }
            }

            Assert.That(entries.Count, Is.GreaterThan(15));
            Assert.That(dwells.Count, Is.GreaterThan(15));
            Assert.That(new RailRun(config, TestKit.Layout, 1).Fingerprint, Is.Not.EqualTo(new RailRun(config, TestKit.Layout, 2).Fingerprint));
        }

        [Test]
        public void EntryWaitsForTheDisturbanceAndAFreePortal()
        {
            var config = new RailConfig();
            var run = new RailRun(config, TestKit.Layout, 5);
            var entered = new int[run.TrainCount];
            for (var tick = 0; tick < 5000 && run.Status == RunStatus.Running; tick++)
            {
                TestKit.DispatchSafely(run);
                run.Step();
                foreach (var e in run.Events.Where(e => e.Kind == RailEventKind.Entered)) { entered[e.Train] = run.Tick; }
            }

            for (var t = 0; t < run.TrainCount; t++)
            {
                Assert.That(entered[t], Is.GreaterThanOrEqualTo(run.Schedule(t).EntryTime + run.EntryDelay(t)));
                Assert.That(run.TrainAt(t).EntryTick, Is.EqualTo(entered[t]));
            }
        }

        [Test]
        public void ConfigIsCopiedAndChangesDoNotLeakIntoTheRun()
        {
            var config = new RailConfig();
            var run = new RailRun(config, TestKit.Layout, 1);
            var hash = run.Hash();
            config.TrainSpeed = 1;
            config.Schedules[0].Stops[0].Depart = 99_999;
            run.Config.Schedules[0].Stops[0].Depart = 99_999;
            run.Schedule(0).Stops[0].Depart = 99_999;
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(run.Schedule(0).Stops[0].Depart, Is.EqualTo(60));
        }

        /// <summary>シード 7・安全な貪欲の運転で完走したときの最終ハッシュ。</summary>
        private const uint FixedHash = 3961780918;
    }
}
