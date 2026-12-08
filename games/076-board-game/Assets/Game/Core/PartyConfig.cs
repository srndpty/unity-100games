using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合の設定。コイン・マス・ラウンドは全て整数。人数は 4 人で固定（<see cref="Players"/>）。
    /// 検証（<see cref="Validate"/>）は和を long で数え、盤と合わせて「1 回の移動で 1 周しない」も確かめる。
    /// </summary>
    [Serializable]
    public sealed class PartyConfig
    {
        public const int Players = 4;

        public const int MaxRounds = 99;

        /// <summary>コインの上限（<see cref="MaxCoins"/>）に設定できる最大。</summary>
        public const int CoinCeiling = 1_000_000;

        public int Rounds = 10;

        public int StartCoins = 10;

        /// <summary>持てるコインの上限。増える分はここで飽和する。</summary>
        public int MaxCoins = 999;

        /// <summary>スタートを通過したときの報酬。</summary>
        public int LapBonus = 5;

        /// <summary>スタートにちょうど止まったときの報酬（通過の報酬は重ねない）。</summary>
        public int GoalBonus = 10;

        public int BlueCoins = 3;

        public int RedCoins = 3;

        public int LuckyMin = 1;

        public int LuckyMax = 6;

        public int ForwardSteps = 3;

        public int BackSteps = 3;

        /// <summary>寄付で他の 1 人に払う枚数。</summary>
        public int DonateCoins = 1;

        public PartyConfig Copy() => (PartyConfig)MemberwiseClone();

        /// <summary>
        /// 範囲を盤と合わせて検証する。満たさなければ理由付きの例外。
        /// 報酬・量は上限（<see cref="MaxCoins"/>）を超えてもよい（増える分は上限で飽和し、増減は long で計算してから範囲に戻す）。
        /// </summary>
        public void Validate(BoardLayout board)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            Require(Rounds, 1, MaxRounds, nameof(Rounds));
            Require(MaxCoins, 1, CoinCeiling, nameof(MaxCoins));
            Require(StartCoins, 0, MaxCoins, nameof(StartCoins));
            Require(LapBonus, 0, CoinCeiling, nameof(LapBonus));
            Require(GoalBonus, 0, CoinCeiling, nameof(GoalBonus));
            Require(BlueCoins, 0, CoinCeiling, nameof(BlueCoins));
            Require(RedCoins, 0, CoinCeiling, nameof(RedCoins));
            Require(LuckyMin, 0, CoinCeiling, nameof(LuckyMin));
            Require(LuckyMax, LuckyMin, CoinCeiling, nameof(LuckyMax));
            Require(DonateCoins, 0, CoinCeiling, nameof(DonateCoins));

            // 1 回の移動（サイコロ・進む・戻る）がマスの数より小さければ、1 回で 1 周しない（通過の報酬は 1 回の移動で高々 1 回）。
            var longestMove = board.Count - 1;
            if (Dice.MaxFace >= board.Count) { throw new ArgumentException($"サイコロの最大 {Dice.MaxFace} がマスの数 {board.Count} 以上です。"); }
            Require(ForwardSteps, 1, longestMove, nameof(ForwardSteps));
            Require(BackSteps, 1, longestMove, nameof(BackSteps));
        }

        /// <summary>全ての値を混ぜる（試合の指紋）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(Rounds);
            hash.Mix(StartCoins);
            hash.Mix(MaxCoins);
            hash.Mix(LapBonus);
            hash.Mix(GoalBonus);
            hash.Mix(BlueCoins);
            hash.Mix(RedCoins);
            hash.Mix(LuckyMin);
            hash.Mix(LuckyMax);
            hash.Mix(ForwardSteps);
            hash.Mix(BackSteps);
            hash.Mix(DonateCoins);
        }

        private static void Require(long value, long min, long max, string name)
        {
            if (value < min || value > max) { throw new ArgumentException($"{name} は {min}〜{max}（{value}）。"); }
        }
    }
}
