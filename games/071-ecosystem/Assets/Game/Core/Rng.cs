using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>乱数の用途。用途ごとに系列を分ける（015）。値は保存しないが、変えると系列が変わる。</summary>
    public enum Purpose
    {
        /// <summary>開始時の配置と初期値（番号は 0 固定の 1 系列）。</summary>
        Placement = 1,

        /// <summary>開始時の草の量（番号はマス）。</summary>
        InitialGrass = 2,

        /// <summary>草の芽吹き（番号はマス）。</summary>
        Sprout = 3,

        /// <summary>移動の同点・徘徊（番号は個体 ID）。</summary>
        Move = 4,

        /// <summary>捕食の獲物の選び方と成否（番号は肉食の ID）。</summary>
        Hunt = 5,

        /// <summary>繁殖の成否と子の場所（番号は親の ID）。</summary>
        Breed = 6,

        /// <summary>草食が肉食から逃げるか（番号は草食の ID）。</summary>
        Flee = 8,

        /// <summary>生まれた個体の寿命と初期エネルギー（番号は生まれた個体の ID）。</summary>
        Birth = 7,
    }

    /// <summary>
    /// 乱数と個体 ID の分離（この作品の重点）。乱数の系列は「試合シード × Tick × 番号（個体 ID・マス）× 用途」から毎回派生し、
    /// ある個体の判断は他の個体がどれだけ乱数を使ったか・処理の順に依らない。個体 ID は乱数を引かずに 1 から増やす。
    /// </summary>
    public static class Rng
    {
        public static RandomSeries For(int seed, long tick, int node, Purpose purpose)
        {
            var h = StateHash.Start();
            h.Mix(tick);
            h.Mix(node);
            return RandomSeries.Derive(seed, unchecked((int)h.Value), (int)purpose);
        }
    }
}
