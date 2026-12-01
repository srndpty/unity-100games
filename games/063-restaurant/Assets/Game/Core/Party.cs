namespace Game.Core
{
    /// <summary>客の組の状態（FSM）。</summary>
    public enum PartyState
    {
        /// <summary>入口の行列で待つ（待ち状態）。</summary>
        Queued,

        /// <summary>給仕に案内されて席へ向かう。</summary>
        Escorted,

        /// <summary>着席してメニューを見る。</summary>
        Browsing,

        /// <summary>注文を取りに来るのを待つ（待ち状態）。</summary>
        WaitingOrder,

        /// <summary>料理を待つ（待ち状態）。</summary>
        WaitingFood,

        /// <summary>食べている。</summary>
        Eating,

        /// <summary>会計を待つ（待ち状態）。</summary>
        WaitingCheck,

        /// <summary>払って帰った。</summary>
        Paid,

        /// <summary>満足度が 0 になって払わずに帰った。</summary>
        Angry,

        /// <summary>閉店の上限を過ぎて払わずに帰った。</summary>
        ClosedOut,
    }

    /// <summary>組の料理の状態。料理は組の番号で識別する。</summary>
    public enum DishState
    {
        None,

        /// <summary>注文票が料理人の列にある。</summary>
        Ticketed,

        Cooking,

        /// <summary>料理口に出ている。</summary>
        OnPass,

        /// <summary>給仕が持っている。</summary>
        Carried,

        Served,

        /// <summary>客が帰って捨てた。</summary>
        Discarded,
    }

    /// <summary>客の 1 組。値は <see cref="Day"/> だけが変える。</summary>
    public sealed class Party
    {
        internal Party(int id, Arrival arrival)
        {
            Id = id;
            Kind = arrival.Kind;
            Size = arrival.Size;
            ArrivedTick = arrival.Tick;
            Satisfaction = DinerConfig.MaxSatisfaction;
            Table = -1;
        }

        public int Id { get; }

        public CustomerKind Kind { get; }

        public int Size { get; }

        public int ArrivedTick { get; }

        public PartyState State { get; internal set; }

        /// <summary>満足度（0〜100）。待ち状態の猶予を過ぎると下がる。</summary>
        public int Satisfaction { get; internal set; }

        /// <summary>今の待ち状態に入ってからの Tick（待ち状態でなければ 0）。</summary>
        public int WaitedTicks { get; internal set; }

        /// <summary>検討・食事の残り Tick。</summary>
        public int TimerTicks { get; internal set; }

        /// <summary>座った席（座る前は -1）。帰った後も記録として残る。</summary>
        public int Table { get; internal set; }

        public DishState Dish { get; internal set; }

        /// <summary>払った額（代金 ＋ チップ）。</summary>
        public long Payment { get; internal set; }

        public bool IsInside => State <= PartyState.WaitingCheck;

        public bool IsWaiting => IsWaitingState(State);

        public static bool IsWaitingState(PartyState state) =>
            state == PartyState.Queued || state == PartyState.WaitingOrder || state == PartyState.WaitingFood || state == PartyState.WaitingCheck;

        internal Party Copy() => (Party)MemberwiseClone();
    }
}
