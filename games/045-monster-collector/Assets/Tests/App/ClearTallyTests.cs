using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>合算の決まり：どの順・どのまとめ方でも同じになり、空を足しても変わらず、受理する値の端でも例外を出さない。</summary>
    public sealed class ClearTallyTests
    {
        private static readonly Records[] _values = (
            from clears in new[] { 1, 2, 1 << 30, int.MaxValue - 1, int.MaxValue }
            from ticks in new[] { 1L, 2, (1L << 53) + 1, long.MaxValue }
            from caught in new[] { 0, 1, 6 }
            select new Records(clears, ticks, caught)).Append(Records.Empty).Append(new Records(0, 0, 3)).ToArray();

        private static (int, long, int) M(params Records[] all) =>
            SaveSteps.Numbers(all.Select(r => new ClearTally(r)).Aggregate(default(ClearTally), ClearTally.Merge).Records);

        /// <summary>製品の合算を使わない答え。</summary>
        private static (int, long, int) Expected(params Records[] all)
        {
            decimal clears = 0;
            var times = new List<long>();
            var caught = 0;
            foreach (var r in all)
            {
                clears += r.Clears;
                if (r.BestTicks != 0) { times.Add(r.BestTicks); }
                if (r.BestCaught > caught) { caught = r.BestCaught; }
            }

            times.Sort();
            return (clears > int.MaxValue ? int.MaxValue : (int)clears, times.Count == 0 ? 0 : times[0], caught);
        }

        [Test]
        public void MergeMatchesThePlainAnswer_InAnyOrderAndGrouping()
        {
            foreach (var a in _values)
            {
                Assert.That(M(a), Is.EqualTo(SaveSteps.Numbers(a)), "空を足しても変わらない");
                foreach (var b in _values)
                {
                    Assert.That(M(a, b), Is.EqualTo(Expected(a, b)));
                    Assert.That(M(b, a), Is.EqualTo(M(a, b)));
                    foreach (var c in _values)
                    {
                        var right = Records.Merge(a, Records.Merge(b, c));
                        if (M(a, b, c) != Expected(a, b, c) || SaveSteps.Numbers(right) != Expected(a, b, c)) { Assert.Fail($"{a.Encode()}{b.Encode()}{c.Encode()}"); }
                    }
                }
            }
        }

        /// <summary>復号できる記録どうしの合算は、必ずまた復号できる（クリアの Tick は必ず 1 以上）。</summary>
        [Test]
        public void MergedRecordsCanAlwaysBeReadBack()
        {
            foreach (var a in _values.Where(r => (r.Clears == 0) == (r.BestTicks == 0)))
            {
                foreach (var b in _values.Where(r => (r.Clears == 0) == (r.BestTicks == 0)))
                {
                    var m = Records.Merge(a, b);
                    Assert.That(SaveSteps.Numbers(SaveSteps.Decode(m.Encode())), Is.EqualTo(SaveSteps.Numbers(m)));
                }
            }

            var f = SaveSteps.NewFlow();
            SaveSteps.QuickClear(f);
            Assert.That(f.ResultTicks, Is.GreaterThan(0));
        }
    }
}
