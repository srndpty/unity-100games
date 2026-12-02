using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    public enum Reject
    {
        None,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>存在しない駅。</summary>
        BadStation,

        /// <summary>同じ駅どうし。</summary>
        SameStation,

        /// <summary>空いている路線（色）がない。</summary>
        NoFreeLine,

        /// <summary>存在しない路線。</summary>
        BadLine,

        /// <summary>廃止予定の路線は編集できない。</summary>
        Retiring,

        /// <summary>路線の端の駅ではない。</summary>
        NotEnd,

        /// <summary>その駅はもう路線にある（環状線・途中への挿入はしない）。</summary>
        AlreadyOnLine,

        /// <summary>列車がその区間を走っている・外す駅に停まっている。</summary>
        TrainOnSegment,

        /// <summary>未知の命令。</summary>
        BadCommand,
    }

    public enum MetroOutcome
    {
        Playing,

        /// <summary>駅の混雑の計時が上限に達した。</summary>
        Overcrowded,
    }

    public enum CommandKind
    {
        /// <summary>空いている色（Line が 0 以上ならその色、−1 なら最小の空いている色）で駅 From → To の路線を新設する。</summary>
        Open,

        /// <summary>路線 Line の端の駅 From から、路線にない駅 To へ 1 区間延ばす。</summary>
        Extend,

        /// <summary>路線 Line の端の駅 From を外す（2 駅の路線なら削除と同じ）。</summary>
        Trim,

        /// <summary>路線 Line を廃止予定にする（列車は次の駅で全員を降ろして消える）。</summary>
        Remove,
    }

    /// <summary>路線の編集の命令。</summary>
    public readonly struct MetroCommand : IEquatable<MetroCommand>
    {
        private MetroCommand(CommandKind kind, int line, int from, int to)
        {
            Kind = kind;
            Line = line;
            From = from;
            To = to;
        }

        public CommandKind Kind { get; }

        /// <summary>路線の番号（色、0〜2）。新設で −1 なら最小の空いている色。</summary>
        public int Line { get; }

        public int From { get; }

        public int To { get; }

        public static MetroCommand Open(int from, int to, int line = -1) => new(CommandKind.Open, line, from, to);

        public static MetroCommand Extend(int line, int end, int to) => new(CommandKind.Extend, line, end, to);

        public static MetroCommand Trim(int line, int end) => new(CommandKind.Trim, line, end, -1);

        public static MetroCommand Remove(int line) => new(CommandKind.Remove, line, -1, -1);

        public bool Equals(MetroCommand other) => Kind == other.Kind && Line == other.Line && From == other.From && To == other.To;

        public override bool Equals(object? obj) => obj is MetroCommand other && Equals(other);

        public override int GetHashCode() => ((((int)Kind * 31) + Line) * 31 + From) * 31 + To;

        public override string ToString() => Kind switch
        {
            CommandKind.Open => Line < 0 ? $"新設 {From} → {To}" : $"新設 路線 {Line} の {From} → {To}",
            CommandKind.Extend => $"延長 路線 {Line} の {From} → {To}",
            CommandKind.Trim => $"端を外す 路線 {Line} の {From}",
            CommandKind.Remove => $"削除 路線 {Line}",
            _ => Kind.ToString(),
        };

        public static bool operator ==(MetroCommand left, MetroCommand right) => left.Equals(right);

        public static bool operator !=(MetroCommand left, MetroCommand right) => !left.Equals(right);
    }

    /// <summary>命令の受付の結果。拒否した命令は状態・ハッシュを変えない。</summary>
    public readonly struct Outcome : IEquatable<Outcome>
    {
        private Outcome(bool accepted, Reject reason)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public static Outcome Ok { get; } = new(true, Reject.None);

        public bool Accepted { get; }

        public Reject Reason { get; }

        public static Outcome Fail(Reject reason) => new(false, reason);

        public bool Equals(Outcome other) => Accepted == other.Accepted && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode() => ((int)Reason * 2) + (Accepted ? 1 : 0);

        public override string ToString() => Accepted ? "受理" : $"拒否（{Reason}）";

        public static bool operator ==(Outcome left, Outcome right) => left.Equals(right);

        public static bool operator !=(Outcome left, Outcome right) => !left.Equals(right);
    }

    /// <summary>乗客（番号と目的の形）。駅の待ちの列か、列車のどちらか 1 つにだけいる。</summary>
    public readonly struct Rider : IEquatable<Rider>
    {
        public Rider(int id, StationShape target)
        {
            Id = id;
            Target = target;
        }

        public int Id { get; }

        public StationShape Target { get; }

        public bool Equals(Rider other) => Id == other.Id && Target == other.Target;

        public override bool Equals(object? obj) => obj is Rider other && Equals(other);

        public override int GetHashCode() => (Id * 4) + (int)Target;

        public override string ToString() => $"#{Id}→{Target}";

        public static bool operator ==(Rider left, Rider right) => left.Equals(right);

        public static bool operator !=(Rider left, Rider right) => !left.Equals(right);
    }

    /// <summary>出来事の累計（Unity 層は前回の描画との差で音を鳴らす、039）。</summary>
    public sealed class MetroCounters
    {
        public int Spawned { get; internal set; }
        public int Delivered { get; internal set; }
        public int Boarded { get; internal set; }

        /// <summary>乗り換え・到達不能で降りた（届いたを除く）。</summary>
        public int Transferred { get; internal set; }
        public int Arrivals { get; internal set; }
        public int Edits { get; internal set; }

        public MetroCounters Clone() => (MetroCounters)MemberwiseClone();
    }

    /// <summary>
    /// 列車（1 路線 1 本）。路線の駅の列の番号 <see cref="StopIndex"/> にいて、走っているなら <see cref="StopIndex"/> → <c>StopIndex + Direction</c> の区間を
    /// <see cref="Progress"/> 単位進んでいる。停車中は <see cref="Timer"/> が 0 になるたびに 1 人降ろす → 1 人乗せる → 発車 のどれか 1 つを行う。
    /// </summary>
    public sealed class Train
    {
        private readonly List<Rider> _riders = new();

        internal Train(int capacity)
        {
            Riders = _riders.AsReadOnly();
            _riders.Capacity = capacity;
        }

        public int StopIndex { get; internal set; }

        /// <summary>+1（列の後ろへ）か −1。</summary>
        public int Direction { get; internal set; } = 1;

        public bool Moving { get; internal set; }

        public int Progress { get; internal set; }

        public int Timer { get; internal set; }

        public IReadOnlyList<Rider> Riders { get; }

        internal List<Rider> RiderList => _riders;

        internal Train Clone()
        {
            var t = new Train(_riders.Capacity)
            {
                StopIndex = StopIndex,
                Direction = Direction,
                Moving = Moving,
                Progress = Progress,
                Timer = Timer,
            };
            t._riders.AddRange(_riders);
            return t;
        }
    }

    /// <summary>路線：重複のない駅の列（2 駅以上）と列車。廃止予定（<see cref="Retiring"/>）の路線は経路の計算に入らない。</summary>
    public sealed class MetroLine
    {
        private readonly List<int> _stops = new();

        internal MetroLine(int slot, Train train)
        {
            Slot = slot;
            Train = train;
            Stops = _stops.AsReadOnly();
        }

        /// <summary>路線の番号（色、0〜2）。</summary>
        public int Slot { get; }

        public IReadOnlyList<int> Stops { get; }

        public bool Retiring { get; internal set; }

        public bool IsActive => !Retiring;

        public Train Train { get; }

        public int First => _stops[0];

        public int Last => _stops[_stops.Count - 1];

        public bool IsEnd(int station) => station == First || station == Last;

        public bool Contains(int station) => _stops.Contains(station);

        internal List<int> StopList => _stops;

        internal MetroLine Clone()
        {
            var l = new MetroLine(Slot, Train.Clone()) { Retiring = Retiring };
            l._stops.AddRange(_stops);
            return l;
        }
    }

    /// <summary>
    /// 1 試合。Tick ごとに 乗客の発生 → 列車（路線の番号順）→ 廃止の済んだ路線を消す → 駅の混雑の計時 → 勝敗 の順に進む。
    /// 路線の編集（<see cref="Apply"/>）は Tick に依らずいつでも受け付け（一時停止中も）、受け付けたら経路表を作り直す（乗客は次の判断から新しい表を使う）。
    /// 乱数は乗客ごとにシード・発生の番号・用途から派生した系列だけを使う（1 試合 = 1 シード、015）。敗北まで続き、結果は運んだ人数と日数。
    /// </summary>
    public sealed class MetroRun
    {
        public const int PurposeSpawn = 1;

        private readonly MetroLine?[] _lines = new MetroLine?[MetroConfig.MaxLines];
        private readonly List<Rider>[] _queues;
        private readonly IReadOnlyList<Rider>[] _queueViews;
        private readonly int[] _crowd;
        private readonly List<MetroLine> _activeScratch = new();

        public MetroRun(MetroRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            var n = rules.StationCount;
            _queues = new List<Rider>[n];
            _queueViews = new IReadOnlyList<Rider>[n];
            for (var i = 0; i < n; i++)
            {
                _queues[i] = new List<Rider>();
                _queueViews[i] = _queues[i].AsReadOnly();
            }

            _crowd = new int[n];
            Routes = new RouteTable(rules);
            NextSpawn = rules.FirstSpawn;
            LostStation = -1;
            Lines = Array.AsReadOnly(_lines);
        }

        private MetroRun(MetroRun other)
            : this(other.Rules, other.Seed)
        {
            for (var i = 0; i < _lines.Length; i++) { _lines[i] = other._lines[i]?.Clone(); }
            for (var i = 0; i < _queues.Length; i++) { _queues[i].AddRange(other._queues[i]); }
            Array.Copy(other._crowd, _crowd, _crowd.Length);
            other.Routes.CopyTo(Routes);
            Ticks = other.Ticks;
            NextSpawn = other.NextSpawn;
            SpawnCount = other.SpawnCount;
            Result = other.Result;
            LostStation = other.LostStation;
            EditVersion = other.EditVersion;
            Counters = other.Counters.Clone();
        }

        public MetroRules Rules { get; }

        public int Seed { get; }

        /// <summary>はじめからの Tick 数。</summary>
        public long Ticks { get; private set; }

        /// <summary>0 から数えた今日（表示は +1）。</summary>
        public int Day => (int)(Ticks / Rules.TicksPerDay);

        /// <summary>次の乗客が出る Tick。</summary>
        public long NextSpawn { get; private set; }

        /// <summary>これまでに出した乗客の数（次の乗客の番号の元）。</summary>
        public int SpawnCount { get; private set; }

        public MetroOutcome Result { get; private set; }

        public bool Finished => Result != MetroOutcome.Playing;

        /// <summary>混雑で終わった駅（終わっていなければ −1）。</summary>
        public int LostStation { get; private set; }

        /// <summary>路線が変わるたびに進む版（新設・延長・端を外す・削除・廃止の完了）。Flow がドラッグの照合に使う。</summary>
        public int EditVersion { get; private set; }

        public MetroCounters Counters { get; } = new();

        public int Delivered => Counters.Delivered;

        /// <summary>路線の番号（色）ごとの路線。空いている色は null。</summary>
        public IReadOnlyList<MetroLine?> Lines { get; }

        public RouteTable Routes { get; }

        /// <summary>星（0〜3）：混雑で終わる前に運んだ人数で決める。1 人でも運べば星 1。</summary>
        public int Stars => Delivered >= Rules.ThreeStarDelivered ? 3 : Delivered >= Rules.TwoStarDelivered ? 2 : Delivered > 0 ? 1 : 0;

        public MetroRun Clone() => new(this);

        public IReadOnlyList<Rider> Waiting(int station) => _queueViews[station];

        /// <summary>駅の混雑の計時（0〜<see cref="MetroRules.CrowdLimit"/>）。</summary>
        public int Crowd(int station) => _crowd[station];

        /// <summary>空いている最小の色（なければ −1）。</summary>
        public int FreeSlot()
        {
            for (var i = 0; i < _lines.Length; i++)
            {
                if (_lines[i] == null) { return i; }
            }

            return -1;
        }

        /// <summary>列車の位置（単位、区間の上を整数で補間）。</summary>
        public Vec2i TrainPosition(int slot)
        {
            var line = _lines[slot] ?? throw new ArgumentException("路線がありません", nameof(slot));
            var t = line.Train;
            var a = Rules.Position(line.Stops[t.StopIndex]);
            if (!t.Moving) { return a; }
            var b = Rules.Position(line.Stops[t.StopIndex + t.Direction]);
            var len = Rules.Distance(line.Stops[t.StopIndex], line.Stops[t.StopIndex + t.Direction]);
            if (len <= 0) { return a; }
            return new Vec2i(a.X + (int)((long)(b.X - a.X) * t.Progress / len), a.Y + (int)((long)(b.Y - a.Y) * t.Progress / len));
        }

        /// <summary>停車中の列車が次に向かう駅（終点では折り返した先）。走っているなら走っている先。</summary>
        public static int NextStop(MetroLine line)
        {
            var t = line.Train;
            return line.Stops[t.StopIndex + HeadingOf(line)];
        }

        // ---- 命令 ----

        /// <summary>受け付けるかだけを返す（状態を変えない）。</summary>
        public Outcome Check(MetroCommand command)
        {
            if (Finished) { return Outcome.Fail(Reject.Finished); }
            var n = Rules.StationCount;
            switch (command.Kind)
            {
                case CommandKind.Open:
                    if (!Station(command.From, n) || !Station(command.To, n)) { return Outcome.Fail(Reject.BadStation); }
                    if (command.From == command.To) { return Outcome.Fail(Reject.SameStation); }
                    if (command.Line >= _lines.Length || command.Line < -1) { return Outcome.Fail(Reject.BadLine); }
                    if (command.Line >= 0) { return _lines[command.Line] == null ? Outcome.Ok : Outcome.Fail(Reject.NoFreeLine); }
                    return FreeSlot() < 0 ? Outcome.Fail(Reject.NoFreeLine) : Outcome.Ok;
                case CommandKind.Extend:
                    {
                        var line = Editable(command.Line, out var reason);
                        if (line == null) { return Outcome.Fail(reason); }
                        if (!Station(command.From, n) || !Station(command.To, n)) { return Outcome.Fail(Reject.BadStation); }
                        if (!line.IsEnd(command.From)) { return Outcome.Fail(Reject.NotEnd); }
                        return line.Contains(command.To) ? Outcome.Fail(Reject.AlreadyOnLine) : Outcome.Ok;
                    }

                case CommandKind.Trim:
                    {
                        var line = Editable(command.Line, out var reason);
                        if (line == null) { return Outcome.Fail(reason); }
                        if (!Station(command.From, n)) { return Outcome.Fail(Reject.BadStation); }
                        if (!line.IsEnd(command.From)) { return Outcome.Fail(Reject.NotEnd); }
                        if (line.Stops.Count == 2) { return Outcome.Ok; }
                        return TrainTouches(line, line.StopList.IndexOf(command.From)) ? Outcome.Fail(Reject.TrainOnSegment) : Outcome.Ok;
                    }

                case CommandKind.Remove:
                    {
                        var line = Editable(command.Line, out var reason);
                        return line == null ? Outcome.Fail(reason) : Outcome.Ok;
                    }

                default:
                    return Outcome.Fail(Reject.BadCommand);
            }
        }

        /// <summary>命令を受け付けて路線を変え、経路表を作り直す。拒否なら何も変えない。</summary>
        public Outcome Apply(MetroCommand command)
        {
            var o = Check(command);
            if (!o.Accepted) { return o; }
            switch (command.Kind)
            {
                case CommandKind.Open:
                    {
                        var slot = command.Line >= 0 ? command.Line : FreeSlot();
                        var line = new MetroLine(slot, new Train(Rules.TrainCapacity));
                        line.StopList.Add(command.From);
                        line.StopList.Add(command.To);
                        line.Train.Timer = Rules.ArrivalDwell;
                        _lines[slot] = line;
                        break;
                    }

                case CommandKind.Extend:
                    {
                        var line = _lines[command.Line]!;
                        if (command.From == line.Last)
                        {
                            line.StopList.Add(command.To);
                        }
                        else
                        {
                            line.StopList.Insert(0, command.To);
                            line.Train.StopIndex++;
                        }

                        break;
                    }

                case CommandKind.Trim:
                    {
                        var line = _lines[command.Line]!;
                        if (line.Stops.Count == 2)
                        {
                            line.Retiring = true;
                            break;
                        }

                        if (command.From == line.Last)
                        {
                            line.StopList.RemoveAt(line.StopList.Count - 1);
                        }
                        else
                        {
                            line.StopList.RemoveAt(0);
                            line.Train.StopIndex--;
                        }

                        break;
                    }

                case CommandKind.Remove:
                    _lines[command.Line]!.Retiring = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の命令 {command.Kind}");
            }

            EditVersion++;
            Counters.Edits++;
            RecomputeRoutes();
            return o;
        }

        // ---- 時間 ----

        /// <summary>1 Tick 進める。終わった試合は進めない（false）。</summary>
        public bool Tick()
        {
            if (Finished) { return false; }
            Ticks++;
            while (Ticks >= NextSpawn) { Spawn(); }

            for (var i = 0; i < _lines.Length; i++)
            {
                var line = _lines[i];
                if (line != null) { StepTrain(line); }
            }

            for (var i = 0; i < _lines.Length; i++)
            {
                var line = _lines[i];
                if (line == null || !line.Retiring || line.Train.Moving || line.Train.Riders.Count > 0 || line.Train.Timer > 0) { continue; }
                _lines[i] = null;
                EditVersion++;
            }

            for (var s = 0; s < _crowd.Length; s++)
            {
                if (_queues[s].Count > Rules.CrowdThreshold)
                {
                    _crowd[s]++;
                    if (_crowd[s] >= Rules.CrowdLimit && LostStation < 0) { LostStation = s; }
                }
                else if (_crowd[s] > 0)
                {
                    _crowd[s]--;
                }
            }

            if (LostStation >= 0) { Result = MetroOutcome.Overcrowded; }
            return true;
        }

        // ---- 内部 ----

        /// <summary>テスト：駅に乗客を直接並べる（発生の乱数を使わずに場面を作る）。</summary>
        internal void PlaceRider(int station, StationShape target)
        {
            _queues[station].Add(new Rider(++SpawnCount, target));
            Counters.Spawned++;
        }

        /// <summary>テスト：次の発生を遠ざける（乗客を直接置く場面で、発生に邪魔させない）。</summary>
        internal void HoldSpawns(long until) => NextSpawn = until;

        /// <summary>
        /// 不変条件の破れを返す（空なら正しい）。テストが毎 Tick 確かめる：路線の列・列車の区間が有効、定員、乗客は 1 か所にだけいる、
        /// 待つ乗客は目的の形の駅にいない、数の保存（出した ＝ 待つ ＋ 乗る ＋ 届いた）。
        /// </summary>
        internal IReadOnlyList<string> Violations()
        {
            var e = new List<string>();
            var ids = new HashSet<int>();
            var count = 0;
            for (var s = 0; s < _queues.Length; s++)
            {
                foreach (var r in _queues[s])
                {
                    count++;
                    if (!ids.Add(r.Id)) { e.Add($"乗客 {r.Id} が 2 か所にいる"); }
                    if (Rules.ShapeOf(s) == r.Target) { e.Add($"乗客 {r.Id} が目的の形の駅 {s} で待っている"); }
                }
            }

            foreach (var line in _lines)
            {
                if (line == null) { continue; }
                var stops = line.Stops;
                if (stops.Count < 2) { e.Add($"路線 {line.Slot} の駅が 2 未満"); }
                var seen = new HashSet<int>();
                foreach (var s in stops)
                {
                    if (!seen.Add(s)) { e.Add($"路線 {line.Slot} に駅 {s} が 2 回"); }
                }

                var t = line.Train;
                if (t.StopIndex < 0 || t.StopIndex >= stops.Count) { e.Add($"路線 {line.Slot} の列車の位置 {t.StopIndex} が範囲外"); }
                if (t.Moving && (t.StopIndex + t.Direction < 0 || t.StopIndex + t.Direction >= stops.Count)) { e.Add($"路線 {line.Slot} の列車が無い区間を走っている"); }
                if (t.Riders.Count > Rules.TrainCapacity) { e.Add($"路線 {line.Slot} の列車が定員超え"); }
                foreach (var r in t.Riders)
                {
                    count++;
                    if (!ids.Add(r.Id)) { e.Add($"乗客 {r.Id} が 2 か所にいる"); }
                }
            }

            if (count + Counters.Delivered != Counters.Spawned) { e.Add($"数が合わない：待つ・乗る {count} ＋ 届いた {Counters.Delivered} ≠ 出した {Counters.Spawned}"); }
            return e;
        }

        private static bool Station(int s, int n) => s >= 0 && s < n;

        private MetroLine? Editable(int slot, out Reject reason)
        {
            reason = Reject.None;
            if (slot < 0 || slot >= _lines.Length || _lines[slot] == null)
            {
                reason = Reject.BadLine;
                return null;
            }

            var line = _lines[slot]!;
            if (line.Retiring)
            {
                reason = Reject.Retiring;
                return null;
            }

            return line;
        }

        /// <summary>列車が列の番号 <paramref name="index"/> の駅に停まっているか、その駅へつながる区間を走っているか。</summary>
        private static bool TrainTouches(MetroLine line, int index)
        {
            var t = line.Train;
            return t.StopIndex == index || (t.Moving && t.StopIndex + t.Direction == index);
        }

        /// <summary>列車がこれから進む向き（停車中は終点で折り返す）。</summary>
        private static int HeadingOf(MetroLine line)
        {
            var t = line.Train;
            if (t.Moving) { return t.Direction; }
            var next = t.StopIndex + t.Direction;
            return next >= 0 && next < line.Stops.Count ? t.Direction : -t.Direction;
        }

        private void RecomputeRoutes()
        {
            _activeScratch.Clear();
            foreach (var line in _lines)
            {
                if (line != null) { _activeScratch.Add(line); }
            }

            Routes.Compute(_activeScratch);
        }

        private void Spawn()
        {
            var rng = RandomSeries.Derive(Seed, SpawnCount, PurposeSpawn);
            var station = rng.Next(Rules.StationCount);
            var own = Rules.ShapeOf(station);
            var target = (StationShape)(((int)own + 1 + rng.Next(MetroConfig.Shapes - 1)) % MetroConfig.Shapes);
            _queues[station].Add(new Rider(++SpawnCount, target));
            Counters.Spawned++;
            var interval = Rules.IntervalOn(Day);
            NextSpawn += rng.Range(Math.Max(1, interval / 2), interval + (interval / 2));
        }

        private void StepTrain(MetroLine line)
        {
            var t = line.Train;
            if (t.Moving)
            {
                var from = line.Stops[t.StopIndex];
                var to = line.Stops[t.StopIndex + t.Direction];
                t.Progress += Rules.TrainSpeed;
                if (t.Progress < Rules.Distance(from, to)) { return; }
                t.StopIndex += t.Direction;
                t.Moving = false;
                t.Progress = 0;
                t.Timer = Rules.ArrivalDwell;
                Counters.Arrivals++;
                return;
            }

            if (t.Timer > 0) { t.Timer--; }
            if (t.Timer > 0) { return; }

            var station = line.Stops[t.StopIndex];
            var shape = Rules.ShapeOf(station);
            var heading = HeadingOf(line);
            var next = line.Stops[t.StopIndex + heading];

            // 1 人降ろす：目的の形の駅なら届いた、廃止予定か次の駅で近づかないなら乗り換え待ち
            var riders = t.RiderList;
            for (var i = 0; i < riders.Count; i++)
            {
                var r = riders[i];
                var arrived = r.Target == shape;
                if (!arrived && !line.Retiring && Routes.Improves(r.Target, station, next)) { continue; }
                riders.RemoveAt(i);
                if (arrived)
                {
                    Counters.Delivered++;
                }
                else
                {
                    _queues[station].Add(r);
                    Counters.Transferred++;
                }

                t.Timer = Rules.BoardTicks;
                return;
            }

            // 廃止予定の路線は乗せない（降ろし終えたら Tick の終わりに消える）
            if (line.Retiring) { return; }

            // 1 人乗せる：並んだ順に、次の駅で目的の形に近づく人
            if (riders.Count < Rules.TrainCapacity)
            {
                var queue = _queues[station];
                for (var i = 0; i < queue.Count; i++)
                {
                    var r = queue[i];
                    if (!Routes.Improves(r.Target, station, next)) { continue; }
                    queue.RemoveAt(i);
                    riders.Add(r);
                    Counters.Boarded++;
                    t.Timer = Rules.BoardTicks;
                    return;
                }
            }

            // 発車
            t.Direction = heading;
            t.Moving = true;
            t.Progress = 0;
        }

        // ---- 再現性 ----

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（022）。規則の指紋も混ぜる（040）。経路表は路線から一意に決まる派生の状態なので混ぜない。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Ticks);
            h.Mix(NextSpawn);
            h.Mix(SpawnCount);
            h.Mix((int)Result);
            h.Mix(LostStation);
            h.Mix(Counters.Delivered);
            for (var s = 0; s < _queues.Length; s++)
            {
                h.Mix(_crowd[s]);
                h.Mix(_queues[s].Count);
                foreach (var r in _queues[s])
                {
                    h.Mix(r.Id);
                    h.Mix((int)r.Target);
                }
            }

            foreach (var line in _lines)
            {
                if (line == null)
                {
                    h.Mix(-1);
                    continue;
                }

                h.Mix(line.Retiring);
                h.Mix(line.Stops.Count);
                foreach (var s in line.Stops) { h.Mix(s); }
                var t = line.Train;
                h.Mix(t.StopIndex);
                h.Mix(t.Direction);
                h.Mix(t.Moving);
                h.Mix(t.Progress);
                h.Mix(t.Timer);
                h.Mix(t.Riders.Count);
                foreach (var r in t.Riders)
                {
                    h.Mix(r.Id);
                    h.Mix((int)r.Target);
                }
            }

            return h.Value;
        }
    }
}
