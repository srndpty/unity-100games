using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// Core を直接動かす経路と、キーの押下・解放を通す経路の照合（レビュー 6.2）、
    /// 入力のない 1 Tick（一時停止など）を挟んでも 2 体の操縦役が詰まらないこと。
    /// </summary>
    public sealed class PathTests
    {
        [TestCase(1)]
        [TestCase(2)]
        public void KeyPathMatchesDirectPlayEveryTick(int seed)
        {
            var direct = Shift.Create(new ShiftConfig(), seed);
            var db = new Brigade();
            var dbots = new[] { new ChefBot(0, db), new ChefBot(1, db) };
            var f = new CookFlow(new ShiftConfig(), seed, new FlowSettings { ReadyTicks = 0, FinishTicks = 1 });
            f.Press(0, InputButton.Confirm);
            f.FlushIntents();
            var s = f.Shift!;
            var kb = new Brigade();
            var kbots = new[] { new ChefBot(0, kb), new ChefBot(1, kb) };
            var pilots = new[] { new KeyPilot(0), new KeyPilot(1) };
            while (!direct.IsOver)
            {
                var a = dbots[0].Next(direct);
                var b = dbots[1].Next(direct);
                foreach (var it in pilots[0].Diff(kbots[0].Next(s))) { f.Enqueue(it); }
                foreach (var it in pilots[1].Diff(kbots[1].Next(s))) { f.Enqueue(it); }
                f.FlushIntents();
                Assert.That(f.HumanInput(0), Is.EqualTo(a), $"Tick {direct.Tick} の 1P の入力");
                Assert.That(f.HumanInput(1), Is.EqualTo(b), $"Tick {direct.Tick} の 2P の入力");
                direct.Step(a, b);
                f.StepTicks(1);
                Assert.That(s.StateHash(), Is.EqualTo(direct.StateHash()), $"Tick {direct.Tick}");
            }
        }

        /// <summary>注文の提供の最も長い間（最初の提供から終わりまで）。</summary>
        private static int LongestServeGap(Shift s)
        {
            var last = -1;
            var longest = 0;
            foreach (var o in s.History)
            {
                if (o.Outcome != OrderOutcome.Served) { continue; }
                if (last >= 0) { longest = Math.Max(longest, o.ResolvedTick - last); }
                last = Math.Max(last, o.ResolvedTick);
            }

            return Math.Max(longest, s.Tick - last);
        }

        [TestCase(500)]
        [TestCase(1000)]
        [TestCase(2000)]
        [TestCase(3000)]
        public void OneIdleTickDoesNotLeaveTheBotsStuck(int at)
        {
            // 修正前は、ここで生じたずれで 2 体が島の上の通路で正面からすれ違えず、往復を続けて 259 点で止まった
            var s = Shift.Create(new ShiftConfig(), 1);
            var b = new Brigade();
            var bots = new[] { new ChefBot(0, b), new ChefBot(1, b) };
            while (!s.IsOver)
            {
                if (s.Tick == at)
                {
                    s.Step(ChefInput.None, ChefInput.None);
                    continue;
                }

                s.Step(bots[0].Next(s), bots[1].Next(s));
            }

            Assert.That(LongestServeGap(s), Is.LessThan(1800), $"得点 {s.Score}");
            Assert.That(s.Score, Is.GreaterThanOrEqualTo(380));
        }

        [Test]
        public void CaptureScriptWithPauseKeepsTheScore()
        {
            // 撮影の台本と同じ手順（よーい・提供の後に一時停止して再開）
            var f = new CookFlow(new ShiftConfig(), 1, new FlowSettings());
            var brigade = new Brigade();
            var bots = new[] { new ChefBot(0, brigade), new ChefBot(1, brigade) };
            var pilots = new[] { new KeyPilot(0), new KeyPilot(1) };
            void Press(int p, InputButton b)
            {
                f.Press(p, b);
                f.Release(p, b);
                f.StepTicks(1);
            }

            void Drive()
            {
                if (f.Screen == FlowScreen.Kitchen)
                {
                    for (var p = 0; p < 2; p++)
                    {
                        foreach (var it in pilots[p].Diff(bots[p].Next(f.Shift!))) { f.Enqueue(it); }
                    }
                }

                f.StepTicks(1);
            }

            Press(0, InputButton.Confirm);
            while (f.Screen != FlowScreen.Kitchen) { Drive(); }
            var s = f.Shift!;
            while (s.Score == 0) { Drive(); }
            foreach (var p in pilots) { p.Forget(); }
            Press(0, InputButton.Cancel);
            Press(0, InputButton.Cancel);
            while (f.Screen == FlowScreen.Kitchen) { Drive(); }
            Assert.That(s.Score, Is.GreaterThanOrEqualTo(380));
            Assert.That(LongestServeGap(s), Is.LessThan(1800));
        }
    }
}
