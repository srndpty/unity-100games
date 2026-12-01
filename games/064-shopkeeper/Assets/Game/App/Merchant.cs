using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役の方針（値札・交渉）。</summary>
    public sealed class Strategy
    {
        public string Name { get; set; } = "";

        /// <summary>ふだんの値札（%）。流行の品は <see cref="HotBonus"/> を足し、不人気の品は <see cref="ColdPenalty"/> を引く。</summary>
        public int Tag { get; set; } = 110;

        public int HotBonus { get; set; } = 20;

        public int ColdPenalty { get; set; } = 20;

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

        /// <summary>相場どおりに値を付け、言い返しの間を取って売る（既定）。</summary>
        public static Strategy Fair() => new() { Name = "相場" };

        /// <summary>安く付けて、言い返しは全て受け入れる。</summary>
        public static Strategy Cheap() => new() { Name = "投げ売り", Tag = 70, HotBonus = 0, ColdPenalty = 0, AcceptPercent = 0, MinMarginPercent = 0, Split = 0 };

        /// <summary>高く付けて値引きしない。</summary>
        public static Strategy Greedy() => new() { Name = "強気", Tag = 190, HotBonus = 10, ColdPenalty = 0, Split = 100, NeverAccept = true };
    }

    /// <summary>
    /// 操縦役：人と同じ HUD のボタンのクリック（<see cref="Intent.Pick"/>）を 1 回ずつ送り、朝の仕入れ・陳列・値札と交渉を進める。撮影・テスト・目標の測定で使う。
    /// 朝の手は今の状態だけから決める（棚から外す → 値札 → 仕入れ → 陳列 → 開店）。送った命令は次の呼び出しで Flow の実行の記録と照合し、
    /// 実行されなかった・別の命令だった・拒否された（受付を先に確かめているので起きないはず）を失敗として数える（048・061）。
    /// </summary>
    public sealed class Merchant
    {
        private readonly List<string> _failures = new();
        private int _expectExecuted = -1;
        private CommandKind _expectKind;
        private int _expectItem;
        private int _serial = -1;
        private int _pendingAge;

        /// <summary>送った命令の実行を待つ呼び出しの上限（届かなければ失敗として数え、次へ進む）。</summary>
        public const int MaxWait = 30;

        public Merchant(Strategy? strategy = null)
        {
            Strategy = strategy ?? Strategy.Fair();
        }

        public Strategy Strategy { get; }

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>送った命令のクリックの数と、実行を確かめた数。</summary>
        public int Sent { get; private set; }

        public int Verified { get; private set; }

        /// <summary>最後に送った命令をまだ確かめていない。</summary>
        public bool Pending => _expectExecuted >= 0;

        /// <summary>この Tick に送るクリック（0 か 1 個）。</summary>
        public IReadOnlyList<Intent> Next(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            Verify(flow);
            if (flow.Serial != _serial)
            {
                _serial = flow.Serial;
                _expectExecuted = -1;
            }

            var run = flow.Run;
            if (run == null || Pending) { return Array.Empty<Intent>(); }
            Intent? pick = flow.Screen switch
            {
                FlowScreen.Morning => Morning(flow, run),
                FlowScreen.Business => Haggle(flow, run),
                FlowScreen.Night => Click(flow, PickTarget.Next, 0, CommandKind.NextDay, -1),
                _ => null,
            };
            return pick.HasValue ? new[] { pick.Value } : Array.Empty<Intent>();
        }

        /// <summary>送った命令が実行され、受理されたかを確かめる。</summary>
        public void Verify(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (_expectExecuted < 0) { return; }
            if (flow.Executed < _expectExecuted)
            {
                if (++_pendingAge > MaxWait)
                {
                    _failures.Add($"{_expectKind}（品 {_expectItem}）のクリックが {MaxWait} 回待っても実行されない（届かず）");
                    _expectExecuted = -1;
                }

                return;
            }

            // 送ったクリックの命令は、送った時点の次の通し番号（開店に続く「次の客」のような自動の命令はその後ろに付く）
            var r = flow.Find(_expectExecuted);
            if (r == null || r.Value.Kind != _expectKind || (_expectItem >= 0 && r.Value.Item != _expectItem))
            {
                _failures.Add($"{_expectKind}（品 {_expectItem}）を送ったが、実行は {(r == null ? "記録なし" : r.Value.ToString())}");
            }
            else if (!r.Value.Outcome.Accepted)
            {
                _failures.Add($"{_expectKind}（品 {_expectItem}）が拒否された：{r.Value.Outcome.Reason}");
            }
            else
            {
                Verified++;
            }

            _expectExecuted = -1;
        }

        /// <summary>品の目標の値札（%）。</summary>
        public int TargetTag(DayPlan plan, int item)
        {
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            var t = Strategy.Tag + (item == plan.HotItem ? Strategy.HotBonus : 0) - (item == plan.ColdItem ? Strategy.ColdPenalty : 0);
            t = Math.Max(ShopConfig.MinTag, Math.Min(ShopConfig.MaxTag, t));
            return t / ShopConfig.TagStep * ShopConfig.TagStep;
        }

        /// <summary>
        /// 品の見込み（1 人の客あたり）：タイプごとに、予算に入り、売れそうな額（値札と期待・上限の中ほどの小さい方）から卸値を引いた額を来店の重みで足す。
        /// 棚に並べる 8 種と、仕入れの順を決める。
        /// </summary>
        public long Score(ShopRules rules, DayPlan plan, int item)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            var tag = rules.Item(item).PriceAt(TargetTag(plan, item));
            long sum = 0;
            for (int t = 0; t < ShopConfig.TypeCount; t++)
            {
                var type = rules.Type(t);
                if (tag > type.Budget) { continue; }
                var v = plan.Value(rules, item, t);
                var sell = Math.Min(tag, v * (type.ExpectMax + type.ToleranceMin) / 200);
                var weight = DemandModel.Weight(rules, plan, item, t, TargetTag(plan, item));
                sum += type.Weight * weight / 1000 * (sell - plan.Wholesale(item));
            }

            return sum;
        }

        /// <summary>品の在庫の目標（倉庫 + 棚、棚の 1 種の上限まで）。</summary>
        public int StockTarget(ShopRun run, int item)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var n = Strategy.Stock + (item == run.Plan.HotItem ? 1 : 0) - (run.Day == run.Rules.Days ? 1 : 0);
            return Math.Max(1, Math.Min(run.Rules.ShelfPerItem, n));
        }

        /// <summary>棚に並べる品（見込みの大きい順に最大 8 種、見込みが正のものだけ）。</summary>
        public List<int> Wanted(ShopRules rules, DayPlan plan)
        {
            var items = new List<int>();
            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                if (Score(rules, plan, i) > 0) { items.Add(i); }
            }

            items.Sort((a, b) =>
            {
                var c = Score(rules, plan, b).CompareTo(Score(rules, plan, a));
                return c != 0 ? c : a.CompareTo(b);
            });
            if (items.Count > ShopConfig.ShelfKinds) { items.RemoveRange(ShopConfig.ShelfKinds, items.Count - ShopConfig.ShelfKinds); }
            return items;
        }

        /// <summary>
        /// 朝の次の手（今の状態だけから決める）：並べない品を棚から下げる → 値札をそろえる → 在庫の目標まで仕入れる → 陳列 → 開店。
        /// 開店（<see cref="PickTarget.Open"/>）なら支度が済んでいる。
        /// </summary>
        public PickTarget PlanMorning(ShopRun run, out int item)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var rules = run.Rules;
            var plan = run.Plan;
            var wanted = Wanted(rules, plan);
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

        private Intent? Morning(ShopFlow flow, ShopRun run)
        {
            var target = PlanMorning(run, out var item);
            return target switch
            {
                PickTarget.Unshelve => Click(flow, target, item, CommandKind.Unshelve, item),
                PickTarget.TagUp or PickTarget.TagDown => Click(flow, target, item, CommandKind.SetTag, item),
                PickTarget.Buy => Click(flow, target, item, CommandKind.Buy, item),
                PickTarget.Shelve => Click(flow, target, item, CommandKind.Shelve, item),
                _ => Click(flow, PickTarget.Open, 0, CommandKind.Open, -1),
            };
        }

        private Intent? Haggle(ShopFlow flow, ShopRun run)
        {
            if (flow.Visit != Visit.Haggling || run.Deal == null || Pending) { return null; }
            var d = run.Deal;
            var wholesale = run.Plan.Wholesale(d.Item);
            if (d.State == DealState.Countered)
            {
                var floor = Math.Max((long)wholesale * Strategy.MinMarginPercent / 100, (long)d.TagPrice * Strategy.AcceptPercent / 100);
                var acceptable = !Strategy.NeverAccept && d.Counter >= floor;
                var lastChance = !Strategy.NeverAccept && d.OffersLeft == 0 && d.Counter > wholesale;
                if (acceptable || lastChance) { return Click(flow, PickTarget.Accept, 0, CommandKind.Accept, d.Item); }
                if (d.OffersLeft == 0) { return Click(flow, PickTarget.Decline, 0, CommandKind.Decline, d.Item); }
            }

            // 出す値段：最初は値札、言い返された後は前の値段と言い返しの間
            var want = d.State == DealState.Open ? d.TagPrice : d.Counter + ((d.LastOffer - d.Counter) * Strategy.Split / 100);
            var step = flow.OfferStep(d.Item);
            if (flow.OfferPrice - want >= step) { return Pick(flow, PickTarget.OfferDown); }
            if (want - flow.OfferPrice >= step) { return Pick(flow, PickTarget.OfferUp); }
            return Click(flow, PickTarget.Offer, 0, CommandKind.Offer, d.Item);
        }

        private static Intent Pick(ShopFlow flow, PickTarget target) => Intent.Pick(target, 0, flow.PickVersion);

        private Intent Click(ShopFlow flow, PickTarget target, int value, CommandKind kind, int item)
        {
            Sent++;
            _pendingAge = 0;
            _expectExecuted = flow.Executed + 1;
            _expectKind = kind;
            _expectItem = item;
            return Intent.Pick(target, value, flow.PickVersion);
        }
    }
}
