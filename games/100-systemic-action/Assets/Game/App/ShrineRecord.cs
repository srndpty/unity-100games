using System;

namespace Game.App
{
    /// <summary>通算記録。クリア回数と、使った解法のビット。1 回のクリアの差分にも同じ型を使う。</summary>
    public readonly struct ShrineRecord
    {
        private const int BridgeBit = 1;
        private const int FloatingPlankBit = 2;

        public ShrineRecord(int clears, int solutionMask)
        {
            Clears = clears;
            SolutionMask = solutionMask;
        }

        public int Clears { get; }

        public int SolutionMask { get; }

        /// <summary>1 回のクリアの差分。渡った足場が決まっていなければ、どの解法にも数えずに例外にする。</summary>
        public static ShrineRecord OfClear(CrossingRoute route) => new(1, route switch
        {
            CrossingRoute.Bridge => BridgeBit,
            CrossingRoute.FloatingPlank => FloatingPlankBit,
            _ => throw new ArgumentOutOfRangeException(nameof(route)),
        });

        /// <summary>
        /// 回数は上限で止まる足し算、解法は論理和。順序と括り方に依らない。
        /// 引数だけから決まり、例外を出さない（保存の受理が、合算の失敗で取り消されない）。
        /// </summary>
        public static ShrineRecord Merge(ShrineRecord a, ShrineRecord b) => new(
            (int)Math.Min(SaveCodec.MaxValue, (long)a.Clears + b.Clears),
            a.SolutionMask | b.SolutionMask);
    }
}
