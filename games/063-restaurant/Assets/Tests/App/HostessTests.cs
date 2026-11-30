using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役の通し・完了判定（売上の確定・混雑）・ビルド前の検証。</summary>
    public sealed class HostessTests
    {
        [Test]
        public void HostessReachesTheTargetWithEveryReservationAccepted([Range(1, 10)] int seed)
        {
            var hostess = new Hostess();
            var s = Bench.Play(new DinerConfig(), seed, hostess);
            TestContext.WriteLine(s.ToString());
            Assert.That(hostess.Failures, Is.Empty);
            Assert.That(hostess.Accepted, Is.GreaterThan(0));
            Assert.That(s.Sales, Is.GreaterThanOrEqualTo(new DinerConfig().TargetSales));
        }

        [Test]
        public void RushHourMakesPartiesWaitInLine([Range(1, 10)] int seed)
        {
            var s = Bench.Play(new DinerConfig(), seed);
            Assert.That(s.MaxQueue, Is.GreaterThanOrEqualTo(2), "昼の山に行列ができる");
            Assert.That(s.QueueDrops, Is.GreaterThan(0), "行列で待って満足度が下がる組が出る");
        }

        [Test]
        public void IdleDayEndsBelowTargetWithEveryoneLeavingUnpaid()
        {
            var flow = new DinerFlow(new DinerConfig(), 4, new FlowSettings { ClosingTicks = 1 });
            flow.StartNew();
            while (flow.Screen == FlowScreen.Service) { flow.StepTicks(1); }
            var day = flow.Day!;
            Assert.That(day.Sales, Is.EqualTo(0));
            Assert.That(day.Succeeded, Is.False);
            Assert.That(day.PaidCount, Is.EqualTo(0));
            Assert.That(day.AngryCount + day.TurnedAway, Is.EqualTo(day.Arrivals.Count));
        }

        [Test]
        public void SalesShownAtResultMatchTheLedger()
        {
            var flow = new DinerFlow(new DinerConfig(), 9, new FlowSettings { ClosingTicks = 2 });
            flow.StartNew();
            var hostess = new Hostess();
            while (flow.Screen != FlowScreen.Result)
            {
                foreach (var i in hostess.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            var day = flow.Day!;
            Assert.That(day.IsClosed, Is.True);
            Assert.That(day.Sales, Is.EqualTo(day.Parties.Where(p => p.State == PartyState.Paid).Sum(p => p.Payment)));
            Assert.That(day.Stars, Is.InRange(0, 3));
        }

        [Test]
        public void HostessFinalHashIsFixedOnMonoAndDotNet()
        {
            var s = Bench.Play(new DinerConfig(), 42);
            TestContext.WriteLine($"{s}・ハッシュ 0x{s.Hash:X8}");
            Assert.That(s.Hash, Is.EqualTo(0x420A6F33u));
        }

        [Test]
        public void HostessDoesNotCarryPlansAcrossDays()
        {
            var fresh = Bench.Play(new DinerConfig(), 5).Hash;

            // 同じ操縦役で途中まで遊んでからタイトルへ戻り、新しい 1 日を始める
            var hostess = new Hostess();
            var flow = new DinerFlow(new DinerConfig(), 5, new FlowSettings { ClosingTicks = 1 });
            flow.StartNew();
            for (var i = 0; i < 2000; i++)
            {
                foreach (var x in hostess.Next(flow)) { flow.Enqueue(x); }
                flow.StepTicks(1);
            }

            // 予約を送った直後に打ち切る
            foreach (var x in hostess.Next(flow)) { flow.Enqueue(x); }
            var again = Bench.Play(new DinerConfig(), 5, hostess);
            Assert.That(again.Hash, Is.EqualTo(fresh));
            Assert.That(hostess.Failures, Is.Empty);
        }

        [Test]
        public void HostessNeverReservesTheSameWorkTwice()
        {
            var flow = new DinerFlow(new DinerConfig(), 11, new FlowSettings { ClosingTicks = 1 });
            flow.StartNew();
            var hostess = new Hostess { Lookahead = 6 };
            while (flow.Screen == FlowScreen.Service)
            {
                foreach (var i in hostess.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
                var tasks = flow.Day!.Tasks;
                var partyTasks = tasks.Where(t => t.Kind != TaskKind.Clear).Select(t => (t.Kind, t.Party)).ToList();
                Assert.That(partyTasks.Distinct().Count(), Is.EqualTo(partyTasks.Count));
            }

            Assert.That(hostess.Failures, Is.Empty);
        }

        [Test]
        public void PlayabilityAcceptsDefaultsAndRejectsAnImpossibleTarget()
        {
            Assert.That(Playability.CheckByHostess(new DinerConfig()), Is.Empty);
            var hard = new DinerConfig { TargetSales = 5000, TwoStarSales = 6000, ThreeStarSales = 7000 };
            var errors = Playability.CheckByHostess(hard);
            Assert.That(errors.Count(e => e.Contains("目標", System.StringComparison.Ordinal)), Is.EqualTo(Playability.Seeds.Length));
            var calm = new DinerConfig { BaseIntervalTicks = 60 * 60, PeakIntervalTicks = 60 * 60, JitterTicks = 0 };
            Assert.That(Playability.CheckByHostess(calm).Any(e => e.Contains("行列", System.StringComparison.Ordinal)), Is.True, "混雑しない設定");
        }
    }
}
