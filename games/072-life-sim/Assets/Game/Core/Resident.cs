using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>行動の種類。家具の行動 5 種と、出勤・眠り込む・待つ。</summary>
    public enum ActionKind
    {
        Idle = 0,
        Cook = 1,
        Sleep = 2,
        Shower = 3,
        Watch = 4,
        Read = 5,
        Work = 6,

        /// <summary>睡眠 0 でその場に眠り込む。</summary>
        Nap = 7,
    }

    /// <summary>行動を選んだ理由・終えた理由。</summary>
    public enum ReasonKind
    {
        None = 0,

        // 選んだ理由
        /// <summary>欲求の効用が一番大きかった。</summary>
        Need,

        /// <summary>まだ達成していない目標の加点で選んだ。</summary>
        Goal,

        /// <summary>飢餓で料理しに行く。</summary>
        Starving,

        /// <summary>睡眠 0 でその場に眠り込む。</summary>
        Exhausted,

        /// <summary>プレイヤーが積んだ行動。</summary>
        Queued,

        /// <summary>出勤の時刻。</summary>
        WorkTime,

        /// <summary>使える家具がない・欲求が満ちていて、うろうろする。</summary>
        Idle,

        // 終えた理由
        /// <summary>最後までやった。</summary>
        Completed,

        /// <summary>プレイヤーがキューから取り消した。</summary>
        CancelledByPlayer,

        /// <summary>飢餓で中断した。</summary>
        StarvingInterrupt,

        /// <summary>睡眠 0 で中断した。</summary>
        ExhaustedInterrupt,

        /// <summary>出勤の時刻で中断した。</summary>
        WorkInterrupt,

        /// <summary>プレイヤーが積んだ行動に替えた。</summary>
        Superseded,

        /// <summary>出勤の時刻までに玄関へ着けなかった。</summary>
        TooLate,

        /// <summary>1 日が終わった。</summary>
        DayEnded,
    }

    /// <summary>候補の状態。</summary>
    public enum CandidateStatus
    {
        /// <summary>始められる。</summary>
        Available = 0,

        /// <summary>席が全て他の住人に予約されている（自分の予約は使える席に数える。届かない席は間取りの検証で起きない）。</summary>
        ReservedByOther = 1,
    }

    /// <summary>
    /// 候補の優先の段。選ぶときは段の高い順に比べ、同じ段の中で効用を比べる。段を効用の大きさで表さないので、
    /// 距離の費用がどれだけ大きくても段の順は崩れない。ふだんより上の段は効用が 0 以下でも選ぶ。
    /// </summary>
    public enum PriorityClass
    {
        /// <summary>欲求と目標で選ぶふだんの行動。</summary>
        Normal = 0,

        /// <summary>行動キューの先頭（プレイヤーの指示）。</summary>
        Queued = 1,

        /// <summary>出勤の呼び出しの間の出勤。</summary>
        Work = 2,

        /// <summary>飢餓の料理。</summary>
        Emergency = 3,
    }

    public static class Actions
    {
        public static ActionKind Of(FurnitureKind kind) => kind switch
        {
            FurnitureKind.Stove => ActionKind.Cook,
            FurnitureKind.Bed => ActionKind.Sleep,
            FurnitureKind.Shower => ActionKind.Shower,
            FurnitureKind.Tv => ActionKind.Watch,
            _ => ActionKind.Read,
        };

        public static bool UsesFurniture(ActionKind a) => a >= ActionKind.Cook && a <= ActionKind.Read;

        public static FurnitureKind FurnitureOf(ActionKind a) => a switch
        {
            ActionKind.Cook => FurnitureKind.Stove,
            ActionKind.Sleep => FurnitureKind.Bed,
            ActionKind.Shower => FurnitureKind.Shower,
            ActionKind.Watch => FurnitureKind.Tv,
            ActionKind.Read => FurnitureKind.Bookshelf,
            _ => throw new ArgumentOutOfRangeException(nameof(a)),
        };
    }

    /// <summary>効用の内訳。<see cref="Total"/> は和。</summary>
    public readonly struct UtilityParts : IEquatable<UtilityParts>
    {
        public UtilityParts(int need, int distance, int goal, int queue, int bonus)
        {
            Need = need;
            Distance = distance;
            Goal = goal;
            Queue = queue;
            Bonus = bonus;
        }

        /// <summary>欲求の曲線 × 広告（飢餓・出勤ではその固定の効用）。</summary>
        public int Need { get; }

        /// <summary>移動の費用（0 以下）。</summary>
        public int Distance { get; }

        public int Goal { get; }
        public int Queue { get; }

        /// <summary>2 人で見るテレビの加点。</summary>
        public int Bonus { get; }

        public int Total => Need + Distance + Goal + Queue + Bonus;

        public bool Equals(UtilityParts other) => Need == other.Need && Distance == other.Distance && Goal == other.Goal && Queue == other.Queue && Bonus == other.Bonus;

        public override bool Equals(object? obj) => obj is UtilityParts other && Equals(other);

        public override int GetHashCode() => unchecked((((((Need * 31) + Distance) * 31) + Goal) * 31 + Queue) * 31 + Bonus);

        public override string ToString() => $"{Total}（欲求 {Need} 距離 {Distance} 目標 {Goal} キュー {Queue} 加点 {Bonus}）";

        public static bool operator ==(UtilityParts left, UtilityParts right) => left.Equals(right);

        public static bool operator !=(UtilityParts left, UtilityParts right) => !left.Equals(right);
    }

    /// <summary>選び直しで比べた候補 1 つ。始められない候補は <see cref="Seat"/> が −1 で、<see cref="Status"/> にその理由。</summary>
    public readonly struct Candidate : IEquatable<Candidate>
    {
        public Candidate(ActionKind action, int furniture, int seat, PriorityClass priority, UtilityParts parts, CandidateStatus status)
        {
            Action = action;
            Furniture = furniture;
            Seat = seat;
            Priority = priority;
            Parts = parts;
            Status = status;
        }

        public ActionKind Action { get; }

        /// <summary>家具の番号（出勤・待つは −1）。</summary>
        public int Furniture { get; }

        public int Seat { get; }
        public PriorityClass Priority { get; }
        public UtilityParts Parts { get; }
        public int Utility => Parts.Total;
        public CandidateStatus Status { get; }

        /// <summary>選べる：始められて、ふだんより上の段か効用が正。</summary>
        public bool Selectable => Status == CandidateStatus.Available && (Priority > PriorityClass.Normal || Utility > 0);

        public bool Equals(Candidate other) => Action == other.Action && Furniture == other.Furniture && Seat == other.Seat && Priority == other.Priority && Parts == other.Parts && Status == other.Status;

        public override bool Equals(object? obj) => obj is Candidate other && Equals(other);

        public override int GetHashCode() => unchecked(((int)Action * 100_000) + Parts.GetHashCode() + (Furniture * 7) + (Seat * 13) + ((int)Priority * 17) + (int)Status);

        public override string ToString() => $"{Action} 家具{Furniture} 席{Seat} {Priority} {Parts} {Status}";

        public static bool operator ==(Candidate left, Candidate right) => left.Equals(right);

        public static bool operator !=(Candidate left, Candidate right) => !left.Equals(right);
    }

    /// <summary>行動根拠ログの 1 件（選んだ・終えた）。選んだ記録は比べた候補（効用の高い順）と、選んだときの欲求を持つ。</summary>
    public sealed class LogEntry
    {
        private readonly int[] _needs;
        private readonly Candidate[] _candidates;

        internal LogEntry(long tick, bool isEnd, ActionKind action, int furniture, int seat, ReasonKind reason, int[] needs, Candidate[] candidates)
        {
            Tick = tick;
            IsEnd = isEnd;
            Action = action;
            Furniture = furniture;
            Seat = seat;
            Reason = reason;
            _needs = (int[])needs.Clone();
            _candidates = candidates;
        }

        public long Tick { get; }

        /// <summary>false は選んだ記録、true は終えた記録。</summary>
        public bool IsEnd { get; }

        public ActionKind Action { get; }
        public int Furniture { get; }
        public int Seat { get; }
        public ReasonKind Reason { get; }

        public int NeedAt(NeedKind need) => _needs[(int)need];

        /// <summary>比べた候補（優先の段の高い順、同じ段は効用の高い順、同点は行動の種類・家具の番号の順）。終えた記録では空。</summary>
        public IReadOnlyList<Candidate> Candidates => Array.AsReadOnly(_candidates);

        public override string ToString() => $"{Tick} {(IsEnd ? "終" : "始")} {Action} 家具{Furniture} 席{Seat} {Reason}";

        internal void Mix(ref StateHash h)
        {
            h.Mix(Tick);
            h.Mix(IsEnd);
            h.Mix((int)Action);
            h.Mix(Furniture);
            h.Mix(Seat);
            h.Mix((int)Reason);
            foreach (var n in _needs) { h.Mix(n); }
            h.Mix(_candidates.Length);
            foreach (var c in _candidates)
            {
                h.Mix((int)c.Action);
                h.Mix(c.Furniture);
                h.Mix(c.Seat);
                h.Mix((int)c.Priority);
                h.Mix(c.Parts.Need);
                h.Mix(c.Parts.Distance);
                h.Mix(c.Parts.Goal);
                h.Mix(c.Parts.Queue);
                h.Mix(c.Parts.Bonus);
                h.Mix((int)c.Status);
            }
        }
    }

    /// <summary>行動キューの 1 件。番号は試合ごとに 1 から増やし、再利用しない。</summary>
    public readonly struct QueueEntry : IEquatable<QueueEntry>
    {
        public QueueEntry(int id, int furniture)
        {
            Id = id;
            Furniture = furniture;
        }

        public int Id { get; }
        public int Furniture { get; }

        public bool Equals(QueueEntry other) => Id == other.Id && Furniture == other.Furniture;

        public override bool Equals(object? obj) => obj is QueueEntry other && Equals(other);

        public override int GetHashCode() => (Id * 64) + Furniture;

        public override string ToString() => $"#{Id} 家具{Furniture}";

        public static bool operator ==(QueueEntry left, QueueEntry right) => left.Equals(right);

        public static bool operator !=(QueueEntry left, QueueEntry right) => !left.Equals(right);
    }

    /// <summary>行動の段。</summary>
    internal enum Stage
    {
        Walk = 0,
        Use = 1,

        /// <summary>出勤して家の外にいる。</summary>
        Away = 2,
    }

    /// <summary>進行中の行動。予約は持たない（予約表が唯一の情報源）。読書の進みは住人の側に持つので中断しても残る。</summary>
    internal sealed class Activity
    {
        public Activity(ActionKind kind, int furniture, int seat, int dest, ReasonKind reason, int queueEntry)
        {
            Kind = kind;
            Furniture = furniture;
            Seat = seat;
            Dest = dest;
            Reason = reason;
            QueueEntry = queueEntry;
        }

        public ActionKind Kind { get; }
        public int Furniture { get; }
        public int Seat { get; }

        /// <summary>行き先のマス（席・玄関・うろうろの先）。眠り込むは今のマス。</summary>
        public int Dest { get; }

        public ReasonKind Reason { get; }

        /// <summary>キューから始めた行動ならその番号（でなければ −1）。</summary>
        public int QueueEntry { get; }

        public Stage Stage { get; set; }
        public int Progress { get; set; }

        /// <summary>行き先までの経路（次に入るマスから行き先まで）。null は未計算。</summary>
        public List<int>? Path { get; set; }

        public int PathIndex { get; set; }

        /// <summary>
        /// 飢えている間に続けた料理（始めた理由に依らない）。飢えが解けても食べ終えるまで睡眠 0・出勤で中断しない。
        /// </summary>
        public bool Rescue { get; set; }

        public Activity Clone() => new(Kind, Furniture, Seat, Dest, Reason, QueueEntry)
        {
            Stage = Stage,
            Progress = Progress,
            Rescue = Rescue,
            Path = Path == null ? null : new List<int>(Path),
            PathIndex = PathIndex,
        };

        public void Mix(ref StateHash h)
        {
            h.Mix((int)Kind);
            h.Mix(Furniture);
            h.Mix(Seat);
            h.Mix(Dest);
            h.Mix((int)Reason);
            h.Mix(QueueEntry);
            h.Mix((int)Stage);
            h.Mix(Progress);
            h.Mix(Rescue ? 1 : 0);
            h.Mix(Path == null ? -1 : Path.Count);
            if (Path != null)
            {
                foreach (var p in Path) { h.Mix(p); }
            }

            h.Mix(PathIndex);
        }
    }

    /// <summary>
    /// 住人。外からは読むだけ（変更は <see cref="LifeRun"/> の命令と Tick だけが行う）。
    /// </summary>
    public sealed class Resident
    {
        private readonly int[] _needs = new int[Kinds.NeedCount];
        private readonly int[] _zeroTicks = new int[Kinds.NeedCount];
        private readonly List<QueueEntry> _queue = new();
        private readonly List<LogEntry> _log = new();
        private readonly GoalSpec[] _goals;
        private Candidate[] _candidates = Array.Empty<Candidate>();

        internal Resident(int id, string name, int cell, int[] needs, GoalSpec[] goals)
        {
            Id = id;
            Name = name;
            Cell = cell;
            Array.Copy(needs, _needs, Kinds.NeedCount);
            _goals = goals;
        }

        public int Id { get; }
        public string Name { get; }

        /// <summary>今いるマス（出勤中は玄関）。</summary>
        public int Cell { get; internal set; }

        public int Need(NeedKind need) => _needs[(int)need];

        /// <summary>欲求が 0 だった Tick の数。</summary>
        public int ZeroTicks(NeedKind need) => _zeroTicks[(int)need];

        /// <summary>この住人の目標（量はシードのぶれの後）。</summary>
        public IReadOnlyList<GoalSpec> Goals => Array.AsReadOnly(_goals);

        public int CooksDone { get; internal set; }
        public int ReadTicks { get; internal set; }

        /// <summary>出勤の時刻までに玄関を出た。</summary>
        public bool LeftForWork { get; internal set; }

        internal Activity? Activity { get; set; }

        public bool HasActivity => Activity != null;

        public ActionKind Action => Activity?.Kind ?? ActionKind.Idle;

        /// <summary>今の行動を選んだ理由（行動がなければ None）。</summary>
        public ReasonKind ActionReason => Activity?.Reason ?? ReasonKind.None;

        /// <summary>今の行動の家具（なければ −1）。</summary>
        public int ActionFurniture => Activity?.Furniture ?? -1;

        /// <summary>今の行動の席（なければ −1）。</summary>
        public int ActionSeat => Activity?.Seat ?? -1;

        /// <summary>今の行動のキューの番号（キューからでなければ −1）。</summary>
        public int ActionQueueEntry => Activity?.QueueEntry ?? -1;

        /// <summary>家具を使っている・眠っている・待っている（歩いている途中ではない）。</summary>
        public bool Using => Activity != null && Activity.Stage == Stage.Use;

        /// <summary>出勤して家の外にいる。</summary>
        public bool Away => Activity != null && Activity.Stage == Stage.Away;

        /// <summary>今の行動の進み（Tick）。</summary>
        public int Progress => Activity?.Progress ?? 0;

        /// <summary>行動キュー（先頭から）。</summary>
        public IReadOnlyList<QueueEntry> Queue => _queue.AsReadOnly();

        /// <summary>行動根拠ログ（古い順、1 日分）。</summary>
        public IReadOnlyList<LogEntry> Log => _log.AsReadOnly();

        /// <summary>最後の選び直しで比べた候補（効用の高い順）。</summary>
        public IReadOnlyList<Candidate> LastCandidates => Array.AsReadOnly(_candidates);

        /// <summary>
        /// 目標を達成しているか。就寝（<see cref="GoalSpec.IsFinalState"/>）は今ベッドで眠っているかで、勝敗は 24:00 のこの値で決まる。
        /// </summary>
        public bool IsGoalMet(GoalSpec goal) => goal.Kind switch
        {
            GoalKind.Cook => CooksDone >= goal.Amount,
            GoalKind.Read => ReadTicks >= goal.Amount,
            GoalKind.Work => LeftForWork,
            _ => Activity != null && Activity.Kind == ActionKind.Sleep && Activity.Stage == Stage.Use,
        };

        /// <summary>まだ達成していない、その種類の目標があるか。</summary>
        public bool HasOpenGoal(GoalKind kind)
        {
            foreach (var g in _goals)
            {
                if (g.Kind == kind && !IsGoalMet(g)) { return true; }
            }

            return false;
        }

        internal int[] NeedsSnapshot() => (int[])_needs.Clone();

        internal void SetNeed(NeedKind need, int value) => _needs[(int)need] = value;

        internal void CountZero(NeedKind need) => _zeroTicks[(int)need]++;

        internal void AddQueue(QueueEntry entry) => _queue.Add(entry);

        internal bool RemoveQueue(int id)
        {
            for (var i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Id != id) { continue; }
                _queue.RemoveAt(i);
                return true;
            }

            return false;
        }

        internal void Record(LogEntry entry) => _log.Add(entry);

        internal void SetCandidates(Candidate[] candidates) => _candidates = candidates;

        internal Resident Clone()
        {
            var c = new Resident(Id, Name, Cell, _needs, _goals)
            {
                CooksDone = CooksDone,
                ReadTicks = ReadTicks,
                LeftForWork = LeftForWork,
                Activity = Activity?.Clone(),
                _candidates = _candidates,
            };
            Array.Copy(_zeroTicks, c._zeroTicks, Kinds.NeedCount);
            c._queue.AddRange(_queue);
            c._log.AddRange(_log);
            return c;
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix(Cell);
            foreach (var n in _needs) { h.Mix(n); }
            foreach (var z in _zeroTicks) { h.Mix(z); }
            foreach (var g in _goals)
            {
                h.Mix((int)g.Kind);
                h.Mix(g.Amount);
            }

            h.Mix(CooksDone);
            h.Mix(ReadTicks);
            h.Mix(LeftForWork);
            h.Mix(_queue.Count);
            foreach (var q in _queue)
            {
                h.Mix(q.Id);
                h.Mix(q.Furniture);
            }

            h.Mix(Activity != null);
            Activity?.Mix(ref h);
            h.Mix(_log.Count);
            foreach (var e in _log) { e.Mix(ref h); }
        }
    }
}
