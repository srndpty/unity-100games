using System;

namespace Game.App
{
    /// <summary>勝敗の数。通算にも、足していない差分（1 試合ぶん・逃していた数試合ぶん）にも使う。</summary>
    public readonly struct DeductionRecord
    {
        public DeductionRecord(int crewWins, int impostorWins)
        {
            CrewWins = crewWins;
            ImpostorWins = impostorWins;
        }

        public int CrewWins { get; }

        public int ImpostorWins { get; }

        /// <summary>足しても何も変わらない差分。</summary>
        public bool IsEmpty => CrewWins == 0 && ImpostorWins == 0;

        /// <summary>1 試合ぶんの差分。</summary>
        public static DeductionRecord OfMatch(bool crewWon) => crewWon ? new(1, 0) : new(0, 1);

        /// <summary>
        /// 陣営ごとに、上限で止まる足し算。0 以上の値なら順序と括り方に依らない。
        /// 引数だけから決まり、例外を出さない（保存の受理が、合算の失敗で取り消されない）。
        /// </summary>
        public static DeductionRecord Merge(DeductionRecord a, DeductionRecord b) =>
            new(Add(a.CrewWins, b.CrewWins), Add(a.ImpostorWins, b.ImpostorWins));

        private static int Add(int a, int b) => (int)Math.Clamp((long)a + b, 0, SaveCodec.MaxWins);
    }
}
