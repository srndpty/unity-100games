using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class TextsTests
    {
        [Test]
        public void ClockRoundsSecondsUp()
        {
            Assert.That(Texts.Clock(54000), Is.EqualTo("15:00"));
            Assert.That(Texts.Clock(53999), Is.EqualTo("15:00"));
            Assert.That(Texts.Clock(53940), Is.EqualTo("14:59"));
            Assert.That(Texts.Clock(1), Is.EqualTo("0:01"));
            Assert.That(Texts.Clock(0), Is.EqualTo("0:00"));
        }

        [Test]
        public void EveryNoticeAndResultHasText()
        {
            // Enum.GetValues<T> は Unity の Mono にないので、0 から続く値を定義の尽きるまで数える。
            for (var i = 0; Enum.IsDefined(typeof(Notice), i); i++)
            {
                var notice = (Notice)i;
                Assert.That(Texts.Notice(notice).Length > 0, Is.EqualTo(notice != Notice.None), notice.ToString());
            }

            for (var i = 0; Enum.IsDefined(typeof(MatchStatus), i); i++)
            {
                var status = (MatchStatus)i;
                Assert.That(Texts.ResultHeadline(status).Length > 0, Is.EqualTo(status != MatchStatus.Playing), status.ToString());
            }
        }

        [Test]
        public void ToastPrefersRefusalThenKeys()
        {
            var none = Array.Empty<ActionResult>();
            var locked = new[]
            {
                new ActionResult(1, ActionKind.Interact, ActionOutcome.Refused, Notice.Locked, 0, DoorState.Locked),
                new ActionResult(1, ActionKind.Heal, ActionOutcome.Refused, Notice.HealthFull, -1, default),
            };
            var empty = new[] { new ActionResult(1, ActionKind.Fire, ActionOutcome.Refused, Notice.Empty, -1, default) };
            var waiting = new[] { new ActionResult(1, ActionKind.Fire, ActionOutcome.Waiting, Notice.None, -1, default) };
            Assert.That(Texts.Toast(HorrorEvents.None, none), Is.EqualTo(string.Empty));
            Assert.That(Texts.Toast(HorrorEvents.Step | HorrorEvents.Gunshot, none), Is.EqualTo(string.Empty));

            // 同じ Tick の拒否は処理した順の最初（扉）を出す。
            Assert.That(Texts.Toast(HorrorEvents.Refused | HorrorEvents.Picked, locked), Is.EqualTo(Texts.Notice(Notice.Locked)));
            Assert.That(Texts.Toast(HorrorEvents.DoorUnlocked | HorrorEvents.KeyPicked, none), Does.StartWith("鍵で扉"));
            Assert.That(Texts.Toast(HorrorEvents.KeyPicked | HorrorEvents.Picked, none), Is.EqualTo("鍵を拾った"));
            Assert.That(Texts.Toast(HorrorEvents.Empty | HorrorEvents.Refused, empty), Is.EqualTo(Texts.Notice(Notice.Empty)));
            Assert.That(Texts.Toast(HorrorEvents.None, waiting), Is.EqualTo(string.Empty));
            Assert.That(Texts.Toast(HorrorEvents.Picked, none), Is.EqualTo("拾った"));
        }

        [Test]
        public void BriefingMatchesRules()
        {
            // 案内の数値は設定と同じ（3 発で倒れる・15 分）。
            var config = new HorrorConfig();
            Assert.That(config.Wanderer.Health, Is.EqualTo(3));
            Assert.That(Texts.Clock(config.TimeLimitTicks), Is.EqualTo("15:00"));
            Assert.That(string.Join("", Texts.Briefing).Contains("3 発", StringComparison.Ordinal), Is.True);
            Assert.That(string.Join("", Texts.Briefing).Contains("15 分", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void LedgerLinesShowBalance()
        {
            var run = new MansionRun(new HorrorConfig(), Mansion.Manor(), 1);
            var lines = Texts.LedgerLines(run.View);
            Assert.That(lines[1].Contains("残り 6", StringComparison.Ordinal), Is.True, lines[1]);
        }
    }
}
