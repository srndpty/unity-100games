using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：走者が同一塁に不正重複しない（占有と進塁を素朴な参照実装と全ての塁の状態で照合）。</summary>
    public sealed class BaseRunningTests
    {
        private static readonly int[] _leadToThird = { 0, 4, 3, 0 };
        private static readonly PlateResult[] _results =
        {
            PlateResult.Strikeout, PlateResult.Walk, PlateResult.GroundOut, PlateResult.FlyOut, PlateResult.InfieldHit,
            PlateResult.OneBaseHit, PlateResult.TwoBaseHit, PlateResult.ThreeBaseHit, PlateResult.HomeRun,
        };

        [Test]
        public void EveryStateAndResultMatchesTheStepByStepReference()
        {
            var batter = TestKit.R(99);
            var checkedCases = 0;
            for (var mask = 0; mask < 8; mask++)
            {
                var bases = TestKit.Bases(mask);
                foreach (var result in _results)
                {
                    foreach (var desired in DesiredCombinations(bases, result))
                    {
                        var advance = BaseRunning.Resolve(bases, batter, result, desired);
                        var reference = Reference(bases, result, desired);
                        for (var bag = 0; bag <= 3; bag++)
                        {
                            Assert.That(advance.Finals[bag], Is.EqualTo(reference[bag]), $"塁 {mask} {result} 狙い {string.Join(",", desired)} の {bag}");
                        }

                        AssertInvariants(bases, result, advance);
                        checkedCases++;
                    }
                }
            }

            Assert.That(checkedCases, Is.GreaterThan(8 * _results.Length));
        }

        [Test]
        public void PlacingOnAnOccupiedBagOrTheSameRunnerTwiceIsRefused()
        {
            var bases = TestKit.Bases(1);
            Assert.That(bases.TryPlace(1, TestKit.R(50), out var after), Is.False);
            Assert.That(after, Is.EqualTo(bases));
            Assert.That(bases.TryPlace(2, TestKit.R(11), out after), Is.False, "一塁の走者を二塁にも置く");
            Assert.That(after, Is.EqualTo(bases));
            Assert.That(bases.TryPlace(0, TestKit.R(50), out _), Is.False);
            Assert.That(bases.TryPlace(4, TestKit.R(50), out _), Is.False);
            Assert.That(bases.TryPlace(2, default, out _), Is.False, "空の走者");
            Assert.That(bases.TryPlace(2, TestKit.R(50), out after), Is.True);
            Assert.That(after.Mask, Is.EqualTo(3));
        }

        [Test]
        public void ForceNeedsEveryBagUpToItFilled()
        {
            Assert.That(BaseRunning.Forced(TestKit.Bases(0b001), 1), Is.True);
            Assert.That(BaseRunning.Forced(TestKit.Bases(0b010), 2), Is.False);
            Assert.That(BaseRunning.Forced(TestKit.Bases(0b011), 2), Is.True);
            Assert.That(BaseRunning.Forced(TestKit.Bases(0b101), 3), Is.False);
            Assert.That(BaseRunning.Forced(TestKit.Bases(0b111), 3), Is.True);
        }

        [Test]
        public void WalkPushesOnlyForcedRunners()
        {
            var advance = BaseRunning.Resolve(TestKit.Bases(0b101), TestKit.R(99), PlateResult.Walk);
            Assert.That(advance.After[1].Id, Is.EqualTo(99));
            Assert.That(advance.After[2].Id, Is.EqualTo(11));
            Assert.That(advance.After[3].Id, Is.EqualTo(13), "三塁の走者はフォースされない");
            Assert.That(advance.Scorers, Is.Empty);
        }

        [Test]
        public void TrailingRunnerStopsBehindTheLeadRunner()
        {
            // 二塁の走者は三塁までしか狙わない。一塁の走者が本塁を狙っても、三塁で止まった前の走者を越えず二塁で止まる。
            var bases = TestKit.Bases(0b011);
            var advance = BaseRunning.Resolve(bases, TestKit.R(99), PlateResult.OneBaseHit, _leadToThird);
            Assert.That(advance.Finals[2], Is.EqualTo(3));
            Assert.That(advance.Finals[1], Is.EqualTo(2), "前の走者（三塁）を越えない");
            Assert.That(advance.Finals[0], Is.EqualTo(1));
            Assert.That(advance.After.Mask, Is.EqualTo(0b111));
        }

        [Test]
        public void HomeAcceptsEveryRunner()
        {
            var advance = BaseRunning.Resolve(TestKit.Bases(0b111), TestKit.R(99), PlateResult.HomeRun);
            Assert.That(advance.Scorers.Count, Is.EqualTo(4));
            Assert.That(advance.Scorers[0].Id, Is.EqualTo(13), "前の走者から");
            Assert.That(advance.Scorers[3].Id, Is.EqualTo(99), "打者が最後");
            Assert.That(advance.After.Count, Is.EqualTo(0));
        }

        [Test]
        public void EmptyBatterIsRejected()
        {
            Assert.Throws<ArgumentException>(() => BaseRunning.Resolve(Bases.Empty, default, PlateResult.Walk));
        }

        /// <summary>外野への安打では、塁にいる走者ごとに狙いの塁（その塁〜本塁）の全ての組み合わせ。それ以外は狙いなし（null 相当の 0）。</summary>
        private static IEnumerable<int[]> DesiredCombinations(Bases bases, PlateResult result)
        {
            if (result is not (PlateResult.OneBaseHit or PlateResult.TwoBaseHit or PlateResult.ThreeBaseHit))
            {
                yield return new int[4];
                yield break;
            }

            for (var d1 = 1; d1 <= 4; d1++)
            {
                for (var d2 = 2; d2 <= 4; d2++)
                {
                    for (var d3 = 3; d3 <= 4; d3++)
                    {
                        if ((!bases.Occupied(1) && d1 != 1) || (!bases.Occupied(2) && d2 != 2) || (!bases.Occupied(3) && d3 != 3)) { continue; }
                        yield return new[] { 0, d1, d2, d3 };
                    }
                }
            }
        }

        /// <summary>
        /// 素朴な参照：走者ごとに行き先（規則から）を決め、全員を 1 塁ずつ「前の塁が空いていれば（本塁は何人でも）」進める回を、動かなくなるまで繰り返す。
        /// 各回は前の走者から動かす。打者は本塁の側から数えて最後。
        /// </summary>
        private static int[] Reference(Bases bases, PlateResult result, int[] desired)
        {
            var hit = BaseRunning.HitBases(result);
            var batterRuns = !BaseRunning.BatterIsOut(result);
            var goal = new[] { -1, -1, -1, -1 };
            var pos = new[] { -1, -1, -1, -1 };
            for (var bag = 1; bag <= 3; bag++)
            {
                if (!bases.Occupied(bag)) { continue; }
                pos[bag] = bag;
                goal[bag] = result switch
                {
                    PlateResult.Strikeout or PlateResult.FlyOut => bag,
                    PlateResult.Walk or PlateResult.GroundOut or PlateResult.InfieldHit => BaseRunning.Forced(bases, bag) ? bag + 1 : bag,
                    PlateResult.HomeRun => 4,
                    _ => Math.Min(4, Math.Max(bag + hit, desired[bag])),
                };
            }

            if (batterRuns)
            {
                pos[0] = 0;
                goal[0] = hit;
            }

            var moved = true;
            while (moved)
            {
                moved = false;
                for (var who = 3; who >= 0; who--)
                {
                    if (pos[who] < 0 || pos[who] >= goal[who]) { continue; }
                    var next = pos[who] + 1;
                    var blocked = false;
                    for (var other = 0; other <= 3; other++)
                    {
                        if (other != who && next < 4 && pos[other] == next) { blocked = true; }
                    }

                    if (blocked) { continue; }
                    pos[who] = next;
                    moved = true;
                }
            }

            return pos;
        }

        private static void AssertInvariants(Bases before, PlateResult result, Advance advance)
        {
            var ids = new HashSet<int>();
            for (var b = 1; b <= 3; b++)
            {
                if (!advance.After.Occupied(b)) { continue; }
                Assert.That(ids.Add(advance.After[b].Id), Is.True, "同じ走者が 2 つの塁にいる");
            }

            // 人数の保存：前の走者 ＋ 打者（アウトでなければ） ＝ 後の走者 ＋ 得点
            var expected = before.Count + (BaseRunning.BatterIsOut(result) ? 0 : 1);
            Assert.That(advance.After.Count + advance.Scorers.Count, Is.EqualTo(expected), $"{result} {before}");

            // 追い越しなし：前にいた走者ほど先（本塁の組は同じでよい）
            var last = 5;
            for (var b = 3; b >= 0; b--)
            {
                var f = advance.Finals[b];
                if (f < 0) { continue; }
                Assert.That(f < last || (f == 4 && last == 4), Is.True, $"{result} {before} {b} 塁の走者が前の走者を越えた");
                Assert.That(f, Is.GreaterThanOrEqualTo(b), "戻らない");
                last = f;
            }

            Assert.That(advance.BatterOut, Is.EqualTo(BaseRunning.BatterIsOut(result)));
        }
    }
}
