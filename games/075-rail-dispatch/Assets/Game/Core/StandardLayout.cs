using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 製品の路線（手作り 1 面）：西の境界 ─ 駅 A ─ 単線 ─ 駅 B ─ 単線 ─ 駅 C ─ 単線 ─ 駅 D ─ 東の境界。
    /// 駅は両端の分岐器と 2 本の番線（1 番線は本線、2 番線は副本線）。駅間の単線は中間の信号で 2 つの閉塞に分ける。
    /// 長さは mm。模式図の座標は 1 駅 6 マス・駅間 10 マス。
    /// </summary>
    public static class StandardLayout
    {
        public const int PortalLength = 400_000;

        public const int SwitchLength = 100_000;

        public const int PlatformLength = 250_000;

        /// <summary>単線の片方の閉塞の長さ（駅間は 2 つ）。</summary>
        public const int LineHalfLength = 1_500_000;

        private static readonly string[] _stations = { "A", "B", "C", "D" };

        public static TrackLayout Create()
        {
            var sections = new List<SectionSpec>();
            var links = new List<(int, int)>();
            var signals = new List<(string, int, Heading)>();

            var westPortal = sections.Count;
            sections.Add(new SectionSpec("WP", SectionKind.Portal, -1, -1, PortalLength, P(0, 0), P(2, 0)));
            signals.Add(("W<", westPortal, Heading.West));
            signals.Add(("W>", westPortal, Heading.East));

            var previous = westPortal;
            for (var station = 0; station < _stations.Length; station++)
            {
                var name = _stations[station];
                var x = 2 + (station * 16);
                if (station > 0)
                {
                    // 前の駅からの単線：中間の信号で 2 つの閉塞。
                    var group = station - 1;
                    var line = $"L{station}";
                    var lineX = x - 10;
                    var a = sections.Count;
                    sections.Add(new SectionSpec(line + "a", SectionKind.Line, -1, group, LineHalfLength, P(lineX, 0), P(lineX + 5, 0)));
                    var b = sections.Count;
                    sections.Add(new SectionSpec(line + "b", SectionKind.Line, -1, group, LineHalfLength, P(lineX + 5, 0), P(x, 0)));
                    links.Add((previous, a));
                    links.Add((a, b));
                    signals.Add((line + "E", a, Heading.East));
                    signals.Add((line + "W", b, Heading.West));
                    previous = b;
                }

                var westSwitch = sections.Count;
                sections.Add(new SectionSpec(name + ".W", SectionKind.Switch, station, -1, SwitchLength, P(x, 0), P(x + 1, 0)));
                var main = sections.Count;
                sections.Add(new SectionSpec(name + "1", SectionKind.Platform, station, -1, PlatformLength, P(x + 1, 0), P(x + 5, 0)));
                var loop = sections.Count;
                sections.Add(new SectionSpec(name + "2", SectionKind.Platform, station, -1, PlatformLength,
                    P(x + 1, 0), P(x + 2, -1), P(x + 4, -1), P(x + 5, 0)));
                var eastSwitch = sections.Count;
                sections.Add(new SectionSpec(name + ".E", SectionKind.Switch, station, -1, SwitchLength, P(x + 5, 0), P(x + 6, 0)));

                links.Add((previous, westSwitch));
                links.Add((westSwitch, main));
                links.Add((westSwitch, loop));
                links.Add((main, eastSwitch));
                links.Add((loop, eastSwitch));
                foreach (var platform in new[] { main, loop })
                {
                    signals.Add((sections[platform].Name + "E", platform, Heading.East));
                    signals.Add((sections[platform].Name + "W", platform, Heading.West));
                }

                previous = eastSwitch;
            }

            var eastPortal = sections.Count;
            var endX = 2 + (_stations.Length * 16) - 10;
            sections.Add(new SectionSpec("EP", SectionKind.Portal, -1, -1, PortalLength, P(endX, 0), P(endX + 2, 0)));
            links.Add((previous, eastPortal));
            signals.Add(("E<", eastPortal, Heading.West));
            signals.Add(("E>", eastPortal, Heading.East));

            return new TrackLayout(_stations, sections, links, signals);
        }

        private static Vec2i P(int x, int y) => new(x, y);
    }
}
