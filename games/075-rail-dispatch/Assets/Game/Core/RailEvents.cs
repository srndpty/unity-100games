namespace Game.Core
{
    /// <summary>試合の状態。</summary>
    public enum RunStatus
    {
        Running,

        /// <summary>全ての列車が退場した。</summary>
        Won,

        /// <summary>立ち往生（デッドロック）が起きた。</summary>
        Deadlock,

        /// <summary>打ち切り時刻を過ぎた。</summary>
        Timeout,
    }

    /// <summary>出来事の種類。</summary>
    public enum RailEventKind
    {
        /// <summary>列車が入線した（Value ＝ 境界の引き上げ線）。</summary>
        Entered,

        /// <summary>進路が設定された（Value ＝ 進路。予約から開通したら <see cref="RailEvent.FromBooking"/>）。</summary>
        RouteSet,

        /// <summary>行程を予約した（Value ＝ 行程）。</summary>
        Booked,

        /// <summary>設定済みの進路が取り消された（Value ＝ 進路）。</summary>
        RouteCancelled,

        /// <summary>予約が取り消された・置き換えられた・捨てられた（Value ＝ 行程）。</summary>
        BookingCancelled,

        /// <summary>最後尾が抜けてセクションが解放された（Value ＝ セクション）。</summary>
        Released,

        /// <summary>停車駅に着いた（Value ＝ 駅）。</summary>
        Arrived,

        /// <summary>折り返して向きを変えた（Value ＝ 駅）。</summary>
        Reversed,

        /// <summary>停車駅を発った（Value ＝ 駅）。</summary>
        Departed,

        /// <summary>境界から出た（Value ＝ 境界の引き上げ線）。</summary>
        Exited,

        /// <summary>立ち往生が起きた（Train ＝ -1）。</summary>
        Deadlock,

        /// <summary>打ち切り時刻を過ぎた（Train ＝ -1）。</summary>
        Timeout,

        /// <summary>全ての列車が退場した（Train ＝ -1）。</summary>
        Won,
    }

    /// <summary>1 Tick の出来事。次の Tick の始めに消える。</summary>
    public readonly struct RailEvent
    {
        public RailEvent(RailEventKind kind, int train, int value, bool fromBooking = false)
        {
            Kind = kind;
            Train = train;
            Value = value;
            FromBooking = fromBooking;
        }

        public RailEventKind Kind { get; }

        public int Train { get; }

        public int Value { get; }

        /// <summary>進路の設定が予約から開通したものか。</summary>
        public bool FromBooking { get; }

        public override string ToString() => $"{Kind}(列車 {Train}, {Value}{(FromBooking ? ", 予約から" : "")})";
    }

    /// <summary>進路の設定の結果。</summary>
    public enum RouteResult
    {
        /// <summary>設定した（全てのセクションを予約した）。</summary>
        Set,

        /// <summary>今は全てを開通できないので予約した（空いた Tick に一度に開通する）。</summary>
        Booked,

        /// <summary>急ぎ：空いている所まで開通し、残りを予約した。</summary>
        Advanced,

        NotRunning,

        UnknownRoute,

        UnknownItinerary,

        /// <summary>行程が列車の前の信号（道筋の終わり）から始まらない。</summary>
        NotAhead,

        /// <summary>始めの信号の手前に向かっている列車がいない。</summary>
        NoTrainApproaching,

        /// <summary>この信号からの進路が既に設定されている。</summary>
        AlreadySet,


        /// <summary>進路のセクションに他の列車がいる。</summary>
        Occupied,

        /// <summary>進路のセクションが他の列車に予約されている。</summary>
        Reserved,

        /// <summary>単線区間に反対向きの列車がいる・予約している。</summary>
        OpposingDirection,
    }

    /// <summary>進路の設定の答え。拒否なら <see cref="Section"/> が理由のセクション（なければ -1）。</summary>
    public readonly struct RouteAnswer
    {
        public RouteAnswer(RouteResult result, int section = -1, int train = -1)
        {
            Result = result;
            Section = section;
            Train = train;
        }

        public RouteResult Result { get; }

        public int Section { get; }

        /// <summary>設定なら対象の列車、競合・予約・急ぎなら相手の列車。なければ -1。</summary>
        public int Train { get; }

        public bool Accepted => Result == RouteResult.Set || Result == RouteResult.Booked || Result == RouteResult.Advanced;

        /// <summary>予約できる理由（今は他の列車のせいで設定できないだけ）。</summary>
        public bool IsConflict => Result == RouteResult.Occupied || Result == RouteResult.Reserved || Result == RouteResult.OpposingDirection;
    }

    /// <summary>取り消しの結果。</summary>
    public enum CancelResult
    {
        /// <summary>予約を取り消した。</summary>
        Booking,

        /// <summary>設定済みで列車がまだ入っていない進路を取り消した。</summary>
        Route,

        NotRunning,

        UnknownTrain,

        /// <summary>取り消すものがない。</summary>
        Nothing,
    }

    /// <summary>信号の現示。</summary>
    public enum Aspect
    {
        Stop,
        Proceed,
    }
}
