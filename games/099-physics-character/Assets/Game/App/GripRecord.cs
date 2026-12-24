using System;

namespace Game.App
{
    /// <summary>通算記録。クリア回数と、ベストタイム（0 は未記録）。1 回のクリアの差分にも同じ型を使う。</summary>
    public readonly struct GripRecord
    {
        public GripRecord(int clears, int bestTicks)
        {
            Clears = clears;
            BestTicks = bestTicks;
        }

        public int Clears { get; }

        public int BestTicks { get; }

        /// <summary>1 回のクリアの差分。0 は未記録を表すので、タイムは 1 以上にする。</summary>
        public static GripRecord OfClear(long elapsedTicks) =>
            new(1, (int)Math.Clamp(elapsedTicks, 1, int.MaxValue));

        /// <summary>回数は上限で止まる足し算、タイムは未記録を除いた小さい方。順序と括り方に依らない。</summary>
        public static GripRecord Merge(GripRecord a, GripRecord b) => new(
            (int)Math.Min(SaveCodec.MaxValue, (long)a.Clears + b.Clears),
            a.BestTicks == 0 ? b.BestTicks
            : b.BestTicks == 0 ? a.BestTicks
            : Math.Min(a.BestTicks, b.BestTicks));
    }
}
