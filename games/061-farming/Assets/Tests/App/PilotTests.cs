using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PilotTests
    {
        [Test]
        public void Pilot_FinishesSevenDays_ReachesTheGoal_OnEverySeed()
        {
            var moneys = new List<long>();
            for (int seed = 1; seed <= 20; seed++)
            {
                var flow = AppLab.NewFlow(seed);
                var s = AppLab.RunToResult(flow);
                Assert.That(s.Finished, Is.True);
                Assert.That(s.Money, Is.EqualTo(s.Rules.StartMoney + s.TotalSales - s.TotalSeedCost));
                moneys.Add(s.Money);
            }

            TestContext.WriteLine("所持金：" + string.Join(", ", moneys));
            Assert.That(moneys.Min(), Is.GreaterThanOrEqualTo(FarmRules.Default.GoalMoney), string.Join(", ", moneys));
        }

        [Test]
        public void DoingNothing_FailsTheGoal()
        {
            var flow = AppLab.NewFlow(3);
            var s = AppLab.RunToResult(flow, new Autopilot { OnlySleep = true });
            Assert.That(s.Succeeded, Is.False);
            Assert.That(s.Money, Is.EqualTo(s.Rules.StartMoney));
            Assert.That(s.TotalSales, Is.Zero);
        }

        /// <summary>整数だけで書くので .NET と Mono で同じ値になる。規則・地図・操縦役を変えたら更新する。</summary>
        [Test]
        public void PilotFinalHash_IsPinned()
        {
            var s = AppLab.RunToResult(AppLab.NewFlow(2026));
            Assert.That(s.Hash(), Is.EqualTo(0x909C05CAu), $"0x{s.Hash():X8} 所持金 {s.Money}");
        }

        [Test]
        public void AfterAnAbandonedGame_ThePilotPlaysTheNextGameTheSame()
        {
            const int first = 41;
            var flow = AppLab.NewFlow(first);
            var pilot = new Autopilot();
            AppLab.RunUntil(flow, f => f.Screen == FlowScreen.Farm && f.State!.Day == 2 && f.State.Tick > 300, pilot);

            // 途中でタイトルへ戻り、同じ操縦役で次の試合（次のシード）を遊ぶ
            AppLab.Tap(flow, InputButton.Cancel);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            AppLab.StartOver(flow); // 前の試合のセーブがあるので確かめる
            var second = AppLab.RunToResult(flow, pilot);

            int nextSeed = unchecked((first * 1103515245) + 12345);
            Assert.That(second.Seed, Is.EqualTo(nextSeed));
            var fresh = AppLab.RunToResult(AppLab.NewFlow(nextSeed));
            Assert.That(second.Hash(), Is.EqualTo(fresh.Hash()));
        }

        [Test]
        public void Replay_StartsANewGameFromTheResult()
        {
            var flow = AppLab.NewFlow(8);
            var pilot = new Autopilot { Replay = true };
            var a = AppLab.RunToResult(flow, pilot);
            AppLab.RunUntil(flow, f => f.Screen == FlowScreen.Farm, pilot);
            Assert.That(flow.State, Is.Not.SameAs(a));
            Assert.That(flow.State!.Day, Is.EqualTo(1));
        }
    }
}
