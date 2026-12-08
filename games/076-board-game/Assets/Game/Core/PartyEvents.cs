namespace Game.Core
{
    /// <summary>試合の状態。</summary>
    public enum MatchStatus
    {
        Running,

        /// <summary>全てのラウンドを終えて順位が確定した。</summary>
        Finished,
    }

    /// <summary>手番の命令の結果。Done 以外は拒否で、状態・乱数・出来事・ハッシュを変えない。</summary>
    public enum TurnResult
    {
        Done,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>座席の番号が 0〜3 でない。</summary>
        UnknownSeat,

        /// <summary>その座席の手番ではない。</summary>
        NotYourTurn,

        /// <summary>サイコロの種類が不正。</summary>
        UnknownDie,
    }

    /// <summary>出来事の種類。Seat は誰の出来事か（試合全体の出来事は -1）。</summary>
    public enum PartyEventKind
    {
        /// <summary>ラウンドが始まった（Value ＝ ラウンド、0 から）。</summary>
        RoundStarted,

        /// <summary>サイコロを振った（Value ＝ 出目、Extra ＝ <see cref="DieKind"/>）。</summary>
        Rolled,

        /// <summary>1 マス進んだ（Value ＝ 着いたマス）。</summary>
        Stepped,

        /// <summary>スタートを通過した（Value ＝ 通過後の周回数）。報酬は続く <see cref="CoinsChanged"/>。</summary>
        PassedStart,

        /// <summary>止まった（Value ＝ マス、Extra ＝ <see cref="SquareKind"/>）。1 手番に 1 回だけ。</summary>
        Landed,

        /// <summary>スタートにちょうど止まった（Value ＝ 周回数）。報酬は続く <see cref="CoinsChanged"/>。</summary>
        Goal,

        /// <summary>コインが変わった（Value ＝ 実際の増減、Extra ＝ 変わった後の枚数）。範囲で切り詰めた後の値。</summary>
        CoinsChanged,

        /// <summary>イベントで移った（Value ＝ 移った先のマス、Extra ＝ 元のマス）。移った先では何も起きない。</summary>
        Moved,

        /// <summary>位置を入れ替えた（Value ＝ 相手の座席、Extra ＝ 自分の新しいマス）。</summary>
        Swapped,

        /// <summary>次の手番の休みが付いた。</summary>
        RestSet,

        /// <summary>休みで手番を飛ばした。</summary>
        Rested,

        /// <summary>全てのラウンドが終わった（Seat ＝ -1）。</summary>
        Finished,
    }

    /// <summary>1 つの出来事。命令ごとに作り直される列（<see cref="PartyMatch.Events"/>）に並ぶ。</summary>
    public readonly struct PartyEvent
    {
        public PartyEvent(PartyEventKind kind, int seat, int value = 0, int extra = 0)
        {
            Kind = kind;
            Seat = seat;
            Value = value;
            Extra = extra;
        }

        public PartyEventKind Kind { get; }

        public int Seat { get; }

        public int Value { get; }

        public int Extra { get; }

        public override string ToString() => $"{Kind}(座席 {Seat}, {Value}, {Extra})";
    }

    /// <summary>1 人の状態の写し。</summary>
    public readonly struct PlayerState
    {
        public PlayerState(int square, int coins, int laps, bool resting)
        {
            Square = square;
            Coins = coins;
            Laps = laps;
            Resting = resting;
        }

        public int Square { get; }

        public int Coins { get; }

        /// <summary>周回数（スタートの通過とゴールの報酬を受けた回数）。</summary>
        public int Laps { get; }

        /// <summary>次の手番を休む。</summary>
        public bool Resting { get; }
    }
}
