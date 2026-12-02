using System.Linq;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有テスト：路線更新時に到達不能経路を残さない／乗客が目的地で下車／混雑閾値の超過計時。</summary>
    public sealed class SubjectTests
    {
        // ---- 路線更新時に到達不能経路を残さない ----

        [Test]
        public void RandomEditsKeepRoutesAndRidersConsistent([Values(1, 2, 3, 4, 5, 6, 7, 8)] int seed)
        {
            // 乱数の編集の列を Tick と混ぜ、編集のたびに経路表を参照実装と照合して乗客の計画を確かめ、毎 Tick 不変条件を検査する
            var run = new MetroRun(Rules(c => c.CrowdLimit = 100_000), seed);
            var rng = new RandomSeries(seed * 31);
            var accepted = 0;
            for (var step = 0; step < 300; step++)
            {
                var o = run.Apply(RandomCommand(rng, run));
                if (o.Accepted)
                {
                    accepted++;
                    MatchesReference(run, $"編集 {step}");
                    if (step % 5 == 0) { AssertNoStrandedPlans(run); }
                }

                Ticks(run, rng.Next(40));
                MatchesReference(run, $"Tick {run.Ticks}");
            }

            Assert.That(accepted, Is.GreaterThan(80), "編集が十分に受け付けられた");
        }

        [Test]
        public void UnreachableRiderWaitsAndBoardsOnceRouteAppears()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            run.PlaceRider(C0, StationShape.Square);
            run.PlaceRider(C0, StationShape.Triangle);
            Assert.That(run.Routes.Reaches(StationShape.Square, C0), Is.False);

            // △ の乗客だけが乗り、□ の乗客は何往復しても乗らない
            Ticks(run, 2000);
            Assert.That(run.Delivered, Is.EqualTo(1));
            Assert.That(run.Waiting(C0).Select(r => r.Target), Is.EqualTo(new[] { StationShape.Square }));

            // □ へ延ばすと、次に列車が来たときに乗って届く
            Ok(run.Apply(MetroCommand.Extend(0, T1, S3)));
            AssertNoStrandedPlans(run);
            Until(run, r => r.Delivered == 2);
            Assert.That(run.Waiting(C0), Is.Empty);
        }

        [Test]
        public void RemovedLineDropsEveryoneAtNextStationAndDisappears()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1, S3 });
            for (var i = 0; i < 4; i++) { run.PlaceRider(C0, StationShape.Square); }
            Until(run, r => r.Lines[0]!.Train.Moving && r.Lines[0]!.Train.Riders.Count == 4);

            Ok(run.Apply(MetroCommand.Remove(0)));
            Assert.That(run.Lines[0]!.Retiring, Is.True);
            Assert.That(run.Routes.Reaches(StationShape.Square, C0), Is.False, "廃止予定の路線はすぐ経路から外れる");
            Assert.That(run.Apply(MetroCommand.Extend(0, S3, C2)).Reason, Is.EqualTo(Reject.Retiring));
            AssertNoStrandedPlans(run);
            Assert.That(run.Apply(MetroCommand.Open(C0, C2)).Accepted, Is.True, "他の色は使える");

            // 次の駅（△）で全員が降り、路線ごと消える。降りた乗客は △ で待つ（□ へは届かない）
            Until(run, r => r.Lines[0] == null);
            Assert.That(run.Waiting(T1).Count, Is.EqualTo(4));
            Assert.That(run.Delivered, Is.Zero);
            Ticks(run, 1000);
            Assert.That(run.Waiting(T1).Count, Is.EqualTo(4), "届かない乗客は乗らない");
        }

        [Test]
        public void RiderWhoseTargetBecomesUnreachableLeavesAtNextStation()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1, C2, S3 });
            run.PlaceRider(C0, StationShape.Square);
            Until(run, r => r.Lines[0]!.Train.Moving && r.Lines[0]!.Train.Riders.Count == 1);

            // 列車が ○ → △ を走っている間に □ の端を外す（走っている区間ではないので受け付ける）
            Ok(run.Apply(MetroCommand.Trim(0, S3)));
            Assert.That(run.Routes.Reaches(StationShape.Square, C0), Is.False);
            AssertNoStrandedPlans(run);
            Until(run, r => Riding(r) == 0);
            Assert.That(run.Waiting(T1).Single().Target, Is.EqualTo(StationShape.Square), "次の駅で降りて待つ");
        }

        [Test]
        public void ReroutedRiderTakesNewShorterLine()
        {
            // ○0 → □3 は 1 本目（0-1-2-3）で 3 駅。○0 から □ への直通を足すと、待つ乗客はそちらに乗る
            var run = Quiet();
            Build(run, new[] { C0, T1, C2, S3 });
            Assert.That(run.Routes.Distance(StationShape.Square, C0), Is.EqualTo(3));
            Build(run, new[] { C0, S3 });
            Assert.That(run.Routes.Distance(StationShape.Square, C0), Is.EqualTo(1));
            run.PlaceRider(C0, StationShape.Square);
            Until(run, r => r.Delivered == 1);
            Assert.That(run.Lines[0]!.Train.Riders, Is.Empty);
            Assert.That(run.Counters.Transferred, Is.Zero);
        }

        /// <summary>
        /// 更新の直後の計画を、試合を複製して先へ進めて確かめる。乗っている乗客は、目的の形の駅で届くか、
        /// 形まで届く駅で乗り換えるか、今いる駅・次の駅（更新で届かなくなった）で降りる。それ以外の駅（届かない駅の先）まで運ばれない。
        /// 待つ乗客は、届くなら近づく区間を持つ路線がその駅にあり、届かないならない（乗れる列車がない）。
        /// </summary>
        private static void AssertNoStrandedPlans(MetroRun run)
        {
            foreach (var line in run.Lines)
            {
                if (line == null) { continue; }
                foreach (var rider in line.Train.Riders)
                {
                    var current = line.Stops[line.Train.StopIndex];
                    var first = MetroRun.NextStop(line);
                    var clone = run.Clone();
                    clone.HoldSpawns(long.MaxValue);
                    for (var i = 0; i < 20_000; i++)
                    {
                        if (clone.Lines.Any(l => l != null && l.Train.Riders.Contains(rider)))
                        {
                            Assert.That(clone.Tick(), Is.True);
                            continue;
                        }

                        var at = Enumerable.Range(0, clone.Rules.StationCount).Where(s => clone.Waiting(s).Contains(rider)).ToArray();
                        if (at.Length == 0) { break; }
                        var s = at[0];
                        var allowed = s == first || (s == current && !line.Train.Moving) || clone.Routes.Reaches(rider.Target, s);
                        Assert.That(allowed, Is.True, $"乗客 {rider} が届かない駅 {s} まで運ばれた（路線 {line.Slot}）");
                        break;
                    }
                }
            }

            for (var s = 0; s < run.Rules.StationCount; s++)
            {
                foreach (var rider in run.Waiting(s))
                {
                    var reaches = run.Routes.Reaches(rider.Target, s);
                    var boardable = run.Lines.Any(l => l != null && l.IsActive && Neighbors(l, s).Any(t => run.Routes.Improves(rider.Target, s, t)));
                    Assert.That(boardable, Is.EqualTo(reaches), $"駅 {s} の乗客 {rider}：届く {reaches}");
                }
            }
        }

        private static int[] Neighbors(MetroLine line, int station)
        {
            var i = line.Stops.ToList().IndexOf(station);
            if (i < 0) { return System.Array.Empty<int>(); }
            return new[] { i - 1, i + 1 }.Where(j => j >= 0 && j < line.Stops.Count).Select(j => line.Stops[j]).ToArray();
        }

        // ---- 乗客が目的地で下車 ----

        [Test]
        public void RiderAlightsAtTargetShapeAndIsCounted()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            run.PlaceRider(C0, StationShape.Triangle);
            Until(run, r => r.Delivered == 1);
            Assert.That(run.Waiting(T1), Is.Empty, "届いた乗客は駅に残らない");
            Assert.That(Riding(run), Is.Zero);
            Assert.That(run.Counters.Boarded, Is.EqualTo(1));
            Assert.That(run.Counters.Transferred, Is.Zero);
        }

        [Test]
        public void RiderStaysOnThroughStationsOfOtherShapes()
        {
            // ○0 - △1 - ○2 - □3：□ へ行く乗客は △・○ で降りずに □ で降りる
            var run = Quiet();
            Build(run, new[] { C0, T1, C2, S3 });
            run.PlaceRider(C0, StationShape.Square);
            var seen = 0;
            while (run.Delivered == 0)
            {
                Ticks(run, 1);
                Assert.That(run.Waiting(T1).Concat(run.Waiting(C2)), Is.Empty, "途中で降りない");
                Assert.That(++seen, Is.LessThan(5000));
            }

            Assert.That(run.Counters.Arrivals, Is.EqualTo(3), "△・○・□ に停まって □ で降りた");
        }

        [Test]
        public void RiderTransfersBetweenLinesToReachTarget()
        {
            // 1 本目 ○0 - △1、2 本目 △1 - □3：○0 から □ へは △1 で乗り換える
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            Build(run, new[] { T1, S3 });
            run.PlaceRider(C0, StationShape.Square);
            Until(run, r => r.Delivered == 1);
            Assert.That(run.Counters.Transferred, Is.EqualTo(1));
            Assert.That(run.Counters.Boarded, Is.EqualTo(2));
        }

        [Test]
        public void EveryReachableRiderIsDeliveredWhenLinesStayFixed([Values(3, 11, 29)] int seed)
        {
            var run = new MetroRun(Rules(c => c.CrowdLimit = 100_000), seed);
            Build(run, ThreeLines);
            Ticks(run, 3000);
            var spawned = run.Counters.Spawned;
            Assert.That(spawned, Is.GreaterThan(10));
            run.HoldSpawns(long.MaxValue);

            // 経路表が変わらなければ、移動のたびに停車数が減るので全員が有限の Tick で届く
            Until(run, r => r.Delivered == spawned, 60_000);
        }

        [Test]
        public void FullTrainLeavesRidersWaitingInOrder()
        {
            var run = Quiet(Rules(c => c.TrainCapacity = 2));
            Build(run, new[] { C0, T1 });
            for (var i = 0; i < 3; i++) { run.PlaceRider(C0, StationShape.Triangle); }
            Until(run, r => r.Lines[0]!.Train.Moving);
            Assert.That(run.Lines[0]!.Train.Riders.Count, Is.EqualTo(2));
            Assert.That(run.Waiting(C0).Count, Is.EqualTo(1), "定員を超えては乗らない");
            Assert.That(run.Waiting(C0)[0].Id, Is.EqualTo(3), "並んだ順に乗る");
        }

        // ---- 混雑閾値の超過計時 ----

        [Test]
        public void CrowdTimerCountsOnlyAboveThreshold()
        {
            var rules = Rules(c =>
            {
                c.CrowdThreshold = 3;
                c.CrowdLimit = 50;
            });
            var run = Quiet(rules);
            for (var i = 0; i < 3; i++) { run.PlaceRider(C0, StationShape.Square); }
            Ticks(run, 100);
            Assert.That(run.Crowd(C0), Is.Zero, "ちょうど閾値なら数えない");

            run.PlaceRider(C0, StationShape.Square);
            Ticks(run, 49);
            Assert.That(run.Crowd(C0), Is.EqualTo(49));
            Assert.That(run.Finished, Is.False, "上限の 1 Tick 前は続く");
            Assert.That(run.Tick(), Is.True);
            Assert.That(run.Crowd(C0), Is.EqualTo(50));
            Assert.That(run.Result, Is.EqualTo(MetroOutcome.Overcrowded));
            Assert.That(run.LostStation, Is.EqualTo(C0));
        }

        [Test]
        public void CrowdTimerRecoversByOnePerTickBelowThreshold()
        {
            var rules = Rules(c =>
            {
                c.CrowdThreshold = 2;
                c.CrowdLimit = 10_000;
            });
            var run = Quiet(rules);
            run.PlaceRider(C0, StationShape.Triangle);
            run.PlaceRider(C0, StationShape.Square);
            run.PlaceRider(C0, StationShape.Square);
            Ticks(run, 40);
            Assert.That(run.Crowd(C0), Is.EqualTo(40));

            // △ の乗客が乗って閾値ちょうどになると、毎 Tick 1 ずつ戻り 0 で止まる
            Build(run, new[] { C0, T1 });
            Until(run, r => r.Waiting(C0).Count == 2);
            var at = run.Crowd(C0);
            Ticks(run, 5);
            Assert.That(run.Crowd(C0), Is.EqualTo(at - 5));
            Ticks(run, at + 20);
            Assert.That(run.Crowd(C0), Is.Zero);
        }

        [Test]
        public void TwoStationsReachingLimitTogetherEndOnceAtLowerIndex()
        {
            var run = Quiet(Rules(c =>
            {
                c.CrowdThreshold = 1;
                c.CrowdLimit = 20;
            }));
            foreach (var s in new[] { C5, C2 })
            {
                run.PlaceRider(s, StationShape.Square);
                run.PlaceRider(s, StationShape.Square);
            }

            Ticks(run, 20);
            Assert.That(run.Result, Is.EqualTo(MetroOutcome.Overcrowded));
            Assert.That(run.LostStation, Is.EqualTo(C2));
            var hash = run.StateHash();
            Assert.That(run.Tick(), Is.False, "決着後は進まない");
            Assert.That(run.Apply(MetroCommand.Open(C0, T1)).Reason, Is.EqualTo(Reject.Finished));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }
    }
}
