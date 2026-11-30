using System;

namespace Game.Core
{
    /// <summary>給仕の作業の種類。</summary>
    public enum TaskKind
    {
        /// <summary>行列の組を席へ案内する（案内の位置 → 席）。</summary>
        Seat,

        /// <summary>注文を取る（席）。注文票は端末で料理人へ送る。</summary>
        TakeOrder,

        /// <summary>料理口の料理を受け取って配膳する（料理口 → 席）。</summary>
        Serve,

        /// <summary>会計（席）。</summary>
        Checkout,

        /// <summary>片付け（席 → 返却口）。</summary>
        Clear,
    }

    /// <summary>予約・取り消し・実行の拒否と失効の理由。</summary>
    public enum Refusal
    {
        None,
        Closed,
        QueueFull,
        NoSuchParty,
        NoSuchTable,
        NoSuchTask,
        TooLarge,
        TableNotClean,
        PartyNotQueued,
        AlreadyReserved,
        NotWaitingOrder,
        NotReady,
        NotWaitingFood,
        NotWaitingCheck,
        NotDirty,
        TaskLocked,
        NothingToDo,

        /// <summary>対象の組が帰った（作業の失効の理由）。</summary>
        PartyLeft,

        /// <summary>クリックした時に見えていた対象が、当てるまでに変わった（別の対象へ読み替えない）。</summary>
        TargetChanged,
    }

    /// <summary>予約の依頼。<see cref="Party"/> と <see cref="Table"/> は種類ごとに使う方だけ意味を持つ（Clear は Party = -1）。</summary>
    public readonly struct TaskRequest : IEquatable<TaskRequest>
    {
        public TaskRequest(TaskKind kind, int party, int table)
        {
            Kind = kind;
            Party = party;
            Table = table;
        }

        public TaskKind Kind { get; }

        public int Party { get; }

        public int Table { get; }

        public bool Equals(TaskRequest other) => Kind == other.Kind && Party == other.Party && Table == other.Table;

        public override bool Equals(object? obj) => obj is TaskRequest other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Party, Table);

        public override string ToString() => $"{Kind}(組 {Party}, 席 {Table})";

        public static bool operator ==(TaskRequest left, TaskRequest right) => left.Equals(right);

        public static bool operator !=(TaskRequest left, TaskRequest right) => !left.Equals(right);
    }

    /// <summary>予約の結果。受け付けたら <see cref="TaskId"/> が作業の番号。</summary>
    public readonly struct Reservation
    {
        public Reservation(Refusal refusal, int taskId)
        {
            Refusal = refusal;
            TaskId = taskId;
        }

        public Refusal Refusal { get; }

        public int TaskId { get; }

        public bool Accepted => Refusal == Refusal.None;
    }

    /// <summary>予約の列の作業 1 つ。番号は 1 日の中で一意。</summary>
    public sealed class WaiterTask
    {
        internal WaiterTask(int id, TaskRequest request)
        {
            Id = id;
            Request = request;
        }

        public int Id { get; }

        public TaskRequest Request { get; }

        public TaskKind Kind => Request.Kind;

        public int Party => Request.Party;

        public int Table => Request.Table;

        /// <summary>次に行う段（0 始まり）。</summary>
        public int Step { get; internal set; }

        /// <summary>1 段でも効果を出したか。出した作業は取り消せない。</summary>
        public bool Started => Step > 0;

        public int StepCount => Kind == TaskKind.Seat || Kind == TaskKind.Serve || Kind == TaskKind.Clear ? 2 : 1;

        internal WaiterTask Copy() => (WaiterTask)MemberwiseClone();
    }

    /// <summary>給仕の手の物（手は 1 つ）。</summary>
    public enum HandKind
    {
        None,

        /// <summary>組の料理。</summary>
        Dish,

        /// <summary>席から下げた食器。</summary>
        Dishes,
    }
}
