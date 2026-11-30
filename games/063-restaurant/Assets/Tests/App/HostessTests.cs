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
            Assert.That(s.Hash, Is.EqualTo(0xF2ECD532u));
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

            // 予約を送った直後（結果を確かめる前）に打ち切る
            while (!hostess.Pending)
            {
                foreach (var x in hostess.Next(flow)) { flow.Enqueue(x); }
                if (!hostess.Pending) { flow.StepTicks(1); }
            }

            Assert.That(hostess.Accepted, Is.GreaterThan(0));

            // 別の Flow の 1 日も通し番号は 1 なので、1 日の参照で試合の替わりを見分ける。保留と集計は新しい 1 日で初めから
            var again = Bench.Play(new DinerConfig(), 5, hostess);
            Assert.That(again.Hash, Is.EqualTo(fresh));
            Assert.That(hostess.Failures, Is.Empty);
            Assert.That(hostess.Accepted, Is.EqualTo(hostess.Sent), "集計は新しい 1 日の分だけ");
        }

        [Test]
        public void LastReservationOnTheClosingTickIsVerified()
        {
            // 予約を送った Tick に閉店する 1 日：照合は営業の画面を抜けた後でも行う
            var c = new DinerConfig { OpenTicks = 60, OvertimeTicks = 0 };
            var flow = new DinerFlow(c, 1, new FlowSettings { ClosingTicks = 5 });
            flow.StartScripted(Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) }));
            var hostess = new Hostess();
            flow.StepTicks(59);
            foreach (var x in hostess.Next(flow)) { flow.Enqueue(x); }
            Assert.That(hostess.Pending, Is.True, "閉店の Tick に案内を送った");
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Closing));
            Assert.That(hostess.Next(flow), Is.Empty);
            Assert.That(hostess.Pending, Is.False);
            Assert.That(hostess.Accepted, Is.EqualTo(1));
            Assert.That(hostess.Sent, Is.EqualTo(1));
        }

        [Test]
        public void UndeliveredReservationIsCountedByTicksNotCalls()
        {
            var flow = new DinerFlow(new DinerConfig(), 3);
            flow.StartScripted(Day.Scripted(new DinerConfig(), new[] { new Arrival(0, CustomerKind.Couple, 2) }));
            flow.StepTicks(1);
            var hostess = new Hostess();
            Assert.That(hostess.Next(flow), Is.Not.Empty, "送ったが Flow に渡さない");

            // Tick が進まない間は何度呼んでも待つ
            for (var i = 0; i < Hostess.PendingLimit * 3; i++) { hostess.Verify(flow); }
            Assert.That(hostess.Missing, Is.Zero);
            flow.StepTicks(Hostess.PendingLimit + 1);
            hostess.Verify(flow);
            Assert.That(hostess.Missing, Is.EqualTo(1));
            Assert.That(hostess.Failures, Has.Count.EqualTo(1));
        }

        [Test]
        public void LookaheadIsValidated()
        {
            var hostess = new Hostess();
            Assert.Throws<System.ArgumentOutOfRangeException>(() => hostess.Lookahead = 0);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => hostess.Lookahead = Hostess.MaxLookahead + 1);
            hostess.Lookahead = Hostess.MaxLookahead;
            Assert.That(hostess.Lookahead, Is.EqualTo(Hostess.MaxLookahead));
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
            Assert.That(errors.Count(e => e.Contains("目標", System.StringComparison.Ordinal)), Is.EqualTo(Playability.Seeds.Count));
            var calm = new DinerConfig { BaseIntervalTicks = 60 * 60, PeakIntervalTicks = 60 * 60, JitterTicks = 0 };
            Assert.That(Playability.CheckByHostess(calm).Any(e => e.Contains("行列", System.StringComparison.Ordinal)), Is.True, "混雑しない設定");
        }
    }
}
