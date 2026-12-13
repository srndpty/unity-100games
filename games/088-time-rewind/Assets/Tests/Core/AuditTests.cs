using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>状態の整合性をログで証明する（LogAudit）と、再現性。</summary>
    public sealed class AuditTests
    {
        /// <summary>進む・巻き戻し・倒れて待つ・やり直しを乱択で混ぜて遊ぶ。</summary>
        internal static void Mix(RewindRun run, uint seed, int ticks)
        {
            var rng = new Lab.Rng(seed);
            for (var i = 0; i < ticks; i++)
            {
                var roll = rng.Next(100);
                if (roll < 2)
                {
                    run.Restart();
                }
                else if (roll < 20 || run.Status == RunStatus.Fallen && roll < 60)
                {
                    var burst = 1 + rng.Next(30);
                    for (var k = 0; k < burst; k++) { run.Tick(PlayerInput.None, true); }
                }
                else
                {
                    run.Tick(rng.Input(), false);
                }
            }
        }

        private static (TimeLog Log, RewindConfig Config) Played(uint seed, RewindConfig? config = null)
        {
            config ??= new RewindConfig();
            var log = new TimeLog();
            var run = Lab.Run(RewindTests.Mixed, config, log);
            Mix(run, seed, 1500);
            return (log, config);
        }

        [Test]
        public void 乱択の遊びのログは検算を通る([Values(1u, 2u, 3u, 4u, 5u)] uint seed, [Values(1, 3)] int speed)
        {
            var (log, config) = Played(seed, new RewindConfig { RewindSpeed = speed, HistoryCapacity = 200 });
            var report = LogAudit.Check(RewindTests.Mixed, config, log);
            Assert.That(report.Ok, Is.True, report.ToString());
            Assert.That(report.Rewinds, Is.GreaterThan(0));
            Assert.That(report.RewindMatches, Is.EqualTo(report.Rewinds));
            Assert.That(report.ImmuneMatches, Is.EqualTo(log.Count));
            Assert.That(report.Forwards, Is.GreaterThan(0));
        }

        [Test]
        public void 進む_Tick_の入力を書き換えたログは拒否する()
        {
            var (log, config) = Played(11);
            var index = First(log, TickKind.Forward);
            var input = log[index].Input;
            var tampered = log.WithEntry(index, log[index].With(input: new PlayerInput(input.Horizontal == 1 ? -1 : 1, input.Jump)));
            var report = LogAudit.Check(RewindTests.Mixed, config, tampered);
            Assert.That(report.Ok, Is.False);
            StringAssert.Contains("再実行", report.Error);
        }

        [Test]
        public void 巻き戻しの後のハッシュを書き換えたログは拒否する()
        {
            var (log, config) = Played(12);
            var index = First(log, TickKind.Rewind);
            var tampered = log.WithEntry(index, log[index].With(timedHash: log[index].TimedHash ^ 1));
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, tampered).Ok, Is.False);
        }

        [Test]
        public void 免疫のハッシュや押下を書き換えたログは拒否する()
        {
            var (log, config) = Played(13);
            var index = First(log, TickKind.Rewind);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithEntry(index, log[index].With(immuneHash: log[index].ImmuneHash ^ 1))).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithEntry(index, log[index].With(pressedMask: 1))).Ok, Is.False);
        }

        [Test]
        public void 種類を書き換えたログと_設定の違うログは拒否する()
        {
            var (log, config) = Played(14);
            var index = First(log, TickKind.Forward);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithEntry(index, log[index].With(kind: TickKind.Rewind))).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Mixed, new RewindConfig { Gravity = 5 }, log).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Timed, config, log).Ok, Is.False);
        }

        [Test]
        public void あふれたログは検算しない()
        {
            var log = new TimeLog(10);
            var run = Lab.Run(RewindTests.Mixed, null, log);
            Lab.Forward(run, Lab.Right, 20);
            Assert.That(log.Overflowed, Is.True);
            Assert.That(log.Count, Is.EqualTo(10));
            Assert.That(LogAudit.Check(RewindTests.Mixed, new RewindConfig(), log).Ok, Is.False);
        }

        [Test]
        public void 複製は元と同じ操作で同じハッシュになり_互いに影響しない()
        {
            var run = Lab.Run(RewindTests.Mixed);
            Mix(run, 21, 400);
            var copy = run.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            Mix(run, 22, 300);
            Mix(copy, 22, 300);
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            copy.Tick(Lab.Right, false);
            copy.Tick(PlayerInput.None, true);
            Assert.That(copy.Hash(), Is.Not.EqualTo(run.Hash()));
        }

        [Test]
        public void 同じ操作の列は_Mono_と_NET_で同じ固定のハッシュになる()
        {
            var run = Lab.Run(RewindTests.Mixed);
            Mix(run, 2026, 3000);
            Assert.That(run.Hash(), Is.EqualTo(0xDA0F01C2u), $"0x{run.Hash():X8}");
        }

        private static int First(TimeLog log, TickKind kind)
        {
            for (var i = 1; i < log.Count; i++)
            {
                if (log[i].Kind == kind) { return i; }
            }

            Assert.Fail($"{kind} の行がありません。");
            return -1;
        }
    }
}
