using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>行動の種類。仕事 5 種（<see cref="JobKind"/>）と、欲求の行動（食べる・寝る）と待つ。</summary>
    public enum ActionKind
    {
        Idle = 0,
        Eat = 1,
        Sleep = 2,
        Build = 3,
        Haul = 4,
        Chop = 5,
        Grow = 6,
        Cook = 7,
    }

    /// <summary>行動を選んだ理由・終えた理由。</summary>
    public enum ReasonKind
    {
        None = 0,

        // 選んだ理由
        /// <summary>空腹で、食べるが仕事に勝った。</summary>
        Hungry,

        /// <summary>飢餓で食べる（作物も食べる）。</summary>
        Starving,

        /// <summary>疲れて寝る。</summary>
        Tired,

        /// <summary>休息 0 でその場に倒れ込んで眠る。</summary>
        Exhausted,

        /// <summary>優先度表に従って仕事を選んだ。</summary>
        Priority,

        /// <summary>やることがない。</summary>
        NothingToDo,

        // 終えた理由
        /// <summary>最後までやった。</summary>
        Completed,

        /// <summary>プレイヤーが対象を取り消した。</summary>
        CancelledByPlayer,

        /// <summary>対象がなくなった・使えなくなった。</summary>
        TargetGone,

        /// <summary>歩いて届かなくなった。</summary>
        NoPath,

        /// <summary>飢餓で中断した。</summary>
        StarvingInterrupt,

        /// <summary>休息 0 で中断した。</summary>
        ExhaustedInterrupt,

        /// <summary>倒れた。</summary>
        Collapsed,

        /// <summary>壁ができて押し出され、作業の場所から離れた。</summary>
        Displaced,

        /// <summary>壁を完成させると上に立つ住民の逃げ場がないので、建設を見合わせた。</summary>
        WouldTrap,
    }

    public static class Actions
    {
        public static ActionKind Of(JobKind job) => (ActionKind)((int)job + (int)ActionKind.Build);

        public static bool IsJob(ActionKind a) => a >= ActionKind.Build && a <= ActionKind.Cook;

        public static JobKind JobOf(ActionKind a) => (JobKind)((int)a - (int)ActionKind.Build);
    }

    /// <summary>行動の手順の 1 段。</summary>
    internal enum ToilStep
    {
        GoSource,
        Pick,
        GoDest,
        Put,
        Work,
        Eat,
        Sleep,
        Wait,
    }

    /// <summary>
    /// 進行中の行動。予約は持たない（予約表が唯一の情報源）。手順は始めたときに決まった段の列で、<see cref="Stage"/> が今の段。
    /// 作業の進み（建設・伐採・植える・収穫）は対象のマスの側に持つので、中断しても残る。調理の進みだけはここに持ち、中断で失う。
    /// </summary>
    internal sealed class Activity
    {
        public Activity(ActionKind kind, ToilStep[] steps, int source, int dest, ItemKind item, int count, bool destAdjacent)
        {
            Kind = kind;
            Steps = steps;
            Source = source;
            Dest = dest;
            Item = item;
            Count = count;
            DestAdjacent = destAdjacent;
        }

        public ActionKind Kind { get; }
        public ToilStep[] Steps { get; }

        /// <summary>取りに行く山のマス（なければ −1）。</summary>
        public int Source { get; }

        /// <summary>行き先・対象のマス（なければ −1。床で寝るときも −1）。</summary>
        public int Dest { get; }

        public ItemKind Item { get; }
        public int Count { get; }

        /// <summary>行き先は対象の隣（木）。</summary>
        public bool DestAdjacent { get; }

        public int Stage { get; set; }

        /// <summary>食べる・調理・待つの進み（Tick または点）。</summary>
        public int Progress { get; set; }

        /// <summary>今の段の経路（次に入るマスから行き先まで）。null は未計算。</summary>
        public List<int>? Path { get; set; }

        public int PathIndex { get; set; }

        public ToilStep Current => Steps[Stage];

        public Activity Clone()
        {
            return new Activity(Kind, Steps, Source, Dest, Item, Count, DestAdjacent)
            {
                Stage = Stage,
                Progress = Progress,
                Path = Path == null ? null : new List<int>(Path),
                PathIndex = PathIndex,
            };
        }

        public void Mix(ref StateHash h)
        {
            h.Mix((int)Kind);
            h.Mix(Steps.Length);
            foreach (var s in Steps) { h.Mix((int)s); }
            h.Mix(Source);
            h.Mix(Dest);
            h.Mix((int)Item);
            h.Mix(Count);
            h.Mix(DestAdjacent);
            h.Mix(Stage);
            h.Mix(Progress);
            h.Mix(Path == null ? -1 : Path.Count);
            if (Path != null)
            {
                foreach (var p in Path) { h.Mix(p); }
            }

            h.Mix(PathIndex);
        }
    }

    /// <summary>行動の記録 1 件（選んだ・終えた）。</summary>
    public readonly struct LogEntry : IEquatable<LogEntry>
    {
        public LogEntry(long tick, bool isEnd, ActionKind action, int target, ReasonKind reason, int hunger, int rest)
        {
            Tick = tick;
            IsEnd = isEnd;
            Action = action;
            Target = target;
            Reason = reason;
            Hunger = hunger;
            Rest = rest;
        }

        public long Tick { get; }

        /// <summary>false は選んだ記録、true は終えた記録。</summary>
        public bool IsEnd { get; }

        public ActionKind Action { get; }
        public int Target { get; }
        public ReasonKind Reason { get; }
        public int Hunger { get; }
        public int Rest { get; }

        public bool Equals(LogEntry other) => Tick == other.Tick && IsEnd == other.IsEnd && Action == other.Action && Target == other.Target
            && Reason == other.Reason && Hunger == other.Hunger && Rest == other.Rest;

        public override bool Equals(object? obj) => obj is LogEntry other && Equals(other);

        public override int GetHashCode() => unchecked((int)Tick * 31 + ((int)Action * 64) + (int)Reason + (IsEnd ? 1 << 20 : 0));

        public override string ToString() => $"{Tick} {(IsEnd ? "終" : "始")} {Action} @{Target} {Reason}";

        public static bool operator ==(LogEntry left, LogEntry right) => left.Equals(right);

        public static bool operator !=(LogEntry left, LogEntry right) => !left.Equals(right);
    }

    /// <summary>選び直しで比べた候補 1 つ。対象が見つからなかった候補は <see cref="Target"/> が −1 で <see cref="Available"/> が false。</summary>
    public readonly struct Candidate : IEquatable<Candidate>
    {
        public Candidate(ActionKind action, int target, int utility, bool available)
        {
            Action = action;
            Target = target;
            Utility = utility;
            Available = available;
        }

        public ActionKind Action { get; }
        public int Target { get; }
        public int Utility { get; }
        public bool Available { get; }

        public bool Equals(Candidate other) => Action == other.Action && Target == other.Target && Utility == other.Utility && Available == other.Available;

        public override bool Equals(object? obj) => obj is Candidate other && Equals(other);

        public override int GetHashCode() => ((int)Action * 100_000) + Utility + (Target * 7) + (Available ? 1 : 0);

        public override string ToString() => $"{Action} @{Target} 効用 {Utility}{(Available ? "" : "（対象なし）")}";

        public static bool operator ==(Candidate left, Candidate right) => left.Equals(right);

        public static bool operator !=(Candidate left, Candidate right) => !left.Equals(right);
    }

    /// <summary>
    /// 住民。外からは読むだけ（変更は <see cref="ColonyRun"/> の命令と Tick だけが行う）。
    /// 位置はマス（<see cref="Cell"/>）と、歩いている途中なら次のマスと進み。
    /// </summary>
    public sealed class Colonist
    {
        public const int LogCapacity = 24;

        private readonly int[] _priorities = new int[Kinds.JobCount];
        private readonly List<LogEntry> _log = new();
        private readonly List<Candidate> _candidates = new();

        internal Colonist(int id, string name, int cell, int hunger, int rest)
        {
            Id = id;
            Name = name;
            Cell = cell;
            Next = -1;
            Hunger = hunger;
            Rest = rest;
            Alive = true;
        }

        public int Id { get; }
        public string Name { get; }

        /// <summary>今いるマス（歩いている途中なら出たマス）。</summary>
        public int Cell { get; internal set; }

        /// <summary>歩いている途中の次のマス（止まっていれば −1）。</summary>
        public int Next { get; internal set; }

        /// <summary>今の 1 歩にかかる Tick。</summary>
        public int MoveTotal { get; internal set; }

        /// <summary>今の 1 歩の進んだ Tick。</summary>
        public int MoveDone { get; internal set; }

        public int Hunger { get; internal set; }
        public int Rest { get; internal set; }

        /// <summary>空腹 0 が続いている Tick。</summary>
        public int StarveCount { get; internal set; }

        public bool Alive { get; internal set; }

        /// <summary>倒れた Tick（生きていれば −1）。</summary>
        public long CollapsedAt { get; internal set; } = -1;

        public ItemKind CarryItem { get; internal set; }
        public int CarryCount { get; internal set; }

        internal Activity? Activity { get; set; }

        /// <summary>今の行動（なければ Idle で、待っているのか止まっているのかは <see cref="HasActivity"/> で分かる）。</summary>
        public ActionKind Action => Activity?.Kind ?? ActionKind.Idle;

        public bool HasActivity => Activity != null;

        /// <summary>今の行動の対象・行き先（なければ −1）。</summary>
        public int ActionTarget => Activity == null ? -1 : Activity.Dest >= 0 ? Activity.Dest : Activity.Source;

        /// <summary>寝ている（寝る行動の眠りの段）。</summary>
        public bool Sleeping => Activity != null && Activity.Kind == ActionKind.Sleep && Activity.Current == ToilStep.Sleep;

        public bool Moving => Next >= 0;

        /// <summary>最後に行動を選んだ理由。</summary>
        public ReasonKind LastReason { get; internal set; }

        /// <summary>行動の記録（古い順、最大 <see cref="LogCapacity"/> 件）。</summary>
        public IReadOnlyList<LogEntry> Log => _log.AsReadOnly();

        /// <summary>最後の選び直しで比べた候補（効用の高い順）。</summary>
        public IReadOnlyList<Candidate> LastCandidates => _candidates.AsReadOnly();

        public int PriorityOf(JobKind job) => _priorities[(int)job];

        internal void SetPriority(JobKind job, int value) => _priorities[(int)job] = value;

        internal void Record(LogEntry entry)
        {
            if (_log.Count == LogCapacity) { _log.RemoveAt(0); }
            _log.Add(entry);
        }

        internal void SetCandidates(List<Candidate> candidates)
        {
            _candidates.Clear();
            _candidates.AddRange(candidates);
        }

        internal Colonist Clone()
        {
            var c = new Colonist(Id, Name, Cell, Hunger, Rest)
            {
                Next = Next,
                MoveTotal = MoveTotal,
                MoveDone = MoveDone,
                StarveCount = StarveCount,
                Alive = Alive,
                CollapsedAt = CollapsedAt,
                CarryItem = CarryItem,
                CarryCount = CarryCount,
                Activity = Activity?.Clone(),
                LastReason = LastReason,
            };
            Array.Copy(_priorities, c._priorities, _priorities.Length);
            c._log.AddRange(_log);
            c._candidates.AddRange(_candidates);
            return c;
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix(Cell);
            h.Mix(Next);
            h.Mix(MoveTotal);
            h.Mix(MoveDone);
            h.Mix(Hunger);
            h.Mix(Rest);
            h.Mix(StarveCount);
            h.Mix(Alive);
            h.Mix(CollapsedAt);
            h.Mix((int)CarryItem);
            h.Mix(CarryCount);
            foreach (var p in _priorities) { h.Mix(p); }
            h.Mix(Activity != null);
            Activity?.Mix(ref h);
        }
    }
}
