using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合：4 人が手番の並びの順に、ラウンドごとに 1 手番ずつ。命令（<see cref="Roll"/>）は 1 手番を一度に解決し、
    /// 起きたことを出来事の列（<see cref="Events"/>）に残す。画面は列を Tick で再生して駒を 1 マスずつ動かす。
    /// 乱数は（シード, ラウンドと座席, 用途）から毎回派生するので、状態に乱数の内部状態を持たない。
    /// </summary>
    public sealed class PartyMatch
    {
        internal const int PurposeDice = 1;

        internal const int PurposeEvent = 2;

        internal const int PurposeOrder = 3;

        private readonly PartyConfig _config;

        private readonly int[] _order;

        private readonly int[] _square;

        private readonly int[] _coins;

        private readonly int[] _laps;

        private readonly bool[] _resting;

        private readonly List<PartyEvent> _events;

        private readonly IReadOnlyList<PartyEvent> _eventsView;

        private PartyMatch(PartyConfig config, BoardLayout board, int seed)
        {
            _config = config;
            Board = board;
            Seed = seed;
            _order = DrawOrder(seed);
            _square = new int[PartyConfig.Players];
            _coins = new int[PartyConfig.Players];
            _laps = new int[PartyConfig.Players];
            _resting = new bool[PartyConfig.Players];
            for (var s = 0; s < PartyConfig.Players; s++) { _coins[s] = config.StartCoins; }
            _events = new List<PartyEvent> { new(PartyEventKind.RoundStarted, -1, 0) };
            _eventsView = _events.AsReadOnly();
        }

        private PartyMatch(PartyMatch source)
        {
            _config = source._config;
            Board = source.Board;
            Seed = source.Seed;
            _order = (int[])source._order.Clone();
            _square = (int[])source._square.Clone();
            _coins = (int[])source._coins.Clone();
            _laps = (int[])source._laps.Clone();
            _resting = (bool[])source._resting.Clone();
            _events = new List<PartyEvent>(source._events);
            _eventsView = _events.AsReadOnly();
            Round = source.Round;
            TurnIndex = source.TurnIndex;
            Status = source.Status;
        }

        public BoardLayout Board { get; }

        public int Seed { get; }

        /// <summary>設定の写し（試合の中の設定は書き換えられない）。</summary>
        public PartyConfig Config => _config.Copy();

        public int Rounds => _config.Rounds;

        public MatchStatus Status { get; private set; }

        /// <summary>今のラウンド（0 から）。終わったら <see cref="Rounds"/>。</summary>
        public int Round { get; private set; }

        /// <summary>手番の並びの中の今の位置（0〜3）。</summary>
        public int TurnIndex { get; private set; }

        /// <summary>今の手番の座席。終わっていたら -1。</summary>
        public int CurrentSeat => Status == MatchStatus.Running ? _order[TurnIndex] : -1;

        /// <summary>直前の命令（作った直後は試合の始め）で起きた出来事。次の命令で作り直される。</summary>
        public IReadOnlyList<PartyEvent> Events => _eventsView;

        public static PartyMatch Create(PartyConfig config, BoardLayout board, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var copy = config.Copy();
            copy.Validate(board);
            return new PartyMatch(copy, board, seed);
        }

        /// <summary>手番の並びの index 番目の座席。</summary>
        public int OrderAt(int index) => _order[index];

        public PlayerState Player(int seat) => new(_square[seat], _coins[seat], _laps[seat], _resting[seat]);

        public PartyMatch Clone() => new(this);

        /// <summary>命令を受け付けるか。拒否の理由の判定は <see cref="Roll"/> と同じ。</summary>
        public TurnResult Check(int seat, DieKind kind)
        {
            if (Status == MatchStatus.Finished) { return TurnResult.Finished; }
            if (seat < 0 || seat >= PartyConfig.Players) { return TurnResult.UnknownSeat; }
            if (seat != CurrentSeat) { return TurnResult.NotYourTurn; }
            if (!Dice.IsDefined(kind)) { return TurnResult.UnknownDie; }
            return TurnResult.Done;
        }

        /// <summary>サイコロを振って 1 手番を解決する。続く人の休みも飛ばして、次に振る人の番まで進める。</summary>
        public TurnResult Roll(int seat, DieKind kind)
        {
            var result = Check(seat, kind);
            if (result != TurnResult.Done) { return result; }
            Resolve(seat, kind, Dice.Face(kind, DiceRandom(seat)));
            return TurnResult.Done;
        }

        /// <summary>テスト用：その座席が今のラウンドで振ったら出る目（乱数の消費なし）。CPU に先の目を読ませないよう公開しない。</summary>
        internal int PeekFace(int seat, DieKind kind) => Dice.Face(kind, DiceRandom(seat));

        /// <summary>テスト用：出目を決めて振る。</summary>
        internal TurnResult RollFace(int seat, DieKind kind, int face)
        {
            var result = Check(seat, kind);
            if (result != TurnResult.Done) { return result; }
            if (face < 1 || face > Dice.Faces(kind)) { throw new ArgumentOutOfRangeException(nameof(face)); }
            Resolve(seat, kind, face);
            return TurnResult.Done;
        }

        /// <summary>テスト用：1 人の状態を置く。</summary>
        internal void Place(int seat, int square, int coins, int laps = 0, bool resting = false)
        {
            if (square < 0 || square >= Board.Count) { throw new ArgumentOutOfRangeException(nameof(square)); }
            if (coins < 0 || coins > _config.MaxCoins) { throw new ArgumentOutOfRangeException(nameof(coins)); }
            _square[seat] = square;
            _coins[seat] = coins;
            _laps[seat] = laps;
            _resting[seat] = resting;
        }

        /// <summary>
        /// 順位（座席ごと、1 から）。コインの多い順、同じなら周回数の多い順、それも同じなら同順位（1・1・3・4 位）。
        /// 試合の途中でも今の値で数える。
        /// </summary>
        public IReadOnlyList<int> Ranks()
        {
            var ranks = new int[PartyConfig.Players];
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                var rank = 1;
                for (var o = 0; o < PartyConfig.Players; o++)
                {
                    if (Ahead(o, s)) { rank++; }
                }

                ranks[s] = rank;
            }

            return Array.AsReadOnly(ranks);
        }

        /// <summary>以後の進み方を決める全ての状態と、設定・盤の指紋のハッシュ。</summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(Seed);
            _config.MixInto(ref hash);
            Board.MixInto(ref hash);
            hash.Mix((int)Status);
            hash.Mix(Round);
            hash.Mix(TurnIndex);
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                hash.Mix(_order[s]);
                hash.Mix(_square[s]);
                hash.Mix(_coins[s]);
                hash.Mix(_laps[s]);
                hash.Mix(_resting[s]);
            }

            return hash.Value;
        }

        internal static int[] DrawOrder(int seed)
        {
            var order = new int[PartyConfig.Players];
            for (var i = 0; i < order.Length; i++) { order[i] = i; }
            var random = RandomSeries.Derive(seed, 0, PurposeOrder);
            for (var i = order.Length - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            return order;
        }

        private int Node(int seat) => (Round * PartyConfig.Players) + seat;

        private uint DiceRandom(int seat) => RandomSeries.Derive(Seed, Node(seat), PurposeDice).NextUInt();

        private bool Ahead(int other, int seat) =>
            _coins[other] > _coins[seat] || (_coins[other] == _coins[seat] && _laps[other] > _laps[seat]);

        private void Resolve(int seat, DieKind kind, int face)
        {
            _events.Clear();
            _events.Add(new PartyEvent(PartyEventKind.Rolled, seat, face, (int)kind));
            for (var step = 1; step <= face; step++)
            {
                _square[seat] = Board.Ahead(_square[seat], 1);
                _events.Add(new PartyEvent(PartyEventKind.Stepped, seat, _square[seat]));
                if (_square[seat] == 0 && step < face)
                {
                    _laps[seat]++;
                    _events.Add(new PartyEvent(PartyEventKind.PassedStart, seat, _laps[seat]));
                    AddCoins(seat, _config.LapBonus);
                }
            }

            Land(seat);
            EndTurn();
        }

        /// <summary>止まったマスのイベントを 1 回だけ解決する。イベントで移った先では何も起こさない。</summary>
        private void Land(int seat)
        {
            var square = _square[seat];
            var kind = Board.KindAt(square);
            _events.Add(new PartyEvent(PartyEventKind.Landed, seat, square, (int)kind));
            var random = RandomSeries.Derive(Seed, Node(seat), PurposeEvent);
            switch (kind)
            {
                case SquareKind.Start:
                    _laps[seat]++;
                    _events.Add(new PartyEvent(PartyEventKind.Goal, seat, _laps[seat]));
                    AddCoins(seat, _config.GoalBonus);
                    break;
                case SquareKind.Blue:
                    AddCoins(seat, _config.BlueCoins);
                    break;
                case SquareKind.Red:
                    AddCoins(seat, -(long)_config.RedCoins);
                    break;
                case SquareKind.Lucky:
                    AddCoins(seat, random.Range(_config.LuckyMin, _config.LuckyMax));
                    break;
                case SquareKind.Forward:
                    MoveTo(seat, Board.Ahead(square, _config.ForwardSteps));
                    break;
                case SquareKind.Back:
                    MoveTo(seat, Board.Behind(square, _config.BackSteps));
                    break;
                case SquareKind.Swap:
                    var pick = random.Next(PartyConfig.Players - 1);
                    var other = pick >= seat ? pick + 1 : pick;
                    (_square[seat], _square[other]) = (_square[other], _square[seat]);
                    _events.Add(new PartyEvent(PartyEventKind.Swapped, seat, other, _square[seat]));
                    break;
                case SquareKind.Donate:
                    for (var other2 = 0; other2 < PartyConfig.Players; other2++)
                    {
                        if (other2 != seat) { Transfer(seat, other2, _config.DonateCoins); }
                    }

                    break;
                case SquareKind.Rest:
                    _resting[seat] = true;
                    _events.Add(new PartyEvent(PartyEventKind.RestSet, seat));
                    break;
                default:
                    throw new InvalidOperationException($"知らないマスの種類 {kind}。");
            }
        }

        private void MoveTo(int seat, int square)
        {
            var from = _square[seat];
            _square[seat] = square;
            _events.Add(new PartyEvent(PartyEventKind.Moved, seat, square, from));
        }

        /// <summary>コインを増減する。0〜上限で切り詰め、実際の増減を出来事に残す。</summary>
        private void AddCoins(int seat, long delta)
        {
            var next = Math.Max(0L, Math.Min((long)_config.MaxCoins, _coins[seat] + delta));
            var actual = (int)(next - _coins[seat]);
            _coins[seat] = (int)next;
            _events.Add(new PartyEvent(PartyEventKind.CoinsChanged, seat, actual, _coins[seat]));
        }

        /// <summary>払う人の持っている分・受け取る人の上限までの空きで切り詰めて移す（払った額 ＝ 受け取った額）。</summary>
        private void Transfer(int from, int to, int amount)
        {
            var moved = Math.Min(amount, Math.Min(_coins[from], _config.MaxCoins - _coins[to]));
            AddCoins(from, -(long)moved);
            AddCoins(to, moved);
        }

        /// <summary>手番を次へ。ラウンドの区切り・終わり・休みの人の飛ばしもここで行う。</summary>
        private void EndTurn()
        {
            while (true)
            {
                TurnIndex++;
                if (TurnIndex == PartyConfig.Players)
                {
                    TurnIndex = 0;
                    Round++;
                    if (Round == _config.Rounds)
                    {
                        Status = MatchStatus.Finished;
                        _events.Add(new PartyEvent(PartyEventKind.Finished, -1));
                        return;
                    }

                    _events.Add(new PartyEvent(PartyEventKind.RoundStarted, -1, Round));
                }

                var seat = _order[TurnIndex];
                if (!_resting[seat]) { return; }
                _resting[seat] = false;
                _events.Add(new PartyEvent(PartyEventKind.Rested, seat));
            }
        }
    }
}
