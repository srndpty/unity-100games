using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>路線と進路の列挙、設定の検証。</summary>
    public sealed class LayoutTests
    {
        private static readonly string[] _intoLine = { "B.E", "L2a" };
        private static readonly string[] _intoStation = { "L2b", "C.W", "C2" };
        private static readonly string[] _outWest = { "A.W", "WP" };

        [Test]
        public void StandardLayoutHasFourStationsAndEnumeratesEveryRoute()
        {
            var layout = TestKit.Layout;
            Assert.That(layout.StationCount, Is.EqualTo(4));
            Assert.That(layout.SectionCount, Is.EqualTo(24));
            Assert.That(layout.SignalCount, Is.EqualTo(26));
            Assert.That(layout.RouteCount, Is.EqualTo(32));
            for (var s = 0; s < layout.StationCount; s++)
            {
                Assert.That(Enumerable.Range(0, layout.SectionCount).Count(i => layout.SectionAt(i).Kind == SectionKind.Platform && layout.SectionAt(i).Station == s), Is.EqualTo(2));
            }

            Assert.That(layout.RouteAt(TestKit.Route("B1E-L2E")).Sections.Select(i => layout.SectionAt(i).Name), Is.EqualTo(_intoLine));
            Assert.That(layout.RouteAt(TestKit.Route("L2E-C2")).Sections.Select(i => layout.SectionAt(i).Name), Is.EqualTo(_intoStation));
            Assert.That(layout.RouteAt(TestKit.Route("A2W-W<")).Sections.Select(i => layout.SectionAt(i).Name), Is.EqualTo(_outWest));
            Assert.That(layout.SignalAt(TestKit.Signal("W<")).IsBoundary, Is.True);
            Assert.That(layout.RoutesFrom(TestKit.Signal("W<")), Is.Empty);
        }

        [Test]
        public void EveryRouteRunsFromSignalToSignalThroughLinkedSections()
        {
            var layout = TestKit.Layout;
            var names = new HashSet<string>();
            for (var r = 0; r < layout.RouteCount; r++)
            {
                var route = layout.RouteAt(r);
                Assert.That(names.Add(route.Name), Is.True, "進路の名前は一意");
                var from = layout.SignalAt(route.From);
                var at = from.Section;
                foreach (var section in route.Sections)
                {
                    Assert.That(layout.SectionAt(at).Next(route.Heading), Does.Contain(section));
                    at = section;
                }

                Assert.That(layout.SignalAt(at, route.Heading), Is.EqualTo(route.To), "終わりは次の信号");
                for (var i = 0; i < route.Sections.Count - 1; i++)
                {
                    Assert.That(layout.SignalAt(route.Sections[i], route.Heading), Is.EqualTo(-1), "途中に信号はない");
                }
            }
        }

        [Test]
        public void LayoutRejectsBrokenDefinitions()
        {
            var a = new SectionSpec("a", SectionKind.Portal, -1, -1, 100, TestKit.P(0, 0), TestKit.P(1, 0));
            var b = new SectionSpec("b", SectionKind.Portal, -1, -1, 100, TestKit.P(1, 0), TestKit.P(2, 0));
            var stations = new[] { "S" };
            var ok = new List<(string, int, Heading)> { ("a<", 0, Heading.West), ("a>", 0, Heading.East), ("b<", 1, Heading.West), ("b>", 1, Heading.East) };
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 1) }, ok), Throws.Nothing);
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 1), (0, 1) }, ok), Throws.ArgumentException, "重複したつながり");
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 0) }, ok), Throws.ArgumentException, "自分へのつながり");
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 2) }, ok), Throws.ArgumentException, "範囲外");
            Assert.That(() => new TrackLayout(stations, new[] { a, new SectionSpec("b", SectionKind.Portal, -1, -1, 0, TestKit.P(1, 0), TestKit.P(2, 0)) }, new[] { (0, 1) }, ok),
                Throws.ArgumentException, "長さ 0");
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 1) }, new List<(string, int, Heading)> { ("a>", 0, Heading.East), ("a>", 1, Heading.East) }),
                Throws.ArgumentException, "信号の名前の重複");
            Assert.That(() => new TrackLayout(stations, new[] { a, b }, new[] { (0, 1) }, new List<(string, int, Heading)> { ("a>", 0, Heading.East) }),
                Throws.ArgumentException, "信号のない行き止まりに着く進路");
            var line = new SectionSpec("l", SectionKind.Line, -1, -1, 100, TestKit.P(1, 0), TestKit.P(2, 0));
            Assert.That(() => new TrackLayout(stations, new[] { a, line }, new[] { (0, 1) }, ok), Throws.ArgumentException, "単線に区間の番号がない");
        }

        [Test]
        public void DefaultConfigIsValid() => Assert.That(() => new RailConfig().Validate(TestKit.Layout), Throws.Nothing);

        private static IEnumerable<TestCaseData> BrokenConfigs()
        {
            yield return Case("速さ 0", c => c.TrainSpeed = 0);
            yield return Case("速さの上限超え", c => c.TrainSpeed = RailConfig.MaxSpeed + 1);
            yield return Case("番線より長い列車", c => c.TrainLength = StandardLayout.PlatformLength + 1);
            yield return Case("長さ 0", c => c.TrainLength = 0);
            yield return Case("負の停車", c => c.MinDwell = -1);
            yield return Case("負の乱れ", c => c.EntryDelayMax = -1);
            yield return Case("星の順", c => c.StarTwoDelay = c.StarThreeDelay - 1);
            yield return Case("星の順 2", c => c.StarOneDelay = c.StarTwoDelay - 1);
            yield return Case("列車がない", c => c.Schedules = Array.Empty<TrainSchedule>());
            yield return Case("列車が多すぎる", c => c.Schedules = Enumerable.Range(0, RailConfig.MaxTrains + 1).Select(_ => StandardTimetable.Create()[0]).ToArray());
            yield return Case("名前が空", c => c.Schedules[0].Name = "");
            yield return Case("停車がない", c => c.Schedules[0].Stops = Array.Empty<ScheduledStop>());
            yield return Case("存在しない駅", c => c.Schedules[0].Stops[0].Station = 4);
            yield return Case("向きの逆の駅", c => c.Schedules[1].Stops[1].Station = 3);
            yield return Case("着が前の発より前", c => c.Schedules[0].Stops[1].Arrive = c.Schedules[0].Stops[0].Depart);
            yield return Case("発が着より前", c => c.Schedules[0].Stops[0].Depart = c.Schedules[0].Stops[0].Arrive - 1);
            yield return Case("退場の向き", c => c.Schedules[2].Exit = Side.West);
            yield return Case("退場が最後の発より前", c => c.Schedules[0].ExitTime = c.Schedules[0].Stops[6].Depart);
            yield return Case("時刻の上限超え", c => c.Schedules[0].ExitTime = RailConfig.MaxTime + 1);
            yield return Case("折り返しのない往復", c => c.Schedules[0].Stops[3].Reverse = false);
        }

        [TestCaseSource(nameof(BrokenConfigs))]
        public void BrokenConfigIsRejected(Action<RailConfig> breakIt)
        {
            var config = new RailConfig();
            breakIt(config);
            Assert.That(() => config.Validate(TestKit.Layout), Throws.ArgumentException);
            Assert.That(() => new RailRun(config, TestKit.Layout, 1), Throws.ArgumentException);
        }

        [Test]
        public void BoundaryValuesAreAccepted()
        {
            var config = new RailConfig { TrainLength = StandardLayout.PlatformLength, MinDwell = 0, EntryDelayMax = 0, DwellExtraMax = RailConfig.MaxDwell, GraceTicks = 0 };
            config.StarTwoDelay = config.StarThreeDelay;
            config.StarOneDelay = config.StarTwoDelay;
            config.Schedules[0].Stops[0].Depart = config.Schedules[0].Stops[0].Arrive;
            Assert.That(() => config.Validate(TestKit.Layout), Throws.Nothing);
        }

        private static TestCaseData Case(string name, Action<RailConfig> breakIt) => new TestCaseData(breakIt).SetName($"BrokenConfigIsRejected({name})");
    }
}
