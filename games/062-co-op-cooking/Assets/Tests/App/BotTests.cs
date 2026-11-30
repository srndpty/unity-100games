using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役（ChefBot）の通し。</summary>
    public sealed class BotTests
    {
        internal sealed class Run
        {
            public Shift Shift = null!;
            public ChefBot?[] Bots = new ChefBot?[2];
            public Brigade Brigade = new();
            public int[] Served = new int[3];
        }

        /// <summary>操縦役で 1 試合を最後まで進める。<paramref name="bots"/> は動かす人の数（1 なら 2P は止まったまま）。</summary>
        internal static Run Play(int seed, int bots, ShiftConfig? config = null, Action<Run>? eachTick = null)
        {
            var r = new Run { Shift = Shift.Create(config ?? new ShiftConfig(), seed) };
            for (var i = 0; i < bots; i++) { r.Bots[i] = new ChefBot(i, r.Brigade); }
            while (!r.Shift.IsOver)
            {
                var a = r.Bots[0]?.Next(r.Shift) ?? ChefInput.None;
                var b = r.Bots[1]?.Next(r.Shift) ?? ChefInput.None;
                eachTick?.Invoke(r);
                r.Shift.Step(a, b);
                foreach (var e in r.Shift.Events)
                {
                    if (e.Kind == ShiftEventKind.Served) { r.Served[r.Shift.History[e.Order].Recipe]++; }
                }
            }

            return r;
        }

        private static int[] Seeds() => new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 };

        [TestCaseSource(nameof(Seeds))]
        public void TwoBotsServeEveryRecipeAndReachTheTarget(int seed)
        {
            var r = Play(seed, 2, eachTick: run =>
            {
                var a = run.Bots[0]!;
                var b = run.Bots[1]!;

                // 判断の中で同じ注文・同じ組み立ての台を 2 体が持たない（059）
                if (a.Order >= 0) { Assert.That(a.Order, Is.Not.EqualTo(b.Order)); }
                if (a.Assembly >= 0) { Assert.That(a.Assembly, Is.Not.EqualTo(b.Assembly)); }

                // 予定表が担当の唯一の情報源：1 注文 1 人・1 人 1 注文・待っている注文だけ（P2-3）
                Assert.That(run.Brigade.Violation(run.Shift), Is.Null);
            });
            Assert.That(r.Served, Is.All.GreaterThanOrEqualTo(1), "3 レシピそれぞれを 1 回以上出す");
            Assert.That(r.Shift.Succeeded, Is.True, $"得点 {r.Shift.Score}");
            Assert.That(r.Bots[0]!.Failures, Is.Empty, string.Join(" / ", r.Bots[0]!.Failures));
            Assert.That(r.Bots[1]!.Failures, Is.Empty, string.Join(" / ", r.Bots[1]!.Failures));
            Assert.That(r.Bots[0]!.Presses, Is.GreaterThan(0));
            foreach (var bot in r.Bots)
            {
                bot!.Next(r.Shift);
                Assert.That(bot.Count(PressOutcome.Matched), Is.EqualTo(bot.Presses), "予約を守る 2 体では全ての押下が期待どおり");
            }
            long sum = 0;
            foreach (var o in r.Shift.History) { sum += o.Points; }
            Assert.That(r.Shift.Score, Is.EqualTo(sum), "得点 ＝ 注文履歴の合計");
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(13)]
        public void OneBotAloneFallsShortOfTheTarget(int seed)
        {
            var r = Play(seed, 1);
            Assert.That(r.Shift.Succeeded, Is.False, $"得点 {r.Shift.Score}");
            Assert.That(r.Shift.Score, Is.GreaterThan(0));
            Assert.That(r.Bots[0]!.Failures, Is.Empty);
        }

        [Test]
        public void DoingNothingFallsShortAndIsPenalized()
        {
            var r = Play(3, 0);
            Assert.That(r.Shift.Succeeded, Is.False);
            Assert.That(r.Shift.Score, Is.LessThan(0));
        }

        [Test]
        public void BotRunHashIsFixed()
        {
            // 整数だけで書いているので .NET と Mono で一致する
            var r = Play(2026, 2);
            Assert.That(r.Shift.StateHash(), Is.EqualTo(2490639396u));
        }

        [Test]
        public void ResetBotsPlayLikeNewOnes()
        {
            var brigade = new Brigade();
            var a = new ChefBot(0, brigade);
            var b = new ChefBot(1, brigade);
            var first = Shift.Create(new ShiftConfig(), 5);
            for (var i = 0; i < 2000; i++) { first.Step(a.Next(first), b.Next(first)); }
            brigade.Clear();
            a.Reset();
            b.Reset();
            var s = Shift.Create(new ShiftConfig(), 6);
            while (!s.IsOver) { s.Step(a.Next(s), b.Next(s)); }
            Assert.That(s.StateHash(), Is.EqualTo(Play(6, 2).Shift.StateHash()), "途中でやめた試合の判断を持ち越さない");
        }

        [Test]
        public void PlayabilityAcceptsDefaultsAndRejectsUnreachableSettings()
        {
            Assert.That(Playability.CheckByBots(new ShiftConfig()), Is.Empty);
            var far = new ShiftConfig { TargetScore = 5000, TwoStarScore = 6000, ThreeStarScore = 7000 };
            Assert.That(Playability.CheckByBots(far), Has.Some.Contains("届かない"));
            var broken = new ShiftConfig { MaxOrders = 0 };
            Assert.That(Playability.CheckByBots(broken), Has.Some.Contains(nameof(ShiftConfig.MaxOrders)));
        }

        [Test]
        [Explicit("数値の調整用")]
        public void Probe()
        {
            foreach (var (interval, lifetime) in new[] { (20, 75), (12, 60), (10, 60), (8, 50) })
            {
                foreach (var bots in new[] { 2, 1 })
                {
                    var config = new ShiftConfig { OrderIntervalTicks = interval * 60, OrderLifetimeTicks = lifetime * 60 };
                    var lines = new List<string>();
                    long sum = 0;
                    for (var seed = 1; seed <= 10; seed++)
                    {
                        var r = Play(seed, bots, config);
                        sum += r.Shift.Score;
                        var expired = 0;
                        foreach (var o in r.Shift.History)
                        {
                            if (o.Outcome == OrderOutcome.Expired) { expired++; }
                        }

                        var fails = (r.Bots[0]?.Failures.Count ?? 0) + (r.Bots[1]?.Failures.Count ?? 0);
                        lines.Add($"bots {bots} seed {seed}: score {r.Shift.Score} served {r.Served[0]}/{r.Served[1]}/{r.Served[2]} expired {expired} fails {fails} trashed {r.Shift.FoodsTrashed}");
                        if (fails > 0) { lines.Add("  " + string.Join(" | ", r.Bots[0]!.Failures)); }
                    }

                    TestContext.Out.WriteLine($"interval {interval}s lifetime {lifetime}s bots {bots}: mean {sum / 10}");
                    TestContext.Out.WriteLine(string.Join(Environment.NewLine, lines));
                }
            }
        }
    }
}
