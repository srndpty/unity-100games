using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>指示を受け付けない理由。拒否は状態を変えない。</summary>
    public enum Rejection
    {
        None = 0,
        GameOver,
        InvalidValue,
        NoUnits,
        TooManyUnits,
        DuplicateUnit,
        NoSuchUnit,
        NotYours,
        NotWorker,
        NoSuchTarget,
        InvalidTarget,
        OutOfMap,
        BadSite,
        NotEnoughResources,
        CannotBuild,
        NoSuchBuilding,
        NotComplete,
        AlreadyComplete,
        CannotTrain,
        QueueFull,

        /// <summary>その建物に、その番号の予約がない（完成した・取り消した）。</summary>
        NoSuchEntry,

        /// <summary>陣営の建物（基礎を含む）が上限の数に達している。</summary>
        BuildingLimit,

        /// <summary>敵のユニットがいる場所には基礎を置けない。</summary>
        Occupied,

        /// <summary>目標へ行けない（採掘・建設の実行の失敗）。</summary>
        Unreachable,
    }

    /// <summary>移動の指示を終えた理由。</summary>
    public enum ArrivalReason
    {
        /// <summary>目標の点に着いた（体の半径以内）。</summary>
        Reached = 0,

        /// <summary>目標へは行けず、行ける中で最も近い所で止まった。</summary>
        NearestReachable,

        /// <summary>経路はあったが、ほかのユニットに阻まれて目標の手前で止まった。</summary>
        Blocked,
    }

    public enum CommandKind
    {
        Move = 0,
        AttackMove,
        Attack,
        Gather,
        Build,
        Resume,
        Stop,
        Train,
        CancelTrain,
        CancelFoundation,
    }

    /// <summary>
    /// 陣営が出す指示（人間・CPU・操縦役が同じ形で使う）。<see cref="Match.Issue"/> が受付で検証し、ユニットごとの <see cref="Order"/> に変える。
    /// </summary>
    public sealed class Command
    {
        /// <summary>1 つの指示で動かせるユニットの数の上限。</summary>
        public const int MaxUnits = 200;

        private Command(CommandKind kind, IReadOnlyList<int> units, Vec2i point = default, int target = -1, BuildingKind building = BuildingKind.Base, int cellX = 0, int cellY = 0, UnitKind unit = UnitKind.Worker, int slot = 0)
        {
            Kind = kind;
            Units = units;
            Point = point;
            Target = target;
            Building = building;
            CellX = cellX;
            CellY = cellY;
            Unit = unit;
            Slot = slot;
        }

        public CommandKind Kind { get; }

        public IReadOnlyList<int> Units { get; }

        public Vec2i Point { get; }

        public int Target { get; }

        public BuildingKind Building { get; }

        public int CellX { get; }

        public int CellY { get; }

        public UnitKind Unit { get; }

        /// <summary>取り消す予約の番号。</summary>
        public int Slot { get; }

        private static ReadOnlyCollection<int> Copy(IEnumerable<int> units)
        {
            if (units == null) { throw new ArgumentNullException(nameof(units)); }
            return new ReadOnlyCollection<int>(new List<int>(units));
        }

        private static readonly IReadOnlyList<int> _none = new ReadOnlyCollection<int>(Array.Empty<int>());

        public static Command Move(IEnumerable<int> units, Vec2i point) => new(CommandKind.Move, Copy(units), point);

        public static Command AttackMove(IEnumerable<int> units, Vec2i point) => new(CommandKind.AttackMove, Copy(units), point);

        public static Command Attack(IEnumerable<int> units, int target) => new(CommandKind.Attack, Copy(units), target: target);

        public static Command Gather(IEnumerable<int> units, int node) => new(CommandKind.Gather, Copy(units), target: node);

        /// <summary>作業員 1 人に、建物の左下のマスを指定して建てさせる。</summary>
        public static Command Build(int worker, BuildingKind kind, int cellX, int cellY) => new(CommandKind.Build, Copy(new[] { worker }), building: kind, cellX: cellX, cellY: cellY);

        /// <summary>未完成の基礎の建設を続ける。</summary>
        public static Command Resume(IEnumerable<int> units, int foundation) => new(CommandKind.Resume, Copy(units), target: foundation);

        public static Command Stop(IEnumerable<int> units) => new(CommandKind.Stop, Copy(units));

        public static Command Train(int building, UnitKind kind) => new(CommandKind.Train, _none, target: building, unit: kind);

        /// <summary>生産の予約を、予約の番号（<see cref="Production.EntryId"/>）で取り消す。</summary>
        public static Command CancelTrain(int building, int entryId) => new(CommandKind.CancelTrain, _none, target: building, slot: entryId);

        public static Command CancelFoundation(int foundation) => new(CommandKind.CancelFoundation, _none, target: foundation);

        public override string ToString() => $"{Kind}([{string.Join(",", Units)}], {Point}, {Target}, {Building}, {CellX}, {CellY}, {Unit}, {Slot})";
    }

    public enum GameEventKind
    {
        /// <summary>生産を予約した（Amount は払った鉱石、Other は木材）。</summary>
        Queued,

        /// <summary>生産の予約を取り消した（返した費用）。</summary>
        QueueCanceled,

        /// <summary>先頭が完成したが出られない（待ち始めた Tick だけ。Amount は種類、Other は <see cref="QueueBlock"/>）。</summary>
        QueueBlocked,

        Trained,

        /// <summary>基礎を置いた（建設費を払った。Amount は鉱石、Other は木材）。</summary>
        FoundationPlaced,

        /// <summary>基礎を置けなかった（Rejection に理由）。</summary>
        BuildFailed,

        FoundationCanceled,
        Completed,

        /// <summary>資源を掘った（Amount は量）。</summary>
        Mined,

        Depleted,

        /// <summary>資源を納めた（Amount は量）。</summary>
        Deposited,

        /// <summary>攻撃した（Unit が攻め手、Target が相手、Amount がダメージ）。</summary>
        Attacked,

        UnitKilled,
        BuildingDestroyed,

        /// <summary>移動の指示を終えた（Other は <see cref="ArrivalReason"/>）。</summary>
        Arrived,

        /// <summary>採掘・建設の続きが目標へ行けずに終わった（Amount は <see cref="OrderKind"/>、Rejection は理由）。</summary>
        JobFailed,

        GameOver,
    }

    /// <summary>出来事（表示・音・テスト用）。</summary>
    public readonly struct GameEvent
    {
        public GameEvent(GameEventKind kind, int side, int unit = -1, int target = -1, int amount = 0, int other = 0, Rejection rejection = Rejection.None, long job = 0)
        {
            Kind = kind;
            Side = side;
            Unit = unit;
            Target = target;
            Amount = amount;
            Other = other;
            Rejection = rejection;
            Job = job;
        }

        public GameEventKind Kind { get; }

        public int Side { get; }

        public int Unit { get; }

        public int Target { get; }

        public int Amount { get; }

        public int Other { get; }

        public Rejection Rejection { get; }

        /// <summary>出来事を起こした実行状態の番号（ユニットの出来事だけ）。</summary>
        public long Job { get; }

        public override string ToString() => $"{Kind}(陣営 {Side}, ユニット {Unit}, 相手 {Target}, {Amount}, {Other}, {Rejection}, Job {Job})";
    }
}
