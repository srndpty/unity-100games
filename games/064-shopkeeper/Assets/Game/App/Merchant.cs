using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>棚に並べる品の選び方。</summary>
    public enum Assortment
    {
        /// <summary>品ごとの見込みが正のものを、大きい順に最大 8 種（品どうしの客の取り合いを見ない）。</summary>
        PerItem,

        /// <summary>
        /// 並べる品の集合ごとの見込み（客は集合の中から重みの比で選ぶ）を、8 種以下の全ての集合（1,013 通り）で比べて最大のものを選ぶ（P2-7）。
        /// </summary>
        BestSet,
    }

    /// <summary>
    /// 操縦役の方針。値札（<see cref="Tag"/> など）・交渉（<see cref="FirstOffer"/>・<see cref="AcceptPercent"/> など）・在庫（<see cref="Stock"/>・<see cref="Assortment"/>）を分けて持つ。
    /// <see cref="StockFrom"/> を与えると、在庫（並べる品と仕入れる数）はその方針で決め、値札と交渉だけを変えた対照実験ができる（P2-6）。
    /// </summary>
    public sealed class Strategy
    {
        public string Name { get; set; } = "";

        /// <summary>ふだんの値札（%）。流行の品は <see cref="HotBonus"/> を足し、不人気の品は <see cref="ColdPenalty"/> を引く。</summary>
        public int Tag { get; set; } = 110;

        public int HotBonus { get; set; } = 20;

        public int ColdPenalty { get; set; } = 20;

        /// <summary>最初に出す値段（基準価格の %）。0 なら値札の額。</summary>
        public int FirstOffer { get; set; }

        /// <summary>言い返しを受け入れる下限（値札の額の %）。</summary>
        public int AcceptPercent { get; set; } = 85;

        /// <summary>言い返しを受け入れる下限（卸値の %）。</summary>
        public int MinMarginPercent { get; set; } = 110;

        /// <summary>出し直すとき、前の値段と言い返しの間のどこに置くか（%、0 で言い返しの額、100 で前の値段）。</summary>
        public int Split { get; set; } = 50;

        /// <summary>言い返しを受け入れない（3 回出して断る）。</summary>
        public bool NeverAccept { get; set; }

        /// <summary>1 種あたりの在庫の目標（倉庫 + 棚）。流行の品は 1 つ多く、最後の日は 1 つ少なく持つ。</summary>
        public int Stock { get; set; } = 2;

        public Assortment Assortment { get; set; } = Assortment.PerItem;

        /// <summary>在庫（並べる品と仕入れる数）を決める方針（null なら自分）。</summary>
        public Strategy? StockFrom { get; set; }

        /// <summary>相場どおりに値を付け、言い返しの間を取って売る（既定）。</summary>
        public static Strategy Fair() => new() { Name = "相場" };

        /// <summary>安く付けて、言い返しは全て受け入れる。</summary>
        public static Strategy Cheap() => new() { Name = "投げ売り", Tag = 70, HotBonus = 0, ColdPenalty = 0, AcceptPercent = 0, MinMarginPercent = 0, Split = 0 };

        /// <summary>高く付けて値引きしない。</summary>
        public static Strategy Greedy() => new() { Name = "強気", Tag = 190, HotBonus = 10, ColdPenalty = 0, Split = 100, NeverAccept = true };

        /// <summary>値札は安くして手に取らせ、交渉では基準の 300% を出してから言い返しを受け入れる（高値を出す抜け道の確認、P2-2）。</summary>
        public static Strategy Anchor() => new() { Name = "安値札・高値提示", Tag = 80, HotBonus = 0, ColdPenalty = 0, FirstOffer = ShopConfig.MaxOfferPercent, AcceptPercent = 0, MinMarginPercent = 0, Split = 100 };

        /// <summary>比較の方針（総合）。</summary>
        public static IReadOnlyList<Strategy> Baselines() => new[] { Fair(), Cheap(), Greedy(), Anchor() };

        public Strategy WithName(string name)
        {
            var c = (Strategy)MemberwiseClone();
            c.Name = name;
            return c;
        }

        /// <summary>範囲の外の値を全て挙げる（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{Name}：{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(Tag), Tag, ShopConfig.MinTag, ShopConfig.MaxTag);
            Range(nameof(HotBonus), HotBonus, 0, ShopConfig.MaxTag);
            Range(nameof(ColdPenalty), ColdPenalty, 0, ShopConfig.MaxTag);
            if (FirstOffer != 0) { Range(nameof(FirstOffer), FirstOffer, 1, ShopConfig.MaxOfferPercent); }
            Range(nameof(AcceptPercent), AcceptPercent, 0, 1000);
            Range(nameof(MinMarginPercent), MinMarginPercent, 0, 1000);
            Range(nameof(Split), Split, 0, 100);
            Range(nameof(Stock), Stock, 1, 99);
            if (StockFrom != null)
            {
                if (StockFrom.StockFrom != null) { e.Add($"{Name}：在庫の方針は 1 段まで"); }
                e.AddRange(StockFrom.Validate());
            }

            return e;
        }
    }

    /// <summary>
    /// 操縦役：人と同じ HUD のボタンのクリック（<see cref="Intent.Pick"/>）を 1 回ずつ送り、朝の仕入れ・陳列・値札と交渉を進める。撮影・テスト・目標の測定で使う。
    /// 朝の手は今の状態だけから決める（棚から外す → 値札 → 仕入れ → 陳列 → 開店）。
    /// 送ったクリックは次の呼び出しで確かめる：命令は Flow の記録と、種類・品・数・値札・値段・交渉の相手・日・試合まで照合し、
    /// 値段の上げ下げ（Core の命令ではない）は Flow の値段が期待した額になったかを見る（048・061・P2-9）。
    /// </summary>
    public sealed class Merchant
    {
        /// <summary>送ったクリックの実行を待つ呼び出しの上限（届かなければ失敗として数え、次へ進む）。</summary>
        public const int MaxWait = 30;

        private readonly List<string> _failures = new();
        private readonly Dictionary<int, List<int>> _wantedCache = new();
        private ShopFlow? _flow;
        private ShopRun? _run;
        private int _serial = -1;
        private int _pendingAge;
        private Expectation? _expect;

        public Merchant(Strategy? strategy = null)
        {
            Strategy = strategy ?? Strategy.Fair();
            var errors = Strategy.Validate();
            if (errors.Count > 0) { throw new ArgumentException("方針が範囲外です：" + string.Join(" / ", errors)); }
        }

        public Strategy Strategy { get; }

        /// <summary>在庫を決める方針。</summary>
        public Strategy StockPolicy => Strategy.StockFrom ?? Strategy;

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>送ったクリック（命令と値段の上げ下げ）の数と、期待どおりだったと確かめた数。</summary>
        public int Sent { get; private set; }

        public int Verified { get; private set; }

        /// <summary>最後に送ったクリックをまだ確かめていない。</summary>
        public bool Pending => _expect != null;

        /// <summary>この Tick に送るクリック（0 か 1 個）。</summary>
        public IReadOnlyList<Intent> Next(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            // 試合の切り替え（別の Flow・別の試合）は、前の試合のクリックを照合する前に見る（P3-1・P3-2）
            if (!ReferenceEquals(flow, _flow) || flow.Serial != _serial || !ReferenceEquals(flow.Run, _run))
            {
                _flow = flow;
                _serial = flow.Serial;
                _run = flow.Run;
                _expect = null;
                _wantedCache.Clear();
            }

            Verify(flow);
            var run = flow.Run;
            if (run == null || Pending) { return Array.Empty<Intent>(); }
            Intent? pick = flow.Screen switch
            {
                FlowScreen.Morning => Morning(flow, run),
                FlowScreen.Business => Haggle(flow, run),
                FlowScreen.Night => Command(flow, PickTarget.Next, 0, new Expectation(CommandKind.NextDay, -1)),
                _ => null,
            };
            return pick.HasValue ? new[] { pick.Value } : Array.Empty<Intent>();
        }

        /// <summary>送ったクリックが期待どおりに実行されたかを確かめる。</summary>
        public void Verify(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var x = _expect;
            if (x == null) { return; }
            if (x.Kind == CommandKind.None)
            {
                // 値段の上げ下げ：Flow の値段が期待した額になったか
                if (flow.OfferPrice == x.Price) { Verified++; }
                else { _failures.Add($"値段を {x.Price} G に変えるクリックを送ったが、{flow.OfferPrice} G"); }
                _expect = null;
                return;
            }

            if (flow.Executed < x.Index)
            {
                if (++_pendingAge > MaxWait)
                {
                    _failures.Add($"{x.Kind}（品 {x.Item}）のクリックが {MaxWait} 回待っても実行されない（届かず）");
                    _expect = null;
                }

                return;
            }

            // 送ったクリックの命令は、送った時点の次の通し番号（開店に続く「次の客」のような自動の命令はその後ろに付く）
            var r = flow.Find(x.Index);
            if (r == null || !x.Matches(r.Value))
            {
                _failures.Add($"{x} を送ったが、実行は {(r == null ? "記録なし" : r.Value.ToString())}");
            }
            else if (!r.Value.Outcome.Accepted)
            {
                _failures.Add($"{x} が拒否された：{r.Value.Outcome.Reason}");
            }
            else
            {
                Verified++;
            }

            _expect = null;
        }

        /// <summary>品の目標の値札（%）。</summary>
        public static int TargetTag(Strategy strategy, DayPlan plan, int item)
        {
            if (strategy == null) { throw new ArgumentNullException(nameof(strategy)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            var t = strategy.Tag + (item == plan.HotItem ? strategy.HotBonus : 0) - (item == plan.ColdItem ? strategy.ColdPenalty : 0);
            t = Math.Max(ShopConfig.MinTag, Math.Min(ShopConfig.MaxTag, t));
            return t / ShopConfig.TagStep * ShopConfig.TagStep;
        }

        public int TargetTag(DayPlan plan, int item) => TargetTag(Strategy, plan, item);

        /// <summary>
        /// 品の見込み（1 人の客あたり）：タイプごとに、品を選ぶ重みと、売れそうな額（値札と、予算で切り詰めた期待・上限の中ほどの小さい方）から卸値を引いた額の積を、
        /// 来店の重みで足す（整数の割り算は最後に 1 回、P3-7）。在庫を決める方針の値札で見積もる。
        /// </summary>
        public static long Score(Strategy policy, ShopRules rules, DayPlan plan, int item)
        {
            if (policy == null) { throw new ArgumentNullException(nameof(policy)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            long sum = 0;
            for (int t = 0; t < ShopConfig.TypeCount; t++) { sum += rules.Type(t).Weight * WeightOf(policy, rules, plan, item, t) * Margin(policy, rules, plan, item, t); }
            return sum / 1000;
        }

        public long Score(ShopRules rules, DayPlan plan, int item) => Score(StockPolicy, rules, plan, item);

        /// <summary>棚に並べる品（仕入れの順に並べた最大 8 種）。日ごとに 1 回だけ求める（P3-8）。</summary>
        public List<int> Wanted(ShopRules rules, DayPlan plan)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            if (_wantedCache.TryGetValue(plan.Day, out var cached)) { return cached; }
            var policy = StockPolicy;
            var scores = new long[ShopConfig.ItemCount];
            for (int i = 0; i < scores.Length; i++) { scores[i] = Score(policy, rules, plan, i); }
            var items = new List<int>();
            if (policy.Assortment == Assortment.BestSet)
            {
                var mask = BestSet(policy, rules, plan);
                for (int i = 0; i < ShopConfig.ItemCount; i++)
                {
                    if ((mask & (1 << i)) != 0) { items.Add(i); }
                }
            }
            else
            {
                for (int i = 0; i < ShopConfig.ItemCount; i++)
                {
                    if (scores[i] > 0) { items.Add(i); }
                }
            }

            items.Sort((a, b) =>
            {
                var c = scores[b].CompareTo(scores[a]);
                return c != 0 ? c : a.CompareTo(b);
            });
            if (items.Count > ShopConfig.ShelfKinds) { items.RemoveRange(ShopConfig.ShelfKinds, items.Count - ShopConfig.ShelfKinds); }
            _wantedCache[plan.Day] = items;
            return items;
        }

        /// <summary>
        /// 並べる品の集合 A の見込み F(A) = Σ_t 来店の重み × Σ_{i∈A} 重み_it × 見込みの粗利_it ÷ (何も買わない重み + Σ_{j∈A} 重み_jt) を、
        /// 8 種以下の全ての集合で比べる（同じなら品の少ない方、さらに番号の小さい方）。整数で比べるため 10^6 倍して切り捨てる。
        /// </summary>
        public static int BestSet(Strategy policy, ShopRules rules, DayPlan plan)
        {
            if (policy == null) { throw new ArgumentNullException(nameof(policy)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            var n = ShopConfig.ItemCount;
            var w = new long[ShopConfig.TypeCount, n];
            var m = new long[ShopConfig.TypeCount, n];
            for (int t = 0; t < ShopConfig.TypeCount; t++)
            {
                for (int i = 0; i < n; i++)
                {
                    w[t, i] = WeightOf(policy, rules, plan, i, t);
                    m[t, i] = Margin(policy, rules, plan, i, t);
                }
            }

            var best = 0;
            long bestValue = 0;
            for (int mask = 1; mask < 1 << n; mask++)
            {
                var size = PopCount(mask);
                if (size > ShopConfig.ShelfKinds) { continue; }
                long value = 0;
                for (int t = 0; t < ShopConfig.TypeCount; t++)
                {
                    long num = 0, den = rules.BrowseWeight;
                    for (int i = 0; i < n; i++)
                    {
                        if ((mask & (1 << i)) == 0) { continue; }
                        num += w[t, i] * m[t, i];
                        den += w[t, i];
                    }

                    if (den > 0) { value += rules.Type(t).Weight * num * 1_000_000 / den; }
                }

                if (value > bestValue || (value == bestValue && value > 0 && size < PopCount(best)))
                {
                    best = mask;
                    bestValue = value;
                }
            }

            return best;
        }

        /// <summary>品の在庫の目標（倉庫 + 棚、棚の 1 種の上限まで）。</summary>
        public int StockTarget(ShopRun run, int item)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var n = StockPolicy.Stock + (item == run.Plan.HotItem ? 1 : 0) - (run.Day == run.Rules.Days ? 1 : 0);
            return Math.Max(1, Math.Min(run.Rules.ShelfPerItem, n));
        }

        /// <summary>
        /// 朝の次の手（今の状態だけから決める）：並べない品を棚から下げる → 値札をそろえる → 在庫の目標まで仕入れる → 陳列 → 開店。
        /// 開店（<see cref="PickTarget.Open"/>）なら支度が済んでいる。
        /// </summary>
        public PickTarget PlanMorning(ShopRun run, out int item)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var plan = run.Plan;
            var wanted = Wanted(run.Rules, plan);
            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                item = i;
                if (!wanted.Contains(i) && run.Shelf[i] > 0) { return PickTarget.Unshelve; }
            }

            foreach (var i in wanted)
            {
                item = i;
                var target = TargetTag(plan, i);
                if (run.Tags[i] < target) { return PickTarget.TagUp; }
                if (run.Tags[i] > target) { return PickTarget.TagDown; }
            }

            foreach (var i in wanted)
            {
                item = i;
                if (run.Shelf[i] + run.Warehouse[i] < StockTarget(run, i) && run.CheckBuy(i, 1) == Reject.None) { return PickTarget.Buy; }
            }

            foreach (var i in wanted)
            {
                item = i;
                if (run.Warehouse[i] > 0 && run.CheckShelve(i, 1) == Reject.None) { return PickTarget.Shelve; }
            }

            item = 0;
            return PickTarget.Open;
        }

        private static long WeightOf(Strategy policy, ShopRules rules, DayPlan plan, int item, int type) =>
            DemandModel.Weight(rules, plan, item, type, TargetTag(policy, plan, item));

        /// <summary>売れたときの見込みの粗利：値札と、予算で切り詰めた期待・上限の中ほどの小さい方から、卸値を引く。</summary>
        private static long Margin(Strategy policy, ShopRules rules, DayPlan plan, int item, int type)
        {
            var ct = rules.Type(type);
            var tag = rules.Item(item).PriceAt(TargetTag(policy, plan, item));
            var v = plan.Value(rules, item, type);
            var sell = Math.Min(Math.Min(tag, ct.Budget), v * (ct.ExpectMax + ct.ToleranceMin) / 200);
            return sell - plan.Wholesale(item);
        }

        private static int PopCount(int x)
        {
            var c = 0;
            for (; x != 0; x &= x - 1) { c++; }
            return c;
        }

        private Intent? Morning(ShopFlow flow, ShopRun run)
        {
            var target = PlanMorning(run, out var item);
            return target switch
            {
                PickTarget.Unshelve => Command(flow, target, item, new Expectation(CommandKind.Unshelve, item) { Quantity = 1 }),
                PickTarget.TagUp => Command(flow, target, item, new Expectation(CommandKind.SetTag, item) { Percent = run.Tags[item] + ShopConfig.TagStep }),
                PickTarget.TagDown => Command(flow, target, item, new Expectation(CommandKind.SetTag, item) { Percent = run.Tags[item] - ShopConfig.TagStep }),
                PickTarget.Buy => Command(flow, target, item, new Expectation(CommandKind.Buy, item) { Quantity = 1 }),
                PickTarget.Shelve => Command(flow, target, item, new Expectation(CommandKind.Shelve, item) { Quantity = 1 }),
                _ => Command(flow, PickTarget.Open, 0, new Expectation(CommandKind.Open, -1)),
            };
        }

        private Intent? Haggle(ShopFlow flow, ShopRun run)
        {
            if (flow.Visit != Visit.Haggling || run.Deal == null) { return null; }
            var d = run.Deal;
            var wholesale = run.Plan.Wholesale(d.Item);
            if (d.State == DealState.Countered)
            {
                var floor = Math.Max((long)wholesale * Strategy.MinMarginPercent / 100, (long)d.TagPrice * Strategy.AcceptPercent / 100);
                var acceptable = !Strategy.NeverAccept && d.Counter >= floor;
                var lastChance = !Strategy.NeverAccept && d.OffersLeft == 0 && d.Counter > wholesale;
                if (acceptable || lastChance) { return Command(flow, PickTarget.Accept, 0, new Expectation(CommandKind.Accept, d.Item) { Price = d.Counter, Visitor = d.Visitor }); }
                if (d.OffersLeft == 0) { return Command(flow, PickTarget.Decline, 0, new Expectation(CommandKind.Decline, d.Item) { Visitor = d.Visitor }); }
            }

            // 出す値段：最初は値札（または方針の %）、言い返された後は前の値段と言い返しの間
            var first = Strategy.FirstOffer > 0 ? run.Rules.Item(d.Item).PriceAt(Strategy.FirstOffer) : d.TagPrice;
            var want = d.State == DealState.Open ? first : d.Counter + ((d.LastOffer - d.Counter) * Strategy.Split / 100);
            var step = flow.OfferStep(d.Item);
            var max = run.Rules.Item(d.Item).MaxOffer;
            if (flow.OfferPrice - want >= step) { return Adjust(flow, PickTarget.OfferDown, Math.Max(1, flow.OfferPrice - step)); }
            if (want - flow.OfferPrice >= step && flow.OfferPrice < max) { return Adjust(flow, PickTarget.OfferUp, Math.Min(max, flow.OfferPrice + step)); }
            return Command(flow, PickTarget.Offer, 0, new Expectation(CommandKind.Offer, d.Item) { Price = flow.OfferPrice, Visitor = d.Visitor });
        }

        private Intent Adjust(ShopFlow flow, PickTarget target, int expected)
        {
            Sent++;
            _pendingAge = 0;
            _expect = new Expectation(CommandKind.None, -1) { Price = expected };
            return Intent.Pick(target, 0, flow.PickVersion);
        }

        private Intent Command(ShopFlow flow, PickTarget target, int value, Expectation x)
        {
            Sent++;
            _pendingAge = 0;
            x.Index = flow.Executed + 1;
            x.Serial = flow.Serial;
            x.Day = flow.Run!.Day;
            _expect = x;
            return Intent.Pick(target, value, flow.PickVersion);
        }

        /// <summary>送ったクリックで期待する命令（<see cref="CommandKind.None"/> は値段の上げ下げ）。</summary>
        private sealed class Expectation
        {
            public Expectation(CommandKind kind, int item)
            {
                Kind = kind;
                Item = item;
            }

            public CommandKind Kind { get; }
            public int Item { get; }
            public int Index { get; set; }
            public int Serial { get; set; }
            public int Day { get; set; }
            public int Quantity { get; set; }
            public int Percent { get; set; }
            public int Price { get; set; }
            public int Visitor { get; set; } = -1;

            public bool Matches(CommandRecord r) =>
                r.Kind == Kind && r.Serial == Serial && r.Day == Day && (Item < 0 || r.Item == Item) &&
                r.Quantity == Quantity && r.Percent == Percent && r.Price == Price && r.Visitor == Visitor;

            public override string ToString() => $"{Kind}（品 {Item}・数 {Quantity}・{Percent}%・{Price} G・客 {Visitor}・{Day} 日目）";
        }
    }
}
