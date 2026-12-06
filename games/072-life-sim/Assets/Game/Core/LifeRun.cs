using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>命令の拒否の理由（None は受理）。</summary>
    public enum Refusal
    {
        None = 0,

        /// <summary>1 日が終わっている。</summary>
        Finished,

        /// <summary>住人の番号が範囲の外。</summary>
        NoResident,

        /// <summary>家具の番号が範囲の外。</summary>
        NoFurniture,

        /// <summary>キューが上限まで埋まっている。</summary>
        QueueFull,

        /// <summary>取り消すキューの番号がその住人のキューにない。</summary>
        NoEntry,

        /// <summary>キューの番号を使い切った。</summary>
        NoMoreIds,
    }

    public enum CommandKind
    {
        Queue = 0,
        Cancel = 1,
    }

    /// <summary>プレイヤーの命令：住人の行動キューに家具の行動を積む・キューから取り消す。</summary>
    public readonly struct LifeCommand : IEquatable<LifeCommand>
    {
        private LifeCommand(CommandKind kind, int resident, int value)
        {
            Kind = kind;
            Resident = resident;
            Value = value;
        }

        public CommandKind Kind { get; }
        public int Resident { get; }

        /// <summary>積むなら家具の番号、取り消すならキューの番号。</summary>
        public int Value { get; }

        public static LifeCommand Queue(int resident, int furniture) => new(CommandKind.Queue, resident, furniture);

        public static LifeCommand Cancel(int resident, int entry) => new(CommandKind.Cancel, resident, entry);

        public bool Equals(LifeCommand other) => Kind == other.Kind && Resident == other.Resident && Value == other.Value;

        public override bool Equals(object? obj) => obj is LifeCommand other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 1_000_003) + (Resident * 65_537) + Value;

        public override string ToString() => Kind == CommandKind.Queue ? $"積む 住人{Resident} 家具{Value}" : $"取消 住人{Resident} #{Value}";

        public static bool operator ==(LifeCommand left, LifeCommand right) => left.Equals(right);

        public static bool operator !=(LifeCommand left, LifeCommand right) => !left.Equals(right);
    }

    public enum DayOutcome
    {
        Running = 0,
        Won = 1,
        Lost = 2,
    }

    public enum LifeEventKind
    {
        /// <summary>行動を始めた（選んだ）。</summary>
        Began = 0,

        /// <summary>行動を終えた（<see cref="LifeEvent.Reason"/> が終えた理由）。</summary>
        Ended,

        /// <summary>席に着いて使い始めた（眠り始めた）。</summary>
        StartedUsing,

        LeftForWork,
        Returned,
        GoalMet,
        Queued,
        Cancelled,
        DayEnded,
    }

    /// <summary>出来事（効果音・HUD の通知のため）。Step の始めに消える。命令の出来事は命令の直後に拾う（060）。</summary>
    public readonly struct LifeEvent : IEquatable<LifeEvent>
    {
        public LifeEvent(LifeEventKind kind, int resident, ActionKind action, int furniture, ReasonKind reason)
        {
            Kind = kind;
            Resident = resident;
            Action = action;
            Furniture = furniture;
            Reason = reason;
        }

        public LifeEventKind Kind { get; }
        public int Resident { get; }
        public ActionKind Action { get; }
        public int Furniture { get; }
        public ReasonKind Reason { get; }

        public bool Equals(LifeEvent other) => Kind == other.Kind && Resident == other.Resident && Action == other.Action && Furniture == other.Furniture && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is LifeEvent other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 100_000) + (Resident * 10_000) + ((int)Action * 1000) + (Furniture * 50) + (int)Reason;

        public override string ToString() => $"{Kind} 住人{Resident} {Action} 家具{Furniture} {Reason}";

        public static bool operator ==(LifeEvent left, LifeEvent right) => left.Equals(right);

        public static bool operator !=(LifeEvent left, LifeEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// 1 日の試合。固定 Tick（1 Tick ＝ 1 分）で、Tick の段は：欲求 → 選び直し（割り込み → 選択）→ 行動 → 集計。
    /// 住人の順は Tick ごとに入れ替える（偶数の Tick は 0・1、奇数は 1・0）。
    /// 命令（キューに積む・取り消す）は受け取った時点で当て、効き目は次の Tick の選び直しから。
    /// </summary>
    public sealed partial class LifeRun
    {
        public const int MaxQueueId = int.MaxValue;
        public const int CandidateLogLimit = 8;

        // 乱数の用途（RandomSeries.Derive の purpose）
        internal const int PurposeNeeds = 1;
        internal const int PurposeGoals = 2;
        internal const int PurposeWander = 3;

        private readonly Resident[] _residents;
        private readonly List<LifeEvent> _events = new();
        private readonly PathField _field;
        private readonly MapGrid _grid;
        private readonly Reservations _reservations;

        /// <summary>行動の段の始めに各住人が席で使っていた家具（使っていなければ −1）。2 人で見る回復をこの写しで決める（Tick の中の作業域）。</summary>
        private readonly int[] _usingAtAct = new int[HouseMap.ResidentCount];

        public LifeRun(LifeRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            var map = rules.Map;
            _grid = new MapGrid(map);
            _field = new PathField(map.CellCount);
            _reservations = new Reservations(map.SeatCount);
            _residents = new Resident[HouseMap.ResidentCount];
            for (var r = 0; r < _residents.Length; r++)
            {
                var rng = RandomSeries.Derive(seed, r, PurposeNeeds);
                var needs = new int[Kinds.NeedCount];
                for (var n = 0; n < needs.Length; n++) { needs[n] = rng.Range(rules.InitialNeedMin, rules.InitialNeedMax + 1); }
                var goalRng = RandomSeries.Derive(seed, r, PurposeGoals);
                var table = rules.GoalsOf(r);
                var goals = new GoalSpec[table.Count];
                for (var g = 0; g < goals.Length; g++)
                {
                    var spec = table[g];
                    var amount = spec.Kind == GoalKind.Read
                        ? Math.Max(1, spec.Amount + goalRng.Range(-rules.ReadJitter, rules.ReadJitter + 1))
                        : spec.Amount;
                    goals[g] = new GoalSpec(spec.Kind, amount);
                }

                _residents[r] = new Resident(r, rules.NameOf(r), map.Starts[r], needs, goals);
            }

            NextQueueId = 1;
        }

        private LifeRun(LifeRun o)
        {
            Rules = o.Rules;
            Seed = o.Seed;
            Tick = o.Tick;
            Outcome = o.Outcome;
            Stars = o.Stars;
            NeedSum = o.NeedSum;
            NextQueueId = o.NextQueueId;
            _grid = o._grid;
            _field = new PathField(Rules.Map.CellCount);
            _reservations = o._reservations.Clone();
            _residents = new Resident[o._residents.Length];
            for (var r = 0; r < _residents.Length; r++) { _residents[r] = o._residents[r].Clone(); }
            _events.AddRange(o._events);
        }

        public LifeRules Rules { get; }
        public int Seed { get; }

        /// <summary>進めた Tick の数（0〜<see cref="LifeRules.DayTicks"/>）。</summary>
        public long Tick { get; private set; }

        /// <summary>今の時刻（分）。次に進める Tick の時刻。</summary>
        public int Minute => Rules.StartMinute + (int)Tick;

        public DayOutcome Outcome { get; private set; }

        public bool Finished => Outcome != DayOutcome.Running;

        /// <summary>結果の星（0〜3）：全目標の達成・欲求 0 の時間が上限以下・欲求の平均。決着まで 0。</summary>
        public int Stars { get; private set; }

        /// <summary>Tick ごとの全ての欲求（2 人 × 4）の和の累計。平均の計算に使う。</summary>
        public long NeedSum { get; private set; }

        /// <summary>次に積むキューの番号。</summary>
        public int NextQueueId { get; internal set; }

        public int ResidentCount => _residents.Length;

        public Resident ResidentAt(int id) => _residents[id];

        public Reservations Reservations => _reservations;

        /// <summary>この Tick（と直後の命令）の出来事。</summary>
        public IReadOnlyList<LifeEvent> Events => _events.AsReadOnly();

        /// <summary>欲求が 0 だった Tick の合計（2 人 × 4 欲求）。</summary>
        public int ZeroTicksTotal
        {
            get
            {
                var sum = 0;
                foreach (var r in _residents)
                {
                    for (var n = 0; n < Kinds.NeedCount; n++) { sum += r.ZeroTicks((NeedKind)n); }
                }

                return sum;
            }
        }

        /// <summary>1 日（進めた分）の欲求の平均（0〜NeedMax）。</summary>
        public int NeedAverage => Tick == 0 ? 0 : (int)(NeedSum / (Tick * HouseMap.ResidentCount * Kinds.NeedCount));

        /// <summary>全ての目標を達成しているか。</summary>
        public bool AllGoalsMet
        {
            get
            {
                foreach (var r in _residents)
                {
                    foreach (var g in r.Goals)
                    {
                        if (!r.IsGoalMet(g)) { return false; }
                    }
                }

                return true;
            }
        }

        public LifeRun Clone() => new(this);

        /// <summary>命令を受け付けるか（状態は変えない）。</summary>
        public Refusal Check(LifeCommand command)
        {
            if (Finished) { return Refusal.Finished; }
            if (command.Resident < 0 || command.Resident >= _residents.Length) { return Refusal.NoResident; }
            var r = _residents[command.Resident];
            if (command.Kind == CommandKind.Queue)
            {
                if (command.Value < 0 || command.Value >= Rules.Map.FurnitureCount) { return Refusal.NoFurniture; }
                if (r.Queue.Count >= Rules.QueueCapacity) { return Refusal.QueueFull; }
                if (NextQueueId >= MaxQueueId) { return Refusal.NoMoreIds; }
                return Refusal.None;
            }

            foreach (var q in r.Queue)
            {
                if (q.Id == command.Value) { return Refusal.None; }
            }

            return Refusal.NoEntry;
        }

        /// <summary>命令を当てる。拒否なら何も変えない（状態・ハッシュとも）。</summary>
        public Refusal Apply(LifeCommand command)
        {
            var refusal = Check(command);
            if (refusal != Refusal.None) { return refusal; }
            var r = _residents[command.Resident];
            if (command.Kind == CommandKind.Queue)
            {
                r.AddQueue(new QueueEntry(NextQueueId, command.Value));
                NextQueueId++;
                _events.Add(new LifeEvent(LifeEventKind.Queued, r.Id, Actions.Of(Rules.Map.Furniture[command.Value].Kind), command.Value, ReasonKind.Queued));
                return Refusal.None;
            }

            var a = r.Activity;
            if (a != null && a.QueueEntry == command.Value) { EndActivity(r, ReasonKind.CancelledByPlayer); }
            var furniture = -1;
            foreach (var q in r.Queue)
            {
                if (q.Id == command.Value) { furniture = q.Furniture; }
            }

            r.RemoveQueue(command.Value);
            _events.Add(new LifeEvent(LifeEventKind.Cancelled, r.Id, ActionKind.Idle, furniture, ReasonKind.CancelledByPlayer));
            return Refusal.None;
        }

        /// <summary>1 Tick 進める。決着の後は何もせず false（出来事は消す）。</summary>
        public bool Step()
        {
            _events.Clear();
            if (Finished) { return false; }

            // 1. 欲求
            foreach (var r in _residents) { Decay(r); }

            // 2. 選び直し（割り込み → 選択）。住人の順は Tick ごとに入れ替える
            var first = (int)(Tick % 2);
            for (var i = 0; i < _residents.Length; i++) { Think(_residents[(first + i) % _residents.Length]); }

            // 3. 行動。2 人で見る回復は、住人の処理の順に依らないよう、段の始めの利用者の写しで決める
            foreach (var r in _residents) { _usingAtAct[r.Id] = r.Activity is { Stage: Stage.Use } a ? a.Furniture : -1; }
            for (var i = 0; i < _residents.Length; i++) { Act(_residents[(first + i) % _residents.Length]); }

            // 4. 集計
            foreach (var r in _residents)
            {
                for (var n = 0; n < Kinds.NeedCount; n++)
                {
                    var v = r.Need((NeedKind)n);
                    NeedSum += v;
                    if (v == 0) { r.CountZero((NeedKind)n); }
                }
            }

            Tick++;
            if (Tick >= Rules.DayTicks) { FinishDay(); }
            return true;
        }

        /// <summary>予約と住人の行動の不変条件の破れ（空なら正しい）。テストで毎 Tick 確かめる。</summary>
        public IReadOnlyList<string> Violations()
        {
            var e = new List<string>();
            var map = Rules.Map;
            for (var s = 0; s < map.SeatCount; s++)
            {
                var owner = _reservations.OwnerOf(s);
                if (owner < 0) { continue; }
                var a = _residents[owner].Activity;
                if (a == null || a.Seat != s) { e.Add($"席 {s} の予約の持ち主（住人 {owner}）がその席を使う行動をしていない"); }
            }

            foreach (var r in _residents)
            {
                var a = r.Activity;
                var held = 0;
                for (var s = 0; s < map.SeatCount; s++)
                {
                    if (_reservations.OwnerOf(s) == r.Id) { held++; }
                }

                if (held > 1) { e.Add($"住人 {r.Id} が {held} 席を予約している"); }
                if (a != null && a.Seat >= 0)
                {
                    if (_reservations.OwnerOf(a.Seat) != r.Id) { e.Add($"住人 {r.Id} の行動の席 {a.Seat} を予約していない"); }
                    if (a.Stage == Stage.Use && r.Cell != map.SeatCell(a.Seat)) { e.Add($"住人 {r.Id} が席 {a.Seat} に立たずに使っている"); }
                }

                if (a == null && held > 0) { e.Add($"行動のない住人 {r.Id} が席を予約している"); }
                if (r.Queue.Count > Rules.QueueCapacity) { e.Add($"住人 {r.Id} のキューが上限を超えた"); }
                for (var n = 0; n < Kinds.NeedCount; n++)
                {
                    var v = r.Need((NeedKind)n);
                    if (v < 0 || v > Rules.NeedMax) { e.Add($"住人 {r.Id} の {(NeedKind)n} が範囲の外（{v}）"); }
                }

                if (a != null && a.QueueEntry >= 0)
                {
                    var found = false;
                    foreach (var q in r.Queue) { found |= q.Id == a.QueueEntry; }
                    if (!found) { e.Add($"住人 {r.Id} の行動のキューの番号 {a.QueueEntry} がキューにない"); }
                }
            }

            return e;
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（022）。規則の指紋も混ぜる（040）。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix((int)Outcome);
            h.Mix(Stars);
            h.Mix(NeedSum);
            h.Mix(NextQueueId);
            foreach (var r in _residents) { r.Mix(ref h); }
            _reservations.Mix(ref h);
            return h.Value;
        }

        private void Decay(Resident r)
        {
            for (var n = 0; n < Kinds.NeedCount; n++)
            {
                var need = (NeedKind)n;
                r.SetNeed(need, Math.Max(0, r.Need(need) - DecayAmount(r, need)));
            }
        }

        /// <summary>
        /// 今の状態でこの Tick に減る量。出勤中は衛生に足し、眠っている間（眠る・眠り込むを使っている）は睡眠以外を割合で抑える（切り捨て）。
        /// </summary>
        internal int DecayAmount(Resident r, NeedKind need)
        {
            var amount = Rules.DecayOf(r.Id, need);
            if (need == NeedKind.Hygiene && r.Away) { amount += Rules.WorkHygieneCost; }
            var a = r.Activity;
            var asleep = a != null && a.Stage == Stage.Use && (a.Kind == ActionKind.Sleep || a.Kind == ActionKind.Nap);
            if (asleep && need != NeedKind.Energy) { amount = amount * Rules.SleepDecayPercent / 100; }
            return amount;
        }

        private void Act(Resident r)
        {
            var a = r.Activity;
            if (a == null) { return; }
            switch (a.Stage)
            {
                case Stage.Walk:
                    Walk(r, a);
                    break;
                case Stage.Use:
                    Use(r, a);
                    break;
                default:
                    if (Minute >= Rules.WorkEndMinute)
                    {
                        _events.Add(new LifeEvent(LifeEventKind.Returned, r.Id, ActionKind.Work, -1, ReasonKind.Completed));
                        EndActivity(r, ReasonKind.Completed);
                    }

                    break;
            }
        }

        private void Walk(Resident r, Activity a)
        {
            if (a.Kind == ActionKind.Work && Minute >= Rules.WorkStartMinute)
            {
                EndActivity(r, ReasonKind.TooLate);
                return;
            }

            if (a.Path == null)
            {
                _field.Compute(_grid, r.Cell);
                a.Path = _field.PathTo(a.Dest) ?? throw new InvalidOperationException("行き先へ歩いて届かない");
                a.PathIndex = 0;
            }

            for (var step = 0; step < Rules.WalkPerTick && a.PathIndex < a.Path.Count; step++)
            {
                r.Cell = a.Path[a.PathIndex];
                a.PathIndex++;
            }

            if (r.Cell != a.Dest) { return; }
            a.Path = null;
            if (a.Kind == ActionKind.Work)
            {
                a.Stage = Stage.Away;
                if (!r.LeftForWork)
                {
                    r.LeftForWork = true;
                    _events.Add(new LifeEvent(LifeEventKind.GoalMet, r.Id, ActionKind.Work, -1, ReasonKind.WorkTime));
                }

                _events.Add(new LifeEvent(LifeEventKind.LeftForWork, r.Id, ActionKind.Work, -1, ReasonKind.WorkTime));
                return;
            }

            a.Stage = Stage.Use;
            if (a.Kind != ActionKind.Idle) { _events.Add(new LifeEvent(LifeEventKind.StartedUsing, r.Id, a.Kind, a.Furniture, a.Reason)); }
        }

        private void Use(Resident r, Activity a)
        {
            a.Progress++;
            var max = Rules.NeedMax;
            switch (a.Kind)
            {
                case ActionKind.Cook:
                    Add(r, NeedKind.Hunger, Rules.GainOf(FurnitureKind.Stove));
                    Add(r, NeedKind.Hygiene, -Rules.CookHygieneCost);
                    if (a.Progress >= Rules.DurationOf(FurnitureKind.Stove))
                    {
                        r.CooksDone++;
                        AnnounceGoal(r, GoalKind.Cook, r.CooksDone, ActionKind.Cook, a.Furniture);
                        EndActivity(r, ReasonKind.Completed);
                    }

                    break;

                case ActionKind.Sleep:
                    Add(r, NeedKind.Energy, Rules.GainOf(FurnitureKind.Bed));

                    // 就寝の目標がある住人は、就寝の時刻の後は満ちても起きない（1 日の終わりにベッドで眠っている）
                    var stay = Minute >= Rules.BedtimeMinute && HasGoal(r, GoalKind.Bedtime);
                    if ((!stay && r.Need(NeedKind.Energy) >= max) || a.Progress >= Rules.DurationOf(FurnitureKind.Bed)) { EndActivity(r, ReasonKind.Completed); }
                    break;

                case ActionKind.Shower:
                    Add(r, NeedKind.Hygiene, Rules.GainOf(FurnitureKind.Shower));
                    if (a.Progress >= Rules.DurationOf(FurnitureKind.Shower)) { EndActivity(r, ReasonKind.Completed); }
                    break;

                case ActionKind.Watch:
                    Add(r, NeedKind.Fun, Rules.GainOf(FurnitureKind.Tv) + (OtherUsedAtAct(r, a.Furniture) ? Rules.TogetherGain : 0));
                    if (a.Progress >= Rules.DurationOf(FurnitureKind.Tv)) { EndActivity(r, ReasonKind.Completed); }
                    break;

                case ActionKind.Read:
                    Add(r, NeedKind.Fun, Rules.GainOf(FurnitureKind.Bookshelf));
                    r.ReadTicks++;
                    AnnounceGoal(r, GoalKind.Read, r.ReadTicks, ActionKind.Read, a.Furniture);
                    if (a.Progress >= Rules.DurationOf(FurnitureKind.Bookshelf)) { EndActivity(r, ReasonKind.Completed); }
                    break;

                case ActionKind.Nap:
                    Add(r, NeedKind.Energy, Rules.NapGain);
                    if (r.Need(NeedKind.Energy) >= Rules.LowBelow) { EndActivity(r, ReasonKind.Completed); }
                    break;

                default:
                    if (a.Progress >= Rules.IdleTicks) { EndActivity(r, ReasonKind.Completed); }
                    break;
            }
        }

        private void Add(Resident r, NeedKind need, int amount) =>
            r.SetNeed(need, Math.Clamp(r.Need(need) + amount, 0, Rules.NeedMax));

        private static bool HasGoal(Resident r, GoalKind kind)
        {
            foreach (var g in r.Goals)
            {
                if (g.Kind == kind) { return true; }
            }

            return false;
        }

        /// <summary>数える目標がちょうど量に届いた Tick に 1 回だけ出来事を出す。</summary>
        private void AnnounceGoal(Resident r, GoalKind kind, int value, ActionKind action, int furniture)
        {
            foreach (var g in r.Goals)
            {
                if (g.Kind == kind && g.Amount == value) { _events.Add(new LifeEvent(LifeEventKind.GoalMet, r.Id, action, furniture, ReasonKind.Goal)); }
            }
        }

        /// <summary>
        /// 行動の段の始めに、他の住人が同じ家具を席で使っていた。同じ Tick に先に処理した住人が見終えても・着いても変わらないので、
        /// 2 人とも使っていた Tick は 2 人とも加点を受ける。
        /// </summary>
        private bool OtherUsedAtAct(Resident r, int furniture)
        {
            for (var o = 0; o < _usingAtAct.Length; o++)
            {
                if (o != r.Id && _usingAtAct[o] == furniture) { return true; }
            }

            return false;
        }

        /// <summary>
        /// 行動を終える唯一の口：予約を全て返し、終えた記録を残す。最後までやったキューの行動はキューから除く
        /// （中断ではキューに残り、次の選び直しでまた先頭から始める）。
        /// </summary>
        internal void EndActivity(Resident r, ReasonKind reason)
        {
            var a = r.Activity ?? throw new InvalidOperationException("行動がありません");
            _reservations.ReleaseOwner(r.Id);
            r.Record(new LogEntry(Tick, true, a.Kind, a.Furniture, a.Seat, reason, r.NeedsSnapshot(), Array.Empty<Candidate>()));
            if (reason == ReasonKind.Completed && a.QueueEntry >= 0) { r.RemoveQueue(a.QueueEntry); }
            r.Activity = null;
            _events.Add(new LifeEvent(LifeEventKind.Ended, r.Id, a.Kind, a.Furniture, reason));
        }

        private void FinishDay()
        {
            var goals = AllGoalsMet;
            var zeroOk = ZeroTicksTotal <= Rules.ZeroLimit;
            var avgOk = NeedAverage >= Rules.ThreeStarAverage;
            Stars = (goals ? 1 : 0) + (zeroOk ? 1 : 0) + (avgOk ? 1 : 0);
            Outcome = goals && zeroOk ? DayOutcome.Won : DayOutcome.Lost;
            _events.Add(new LifeEvent(LifeEventKind.DayEnded, -1, ActionKind.Idle, -1, ReasonKind.DayEnded));
        }
    }
}
