using System.Linq;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>路線の命令の受付と境界、経路表、列車の動き、再現性。</summary>
    public sealed class RuleTests
    {
        // ---- 命令の受付 ----

        [Test]
        public void OpenExtendAndTrimChangeStops()
        {
            var run = Quiet();
            Ok(run.Apply(MetroCommand.Open(T1, C2)));
            Ok(run.Apply(MetroCommand.Extend(0, C2, S3)));
            Ok(run.Apply(MetroCommand.Extend(0, T1, C0)));
            Assert.That(run.Lines[0]!.Stops, Is.EqualTo(new[] { C0, T1, C2, S3 }));
            Assert.That(run.Lines[0]!.Train.StopIndex, Is.EqualTo(1), "先頭へ延ばすと列車の番号もずれる");
            Assert.That(run.EditVersion, Is.EqualTo(3));

            Ok(run.Apply(MetroCommand.Trim(0, S3)));
            Assert.That(run.Lines[0]!.Stops, Is.EqualTo(new[] { C0, T1, C2 }));
        }

        [Test]
        public void RejectedCommandsChangeNothing()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1, C2 });
            Build(run, new[] { T4, S3 });
            Build(run, new[] { C5, T4 });
            run.PlaceRider(C0, StationShape.Square);
            Ticks(run, 37);
            var hash = run.StateHash();
            var version = run.EditVersion;

            void Rejects(MetroCommand c, Reject reason)
            {
                Assert.That(run.Check(c).Reason, Is.EqualTo(reason), $"{c} の確認");
                Assert.That(run.Apply(c).Reason, Is.EqualTo(reason), c.ToString());
                Assert.That(run.StateHash(), Is.EqualTo(hash), $"{c} で状態が変わった");
                Assert.That(run.EditVersion, Is.EqualTo(version));
            }

            Rejects(MetroCommand.Open(C0, S3), Reject.NoFreeLine);
            Rejects(MetroCommand.Extend(0, T1, S3), Reject.NotEnd);
            Rejects(MetroCommand.Extend(0, C2, C0), Reject.AlreadyOnLine);
            Rejects(MetroCommand.Extend(0, C2, 99), Reject.BadStation);
            Rejects(MetroCommand.Extend(0, C2, -1), Reject.BadStation);
            Rejects(MetroCommand.Extend(3, C2, S3), Reject.BadLine);
            Rejects(MetroCommand.Extend(-1, C2, S3), Reject.BadLine);
            Rejects(MetroCommand.Trim(0, T1), Reject.NotEnd);
            Rejects(MetroCommand.Remove(5), Reject.BadLine);
        }

        [Test]
        public void OpenUsesRequestedFreeSlot()
        {
            var run = Quiet();
            Ok(run.Apply(MetroCommand.Open(C0, T1, 2)));
            Assert.That(run.Lines[2]!.Stops, Is.EqualTo(new[] { C0, T1 }));
            Assert.That(run.Lines[0], Is.Null);
            var hash = run.StateHash();
            Assert.That(run.Apply(MetroCommand.Open(C2, S3, 2)).Reason, Is.EqualTo(Reject.NoFreeLine), "使っている色");
            Assert.That(run.Apply(MetroCommand.Open(C2, S3, 3)).Reason, Is.EqualTo(Reject.BadLine));
            Assert.That(run.Apply(MetroCommand.Open(C2, S3, -2)).Reason, Is.EqualTo(Reject.BadLine));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
            Ok(run.Apply(MetroCommand.Open(C2, S3)));
            Assert.That(run.Lines[0]!.Stops, Is.EqualTo(new[] { C2, S3 }), "−1 は最小の空いている色");
        }

        [Test]
        public void OpenRejectsBadOrSameStations()
        {
            var run = Quiet();
            Assert.That(run.Apply(MetroCommand.Open(C0, C0)).Reason, Is.EqualTo(Reject.SameStation));
            Assert.That(run.Apply(MetroCommand.Open(C0, 6)).Reason, Is.EqualTo(Reject.BadStation));
            Assert.That(run.Lines.All(l => l == null), Is.True);
        }

        [Test]
        public void TrimRejectsSegmentUnderTrain()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1, C2 });

            // 列車が ○0 に停まっている間は ○0 を外せない。△1 → ○2 を走っている間は ○2 を外せない
            Assert.That(run.Apply(MetroCommand.Trim(0, C0)).Reason, Is.EqualTo(Reject.TrainOnSegment));
            Until(run, r => r.Lines[0]!.Train.Moving && r.Lines[0]!.Train.StopIndex == 1);
            Assert.That(run.Apply(MetroCommand.Trim(0, C2)).Reason, Is.EqualTo(Reject.TrainOnSegment));
            Ok(run.Apply(MetroCommand.Trim(0, C0)), "後ろの端は外せる");
            Assert.That(run.Lines[0]!.Train.StopIndex, Is.Zero);
            Assert.That(run.Lines[0]!.Stops, Is.EqualTo(new[] { T1, C2 }));
            Clean(run);
        }

        [Test]
        public void TrimOfTwoStationLineRetiresIt()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            Ok(run.Apply(MetroCommand.Trim(0, C0)));
            Assert.That(run.Lines[0]!.Retiring, Is.True);
            Until(run, r => r.Lines[0] == null);
        }

        [Test]
        public void SlotIsReusedAfterRetiredLineDisappears()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            Build(run, new[] { C2, S3 });
            Build(run, new[] { T4, C5 });
            Ok(run.Apply(MetroCommand.Remove(1)));
            Assert.That(run.Apply(MetroCommand.Open(C0, S3)).Reason, Is.EqualTo(Reject.NoFreeLine), "廃止予定の間は色を使えない");
            var version = run.EditVersion;
            Until(run, r => r.Lines[1] == null);
            Assert.That(run.EditVersion, Is.EqualTo(version + 1), "消えたら版が進む");
            Ok(run.Apply(MetroCommand.Open(C0, S3)));
            Assert.That(run.Lines[1]!.Stops, Is.EqualTo(new[] { C0, S3 }));
        }

        // ---- 経路表 ----

        [Test]
        public void RoutesWithoutLinesReachOnlyOwnShape()
        {
            var run = Quiet();
            for (var s = 0; s < run.Rules.StationCount; s++)
            {
                for (var k = 0; k < MetroConfig.Shapes; k++)
                {
                    var own = (int)run.Rules.ShapeOf(s) == k;
                    Assert.That(run.Routes.Distance((StationShape)k, s), Is.EqualTo(own ? 0 : RouteTable.Unreachable));
                }
            }
        }

        [Test]
        public void RoutesMatchReferenceOnRandomNetworks([Range(1, 200)] int seed)
        {
            var run = Quiet();
            var rng = new RandomSeries(seed);
            for (var i = 0; i < 12; i++)
            {
                if (run.Apply(RandomCommand(rng, run)).Accepted) { MatchesReference(run, $"編集 {i}"); }
            }
        }

        [Test]
        public void ShortestRouteCountsStopsAcrossTransfers()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            Build(run, new[] { T1, C2, S3 });
            Assert.That(run.Routes.Distance(StationShape.Square, C0), Is.EqualTo(3));
            Assert.That(run.Routes.Distance(StationShape.Square, T1), Is.EqualTo(2));
            Assert.That(run.Routes.Improves(StationShape.Square, C0, T1), Is.True);
            Assert.That(run.Routes.Improves(StationShape.Square, T1, C0), Is.False);
            Assert.That(run.Routes.Reaches(StationShape.Square, T4), Is.False);
        }

        // ---- 列車 ----

        [Test]
        public void TrainShuttlesBetweenEndsAtConfiguredSpeed()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            var length = run.Rules.Distance(C0, T1);
            var dwell = run.Rules.ArrivalDwell;

            // 着いてから ArrivalDwell Tick で発車し、長さ ÷ 速さ（切り上げ）の Tick で次の駅に着く
            Ticks(run, dwell);
            Assert.That(run.Lines[0]!.Train.Moving, Is.True);
            var travel = (length + run.Rules.TrainSpeed - 1) / run.Rules.TrainSpeed;
            Ticks(run, travel - 1);
            Assert.That(run.Lines[0]!.Train.Moving, Is.True);
            Ticks(run, 1);
            Assert.That(run.Lines[0]!.Train.Moving, Is.False);
            Assert.That(run.Lines[0]!.Stops[run.Lines[0]!.Train.StopIndex], Is.EqualTo(T1));

            // 終点で折り返す
            Ticks(run, dwell);
            Assert.That(run.Lines[0]!.Train.Direction, Is.EqualTo(-1));
            Assert.That(MetroRun.NextStop(run.Lines[0]!), Is.EqualTo(C0));
        }

        [Test]
        public void TrainPositionInterpolatesAlongSegment()
        {
            var run = Quiet();
            Build(run, new[] { C0, T1 });
            Assert.That(run.TrainPosition(0), Is.EqualTo(run.Rules.Position(C0)));
            Until(run, r => r.Lines[0]!.Train.Progress * 2 >= r.Rules.Distance(C0, T1));
            var p = run.TrainPosition(0);
            var a = run.Rules.Position(C0);
            var b = run.Rules.Position(T1);
            Assert.That(p.X, Is.InRange(System.Math.Min(a.X, b.X), System.Math.Max(a.X, b.X)));
            Assert.That(System.Math.Abs((p.X * 2) - (a.X + b.X)), Is.LessThan(200), "半分ほど進んだ");
        }

        // ---- 発生と再現性 ----

        [Test]
        public void SpawnsAreDeterministicAndNeverTargetOwnShape()
        {
            var a = new MetroRun(MetroRules.Default, 42);
            var b = new MetroRun(MetroRules.Default, 42);
            Ticks(a, 3000);
            Ticks(b, 3000);
            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
            Assert.That(a.Counters.Spawned, Is.GreaterThan(15));

            var c = new MetroRun(MetroRules.Default, 43);
            Ticks(c, 3000);
            Assert.That(c.StateHash(), Is.Not.EqualTo(a.StateHash()), "シードが違えば違う乗客");

            var targets = Enumerable.Range(0, 6).SelectMany(s => a.Waiting(s)).Select(r => r.Target).Distinct().Count();
            Assert.That(targets, Is.EqualTo(3), "全ての形が目的地になる");
        }

        [Test]
        public void SpawnIntervalShrinksDailyToMinimum()
        {
            var rules = MetroRules.Default;
            Assert.That(rules.IntervalOn(0), Is.EqualTo(rules.SpawnInterval));
            Assert.That(rules.IntervalOn(1), Is.EqualTo(rules.SpawnInterval * (100 - rules.SpawnDecayPercent) / 100));
            for (var day = 1; day < 200; day++) { Assert.That(rules.IntervalOn(day), Is.LessThanOrEqualTo(rules.IntervalOn(day - 1)), "縮むだけ"); }
            Assert.That(rules.IntervalOn(1000), Is.EqualTo(rules.SpawnIntervalMin));
            Assert.That(rules.IntervalOn(int.MaxValue), Is.EqualTo(rules.SpawnIntervalMin), "日が大きくても桁あふれしない");
        }

        [Test]
        public void CloneContinuesIdentically()
        {
            var run = new MetroRun(MetroRules.Default, 9);
            Build(run, ThreeLines);
            Ticks(run, 2500);
            var copy = run.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
            Ticks(run, 2000);
            Assert.That(copy.StateHash(), Is.Not.EqualTo(run.StateHash()), "複製は元と状態を共有しない");
            Ticks(copy, 2000);
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
            Assert.That(copy.Delivered, Is.EqualTo(run.Delivered));
        }

        [Test]
        public void HashSeesFutureDeterminingDifferences()
        {
            // 同じ位置でも、列車の停車の残りや乗客の目的が違えば以後が分かれるので違うハッシュになる
            var a = Quiet();
            var b = Quiet();
            Build(a, new[] { C0, T1 });
            Build(b, new[] { C0, T1 });
            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
            a.PlaceRider(C0, StationShape.Square);
            b.PlaceRider(C0, StationShape.Triangle);
            Assert.That(a.StateHash(), Is.Not.EqualTo(b.StateHash()));

            var c = Quiet();
            var d = Quiet(Rules(x => x.TrainCapacity = 5));
            Assert.That(c.StateHash(), Is.Not.EqualTo(d.StateHash()), "規則の指紋");
        }
    }
}
