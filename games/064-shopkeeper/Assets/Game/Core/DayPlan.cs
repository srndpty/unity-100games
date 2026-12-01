using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>その日に来る客 1 人。乱数で引く値は全て来店予定を作るときに決め、交渉の成否で以後の客の乱数が変わらないようにする。</summary>
    public sealed class Visitor
    {
        internal Visitor(int index, int type, int expectPercent, int tolerancePercent, uint choiceRoll)
        {
            Index = index;
            Type = type;
            ExpectPercent = expectPercent;
            TolerancePercent = tolerancePercent;
            ChoiceRoll = choiceRoll;
        }

        /// <summary>その日の何人目か（0 から）。</summary>
        public int Index { get; }

        public int Type { get; }

        /// <summary>「この値なら買う」額（評価額の %）。</summary>
        public int ExpectPercent { get; }

        /// <summary>言い返して粘る上限（評価額の %）。</summary>
        public int TolerancePercent { get; }

        /// <summary>品を選ぶ抽選に使う値（重みの合計で割った余り）。</summary>
        public uint ChoiceRoll { get; }
    }

    /// <summary>
    /// 1 日の計画：流行・不人気の品、卸値、来店予定。試合のシードと日だけから決まる（<see cref="RandomSeries.Derive"/> で用途ごとに系列を分ける）。
    /// 計画は変更できない。
    /// </summary>
    public sealed class DayPlan
    {
        public const int PurposeTrend = 1;
        public const int PurposeWholesale = 2;
        public const int PurposeVisitors = 3;

        private readonly int[] _wholesale;
        private readonly Visitor[] _visitors;

        private DayPlan(int day, int hot, int cold, int[] wholesale, Visitor[] visitors)
        {
            Day = day;
            HotItem = hot;
            ColdItem = cold;
            _wholesale = wholesale;
            _visitors = visitors;
            Visitors = Array.AsReadOnly(_visitors);
        }

        public int Day { get; }

        /// <summary>流行の品（需要 × <see cref="ShopRules.HotPermille"/>）。</summary>
        public int HotItem { get; }

        /// <summary>不人気の品（需要 × <see cref="ShopRules.ColdPermille"/>）。</summary>
        public int ColdItem { get; }

        public IReadOnlyList<Visitor> Visitors { get; }

        public int Wholesale(int item) => _wholesale[item];

        public static DayPlan Create(ShopRules rules, int seed, int day)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (day < 1 || day > rules.Days) { throw new ArgumentOutOfRangeException(nameof(day)); }
            var n = ShopConfig.ItemCount;

            var trend = RandomSeries.Derive(seed, day, PurposeTrend);
            var hot = trend.Next(n);
            var cold = (hot + 1 + trend.Next(n - 1)) % n;

            var ws = RandomSeries.Derive(seed, day, PurposeWholesale);
            var wholesale = new int[n];
            for (int i = 0; i < n; i++)
            {
                wholesale[i] = rules.Item(i).PriceAt(ws.Range(rules.WholesaleMin, rules.WholesaleMax));
            }

            var vs = RandomSeries.Derive(seed, day, PurposeVisitors);
            var count = vs.Range(rules.CustomersMin, rules.CustomersMax);
            var weights = new int[ShopConfig.TypeCount];
            for (int t = 0; t < weights.Length; t++) { weights[t] = rules.Type(t).Weight; }
            var visitors = new Visitor[count];
            for (int i = 0; i < count; i++)
            {
                var type = rules.Type(vs.Weighted(weights));
                var expect = vs.Range(type.ExpectMin, type.ExpectMax);
                var tolerance = vs.Range(type.ToleranceMin, type.ToleranceMax);
                visitors[i] = new Visitor(i, type.Id, expect, tolerance, vs.NextUInt());
            }

            return new DayPlan(day, hot, cold, wholesale, visitors);
        }

        /// <summary>品の今日の需要（千分率）。</summary>
        public int Demand(ShopRules rules, int item)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return item == HotItem ? rules.HotPermille : item == ColdItem ? rules.ColdPermille : 1000;
        }

        /// <summary>
        /// 評価額 V = 基準価格 × 需要 × 好み（千分率どうし、long で切り捨て、1 以上）。
        /// </summary>
        public long Value(ShopRules rules, int item, int type)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var it = rules.Item(item);
            var v = (long)it.BasePrice * Demand(rules, item) * rules.Type(type).Like(it.Category) / 1_000_000;
            return Math.Max(1, v);
        }
    }

    /// <summary>需要と価格のモデル（重点）。品を選ぶ重みは値札と評価額の比で決まる。</summary>
    public static class DemandModel
    {
        /// <summary>
        /// 値札と評価額の比 r（千分率）から重みの係数（千分率）：r ≤ 600 で 1400、そこから r = 2000 で 0 まで直線。
        /// 評価額ちょうど（r = 1000）で 1000、2 倍以上で手に取らない。
        /// </summary>
        public static long PriceFactor(long tagPrice, long value)
        {
            if (value <= 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            var r = tagPrice * 1000 / value;
            return r <= 600 ? 1400 : Math.Max(0, 2000 - r);
        }

        /// <summary>品を選ぶ重み = 好み × 需要 ÷ 1000 × 係数 ÷ 1000（予算を超える品は 0）。</summary>
        public static long Weight(ShopRules rules, DayPlan plan, int item, int type, int tagPercent)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            var it = rules.Item(item);
            var ct = rules.Type(type);
            var tag = it.PriceAt(tagPercent);
            if (tag > ct.Budget) { return 0; }
            var v = plan.Value(rules, item, type);
            return (long)ct.Like(it.Category) * plan.Demand(rules, item) / 1000 * PriceFactor(tag, v) / 1000;
        }
    }
}
