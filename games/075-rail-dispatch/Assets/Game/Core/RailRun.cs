using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合（1 つの時刻表を 1 つのシードで走らせる）。1 Tick ＝ ゲームの 1 秒。
    /// <see cref="Step"/> の順序：入線 → 列車ごと（番号の順）に発車・移動・入った進路を信号から外す・区分解放・到着 → 予約の再評価（列車の番号順）
    /// → 立ち往生の検出 → 終わりの判定。解放された Tick に予約の行程が開通し、その Tick の終わりには信号が進行になる。
    /// 進路の設定・取り消しは Tick の間に受け付ける（連動の規則は <see cref="RailRun"/> の Interlocking.cs）。
    /// </summary>
    public sealed partial class RailRun
    {
        public const int PurposeEntry = 1;

        public const int PurposeDwell = 2;

        private readonly RailConfig _config;
        private readonly Train[] _trains;
        private readonly int[] _owner;
        private readonly int[] _booked;
        private readonly int[] _enteredGroup;
        private int _nextGroup;
        private readonly List<ActiveRoute> _active = new();
        private readonly List<RailEvent> _events = new();
        private readonly int[] _portals = new int[2];
        private int[] _stuck = Array.Empty<int>();

        public RailRun(RailConfig config, TrackLayout layout, int seed)
        {
            config.Validate(layout);
            _config = config.Copy();
            Layout = layout;
            Seed = seed;
            _portals[(int)Side.West] = FindPortal(layout, Heading.West);
            _portals[(int)Side.East] = FindPortal(layout, Heading.East);

            _owner = new int[layout.SectionCount];
            for (var i = 0; i < _owner.Length; i++) { _owner[i] = -1; }

            _trains = new Train[_config.Schedules.Length];
            _booked = new int[_trains.Length];
            for (var i = 0; i < _booked.Length; i++) { _booked[i] = -1; }
            _enteredGroup = new int[_trains.Length];
            for (var i = 0; i < _enteredGroup.Length; i++) { _enteredGroup[i] = -1; }
            for (var t = 0; t < _trains.Length; t++)
            {
                var schedule = _config.Schedules[t];
                var entry = RandomSeries.Derive(seed, t, PurposeEntry).Range(0, _config.EntryDelayMax);
                var dwellSeries = RandomSeries.Derive(seed, t, PurposeDwell);
                var extra = new int[schedule.Stops.Length];
                for (var i = 0; i < extra.Length; i++) { extra[i] = dwellSeries.Range(0, _config.DwellExtraMax); }
                _trains[t] = new Train(t, schedule, _config.TrainLength, entry, extra);
            }

            var fingerprint = StateHash.Start();
            _config.MixInto(ref fingerprint);
            fingerprint.Mix(layout.Fingerprint);
            fingerprint.Mix(seed);
            Fingerprint = fingerprint.Value;
        }

        public TrackLayout Layout { get; }

        public int Seed { get; }

        /// <summary>設定・路線・シードの指紋。</summary>
        public uint Fingerprint { get; }

        /// <summary>今の時刻（Tick ＝ 秒）。</summary>
        public int Tick { get; private set; }

        public RunStatus Status { get; private set; }

        /// <summary>状態が変わるたびに増える版（Tick・進路の設定・取り消し）。描画のキャッシュの鍵に使う。</summary>
        public int Version { get; private set; }

        public int TrainCount => _trains.Length;

        /// <summary>打ち切り時刻。</summary>
        public int Deadline => _config.Deadline;

        /// <summary>この Tick（と、その後の命令）の出来事。</summary>
        public IReadOnlyList<RailEvent> Events => _events.AsReadOnly();

        /// <summary>立ち往生した列車（番号の順）。立ち往生でなければ空。</summary>
        public IReadOnlyList<int> StuckTrains => Array.AsReadOnly(_stuck);

        /// <summary>設定の写し（書き換えても試合は変わらない）。</summary>
        public RailConfig Config => _config.Copy();

        public TrainSchedule Schedule(int train) => _config.Schedules[train].Copy();

        /// <summary>入線の遅れ（乱れ）。</summary>
        public int EntryDelay(int train) => _trains[train].EntryDelay;

        /// <summary>停車の延び（乱れ）。</summary>
        public int DwellExtra(int train, int stop) => _trains[train].DwellExtra[stop];

        /// <summary>セクションを占有・予約している列車。空きなら -1。</summary>
        public int OwnerOf(int section) => _owner[section];

        /// <summary>セクションに列車の体がかかっているか（予約だけなら false）。</summary>
        public bool IsOccupied(int section)
        {
            var owner = _owner[section];
            if (owner < 0) { return false; }
            var train = _trains[owner];
            var headIndex = HeadIndex(train);
            for (var i = 0; i <= headIndex; i++)
            {
                if (train.Path[i] == section) { return true; }
            }

            return false;
        }

        /// <summary>信号の現示：進路が設定されていて、その最初のセクションに列車がまだ入っていなければ進行。</summary>
        public Aspect AspectOf(int signal) => ActiveFrom(signal) >= 0 ? Aspect.Proceed : Aspect.Stop;

        /// <summary>信号から設定済みで、列車がまだ入っていない進路。なければ -1。</summary>
        public int RouteSetAt(int signal)
        {
            var index = ActiveFrom(signal);
            return index < 0 ? -1 : _active[index].Route;
        }

        public TrainView TrainAt(int index)
        {
            var train = _trains[index];
            var body = new List<BodyPart>();
            var headSection = -1;
            if (train.Phase == TrainPhase.Running)
            {
                var headIndex = HeadIndex(train);
                headSection = train.Path[headIndex];
                var tail = train.Head - train.Length;
                long start = 0;
                for (var i = 0; i <= headIndex; i++)
                {
                    var section = Layout.SectionAt(train.Path[i]);
                    var from = Math.Max(start, tail) - start;
                    var to = Math.Min(start + section.Length, train.Head) - start;
                    if (to > from)
                    {
                        body.Add(train.Heading == Heading.East
                            ? new BodyPart(section.Id, (int)from, (int)to)
                            : new BodyPart(section.Id, (int)(section.Length - to), (int)(section.Length - from)));
                    }

                    start += section.Length;
                }
            }

            var nextStation = train.NextStop < train.Schedule.Stops.Length ? train.Schedule.Stops[train.NextStop].Station : -1;
            return new TrainView(train, body.AsReadOnly(), headSection, nextStation);
        }

        /// <summary>
        /// 遅れの合計（秒）：発った停車ごとの（発った Tick − 発の予定）と、退場した列車の（退場 Tick − 退場の予定）の正の部分の和。
        /// まだ起きていない発車・退場は数えない。
        /// </summary>
        public long TotalDelay()
        {
            long total = 0;
            foreach (var train in _trains)
            {
                var stops = train.Schedule.Stops;
                for (var i = 0; i < stops.Length; i++)
                {
                    if (train.DepartTicks[i] >= 0) { total += Math.Max(0, train.DepartTicks[i] - stops[i].Depart); }
                }

                if (train.ExitTick >= 0) { total += Math.Max(0, train.ExitTick - train.Schedule.ExitTime); }
            }

            return total;
        }

        /// <summary>
        /// まだ数えていない遅れの下限（秒）：退場していない列車ごとに、次に数える予定（次の停車の発、停車が残っていなければ退場）を今の時刻が過ぎた分。
        /// その発車・退場はまだ起きていないので、終わったときの遅れの合計は少なくとも <see cref="TotalDelay"/> ＋ これ（運行中の画面の見込みに使う。採点は変えない）。
        /// </summary>
        public long PendingDelay()
        {
            long total = 0;
            foreach (var train in _trains)
            {
                if (train.Phase == TrainPhase.Exited) { continue; }
                var stops = train.Schedule.Stops;
                var due = train.NextStop < stops.Length ? stops[train.NextStop].Depart : train.Schedule.ExitTime;
                total += Math.Max(0, Tick - due);
            }

            return total;
        }

        /// <summary>
        /// 列車の今の遅れ（秒）：次の予定（停車中なら発、走行中・入線前なら次の着、残りが退場なら退場）を今の時刻が過ぎた分。退場した列車は 0。
        /// </summary>
        public int CurrentLateness(int index)
        {
            var train = _trains[index];
            if (train.Phase == TrainPhase.Exited) { return 0; }
            var stops = train.Schedule.Stops;
            int due;
            if (train.NextStop >= stops.Length) { due = train.Schedule.ExitTime; }
            else if (train.AtStop) { due = stops[train.NextStop].Depart; }
            else { due = stops[train.NextStop].Arrive; }
            return Math.Max(0, Tick - due);
        }

        /// <summary>1 Tick 進める。終わった試合では出来事を消すだけ。</summary>
        public void Step()
        {
            _events.Clear();
            if (Status != RunStatus.Running) { return; }
            Tick++;
            Version++;

            foreach (var train in _trains) { TryEnter(train); }
            foreach (var train in _trains) { Advance(train); }
            ReevaluateBookings();
            DetectDeadlock();
            if (Status != RunStatus.Running) { return; }

            var allExited = true;
            foreach (var train in _trains) { allExited &= train.Phase == TrainPhase.Exited; }
            if (allExited)
            {
                Status = RunStatus.Won;
                _events.Add(new RailEvent(RailEventKind.Won, -1, Tick));
            }
            else if (Tick > Deadline)
            {
                Status = RunStatus.Timeout;
                _events.Add(new RailEvent(RailEventKind.Timeout, -1, Tick));
            }
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（指紋も含む）。</summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(Fingerprint);
            hash.Mix(Tick);
            hash.Mix((int)Status);
            foreach (var owner in _owner) { hash.Mix(owner); }
            foreach (var booked in _booked) { hash.Mix(booked); }
            foreach (var group in _enteredGroup) { hash.Mix(group); }
            hash.Mix(_active.Count);
            foreach (var active in _active)
            {
                hash.Mix(active.Route);
                hash.Mix(active.Train);
                hash.Mix(active.Group);
            }

            foreach (var train in _trains)
            {
                hash.Mix((int)train.Phase);
                hash.Mix((int)train.Heading);
                hash.Mix(train.Head);
                hash.Mix(train.Path.Count);
                foreach (var section in train.Path) { hash.Mix(section); }
                hash.Mix(train.NextStop);
                hash.Mix(train.AtStop);
                hash.Mix(train.EntryTick);
                hash.Mix(train.ExitTick);
                foreach (var tick in train.ArriveTicks) { hash.Mix(tick); }
                foreach (var tick in train.DepartTicks) { hash.Mix(tick); }
            }

            foreach (var stuck in _stuck) { hash.Mix(stuck); }
            return hash.Value;
        }

        /// <summary>
        /// 進路の持ち主の不変条件の破れ（テスト用。空なら成り立つ）：持ち主の表と道筋が一致する（表の持ち主の道筋にそのセクションがあり、道筋のセクションの持ち主は自分）、
        /// 設定済みの進路は列車がまだ入っておらず、全てのセクションがその列車の道筋の終わりの方に並ぶ、1 つの信号に進路は 1 つ、
        /// 単線区間を持つ列車の向きはそろう、予約の行程はその列車の前の信号から始まる。
        /// </summary>
        internal List<string> Violations()
        {
            var found = new List<string>();
            for (var s = 0; s < _owner.Length; s++)
            {
                var owner = _owner[s];
                if (owner >= 0 && !_trains[owner].Path.Contains(s)) { found.Add($"{Layout.SectionAt(s).Name} の持ち主 {owner} の道筋にそのセクションがない"); }
            }

            foreach (var train in _trains)
            {
                var seen = new HashSet<int>();
                foreach (var section in train.Path)
                {
                    if (!seen.Add(section)) { found.Add($"列車 {train.Index} の道筋に {Layout.SectionAt(section).Name} が 2 度ある"); }
                    if (_owner[section] != train.Index) { found.Add($"列車 {train.Index} の道筋の {Layout.SectionAt(section).Name} の持ち主が {_owner[section]}"); }
                }
            }

            var signals = new HashSet<int>();
            foreach (var active in _active)
            {
                var route = Layout.RouteAt(active.Route);
                var train = _trains[active.Train];
                if (!signals.Add(route.From)) { found.Add($"信号 {Layout.SignalAt(route.From).Name} に進路が 2 つある"); }
                if (train.Phase != TrainPhase.Running) { found.Add($"進路 {route.Name} の列車 {active.Train} が線路の上にいない"); continue; }
                if (IsOccupied(route.Sections[0])) { found.Add($"進路 {route.Name} に列車 {active.Train} がもう入っている"); }
                var start = train.Path.IndexOf(route.Sections[0]);
                if (start <= HeadIndex(train) || start + route.Sections.Count > train.Path.Count)
                {
                    found.Add($"進路 {route.Name} が列車 {active.Train} の道筋の先にない");
                    continue;
                }

                for (var i = 0; i < route.Sections.Count; i++)
                {
                    if (train.Path[start + i] != route.Sections[i]) { found.Add($"進路 {route.Name} のセクションが列車 {active.Train} の道筋と食い違う"); }
                }
            }

            var groupHeading = new Dictionary<int, Heading>();
            for (var s = 0; s < _owner.Length; s++)
            {
                var group = Layout.SectionAt(s).Group;
                if (group < 0 || _owner[s] < 0) { continue; }
                var heading = _trains[_owner[s]].Heading;
                if (groupHeading.TryGetValue(group, out var other) && other != heading) { found.Add($"単線区間 {group} に向きの違う列車がいる"); }
                groupHeading[group] = heading;
            }

            for (var t = 0; t < _booked.Length; t++)
            {
                if (_booked[t] >= 0 && SignalAhead(t) != Layout.ItineraryAt(_booked[t]).From) { found.Add($"列車 {t} の予約が前の信号から始まらない"); }
            }

            return found;
        }

        private static int FindPortal(TrackLayout layout, Heading outward)
        {
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var section = layout.SectionAt(s);
                if (section.Kind != SectionKind.Portal || section.Next(outward).Count != 0) { continue; }
                var inward = outward == Heading.East ? Heading.West : Heading.East;
                if (layout.SignalAt(s, inward) < 0) { throw new ArgumentException($"境界の引き上げ線 {section.Name} に入線の信号がありません。"); }
                return s;
            }

            throw new ArgumentException($"{(outward == Heading.West ? "西" : "東")}の境界の引き上げ線がありません。");
        }

        private void TryEnter(Train train)
        {
            if (train.Phase != TrainPhase.Waiting || Tick < train.Schedule.EntryTime + train.EntryDelay) { return; }
            var portal = _portals[(int)train.Schedule.Entry];
            if (_owner[portal] >= 0) { return; }
            train.Phase = TrainPhase.Running;
            train.Path.Add(portal);
            train.Head = Layout.SectionAt(portal).Length;
            train.EntryTick = Tick;
            _owner[portal] = train.Index;
            _events.Add(new RailEvent(RailEventKind.Entered, train.Index, portal));
        }

        /// <summary>発車 → 移動 → 区分解放 → 到着（折り返し）→ 退場。</summary>
        private void Advance(Train train)
        {
            if (train.Phase != TrainPhase.Running) { return; }
            var stops = train.Schedule.Stops;
            if (train.AtStop)
            {
                var stop = stops[train.NextStop];
                var ready = Tick >= stop.Depart && Tick >= train.ArriveTicks[train.NextStop] + _config.MinDwell + train.DwellExtra[train.NextStop];
                if (!ready || HeadIndex(train) >= train.Path.Count - 1) { return; }
                train.AtStop = false;
                train.DepartTicks[train.NextStop] = Tick;
                _events.Add(new RailEvent(RailEventKind.Departed, train.Index, stop.Station));
                train.NextStop++;
            }

            var limit = PathLength(train);
            var stopPoint = StopPoint(train);
            if (stopPoint >= 0) { limit = Math.Min(limit, stopPoint); }
            train.Head = Math.Min(train.Head + _config.TrainSpeed, limit);
            DropEnteredRoutes(train);
            ReleaseBehind(train);

            if (stopPoint >= 0 && train.Head == StopPoint(train))
            {
                train.AtStop = true;
                train.ArriveTicks[train.NextStop] = Tick;
                var stop = stops[train.NextStop];
                _events.Add(new RailEvent(RailEventKind.Arrived, train.Index, stop.Station));
                if (stop.Reverse) { Reverse(train, stop.Station); }
                return;
            }

            var last = train.Path[train.Path.Count - 1];
            var boundary = Layout.SignalAt(last, train.Heading);
            if (train.NextStop == stops.Length && train.Head == PathLength(train) && boundary >= 0 && Layout.SignalAt(boundary).IsBoundary)
            {
                foreach (var section in train.Path) { _owner[section] = -1; }
                train.Path.Clear();
                train.Phase = TrainPhase.Exited;
                train.ExitTick = Tick;
                _events.Add(new RailEvent(RailEventKind.Exited, train.Index, last));
            }
        }

        /// <summary>次の停車駅の番線が道筋にあれば、その番線の出口までの距離。なければ -1。</summary>
        private long StopPoint(Train train)
        {
            if (train.AtStop || train.NextStop >= train.Schedule.Stops.Length) { return -1; }
            var station = train.Schedule.Stops[train.NextStop].Station;
            long end = 0;
            var headIndex = HeadIndex(train);
            for (var i = 0; i < train.Path.Count; i++)
            {
                var section = Layout.SectionAt(train.Path[i]);
                end += section.Length;
                if (i >= headIndex && section.Kind == SectionKind.Platform && section.Station == station) { return end; }
            }

            return -1;
        }

        /// <summary>最後尾が抜けたセクションを道筋の始めから外して解放する（最後尾がちょうど境界なら抜けた）。</summary>
        private void ReleaseBehind(Train train)
        {
            while (train.Path.Count > 1)
            {
                var first = Layout.SectionAt(train.Path[0]);
                if (train.Head - train.Length < first.Length) { return; }
                train.Path.RemoveAt(0);
                train.Head -= first.Length;
                _owner[first.Id] = -1;
                _events.Add(new RailEvent(RailEventKind.Released, train.Index, first.Id));
            }
        }

        /// <summary>折り返し：先に予約した進路を外し、体の占めるセクションを逆順の道筋にして向きを変える。</summary>
        private void Reverse(Train train, int station)
        {
            var headIndex = HeadIndex(train);
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].Train != train.Index) { continue; }
                _events.Add(new RailEvent(RailEventKind.RouteCancelled, train.Index, _active[i].Route));
                _active.RemoveAt(i);
            }

            for (var i = train.Path.Count - 1; i > headIndex; i--)
            {
                _owner[train.Path[i]] = -1;
                train.Path.RemoveAt(i);
            }

            var total = PathLength(train);
            train.Path.Reverse();
            train.Head = total - (train.Head - train.Length);
            train.Heading = train.Heading == Heading.East ? Heading.West : Heading.East;
            _events.Add(new RailEvent(RailEventKind.Reversed, train.Index, station));
        }

        private long PathLength(Train train)
        {
            long total = 0;
            foreach (var section in train.Path) { total += Layout.SectionAt(section).Length; }
            return total;
        }

        /// <summary>先頭のいるセクションの道筋の番号（先頭がちょうど境界なら手前のセクション）。</summary>
        private int HeadIndex(Train train)
        {
            long end = 0;
            for (var i = 0; i < train.Path.Count; i++)
            {
                end += Layout.SectionAt(train.Path[i]).Length;
                if (train.Head <= end) { return i; }
            }

            return train.Path.Count - 1;
        }

        private void DetectDeadlock()
        {
            var headings = new Heading[_trains.Length];
            var waitingAt = new int[_trains.Length];
            for (var t = 0; t < _trains.Length; t++)
            {
                var train = _trains[t];
                headings[t] = train.Heading;
                waitingAt[t] = -1;
                // 進路が増えなければ動けない列車だけが待つ：道筋の終わりまで走り切ったか、停車していて先のセクションがなく発てない（折り返した直後など）。
                // 最後のセクションに入っただけで走っている列車は、進んで後ろのセクションを空けられるので待たない。
                if (train.Phase != TrainPhase.Running) { continue; }
                var stuckAtStop = train.AtStop && HeadIndex(train) >= train.Path.Count - 1;
                if (train.Head < PathLength(train) && !stuckAtStop) { continue; }
                var signal = Layout.SignalAt(train.Path[train.Path.Count - 1], train.Heading);
                if (signal >= 0 && !Layout.SignalAt(signal).IsBoundary) { waitingAt[t] = signal; }
            }

            var stuck = DeadlockDetector.Find(Layout, _owner, headings, waitingAt);
            if (stuck.Count == 0) { return; }
            _stuck = new int[stuck.Count];
            for (var i = 0; i < _stuck.Length; i++) { _stuck[i] = stuck[i]; }
            Status = RunStatus.Deadlock;
            _events.Add(new RailEvent(RailEventKind.Deadlock, -1, _stuck.Length));
        }

        /// <summary>設定済みで列車がまだ入っていない進路。<see cref="Group"/> は一度に開いた組（行程・急ぎで先に開いた所・1 本の進路）の番号。</summary>
        private readonly struct ActiveRoute
        {
            public ActiveRoute(int route, int train, int group)
            {
                Route = route;
                Train = train;
                Group = group;
            }

            public int Route { get; }

            public int Train { get; }

            public int Group { get; }
        }
    }
}
