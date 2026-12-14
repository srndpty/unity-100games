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
        public void まだ挙動に差が出ていない設定の違いも_見出しで拒否する()
        {
            // 100 Tick 進むだけでは、履歴の容量 3600 と 7200 の違いは状態に現れない。
            var a = new RewindConfig { HistoryCapacity = 3600 };
            var b = new RewindConfig { HistoryCapacity = 7200 };
            var log = new TimeLog();
            var run = Lab.Run(RewindTests.Mixed, a, log);
            Lab.Forward(run, Lab.Right, 100);
            var other = Lab.Run(RewindTests.Mixed, b);
            Lab.Forward(other, Lab.Right, 100);
            Assert.That(other.State.Hash(), Is.EqualTo(run.State.Hash()), "前提：状態は同じ");

            Assert.That(LogAudit.Check(RewindTests.Mixed, a, log).Ok, Is.True);
            var report = LogAudit.Check(RewindTests.Mixed, b, log);
            Assert.That(report.Ok, Is.False);
            Assert.That(report.Error, Does.Contain("設定"));
        }

        [Test]
        public void 届いていない所だけが違う地図のログも_見出しで拒否する()
        {
            var near = Lab.Map("......\nS....G\n######");
            var far = Lab.Map(".....#\nS....G\n######");
            var log = new TimeLog();
            var run = Lab.Run(near, null, log);
            Lab.Forward(run, Lab.Idle, 30);
            var other = Lab.Run(far);
            Lab.Forward(other, Lab.Idle, 30);
            Assert.That(other.State.Hash(), Is.EqualTo(run.State.Hash()), "前提：状態は同じ");
            Assert.That(far.Fingerprint, Is.Not.EqualTo(near.Fingerprint));

            Assert.That(LogAudit.Check(near, new RewindConfig(), log).Ok, Is.True);
            var report = LogAudit.Check(far, new RewindConfig(), log);
            Assert.That(report.Ok, Is.False);
            Assert.That(report.Error, Does.Contain("問題"));
        }

        [Test]
        public void 見出しを書き換えたログは拒否する()
        {
            var (log, config) = Played(15);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log).Ok, Is.True);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithHeader(schema: TimeLog.CurrentSchema + 1)).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithHeader(schema: 0)).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithHeader(level: log.LevelFingerprint ^ 1)).Ok, Is.False);
            Assert.That(LogAudit.Check(RewindTests.Mixed, config, log.WithHeader(config: log.ConfigFingerprint ^ 1)).Ok, Is.False);
        }

        [Test]
        public void 違う問題の進行で同じログを使い回すと例外()
        {
            var log = new TimeLog();
            Lab.Run(RewindTests.Mixed, null, log);
            Assert.Throws<System.InvalidOperationException>(() => Lab.Run(RewindTests.Timed, null, log));
            Assert.Throws<System.InvalidOperationException>(() => Lab.Run(RewindTests.Mixed, new RewindConfig { Gravity = 5 }, log));
        }

        [Test]
        public void 問題の指紋は動きを決める内容だけで決まる()
        {
            var a = Lab.Level("level あ\nhint 一\nmap\n....\nS..G\n####\nend\n");
            var b = Lab.Level("level い\nhint 二\nmap\n....\nS..G\n####\nend\n");
            var c = Lab.Level("level あ\nmap\n....\nS.G.\n####\nend\n");
            Assert.That(b.Fingerprint, Is.EqualTo(a.Fingerprint), "名前と案内は含まない");
            Assert.That(c.Fingerprint, Is.Not.EqualTo(a.Fingerprint));
            Assert.That(new RewindConfig { JumpSpeed = 75 }.Fingerprint(), Is.Not.EqualTo(new RewindConfig().Fingerprint()));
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
            Assert.That(run.Hash(), Is.EqualTo(0xC395B037u), $"0x{run.Hash():X8}");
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
