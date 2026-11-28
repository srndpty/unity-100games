namespace Game.Core
{
    /// <summary>出来事の種類。</summary>
    public enum MatchEventKind
    {
        BombPlaced = 0,
        PlaceRejected,

        /// <summary>爆弾が爆発した。<see cref="MatchEvent.Cause"/> は導火線なら 0、連鎖なら元の爆弾の番号。</summary>
        Detonated,

        /// <summary>爆風が 1 マスに届いた（爆弾ごと・マスごと）。</summary>
        Flame,

        WallBroken,
        ItemBurned,
        ItemRevealed,
        ItemTaken,
        Down,
        Ended,
    }

    /// <summary>1 Tick の出来事。Tick の始めに消して、その Tick に起きた順に積む。</summary>
    public readonly struct MatchEvent
    {
        public MatchEvent(MatchEventKind kind, int seat = -1, int bombId = 0, int cell = -1, int cause = 0, int order = 0, Item item = Item.None, PlaceVerdict verdict = PlaceVerdict.None)
        {
            Kind = kind;
            Seat = seat;
            BombId = bombId;
            Cell = cell;
            Cause = cause;
            Order = order;
            Item = item;
            Verdict = verdict;
        }

        public MatchEventKind Kind { get; }

        public int Seat { get; }

        public int BombId { get; }

        public int Cell { get; }

        /// <summary>連鎖の元の爆弾の番号（導火線なら 0）。</summary>
        public int Cause { get; }

        /// <summary>この Tick の爆発の順番（1 から）。</summary>
        public int Order { get; }

        public Item Item { get; }

        public PlaceVerdict Verdict { get; }

        public override string ToString() => $"{Kind}(seat {Seat}, bomb {BombId}, cell {Cell}, cause {Cause}, order {Order}, {Item}, {Verdict})";
    }
}
