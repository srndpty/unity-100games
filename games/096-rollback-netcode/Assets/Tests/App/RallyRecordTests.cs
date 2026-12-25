using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>勝敗と回線の設定の合算。</summary>
    public sealed class RallyRecordTests
    {
        private const int Max = 1000000;
        private static readonly int[] _values = { 0, 1, 7, Max - 1, Max, int.MaxValue };

        /// <summary>指定なし・全て 0・既定と違う値・最大。全て 0 は「指定なし」とは別。</summary>
        private static readonly LinkValue?[] _links =
        {
            null, default(LinkValue), new LinkValue(9, 1, 40, 250), new LinkValue(120, 60, 1000, 1000),
        };

        private static IEnumerable<RallyRecord> All =>
            from wins in _values from losses in _values from link in _links select new RallyRecord(wins, losses, link);

        private static (int Wins, int Losses, LinkValue? Link) Parts(RallyRecord record) => (record.Wins, record.Losses, record.Link);

        [TestCase(7, 3, 1, 0, 8, 3)]
        [TestCase(7, 3, 0, 1, 7, 4)]
        [TestCase(Max, 3, 1, 1, Max, 4)]
        [TestCase(3, Max, 1, 1, 4, Max)]
        [TestCase(Max - 1, 0, 3, 0, Max, 0)]
        [TestCase(int.MaxValue, 0, int.MaxValue, 1, Max, 1)]
        [TestCase(0, 0, -1, int.MinValue, 0, 0)]
        public void WinsAndLossesStopAtTheirOwnLimits(int wins, int losses, int moreWins, int moreLosses, int wantWins, int wantLosses)
        {
            var merged = RallyRecord.Merge(new RallyRecord(wins, losses), new RallyRecord(moreWins, moreLosses));
            Assert.That((merged.Wins, merged.Losses), Is.EqualTo((wantWins, wantLosses)));
        }

        [Test]
        public void GroupingAndTheEmptyRecordDoNotMatter()
        {
            foreach (var a in All)
            {
                if (a.Wins <= Max && a.Losses <= Max)
                {
                    Assert.That(Parts(RallyRecord.Merge(a, default)), Is.EqualTo(Parts(a)));
                    Assert.That(Parts(RallyRecord.Merge(default, a)), Is.EqualTo(Parts(a)));
                }

                foreach (var b in All)
                {
                    var ab = RallyRecord.Merge(a, b);
                    foreach (var link in _links)
                    {
                        var c = new RallyRecord(Max - 3, 5, link);
                        if (!Parts(RallyRecord.Merge(ab, c)).Equals(Parts(RallyRecord.Merge(a, RallyRecord.Merge(b, c)))))
                        {
                            Assert.Fail($"{Parts(a)} {Parts(b)} {Parts(c)}");
                        }
                    }
                }
            }
        }

        /// <summary>順序で変わるのは、両方が違う設定を指定したときの設定だけ。そのときは後の値が残る。</summary>
        [Test]
        public void OnlyTwoDifferentSettingsDependOnTheOrder()
        {
            foreach (var a in _links)
            {
                foreach (var b in _links)
                {
                    var (first, second) = (new RallyRecord(7, 3, a), new RallyRecord(1, 2, b));
                    var (forward, back) = (Parts(RallyRecord.Merge(first, second)), Parts(RallyRecord.Merge(second, first)));
                    Assert.That((forward.Wins, forward.Losses), Is.EqualTo((back.Wins, back.Losses)));
                    var clash = a.HasValue && b.HasValue && !a.Value.Equals(b.Value);
                    Assert.That(forward.Link.Equals(back.Link), Is.EqualTo(!clash));
                    if (b.HasValue) { Assert.That(forward.Link, Is.EqualTo(b), "後の指定が残る"); }
                    else { Assert.That(forward.Link, Is.EqualTo(a), "指定がなければ元のまま"); }
                }
            }
        }

        /// <summary>何試合足しても、設定を足したり消したりしない。</summary>
        [Test]
        public void MatchesNeverTouchTheSettings()
        {
            foreach (var link in _links)
            {
                var total = new RallyRecord(7, 3, link);
                for (var i = 0; i < 20; i++) { total = RallyRecord.Merge(total, RallyRecord.OfMatch(i % 3 == 0)); }
                Assert.That(Parts(total), Is.EqualTo((14, 16, link)));
            }
        }

        /// <summary>渡した設定も、取り出した設定も、書き換えて記録を変えられない。</summary>
        [Test]
        public void SettingsAreNeverShared()
        {
            var given = new LinkSettings { DelayTicks = 9, JitterTicks = 1, LossPermille = 40, ReorderPermille = 250 };
            var record = new RallyRecord(7, 3, LinkValue.Of(given));
            given.DelayTicks = 0;
            var taken = record.Link!.Value.ToSettings();
            taken.LossPermille = 1000;
            Assert.That(record.Link, Is.EqualTo(new LinkValue(9, 1, 40, 250)));
            Assert.That(record.Link!.Value.ToSettings(), Is.Not.SameAs(record.Link!.Value.ToSettings()));
        }
    }
}
