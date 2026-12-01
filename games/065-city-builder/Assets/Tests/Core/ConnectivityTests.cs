using System;
using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>
    /// インフラ接続のグラフ探索（中心課題）。BFS の結果を、隣接を変わらなくなるまで伝え続ける素朴な参照実装と乱数のマップで照合する（016・019）。
    /// </summary>
    public sealed class ConnectivityTests
    {
        private const int W = CityConfig.Width;
        private const int H = CityConfig.Height;
        private const int N = W * H;

        [Test]
        public void MatchesNaiveReferenceOnRandomMaps()
        {
            var rules = Rules(c =>
            {
                c.PlantCapacity = 9;
                c.CommuteDistance = 6;
            });
            var conn = new Connectivity();
            for (var seed = 1; seed <= 300; seed++)
            {
                var tiles = RandomMap(rules, seed);
                conn.Compute(tiles, rules);
                var expected = Reference(tiles, rules);
                for (var i = 0; i < N; i++)
                {
                    Assert.That(conn.PowerDistance(i), Is.EqualTo(expected.PowerDistance[i]), $"シード {seed}・マス {i}：電力の距離");
                    Assert.That(conn.Powered(i), Is.EqualTo(expected.Powered[i]), $"シード {seed}・マス {i}：通電");
                    Assert.That(conn.RoadLinked(i), Is.EqualTo(expected.RoadLinked[i]), $"シード {seed}・マス {i}：道路の到達");
                    Assert.That(conn.RoadAccess(i), Is.EqualTo(expected.RoadAccess[i]), $"シード {seed}・マス {i}：道路接続");
                    Assert.That(conn.JobDistance(i), Is.EqualTo(expected.JobDistance[i]), $"シード {seed}・マス {i}：働き口の距離");
                    Assert.That(conn.HomeDistance(i), Is.EqualTo(expected.HomeDistance[i]), $"シード {seed}・マス {i}：住宅の距離");
                    Assert.That(conn.Reach(i), Is.EqualTo(expected.Reach[i]), $"シード {seed}・マス {i}：通勤");
                }

                Assert.That(conn.PoweredZones + conn.ShortZones, Is.EqualTo(Enumerable.Range(0, N).Count(i => tiles[i].IsZone && expected.PowerDistance[i] >= 0)), $"シード {seed}");
            }
        }

        [Test]
        public void RandomMapsExerciseAllCases()
        {
            // 照合が空にならない：停電（容量不足）・通電・道路なし・通勤の可否の全てが出る
            var rules = Rules(c =>
            {
                c.PlantCapacity = 9;
                c.CommuteDistance = 6;
            });
            int powered = 0, shortage = 0, linked = 0, reach = 0, noReach = 0;
            var conn = new Connectivity();
            for (var seed = 1; seed <= 300; seed++)
            {
                var tiles = RandomMap(rules, seed);
                conn.Compute(tiles, rules);
                powered += conn.PoweredZones;
                shortage += conn.ShortZones;
                for (var i = 0; i < N; i++)
                {
                    if (!tiles[i].IsZone || !conn.RoadAccess(i)) { continue; }
                    linked++;
                    if (conn.Reach(i)) { reach++; }
                    else { noReach++; }
                }
            }

            Assert.That(powered, Is.GreaterThan(100));
            Assert.That(shortage, Is.GreaterThan(100));
            Assert.That(linked, Is.GreaterThan(100));
            Assert.That(reach, Is.GreaterThan(50));
            Assert.That(noReach, Is.GreaterThan(50));
        }

        [Test]
        public void RoadAloneDoesNotConductButRoadLineDoes()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Plant, P(2, 2), P(2, 2)));
            Ok(run.Build(BuildTool.Road, P(4, 2), P(6, 2)));
            Ok(run.Build(BuildTool.Residential, P(7, 2), P(7, 2)));
            Assert.That(run.Connectivity.Powered(CityRules.Index(7, 2)), Is.False, "道路だけでは電気が通らない");
            Ok(run.Build(BuildTool.Line, P(4, 2), P(6, 2)));
            Assert.That(run.Tile(5, 2).Facility, Is.EqualTo(Facility.RoadLine));
            Assert.That(run.Connectivity.Powered(CityRules.Index(7, 2)), Is.True, "電線つき道路は伝える");
            Assert.That(run.Connectivity.PowerDistance(CityRules.Index(7, 2)), Is.EqualTo(4));
        }

        [Test]
        public void PlantIsTwoByTwoAndAllTilesAreSources()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Plant, P(2, 2), P(9, 9)));
            foreach (var i in CityRun.PlantTiles(CityRules.Index(2, 2)))
            {
                Assert.That(run.Tile(i).Facility, Is.EqualTo(Facility.Plant));
                Assert.That(run.Tile(i).PlantAnchor, Is.EqualTo(CityRules.Index(2, 2)));
                Assert.That(run.Connectivity.PowerDistance(i), Is.Zero);
            }

            Assert.That(run.Connectivity.Plants, Is.EqualTo(1));
            Assert.That(run.Funds, Is.EqualTo(run.Rules.StartFunds - run.Rules.PlantCost));
        }

        [Test]
        public void WaterBlocksPowerAndRoads()
        {
            // 川（x 21〜22、y 13）を挟んで電線は引けない：川の手前で止まる
            var run = new CityRun(Rules(), 1);
            var plan = run.Plan(BuildTool.Line, P(18, 13), P(25, 13));
            Assert.That(plan.Tiles.Any(i => run.Rules.GroundAt(i) == Ground.Water), Is.False);
            Ok(run.Build(BuildTool.Plant, P(16, 13), P(16, 13)));
            Ok(run.Build(BuildTool.Line, P(18, 13), P(25, 13)));
            Ok(run.Build(BuildTool.Residential, P(25, 14), P(25, 14)));
            Assert.That(run.Connectivity.Powered(CityRules.Index(25, 14)), Is.False, "川の向こうへ電気は届かない");

            // 浅瀬の行（y 17）なら渡れる
            Ok(run.Build(BuildTool.Line, P(18, 14), P(18, 17)));
            Ok(run.Build(BuildTool.Line, P(18, 17), P(25, 17)));
            Ok(run.Build(BuildTool.Line, P(25, 16), P(25, 15)));
            Assert.That(run.Connectivity.Powered(CityRules.Index(25, 14)), Is.True);
        }

        [Test]
        public void CommuteDistanceBoundary()
        {
            // 住宅の隣の道路から工業の隣の道路まで、ちょうど通勤距離なら届き、1 超えると届かない
            for (var extra = 0; extra <= 1; extra++)
            {
                var d = 5;
                var run = new CityRun(Rules(c => c.CommuteDistance = d), 1);
                Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(1 + d + extra, EntranceY)));
                Ok(run.Build(BuildTool.Residential, P(1, EntranceY + 1), P(1, EntranceY + 1)));
                Ok(run.Build(BuildTool.Industrial, P(1 + d + extra, EntranceY + 1), P(1 + d + extra, EntranceY + 1)));
                var home = CityRules.Index(1, EntranceY + 1);
                Assert.That(run.Connectivity.RoadAccess(home), Is.True);
                Assert.That(run.Connectivity.Reach(home), Is.EqualTo(extra == 0), $"距離 {d + extra}");
            }
        }

        [Test]
        public void RoadsNotLinkedToEntranceGiveNoAccess()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Road, P(5, 5), P(10, 5)));
            Ok(run.Build(BuildTool.Industrial, P(6, 6), P(6, 6)));
            Assert.That(run.Connectivity.RoadAccess(CityRules.Index(6, 6)), Is.False);
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(5, 6)));
            Assert.That(run.Connectivity.RoadAccess(CityRules.Index(6, 6)), Is.True, "入口とつながると道路接続あり");
            Assert.That(run.Connectivity.Reach(CityRules.Index(6, 6)), Is.True, "工業は道路接続だけでよい");
        }

        [Test]
        public void ComputeDoesNotDependOnPreviousState()
        {
            var rules = Rules();
            var conn = new Connectivity();
            var a = RandomMap(rules, 11);
            var b = RandomMap(rules, 12);
            conn.Compute(a, rules);
            conn.Compute(b, rules);
            var fresh = new Connectivity();
            fresh.Compute(b, rules);
            for (var i = 0; i < N; i++)
            {
                Assert.That(conn.Powered(i), Is.EqualTo(fresh.Powered(i)));
                Assert.That(conn.PowerDistance(i), Is.EqualTo(fresh.PowerDistance(i)));
                Assert.That(conn.Reach(i), Is.EqualTo(fresh.Reach(i)));
            }
        }

        // ---- 乱数のマップと参照実装 ----

        /// <summary>陸に道路・電線・電線つき道路・区画・発電所をばらまいたマップ（入口は必ず道路）。</summary>
        internal static CityTile[] RandomMap(CityRules rules, int seed)
        {
            var rng = new SeededRandom(seed);
            var tiles = new CityTile[N];
            for (var i = 0; i < N; i++) { tiles[i] = CityTile.Empty; }
            var density = 30 + rng.Next(50);
            for (var i = 0; i < N; i++)
            {
                if (rules.GroundAt(i) != Ground.Land || rng.Next(100) >= density) { continue; }
                var kind = rng.Next(12);
                tiles[i] = kind switch
                {
                    < 4 => new CityTile(Facility.Road, 0, -1),
                    < 6 => new CityTile(Facility.Line, 0, -1),
                    6 => new CityTile(Facility.RoadLine, 0, -1),
                    7 or 8 => new CityTile(Facility.Residential, rng.Next(4), -1),
                    9 => new CityTile(Facility.Commercial, rng.Next(4), -1),
                    10 => new CityTile(Facility.Industrial, rng.Next(4), -1),
                    _ => CityTile.Empty,
                };
            }

            var plants = rng.Next(4);
            for (var p = 0; p < plants; p++)
            {
                int x = rng.Next(W - 1), y = rng.Next(H - 1);
                var anchor = CityRules.Index(x, y);
                var cells = CityRun.PlantTiles(anchor);
                if (cells.Any(c => rules.GroundAt(c) != Ground.Land || tiles[c].Facility == Facility.Plant)) { continue; }
                foreach (var c in cells) { tiles[c] = new CityTile(Facility.Plant, 0, anchor); }
            }

            tiles[rules.Entrance] = new CityTile(Facility.Road, 0, -1);
            return tiles;
        }

        internal sealed class Expected
        {
            public int[] PowerDistance { get; set; } = new int[N];
            public bool[] Powered { get; set; } = new bool[N];
            public bool[] RoadLinked { get; set; } = new bool[N];
            public bool[] RoadAccess { get; set; } = new bool[N];
            public int[] JobDistance { get; set; } = new int[N];
            public int[] HomeDistance { get; set; } = new int[N];
            public bool[] Reach { get; set; } = new bool[N];
        }

        private static IEnumerable<int> Neighbors(int i)
        {
            int x = i % W, y = i / W;
            if (x > 0) { yield return i - 1; }
            if (x < W - 1) { yield return i + 1; }
            if (y > 0) { yield return i - W; }
            if (y < H - 1) { yield return i + W; }
        }

        /// <summary>距離を「隣の距離 ＋ 1 の最小」で変わらなくなるまで緩める。</summary>
        private static int[] Relax(Func<int, bool> node, Func<int, bool> source)
        {
            var d = Enumerable.Repeat(-1, N).ToArray();
            for (var i = 0; i < N; i++)
            {
                if (node(i) && source(i)) { d[i] = 0; }
            }

            for (var changed = true; changed;)
            {
                changed = false;
                for (var i = 0; i < N; i++)
                {
                    if (!node(i)) { continue; }
                    foreach (var n in Neighbors(i))
                    {
                        if (d[n] < 0 || (d[i] >= 0 && d[i] <= d[n] + 1)) { continue; }
                        d[i] = d[n] + 1;
                        changed = true;
                    }
                }
            }

            return d;
        }

        internal static Expected Reference(CityTile[] tiles, CityRules rules)
        {
            var e = new Expected();
            e.PowerDistance = Relax(i => tiles[i].Conducts, i => tiles[i].Facility == Facility.Plant);

            // 成分は「届いたマスの間で最小の番号を伝える」で決める
            var label = Enumerable.Range(0, N).Select(i => e.PowerDistance[i] >= 0 ? i : -1).ToArray();
            for (var changed = true; changed;)
            {
                changed = false;
                for (var i = 0; i < N; i++)
                {
                    if (label[i] < 0) { continue; }
                    foreach (var n in Neighbors(i))
                    {
                        if (label[n] >= 0 && label[n] < label[i])
                        {
                            label[i] = label[n];
                            changed = true;
                        }
                    }
                }
            }

            foreach (var group in Enumerable.Range(0, N).Where(i => label[i] >= 0).GroupBy(i => label[i]))
            {
                var capacity = group.Count(i => tiles[i].Facility == Facility.Plant && tiles[i].PlantAnchor == i) * rules.PlantCapacity;
                foreach (var z in group.Where(i => tiles[i].IsZone).OrderBy(i => e.PowerDistance[i]).ThenBy(i => i).Take(capacity)) { e.Powered[z] = true; }
            }

            var linked = Relax(i => tiles[i].HasRoad, i => i == rules.Entrance);
            for (var i = 0; i < N; i++) { e.RoadLinked[i] = linked[i] >= 0; }
            for (var i = 0; i < N; i++) { e.RoadAccess[i] = tiles[i].IsZone && Neighbors(i).Any(n => e.RoadLinked[n]); }
            e.JobDistance = Relax(i => e.RoadLinked[i], i => Neighbors(i).Any(n => tiles[n].Facility is Facility.Commercial or Facility.Industrial));
            e.HomeDistance = Relax(i => e.RoadLinked[i], i => Neighbors(i).Any(n => tiles[n].Facility == Facility.Residential));
            var limit = rules.CommuteDistance;
            for (var i = 0; i < N; i++)
            {
                e.Reach[i] = tiles[i].Facility switch
                {
                    Facility.Residential => Neighbors(i).Any(n => e.RoadLinked[n] && e.JobDistance[n] >= 0 && e.JobDistance[n] <= limit),
                    Facility.Commercial => Neighbors(i).Any(n => e.RoadLinked[n] && e.HomeDistance[n] >= 0 && e.HomeDistance[n] <= limit),
                    Facility.Industrial => e.RoadAccess[i],
                    _ => false,
                };
            }

            return e;
        }
    }
}
