using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面に描く盤の状態。Core の試合は 1 手番を一度に解決するので、画面は出来事を 1 つずつ当ててこの写しを進める（044 の卓）。
    /// 演出を全て当て終えたら Core の状態と一致する（<see cref="Matches"/>、Flow が手番ごとに確かめる）。
    /// </summary>
    public sealed class BoardView
    {
        private readonly int[] _square = new int[PartyConfig.Players];
        private readonly int[] _coins = new int[PartyConfig.Players];
        private readonly int[] _laps = new int[PartyConfig.Players];
        private readonly bool[] _resting = new bool[PartyConfig.Players];

        /// <summary>表示しているラウンド（0 から）。</summary>
        public int Round { get; private set; }

        /// <summary>最後に振った人（まだなら -1）。</summary>
        public int Mover { get; private set; } = -1;

        /// <summary>最後の出目（まだなら 0）。</summary>
        public int Face { get; private set; }

        public DieKind Die { get; private set; }

        /// <summary>最後に止まったマス（その手番の間だけ。なければ -1）。</summary>
        public int LandedSquare { get; private set; } = -1;

        public bool Finished { get; private set; }

        /// <summary>出来事を当てるたびに進む版（描画のキャッシュの鍵）。</summary>
        public int Version { get; private set; }

        public int SquareOf(int seat) => _square[seat];

        public int CoinsOf(int seat) => _coins[seat];

        public int LapsOf(int seat) => _laps[seat];

        public bool RestingOf(int seat) => _resting[seat];

        /// <summary>試合の始めの状態にする（出来事を当てる前）。</summary>
        public void Reset(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                var p = match.Player(s);
                _square[s] = p.Square;
                _coins[s] = p.Coins;
                _laps[s] = p.Laps;
                _resting[s] = p.Resting;
            }

            Round = 0;
            Mover = -1;
            Face = 0;
            Die = DieKind.Normal;
            LandedSquare = -1;
            Finished = false;
            Version++;
        }

        public void Apply(PartyEvent e)
        {
            switch (e.Kind)
            {
                case PartyEventKind.RoundStarted:
                    Round = e.Value;
                    break;
                case PartyEventKind.Rolled:
                    Mover = e.Seat;
                    Face = e.Value;
                    Die = (DieKind)e.Extra;
                    LandedSquare = -1;
                    break;
                case PartyEventKind.Stepped:
                    _square[e.Seat] = e.Value;
                    break;
                case PartyEventKind.PassedStart:
                case PartyEventKind.Goal:
                    _laps[e.Seat] = e.Value;
                    break;
                case PartyEventKind.Landed:
                    LandedSquare = e.Value;
                    break;
                case PartyEventKind.CoinsChanged:
                    _coins[e.Seat] = e.Extra;
                    break;
                case PartyEventKind.Moved:
                    _square[e.Seat] = e.Value;
                    break;
                case PartyEventKind.Swapped:
                    _square[e.Value] = _square[e.Seat];
                    _square[e.Seat] = e.Extra;
                    break;
                case PartyEventKind.RestSet:
                    _resting[e.Seat] = true;
                    break;
                case PartyEventKind.Rested:
                    _resting[e.Seat] = false;
                    break;
                case PartyEventKind.Finished:
                    Finished = true;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e), e.Kind, "未定義の出来事です。");
            }

            Version++;
        }

        /// <summary>
        /// ラウンドと全ての人の位置・コイン・周回・休みが試合と同じか。終わった試合はラウンドを最後のラウンドのまま見せる
        /// （Core は終わると <see cref="PartyMatch.Rounds"/> まで数えるが、次のラウンドの始まりの出来事は出さない）。
        /// </summary>
        public bool Matches(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var finished = match.Status == MatchStatus.Finished;
            if (Round != (finished ? match.Rounds - 1 : match.Round)) { return false; }
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                var p = match.Player(s);
                if (p.Square != _square[s] || p.Coins != _coins[s] || p.Laps != _laps[s] || p.Resting != _resting[s]) { return false; }
            }

            return Finished == finished;
        }
    }
}
