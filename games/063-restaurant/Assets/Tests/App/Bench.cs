using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>テストの場面を作る道具と、操縦役の通し。</summary>
    internal static class Bench
    {
        public sealed class RunStats
        {
            public long Sales;
            public int Paid;
            public int Angry;
            public int TurnedAway;
            public int ClosedOut;
            public int MaxQueue;
            public int QueueDrops;
            public int Ticks;
            public int Satisfaction;
            public int Failures;
            public uint Hash;

            public override string ToString() =>
                $"売上 {Sales}・払った {Paid}・怒った {Angry}・入れず {TurnedAway}・閉店 {ClosedOut}・行列最大 {MaxQueue}・満足 {Satisfaction}・{Ticks / 60} 秒・失敗 {Failures}";
        }

        /// <summary>操縦役で 1 日を通す（Flow を通してクリックを送る）。</summary>
        public static RunStats Play(DinerConfig config, int seed, Hostess? hostess = null, Action<DinerFlow>? eachTick = null)
        {
            hostess ??= new Hostess();
            var flow = new DinerFlow(config, seed, new FlowSettings { ClosingTicks = 1 });
            flow.StartNew();
            var stats = new RunStats();
            var day = flow.Day!;
            while (flow.Screen == FlowScreen.Service)
            {
                foreach (var intent in hostess.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
                eachTick?.Invoke(flow);
                stats.MaxQueue = Math.Max(stats.MaxQueue, day.Queue.Count);
                stats.QueueDrops += day.Events.Count(e => e.Kind == DayEventKind.SatisfactionDropped && day.Parties[e.Party].State == PartyState.Queued);
            }

            Assert.That(day.IsClosed, Is.True);

            // 最後の Tick に送った予約も照合する。送った数 ＝ 受理 ＋ 拒否 ＋ 取り違え ＋ 届かず（保留は 0）
            hostess.Verify(flow);
            Assert.That(hostess.Pending, Is.False, "最後の予約も確かめた");
            Assert.That(hostess.Accepted + hostess.Rejected + hostess.Mismatched + hostess.Missing, Is.EqualTo(hostess.Sent));
            stats.Sales = day.Sales;
            stats.Paid = day.PaidCount;
            stats.Angry = day.AngryCount;
            stats.TurnedAway = day.TurnedAway;
            stats.ClosedOut = day.ClosedOutCount;
            stats.Ticks = day.Tick;
            stats.Satisfaction = day.AverageSatisfaction;
            stats.Failures = hostess.Failures.Count;
            stats.Hash = day.StateHash();
            return stats;
        }
    }

    /// <summary>既定値を決めるための測定（手で流す）。</summary>
    public sealed class Probes
    {
        [Test]
        [Explicit("既定値の測定")]
        public void HostessAcrossSeeds()
        {
            var c = new DinerConfig();
            long total = 0;
            long min = long.MaxValue;
            for (var seed = 1; seed <= 20; seed++)
            {
                var s = Bench.Play(c, seed);
                total += s.Sales;
                min = Math.Min(min, s.Sales);
                TestContext.WriteLine($"シード {seed}：{s}");
            }

            TestContext.WriteLine($"平均 {total / 20}・最小 {min}");
        }
    }
}
