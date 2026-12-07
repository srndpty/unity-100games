using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>進む向き。全てのセクションは西 → 東の向きを持ち、東行きは東の端から出る。</summary>
    public enum Heading
    {
        East,
        West,
    }

    /// <summary>セクションの種類。</summary>
    public enum SectionKind
    {
        /// <summary>境界の引き上げ線。列車はここに現れ、ここから外へ出て退場する。</summary>
        Portal,

        /// <summary>駅の両端の分岐器。</summary>
        Switch,

        /// <summary>駅の番線。停車はこの中で行う。</summary>
        Platform,

        /// <summary>駅間の単線。</summary>
        Line,
    }

    /// <summary>
    /// 線路のセクション（閉塞）。長さは整数の mm。西の端・東の端でつながるセクションの一覧を持つ。
    /// <see cref="Group"/> は同じ単線区間に属するセクションに同じ番号を振る（向きの鎖錠の単位）。単線でなければ -1。
    /// </summary>
    public sealed class Section
    {
        internal Section(int id, string name, SectionKind kind, int station, int group, int length, IReadOnlyList<Vec2i> points)
        {
            Id = id;
            Name = name;
            Kind = kind;
            Station = station;
            Group = group;
            Length = length;
            var copy = new Vec2i[points.Count];
            for (var i = 0; i < copy.Length; i++) { copy[i] = points[i]; }
            Points = Array.AsReadOnly(copy);
        }

        public int Id { get; }

        public string Name { get; }

        public SectionKind Kind { get; }

        /// <summary>属する駅（番線・分岐器）。駅に属さなければ -1。</summary>
        public int Station { get; }

        public int Group { get; }

        public int Length { get; }

        /// <summary>描画用の折れ線（西の端 → 東の端、模式図の整数座標）。距離には使わない。</summary>
        public ReadOnlyCollection<Vec2i> Points { get; }

        internal int[] WestLinks { get; set; } = Array.Empty<int>();

        internal int[] EastLinks { get; set; } = Array.Empty<int>();

        /// <summary>この向きに進んだとき、出口の先につながるセクション。</summary>
        public IReadOnlyList<int> Next(Heading heading) => Array.AsReadOnly(heading == Heading.East ? EastLinks : WestLinks);
    }

    /// <summary>
    /// 信号機：セクション <see cref="Section"/> を向き <see cref="Heading"/> で出る所に立つ。
    /// <see cref="IsBoundary"/> は境界の外への出口で、ここから始まる進路はない（列車はここで退場する）。
    /// </summary>
    public sealed class Signal
    {
        internal Signal(int id, string name, int section, Heading heading, bool isBoundary)
        {
            Id = id;
            Name = name;
            Section = section;
            Heading = heading;
            IsBoundary = isBoundary;
        }

        public int Id { get; }

        public string Name { get; }

        public int Section { get; }

        public Heading Heading { get; }

        public bool IsBoundary { get; }
    }

    /// <summary>進路：信号 <see cref="From"/> から次の信号 <see cref="To"/> までのセクションの列（From の立つセクションは含まない）。</summary>
    public sealed class Route
    {
        internal Route(int id, string name, int from, int to, Heading heading, int[] sections)
        {
            Id = id;
            Name = name;
            From = from;
            To = to;
            Heading = heading;
            Sections = Array.AsReadOnly(sections);
        }

        public int Id { get; }

        public string Name { get; }

        public int From { get; }

        public int To { get; }

        public Heading Heading { get; }

        public ReadOnlyCollection<int> Sections { get; }
    }

    /// <summary>
    /// 行程：信号 <see cref="From"/> から、次の駅の番線か境界の出口まで続く進路の列（単線の中間の信号は通り抜ける）。
    /// プレイヤーは列車ごとに行き先の番線（か出口）を選び、行程の全ての進路を一度に開く・予約する。
    /// </summary>
    public sealed class Itinerary
    {
        internal Itinerary(int id, int from, int to, int end, int station, bool isExit, Heading heading, int[] routes)
        {
            Id = id;
            From = from;
            To = to;
            End = end;
            Station = station;
            IsExit = isExit;
            Heading = heading;
            Routes = Array.AsReadOnly(routes);
        }

        public int Id { get; }

        public int From { get; }

        /// <summary>行程の終わりの信号（番線の出口側の信号か、境界の出口）。</summary>
        public int To { get; }

        /// <summary>行き先のセクション（番線か、境界の引き上げ線）。</summary>
        public int End { get; }

        /// <summary>行き先の番線の駅。出口なら -1。</summary>
        public int Station { get; }

        public bool IsExit { get; }

        public Heading Heading { get; }

        public ReadOnlyCollection<int> Routes { get; }
    }

    /// <summary>セクションの定義（路線を作る入力）。</summary>
    public readonly struct SectionSpec
    {
        public SectionSpec(string name, SectionKind kind, int station, int group, int length, params Vec2i[] points)
        {
            Name = name;
            Kind = kind;
            Station = station;
            Group = group;
            Length = length;
            Points = points;
        }

        public string Name { get; }

        public SectionKind Kind { get; }

        public int Station { get; }

        public int Group { get; }

        public int Length { get; }

        public Vec2i[] Points { get; }
    }

    /// <summary>
    /// 固定の路線：セクション・つながり・信号・駅と、信号から列挙した全ての進路。作るときに検証する。
    /// つながりは「a の東の端 ― b の西の端」の組で与える（全てのセクションは西 → 東の向き）。
    /// 進路は信号から出口の先へ、次の信号（境界を含む）に着くまでの全ての分かれ方を列挙する。
    /// </summary>
    public sealed class TrackLayout
    {
        public const int MaxSections = 64;

        public const int MaxSectionLength = 100_000_000;

        public const int MaxRouteLength = 16;

        private readonly Section[] _sections;
        private readonly Signal[] _signals;
        private readonly Route[] _routes;
        private readonly string[] _stations;
        private readonly int[][] _routesFrom;
        private readonly Itinerary[] _itineraries;
        private readonly int[][] _itinerariesFrom;
        private readonly int[] _signalAt;
        private readonly Dictionary<string, int> _routeByName = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _signalByName = new(StringComparer.Ordinal);

        public TrackLayout(IReadOnlyList<string> stations, IReadOnlyList<SectionSpec> sections, IReadOnlyList<(int East, int West)> links,
            IReadOnlyList<(string Name, int Section, Heading Heading)> signals)
        {
            if (stations.Count < 1) { throw new ArgumentException("駅がありません。", nameof(stations)); }
            if (sections.Count < 1 || sections.Count > MaxSections)
            {
                throw new ArgumentException($"セクションは 1〜{MaxSections} 個です（{sections.Count}）。", nameof(sections));
            }

            _stations = new string[stations.Count];
            for (var i = 0; i < _stations.Length; i++) { _stations[i] = stations[i]; }

            _sections = new Section[sections.Count];
            for (var i = 0; i < sections.Count; i++)
            {
                var spec = sections[i];
                if (spec.Length < 1 || spec.Length > MaxSectionLength)
                {
                    throw new ArgumentException($"セクション {spec.Name} の長さ {spec.Length} が 1〜{MaxSectionLength} の外です。", nameof(sections));
                }

                var platformLike = spec.Kind == SectionKind.Platform || spec.Kind == SectionKind.Switch;
                if (platformLike != (spec.Station >= 0) || spec.Station >= stations.Count)
                {
                    throw new ArgumentException($"セクション {spec.Name} の駅 {spec.Station} が種類 {spec.Kind} と合いません。", nameof(sections));
                }

                if ((spec.Kind == SectionKind.Line) != (spec.Group >= 0))
                {
                    throw new ArgumentException($"セクション {spec.Name}：単線区間の番号は単線だけに付けます。", nameof(sections));
                }

                if (spec.Points == null || spec.Points.Length < 2)
                {
                    throw new ArgumentException($"セクション {spec.Name} の描画の点が 2 つ未満です。", nameof(sections));
                }

                _sections[i] = new Section(i, spec.Name, spec.Kind, spec.Station, spec.Group, spec.Length, spec.Points);
            }

            var east = new List<int>[_sections.Length];
            var west = new List<int>[_sections.Length];
            for (var i = 0; i < _sections.Length; i++)
            {
                east[i] = new List<int>();
                west[i] = new List<int>();
            }

            foreach (var (a, b) in links)
            {
                if (a < 0 || a >= _sections.Length || b < 0 || b >= _sections.Length || a == b)
                {
                    throw new ArgumentException($"つながり ({a}, {b}) が範囲の外か同じセクションです。", nameof(links));
                }

                if (east[a].Contains(b)) { throw new ArgumentException($"つながり ({a}, {b}) が重複しています。", nameof(links)); }
                east[a].Add(b);
                west[b].Add(a);
            }

            for (var i = 0; i < _sections.Length; i++)
            {
                _sections[i].EastLinks = east[i].ToArray();
                _sections[i].WestLinks = west[i].ToArray();
            }

            _signals = new Signal[signals.Count];
            _signalAt = new int[_sections.Length * 2];
            for (var i = 0; i < _signalAt.Length; i++) { _signalAt[i] = -1; }

            for (var i = 0; i < signals.Count; i++)
            {
                var (name, section, heading) = signals[i];
                if (section < 0 || section >= _sections.Length) { throw new ArgumentException($"信号 {name} のセクション {section} が範囲の外です。", nameof(signals)); }
                var slot = (section * 2) + (int)heading;
                if (_signalAt[slot] >= 0) { throw new ArgumentException($"信号 {name} と同じ所に信号があります。", nameof(signals)); }
                if (_signalByName.ContainsKey(name)) { throw new ArgumentException($"信号の名前 {name} が重複しています。", nameof(signals)); }

                // 出口の先に何もつながっていない信号が境界（境界の引き上げ線の外の端だけに置ける）。
                var boundary = _sections[section].Next(heading).Count == 0;
                if (boundary && _sections[section].Kind != SectionKind.Portal)
                {
                    throw new ArgumentException($"信号 {name}：先のない出口は境界の引き上げ線だけです。", nameof(signals));
                }

                _signals[i] = new Signal(i, name, section, heading, boundary);
                _signalAt[slot] = i;
                _signalByName.Add(name, i);
            }

            var routes = new List<Route>();
            var from = new List<int>[_signals.Length];
            for (var s = 0; s < _signals.Length; s++)
            {
                from[s] = new List<int>();
                var signal = _signals[s];
                if (signal.IsBoundary) { continue; }
                var trail = new List<int>();
                Enumerate(signal, signal.Section, trail, routes, from[s]);
                if (from[s].Count == 0) { throw new ArgumentException($"信号 {signal.Name} から出る進路がありません。", nameof(signals)); }
            }

            _routes = routes.ToArray();
            _routesFrom = new int[_signals.Length][];
            for (var s = 0; s < _signals.Length; s++) { _routesFrom[s] = from[s].ToArray(); }
            foreach (var route in _routes) { _routeByName.Add(route.Name, route.Id); }

            var itineraries = new List<Itinerary>();
            _itinerariesFrom = new int[_signals.Length][];
            for (var s = 0; s < _signals.Length; s++)
            {
                var list = new List<int>();
                if (!_signals[s].IsBoundary) { Chain(s, s, new List<int>(), itineraries, list); }
                _itinerariesFrom[s] = list.ToArray();
            }

            _itineraries = itineraries.ToArray();

            Fingerprint = ComputeFingerprint();
        }

        public int SectionCount => _sections.Length;

        public int SignalCount => _signals.Length;

        public int RouteCount => _routes.Length;

        public int ItineraryCount => _itineraries.Length;

        public int StationCount => _stations.Length;

        /// <summary>路線の全ての値から作った指紋（状態のハッシュに混ぜる）。</summary>
        public uint Fingerprint { get; }

        public Section SectionAt(int id) => _sections[id];

        public Signal SignalAt(int id) => _signals[id];

        public Route RouteAt(int id) => _routes[id];

        public string StationName(int station) => _stations[station];

        /// <summary>信号から出る進路の番号。</summary>
        public IReadOnlyList<int> RoutesFrom(int signal) => Array.AsReadOnly(_routesFrom[signal]);

        public Itinerary ItineraryAt(int id) => _itineraries[id];

        /// <summary>信号から出る行程（次の駅の番線・境界の出口まで）の番号。</summary>
        public IReadOnlyList<int> ItinerariesFrom(int signal) => Array.AsReadOnly(_itinerariesFrom[signal]);

        /// <summary>信号から行き先のセクションまでの行程。なければ -1。</summary>
        public int ItineraryTo(int signal, int end)
        {
            foreach (var id in _itinerariesFrom[signal])
            {
                if (_itineraries[id].End == end) { return id; }
            }

            return -1;
        }

        /// <summary>セクションを向きで出る所の信号。なければ -1。</summary>
        public int SignalAt(int section, Heading heading) => _signalAt[(section * 2) + (int)heading];

        /// <summary>名前の進路（始めの信号の名前と、行き先（番線ならその名前「W>-A1」、それ以外は終わりの信号の名前「B1E-L2E」）を - でつなぐ）。なければ -1。</summary>
        public int FindRoute(string name) => _routeByName.TryGetValue(name, out var id) ? id : -1;

        /// <summary>名前の信号。なければ -1。</summary>
        public int FindSignal(string name) => _signalByName.TryGetValue(name, out var id) ? id : -1;

        /// <summary>名前のセクション。なければ -1。</summary>
        public int FindSection(string name)
        {
            foreach (var section in _sections)
            {
                if (section.Name == name) { return section.Id; }
            }

            return -1;
        }

        /// <summary>信号 <paramref name="at"/> から、番線か境界に着くまで進路をつなぐ（単線の中間の信号は通り抜ける）。</summary>
        private void Chain(int start, int at, List<int> chain, List<Itinerary> itineraries, List<int> from)
        {
            foreach (var route in _routesFrom[at])
            {
                chain.Add(route);
                var to = _signals[_routes[route].To];
                var section = _sections[to.Section];
                if (to.IsBoundary || section.Kind == SectionKind.Platform)
                {
                    var id = itineraries.Count;
                    itineraries.Add(new Itinerary(id, start, to.Id, to.Section, to.IsBoundary ? -1 : section.Station, to.IsBoundary, _routes[route].Heading, chain.ToArray()));
                    from.Add(id);
                }
                else if (chain.Count < MaxRouteLength)
                {
                    Chain(start, to.Id, chain, itineraries, from);
                }

                chain.RemoveAt(chain.Count - 1);
            }
        }

        private void Enumerate(Signal start, int at, List<int> trail, List<Route> routes, List<int> from)
        {
            foreach (var next in _sections[at].Next(start.Heading))
            {
                if (trail.Contains(next) || next == start.Section)
                {
                    throw new ArgumentException($"信号 {start.Name} からの進路が輪になります。");
                }

                trail.Add(next);
                if (trail.Count > MaxRouteLength) { throw new ArgumentException($"信号 {start.Name} からの進路が {MaxRouteLength} セクションを超えます。"); }
                var end = SignalAt(next, start.Heading);
                if (end >= 0)
                {
                    var id = routes.Count;
                    var destination = _sections[next].Kind == SectionKind.Platform ? _sections[next].Name : _signals[end].Name;
                    routes.Add(new Route(id, $"{start.Name}-{destination}", start.Id, end, start.Heading, trail.ToArray()));
                    from.Add(id);
                }
                else if (_sections[next].Next(start.Heading).Count == 0)
                {
                    throw new ArgumentException($"信号 {start.Name} からの進路が信号のない行き止まり（{_sections[next].Name}）に着きます。");
                }
                else
                {
                    Enumerate(start, next, trail, routes, from);
                }

                trail.RemoveAt(trail.Count - 1);
            }
        }

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(_stations.Length);
            foreach (var section in _sections)
            {
                hash.Mix((int)section.Kind);
                hash.Mix(section.Station);
                hash.Mix(section.Group);
                hash.Mix(section.Length);
                hash.Mix(section.EastLinks.Length);
                foreach (var link in section.EastLinks) { hash.Mix(link); }
            }

            foreach (var signal in _signals)
            {
                hash.Mix(signal.Section);
                hash.Mix((int)signal.Heading);
            }

            return hash.Value;
        }
    }
}
