using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>来店 1 組の予定。</summary>
    public readonly struct Arrival
    {
        public Arrival(int tick, CustomerKind kind, int size)
        {
            Tick = tick;
            Kind = kind;
            Size = size;
        }

        public int Tick { get; }

        public CustomerKind Kind { get; }

        public int Size { get; }
    }

    /// <summary>
    /// 1 日の来店予定。試合の始めにシードから全て作る（営業中の出来事に左右されない）。
    /// 間隔は営業の始めと終わりで <see cref="DinerConfig.BaseIntervalTicks"/>、真ん中で <see cref="DinerConfig.PeakIntervalTicks"/>、
    /// その間は直線で変わり（昼の山）、±<see cref="DinerConfig.JitterTicks"/> のぶれを足す。
    /// 間隔・タイプ・人数は別の乱数系列で引くので、タイプの重みを変えても来店の時刻は変わらない。
    /// </summary>
    public static class ArrivalPlan
    {
        public const int TimePurpose = 1;
        public const int KindPurpose = 2;
        public const int SizePurpose = 3;

        public static ReadOnlyCollection<Arrival> Create(DinerConfig config, int seed)
        {
            var time = RandomSeries.Derive(seed, 0, TimePurpose);
            var kinds = RandomSeries.Derive(seed, 0, KindPurpose);
            var sizes = RandomSeries.Derive(seed, 0, SizePurpose);
            var weights = new int[config.Types.Length];
            for (var i = 0; i < weights.Length; i++) { weights[i] = config.Types[i].Weight; }

            var list = new List<Arrival>();
            var t = 0;
            while (true)
            {
                var kind = (CustomerKind)kinds.Weighted(weights);
                var type = config.Type(kind);
                list.Add(new Arrival(t, kind, sizes.Range(type.MinSize, type.MaxSize)));
                var gap = IntervalAt(config, t) + time.Range(-config.JitterTicks, config.JitterTicks);
                t += Math.Max(1, gap);
                if (t >= config.OpenTicks) { break; }
            }

            return list.AsReadOnly();
        }

        /// <summary>時刻 t の来店の間隔（ぶれを除く）。真ん中で最も短い。</summary>
        /// <summary>来店予定の全ての時刻・タイプ・人数の指紋。</summary>
        public static uint Fingerprint(IReadOnlyList<Arrival> arrivals)
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(arrivals.Count);
            foreach (var a in arrivals)
            {
                h.Mix(a.Tick);
                h.Mix((int)a.Kind);
                h.Mix(a.Size);
            }

            return h.Value;
        }

        public static int IntervalAt(DinerConfig config, int t)
        {
            var open = (long)config.OpenTicks;
            // 真ん中からの距離の割合（0 = 真ん中、open = 端）を整数で持つ。
            var fromMiddle = Math.Abs((2L * t) - open);
            var span = (long)config.BaseIntervalTicks - config.PeakIntervalTicks;
            return (int)(config.PeakIntervalTicks + (span * Math.Min(fromMiddle, open) / open));
        }
    }
}
