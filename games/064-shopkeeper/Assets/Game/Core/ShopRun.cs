using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>1 日の段。朝（仕入れ・陳列・値札）→ 営業（客が 1 人ずつ来て交渉）→ 夜（集計）。最後の日の夜の後は終わり。</summary>
    public enum Phase
    {
        Morning,
        Business,
        Night,
        Finished,
    }

    /// <summary>命令を受け付けなかった理由。拒否は状態を何も変えない。</summary>
    public enum Reject
    {
        None,
        WrongPhase,
        BadItem,
        BadQuantity,
        NoSupply,
        NoFunds,
        WarehouseFull,
        NotInWarehouse,
        ShelfFull,
        ShelfItemFull,
        NotOnShelf,
        BadTag,
        DealActive,
        NoDeal,
        BadPrice,
        NoOffersLeft,
        NoCounter,

        /// <summary>今朝の取引が上限（<see cref="ShopConfig.MaxMorningEntries"/>）に達した。</summary>
        TooManyEntries,
    }

    public readonly struct Outcome : IEquatable<Outcome>
    {
        private Outcome(bool accepted, Reject reason)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public static Outcome Ok { get; } = new(true, Reject.None);

        public bool Accepted { get; }

        public Reject Reason { get; }

        public static Outcome Fail(Reject reason) => new(false, reason);

        public bool Equals(Outcome other) => Accepted == other.Accepted && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode() => ((int)Reason * 2) + (Accepted ? 1 : 0);

        public override string ToString() => Accepted ? "受理" : $"拒否（{Reason}）";

        public static bool operator ==(Outcome left, Outcome right) => left.Equals(right);

        public static bool operator !=(Outcome left, Outcome right) => !left.Equals(right);
    }

    public enum EventKind
    {
        Rejected,
        Bought,
        Shelved,
        Unshelved,
        TagChanged,
        Opened,

        /// <summary>客が来た（<see cref="ShopEvent.Visitor"/>）。</summary>
        Arrived,

        /// <summary>客が見るだけで帰った（手に取りたい品がない）。</summary>
        Browsed,

        /// <summary>客が品を手に取り、カウンターへ来た（交渉の始まり、品は取り置き）。</summary>
        Picked,

        /// <summary>客が言い返した（<see cref="ShopEvent.Amount"/> は言い返した額）。</summary>
        Countered,

        /// <summary>客の機嫌が 1 段下がった。</summary>
        MoodDown,

        /// <summary>売れた（<see cref="ShopEvent.Amount"/> は売値）。</summary>
        Sold,

        /// <summary>交渉が決まらず客が帰った（品は棚へ戻る）。</summary>
        Walked,

        DayClosed,
        DayStarted,
        Finished,
    }

    public readonly struct ShopEvent : IEquatable<ShopEvent>
    {
        public ShopEvent(EventKind kind, int item = -1, int quantity = 0, long amount = 0, int visitor = -1, Reject reason = Reject.None)
        {
            Kind = kind;
            Item = item;
            Quantity = quantity;
            Amount = amount;
            Visitor = visitor;
            Reason = reason;
        }

        public EventKind Kind { get; }
        public int Item { get; }
        public int Quantity { get; }
        public long Amount { get; }
        public int Visitor { get; }
        public Reject Reason { get; }

        public bool Equals(ShopEvent other) =>
            Kind == other.Kind && Item == other.Item && Quantity == other.Quantity && Amount == other.Amount && Visitor == other.Visitor && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is ShopEvent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Item, Quantity, Amount, Visitor, Reason);

        public override string ToString() => $"{Kind}(品{Item} ×{Quantity} {Amount} 客{Visitor} {Reason})";

        public static bool operator ==(ShopEvent left, ShopEvent right) => left.Equals(right);

        public static bool operator !=(ShopEvent left, ShopEvent right) => !left.Equals(right);
    }

    public enum DealState
    {
        /// <summary>客が品を持ってきた（まだ値段を出していない）。</summary>
        Open,

        /// <summary>客が言い返した（受け入れるか、出し直すか、断る）。</summary>
        Countered,

        Sold,
        Walked,
    }

    /// <summary>
    /// 1 人の客との交渉（トランザクション）。始まりに棚の 1 個を取り置き、成立で台帳に販売を 1 行だけ書く。
    /// 決まらなければ取り置きを棚へ戻すだけで、棚・台帳・資金は交渉前と同じ。
    /// </summary>
    public sealed class Deal
    {
        internal Deal(Visitor visitor, int item, int tagPrice, long value, int expect, int limit, int mood)
        {
            Visitor = visitor.Index;
            Type = visitor.Type;
            Item = item;
            TagPrice = tagPrice;
            Value = value;
            Expect = expect;
            Limit = limit;
            Mood = mood;
            MaxMood = mood;
        }

        public int Visitor { get; }
        public int Type { get; }
        public int Item { get; }

        /// <summary>手に取ったときの値札の額。</summary>
        public int TagPrice { get; }

        /// <summary>この客にとっての評価額（画面には出さない）。</summary>
        public long Value { get; }

        /// <summary>この額以下なら買う（画面には出さない）。</summary>
        public int Expect { get; }

        /// <summary>この額までは言い返して粘る（画面には出さない）。</summary>
        public int Limit { get; }

        public int Mood { get; internal set; }

        public int MaxMood { get; }

        /// <summary>出した値段の回数。</summary>
        public int Offers { get; internal set; }

        /// <summary>直前に出した値段（まだなら 0）。</summary>
        public int LastOffer { get; internal set; }

        /// <summary>客が言い返した額（まだなら 0）。</summary>
        public int Counter { get; internal set; }

        public DealState State { get; internal set; }

        /// <summary>売値（売れたときだけ）。</summary>
        public int Price { get; internal set; }

        public bool IsActive => State is DealState.Open or DealState.Countered;

        public int OffersLeft => ShopConfig.MaxOffers - Offers;

        public Deal Clone() => (Deal)MemberwiseClone();
    }

    /// <summary>1 日の集計（夜の報告と結果の内訳）。</summary>
    public sealed class DayStats
    {
        public DayStats(int day) => Day = day;

        public int Day { get; }
        public int Visitors { get; internal set; }
        public int Browsed { get; internal set; }
        public int Walked { get; internal set; }
        public int Sold { get; internal set; }
        public long Revenue { get; internal set; }

        /// <summary>売れた品の原価（先入先出）。</summary>
        public long Cogs { get; internal set; }

        /// <summary>仕入れに払った額。</summary>
        public long Purchases { get; internal set; }

        public long GrossProfit => Revenue - Cogs;

        public DayStats Clone() => (DayStats)MemberwiseClone();
    }

    /// <summary>
    /// 7 日の試合（命令駆動、Tick を持たない）。朝の仕入れ・陳列・値札、営業の客と交渉、夜の集計を段ごとに受け付ける。
    /// 在庫・棚・資金は台帳（<see cref="Ledger"/>）と同じ値を持ち、いつでも <see cref="Ledger.Totals"/> と一致する（取り置きの 1 個は棚に数える）。
    /// 命令は全て先に受付を確かめ、拒否なら状態を何も変えない（出来事に理由を 1 つ出すだけ）。
    /// </summary>
    public sealed class ShopRun
    {
        private readonly int[] _warehouse = new int[ShopConfig.ItemCount];
        private readonly int[] _shelf = new int[ShopConfig.ItemCount];
        private readonly int[] _tags = new int[ShopConfig.ItemCount];
        private readonly int[] _supply = new int[ShopConfig.ItemCount];
        private readonly List<ShopEvent> _events = new();
        private readonly List<DayStats> _stats = new();
        private Ledger _ledger = new();
        private int _morningEntries;

        public ShopRun(ShopRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            Day = 1;
            Phase = Phase.Morning;
            Funds = rules.StartFunds;
            for (int i = 0; i < _tags.Length; i++) { _tags[i] = rules.DefaultTag; }
            Plan = DayPlan.Create(rules, seed, 1);
            ResetSupply();
            _stats.Add(new DayStats(1));
            Warehouse = Array.AsReadOnly(_warehouse);
            Shelf = Array.AsReadOnly(_shelf);
            Tags = Array.AsReadOnly(_tags);
            SupplyLeft = Array.AsReadOnly(_supply);
            Events = _events.AsReadOnly();
            Stats = _stats.AsReadOnly();
        }

        public ShopRules Rules { get; }
        public int Seed { get; }
        public int Day { get; private set; }
        public Phase Phase { get; private set; }
        public long Funds { get; private set; }
        public DayPlan Plan { get; private set; }

        public IReadOnlyList<int> Warehouse { get; }

        /// <summary>棚の数（交渉中に取り置いた 1 個は含まない）。</summary>
        public IReadOnlyList<int> Shelf { get; }

        /// <summary>品ごとの値札（基準価格の %）。</summary>
        public IReadOnlyList<int> Tags { get; }

        /// <summary>問屋のその日の残り。</summary>
        public IReadOnlyList<int> SupplyLeft { get; }

        /// <summary>次に来る客の番号（来店予定の数と同じなら、その日の客は全て来た）。</summary>
        public int NextVisitor { get; private set; }

        /// <summary>今の交渉（なければ null）。</summary>
        public Deal? Deal { get; private set; }

        /// <summary>直前の交渉（終わったものを含む。画面の表示用）。</summary>
        public Deal? LastDeal { get; private set; }

        public Ledger Ledger => _ledger;

        /// <summary>直前の命令の出来事。命令のたびに空にする。</summary>
        public IReadOnlyList<ShopEvent> Events { get; }

        /// <summary>日ごとの集計（今日を含む）。</summary>
        public IReadOnlyList<DayStats> Stats { get; }

        public DayStats Today => _stats[Day - 1];

        public bool Finished => Phase == Phase.Finished;

        /// <summary>利益 ＝ 最終資金 − 初期資金（残った在庫は数えない）。</summary>
        public long Profit => Funds - Rules.StartFunds;

        public bool Succeeded => Profit >= Rules.GoalProfit;

        public int Stars => Profit >= Rules.ThreeStarProfit ? 3 : Profit >= Rules.TwoStarProfit ? 2 : Profit >= Rules.GoalProfit ? 1 : 0;

        public int WarehouseTotal
        {
            get
            {
                var n = 0;
                foreach (var w in _warehouse) { n += w; }
                return n;
            }
        }

        /// <summary>棚に並んでいる品の種類（取り置きの品を含む）。</summary>
        public int ShelfKinds
        {
            get
            {
                var n = 0;
                for (int i = 0; i < _shelf.Length; i++)
                {
                    if (OnShelf(i) > 0) { n++; }
                }

                return n;
            }
        }

        /// <summary>棚の数に取り置きの 1 個を足したもの（台帳から見た棚）。</summary>
        public int OnShelf(int item) => _shelf[item] + (Deal != null && Deal.Item == item ? 1 : 0);

        public int TagPrice(int item) => Rules.Item(item).PriceAt(_tags[item]);

        /// <summary>今朝台帳へ書いた取引の数。</summary>
        public int MorningEntries => _morningEntries;

        /// <summary>
        /// 客が品に払う額の範囲：期待 E（この額以下なら買う）と上限 L（ここまでは言い返して粘る）。
        /// どちらも評価額の割合から決め、客のタイプの予算で切り詰める（交渉で予算を超えて売れない）。セーブの再生でも同じ関数で売値を確かめる。
        /// </summary>
        public static (int Expect, int Limit) PriceBounds(ShopRules rules, DayPlan plan, Visitor v, int item)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (plan == null) { throw new ArgumentNullException(nameof(plan)); }
            if (v == null) { throw new ArgumentNullException(nameof(v)); }
            var budget = rules.Type(v.Type).Budget;
            var value = plan.Value(rules, item, v.Type);
            var expect = (int)Math.Min(budget, Math.Max(1, value * v.ExpectPercent / 100));
            var limit = (int)Math.Min(budget, Math.Max(expect, value * v.TolerancePercent / 100));
            return (expect, limit);
        }

        public ShopRun Clone()
        {
            var c = new ShopRun(Rules, Seed)
            {
                Day = Day,
                Phase = Phase,
                Funds = Funds,
                Plan = Plan,
                NextVisitor = NextVisitor,
                Deal = Deal?.Clone(),
                _ledger = _ledger.Clone(),
                _morningEntries = _morningEntries,
            };
            c.LastDeal = LastDeal == null ? null : ReferenceEquals(LastDeal, Deal) ? c.Deal : LastDeal.Clone();
            Array.Copy(_warehouse, c._warehouse, _warehouse.Length);
            Array.Copy(_shelf, c._shelf, _shelf.Length);
            Array.Copy(_tags, c._tags, _tags.Length);
            Array.Copy(_supply, c._supply, _supply.Length);
            c._stats.Clear();
            foreach (var s in _stats) { c._stats.Add(s.Clone()); }
            c._events.AddRange(_events);
            return c;
        }

        // ---- 朝 ----

        /// <summary>問屋から <paramref name="quantity"/> 個を今日の卸値で仕入れる（資金・問屋の残り・倉庫の容量を先に確かめる）。</summary>
        public Outcome Buy(int item, int quantity)
        {
            _events.Clear();
            var r = CheckBuy(item, quantity);
            if (r != Reject.None) { return Refuse(r); }
            var price = Plan.Wholesale(item);
            Funds -= (long)price * quantity;
            _supply[item] -= quantity;
            _warehouse[item] += quantity;
            Today.Purchases += (long)price * quantity;
            _ledger.Append(EntryKind.Buy, Day, item, quantity, price, -1);
            _morningEntries++;
            _events.Add(new ShopEvent(EventKind.Bought, item, quantity, (long)price * quantity));
            return Outcome.Ok;
        }

        public Reject CheckBuy(int item, int quantity)
        {
            if (Phase != Phase.Morning) { return Reject.WrongPhase; }
            if (!IsItem(item)) { return Reject.BadItem; }
            if (quantity < 1) { return Reject.BadQuantity; }
            if (quantity > _supply[item]) { return Reject.NoSupply; }
            if (_morningEntries >= ShopConfig.MaxMorningEntries) { return Reject.TooManyEntries; }
            if ((long)WarehouseTotal + quantity > Rules.WarehouseCapacity) { return Reject.WarehouseFull; }
            if ((long)Plan.Wholesale(item) * quantity > Funds) { return Reject.NoFunds; }
            return Reject.None;
        }

        /// <summary>倉庫から棚へ。棚に並べる種類は <see cref="ShopConfig.ShelfKinds"/> まで、1 種は <see cref="ShopRules.ShelfPerItem"/> まで。</summary>
        public Outcome Shelve(int item, int quantity)
        {
            _events.Clear();
            var r = CheckShelve(item, quantity);
            if (r != Reject.None) { return Refuse(r); }
            _warehouse[item] -= quantity;
            _shelf[item] += quantity;
            _ledger.Append(EntryKind.Shelve, Day, item, quantity, 0, -1);
            _morningEntries++;
            _events.Add(new ShopEvent(EventKind.Shelved, item, quantity));
            return Outcome.Ok;
        }

        public Reject CheckShelve(int item, int quantity)
        {
            if (Phase != Phase.Morning) { return Reject.WrongPhase; }
            if (!IsItem(item)) { return Reject.BadItem; }
            if (quantity < 1) { return Reject.BadQuantity; }
            if (quantity > _warehouse[item]) { return Reject.NotInWarehouse; }
            if (_morningEntries >= ShopConfig.MaxMorningEntries) { return Reject.TooManyEntries; }
            if (_shelf[item] == 0 && ShelfKinds >= ShopConfig.ShelfKinds) { return Reject.ShelfFull; }
            if ((long)_shelf[item] + quantity > Rules.ShelfPerItem) { return Reject.ShelfItemFull; }
            return Reject.None;
        }

        /// <summary>棚から倉庫へ下げる。</summary>
        public Outcome Unshelve(int item, int quantity)
        {
            _events.Clear();
            var r = CheckUnshelve(item, quantity);
            if (r != Reject.None) { return Refuse(r); }
            _shelf[item] -= quantity;
            _warehouse[item] += quantity;
            _ledger.Append(EntryKind.Unshelve, Day, item, quantity, 0, -1);
            _morningEntries++;
            _events.Add(new ShopEvent(EventKind.Unshelved, item, quantity));
            return Outcome.Ok;
        }

        public Reject CheckUnshelve(int item, int quantity)
        {
            if (Phase != Phase.Morning) { return Reject.WrongPhase; }
            if (!IsItem(item)) { return Reject.BadItem; }
            if (quantity < 1) { return Reject.BadQuantity; }
            if (quantity > _shelf[item]) { return Reject.NotOnShelf; }
            if (_morningEntries >= ShopConfig.MaxMorningEntries) { return Reject.TooManyEntries; }

            // 棚から下げた分は倉庫へ戻る（倉庫の容量は仕入れのときだけ見る。下げても総数は増えない）
            return Reject.None;
        }

        /// <summary>値札を基準価格の <paramref name="percent"/> % にする（<see cref="ShopConfig.MinTag"/>〜<see cref="ShopConfig.MaxTag"/>、5 刻み）。</summary>
        public Outcome SetTag(int item, int percent)
        {
            _events.Clear();
            var r = CheckTag(item, percent);
            if (r != Reject.None) { return Refuse(r); }
            _tags[item] = percent;
            _events.Add(new ShopEvent(EventKind.TagChanged, item, 0, percent));
            return Outcome.Ok;
        }

        public Reject CheckTag(int item, int percent)
        {
            if (Phase != Phase.Morning) { return Reject.WrongPhase; }
            if (!IsItem(item)) { return Reject.BadItem; }
            if (percent < ShopConfig.MinTag || percent > ShopConfig.MaxTag || percent % ShopConfig.TagStep != 0) { return Reject.BadTag; }
            return Reject.None;
        }

        /// <summary>開店する（棚が空でもよい。客は見るだけで帰る）。</summary>
        public Outcome Open()
        {
            _events.Clear();
            if (Phase != Phase.Morning) { return Refuse(Reject.WrongPhase); }
            Phase = Phase.Business;
            NextVisitor = 0;
            _events.Add(new ShopEvent(EventKind.Opened));
            return Outcome.Ok;
        }

        // ---- 営業 ----

        /// <summary>
        /// 次の客を迎える。客は棚を見て、需要と値札の比で重みを付けた抽選で 1 品を手に取るか、見るだけで帰る。
        /// その日の客が全て来た後に呼ぶと店を閉め、夜になる。
        /// </summary>
        public Outcome NextCustomer()
        {
            _events.Clear();
            if (Phase != Phase.Business) { return Refuse(Reject.WrongPhase); }
            if (Deal != null) { return Refuse(Reject.DealActive); }
            if (NextVisitor >= Plan.Visitors.Count)
            {
                Phase = Phase.Night;
                _events.Add(new ShopEvent(EventKind.DayClosed, amount: Today.Revenue));
                return Outcome.Ok;
            }

            var v = Plan.Visitors[NextVisitor++];
            Today.Visitors++;
            _events.Add(new ShopEvent(EventKind.Arrived, visitor: v.Index, quantity: v.Type));
            var item = Choose(v);
            if (item < 0)
            {
                Today.Browsed++;
                _events.Add(new ShopEvent(EventKind.Browsed, visitor: v.Index));
                return Outcome.Ok;
            }

            var value = Plan.Value(Rules, item, v.Type);
            var (expect, limit) = PriceBounds(Rules, Plan, v, item);
            _shelf[item]--;
            Deal = new Deal(v, item, TagPrice(item), value, expect, limit, Rules.Type(v.Type).Patience);
            LastDeal = Deal;
            _events.Add(new ShopEvent(EventKind.Picked, item, 1, Deal.TagPrice, v.Index));
            return Outcome.Ok;
        }

        /// <summary>
        /// 値段を出す（最大 <see cref="ShopConfig.MaxOffers"/> 回）。期待以下なら買う。上限を超えるか、前より高い値段なら機嫌が下がり、0 で帰る。
        /// それ以外は言い返す：上限以内の値段なら 言い返す額 = 提示 − (提示 − 期待) × 強さ ÷ 100（期待〜上限に収める）、
        /// 上限を超える値段には期待の額しか言わない（高値を出してから言い返しを受け入れる抜け道を塞ぐ、P2-2）。
        /// </summary>
        public Outcome Offer(int price)
        {
            _events.Clear();
            var r = CheckOffer(price);
            if (r != Reject.None) { return Refuse(r); }
            var d = Deal!;
            var raised = d.LastOffer > 0 && price > d.LastOffer;
            d.Offers++;
            d.LastOffer = price;
            if (price <= d.Expect)
            {
                Sell(d, price);
                return Outcome.Ok;
            }

            var down = (price > d.Limit ? 1 : 0) + (raised ? 1 : 0);
            if (down > 0)
            {
                d.Mood = Math.Max(0, d.Mood - down);
                _events.Add(new ShopEvent(EventKind.MoodDown, d.Item, down, d.Mood, d.Visitor));
                if (d.Mood == 0)
                {
                    Walk(d);
                    return Outcome.Ok;
                }
            }

            d.Counter = CounterFor(d, price);
            d.State = DealState.Countered;
            _events.Add(new ShopEvent(EventKind.Countered, d.Item, 0, d.Counter, d.Visitor));
            return Outcome.Ok;
        }

        /// <summary>提示 <paramref name="price"/>（期待を超える額）への言い返しの額。</summary>
        public int CounterFor(Deal d, int price)
        {
            if (d == null) { throw new ArgumentNullException(nameof(d)); }
            if (price > d.Limit) { return d.Expect; }
            var haggle = Rules.Type(d.Type).Haggle;
            var counter = price - ((long)(price - d.Expect) * haggle / 100);
            return (int)Math.Min(d.Limit, Math.Max(d.Expect, counter));
        }

        public Reject CheckOffer(int price)
        {
            if (Phase != Phase.Business) { return Reject.WrongPhase; }
            if (Deal == null) { return Reject.NoDeal; }
            if (Deal.Offers >= ShopConfig.MaxOffers) { return Reject.NoOffersLeft; }
            if (price < 1 || price > Rules.Item(Deal.Item).MaxOffer) { return Reject.BadPrice; }
            return Reject.None;
        }

        /// <summary>客が言い返した額で売る。</summary>
        public Outcome Accept()
        {
            _events.Clear();
            if (Phase != Phase.Business) { return Refuse(Reject.WrongPhase); }
            if (Deal == null) { return Refuse(Reject.NoDeal); }
            if (Deal.State != DealState.Countered) { return Refuse(Reject.NoCounter); }
            Sell(Deal, Deal.Counter);
            return Outcome.Ok;
        }

        /// <summary>交渉をやめて客を帰す（品は棚へ戻る）。</summary>
        public Outcome Decline()
        {
            _events.Clear();
            if (Phase != Phase.Business) { return Refuse(Reject.WrongPhase); }
            if (Deal == null) { return Refuse(Reject.NoDeal); }
            Walk(Deal);
            return Outcome.Ok;
        }

        // ---- 夜 ----

        /// <summary>次の日の朝へ（最後の日なら終わり）。</summary>
        public Outcome NextDay()
        {
            _events.Clear();
            if (Phase != Phase.Night) { return Refuse(Reject.WrongPhase); }
            if (Day >= Rules.Days)
            {
                Phase = Phase.Finished;
                _events.Add(new ShopEvent(EventKind.Finished, amount: Profit));
                return Outcome.Ok;
            }

            StartDay(Day + 1);
            _events.Add(new ShopEvent(EventKind.DayStarted, quantity: Day));
            return Outcome.Ok;
        }

        // ---- ハッシュ ----

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（規則の指紋・シード・台帳を含む、022）。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Day);
            h.Mix((int)Phase);
            h.Mix(Funds);
            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                h.Mix(_warehouse[i]);
                h.Mix(_shelf[i]);
                h.Mix(_tags[i]);
                h.Mix(_supply[i]);
            }

            h.Mix(NextVisitor);
            h.Mix(_morningEntries);
            h.Mix(Deal != null);
            if (Deal != null)
            {
                h.Mix(Deal.Visitor);
                h.Mix(Deal.Item);
                h.Mix(Deal.Offers);
                h.Mix(Deal.Mood);
                h.Mix(Deal.LastOffer);
                h.Mix(Deal.Counter);
                h.Mix((int)Deal.State);
            }

            h.Mix(_ledger.Count);
            foreach (var e in _ledger.Entries)
            {
                h.Mix((int)e.Kind);
                h.Mix(e.Day);
                h.Mix(e.Item);
                h.Mix(e.Quantity);
                h.Mix(e.UnitPrice);
                h.Mix(e.Visitor);
            }

            foreach (var s in _stats)
            {
                h.Mix(s.Visitors);
                h.Mix(s.Browsed);
                h.Mix(s.Walked);
                h.Mix(s.Sold);
                h.Mix(s.Revenue);
                h.Mix(s.Cogs);
                h.Mix(s.Purchases);
            }

            return h.Value;
        }

        // ---- 内部 ----

        private static bool IsItem(int item) => item >= 0 && item < ShopConfig.ItemCount;

        private Outcome Refuse(Reject reason)
        {
            _events.Add(new ShopEvent(EventKind.Rejected, reason: reason));
            return Outcome.Fail(reason);
        }

        /// <summary>棚の品から重み付きで 1 つ選ぶ（なければ -1）。抽選の値は来店予定で決めた値の余り。</summary>
        private int Choose(Visitor v)
        {
            var weights = new long[ShopConfig.ItemCount + 1];
            long total = 0;
            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                if (_shelf[i] <= 0) { continue; }
                weights[i] = DemandModel.Weight(Rules, Plan, i, v.Type, _tags[i]);
                total += weights[i];
            }

            if (total == 0) { return -1; }
            weights[ShopConfig.ItemCount] = Rules.BrowseWeight;
            total += Rules.BrowseWeight;
            var roll = (long)(v.ChoiceRoll % (ulong)total);
            for (int i = 0; i < weights.Length; i++)
            {
                if (roll < weights[i]) { return i < ShopConfig.ItemCount ? i : -1; }
                roll -= weights[i];
            }

            throw new InvalidOperationException("重みの合計が合いません");
        }

        private void Sell(Deal d, int price)
        {
            if (price > d.Limit) { throw new InvalidOperationException($"上限 {d.Limit} を超える売値 {price}（予算で切り詰めた上限を超えて売らない）"); }
            d.State = DealState.Sold;
            d.Price = price;
            Funds += price;
            var cogs = _ledger.Append(EntryKind.Sale, Day, d.Item, 1, price, d.Visitor);
            Today.Sold++;
            Today.Revenue += price;
            Today.Cogs += cogs;
            Deal = null;
            _events.Add(new ShopEvent(EventKind.Sold, d.Item, 1, price, d.Visitor));
        }

        /// <summary>交渉の失敗：取り置きを棚へ戻すだけ（台帳・資金は変えない）。</summary>
        private void Walk(Deal d)
        {
            d.State = DealState.Walked;
            _shelf[d.Item]++;
            Today.Walked++;
            Deal = null;
            _events.Add(new ShopEvent(EventKind.Walked, d.Item, 1, 0, d.Visitor));
        }

        private void StartDay(int day)
        {
            Day = day;
            Phase = Phase.Morning;
            Plan = DayPlan.Create(Rules, Seed, day);
            NextVisitor = 0;
            LastDeal = null;
            _morningEntries = 0;
            ResetSupply();
            _stats.Add(new DayStats(day));
        }

        private void ResetSupply()
        {
            for (int i = 0; i < _supply.Length; i++) { _supply[i] = Rules.Item(i).Supply; }
        }

        // ---- セーブからの再生 ----

        /// <summary>
        /// 台帳の行を 1 日目の朝から順に当て直して、<paramref name="day"/> 日目の朝の状態を作る。
        /// 仕入れ・陳列は朝の受付（資金・問屋の残り・倉庫と棚の容量）をそのまま通し、仕入れの単価がその日の卸値と一致するか、
        /// 販売は棚にある品・その日の客の順（1 人 1 回まで）・提示できる範囲の値かを確かめる。合わなければ理由を返す。
        /// </summary>
        internal static ShopRun? Replay(ShopRules rules, int seed, int day, IReadOnlyList<LedgerEntry> entries, out string error)
        {
            var s = new ShopRun(rules, seed);
            var lastSaleVisitor = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Seq != i) { return Fail($"{i} 行目の通し番号 {e.Seq} が合いません", out error); }
                if (e.Day < s.Day || e.Day >= day) { return Fail($"{i} 行目の日 {e.Day} が順になっていないか、セーブの日 {day} 以降です", out error); }
                while (s.Day < e.Day)
                {
                    s.SkipRestOfDay();
                    lastSaleVisitor = -1;
                }

                if (!IsItem(e.Item)) { return Fail($"{i} 行目の品 {e.Item} がありません", out error); }
                Reject r;
                switch (e.Kind)
                {
                    case EntryKind.Buy:
                        if (e.Visitor != -1) { return Fail($"{i} 行目の仕入れに客があります", out error); }
                        if (e.UnitPrice != s.Plan.Wholesale(e.Item)) { return Fail($"{i} 行目の卸値 {e.UnitPrice} がその日の卸値 {s.Plan.Wholesale(e.Item)} と違います", out error); }
                        r = s.Buy(e.Item, e.Quantity).Reason;
                        break;
                    case EntryKind.Shelve:
                        if (e.UnitPrice != 0 || e.Visitor != -1) { return Fail($"{i} 行目の陳列に値段か客があります", out error); }
                        r = s.Shelve(e.Item, e.Quantity).Reason;
                        break;
                    case EntryKind.Unshelve:
                        if (e.UnitPrice != 0 || e.Visitor != -1) { return Fail($"{i} 行目の下げに値段か客があります", out error); }
                        r = s.Unshelve(e.Item, e.Quantity).Reason;
                        break;
                    case EntryKind.Sale:
                        if (s.Phase == Phase.Morning) { s.Open(); }
                        if (e.Quantity != 1) { return Fail($"{i} 行目の販売の数 {e.Quantity} は 1 個だけです", out error); }
                        if (e.Visitor <= lastSaleVisitor || e.Visitor >= s.Plan.Visitors.Count) { return Fail($"{i} 行目の客 {e.Visitor} が順になっていないか、その日の客ではありません", out error); }
                        if (e.UnitPrice < 1 || e.UnitPrice > PriceBounds(rules, s.Plan, s.Plan.Visitors[e.Visitor], e.Item).Limit)
                        {
                            return Fail($"{i} 行目の売値 {e.UnitPrice} がその客の上限（予算と評価額から決まる額）を超えるか 1 未満です", out error);
                        }
                        if (s._shelf[e.Item] < 1) { return Fail($"{i} 行目の品 {e.Item} が棚にありません", out error); }
                        lastSaleVisitor = e.Visitor;
                        s._shelf[e.Item]--;
                        s.Funds += e.UnitPrice;
                        s.Today.Sold++;
                        s.Today.Revenue += e.UnitPrice;
                        s.Today.Cogs += s._ledger.Append(EntryKind.Sale, s.Day, e.Item, 1, e.UnitPrice, e.Visitor);
                        s.NextVisitor = e.Visitor + 1;
                        r = Reject.None;
                        break;
                    default:
                        return Fail($"{i} 行目の取引の種類 {(int)e.Kind} がありません", out error);
                }

                if (r != Reject.None) { return Fail($"{i} 行目（{e}）を受け付けません：{r}", out error); }
            }

            while (s.Day < day) { s.SkipRestOfDay(); }
            s._events.Clear();
            error = "";
            return s;
        }

        /// <summary>再生用：その日の残りを飛ばして次の日の朝へ（客の集計はセーブの行から入れ直す）。</summary>
        private void SkipRestOfDay()
        {
            if (Phase == Phase.Morning) { Open(); }
            NextVisitor = Plan.Visitors.Count;
            Phase = Phase.Night;
            NextDay();
        }

        /// <summary>再生用：過ぎた日の客の集計を入れる（販売の数と合わせて来店予定の数になること）。</summary>
        internal bool RestoreVisitorStats(int day, int browsed, int walked, out string error)
        {
            if (day < 1 || day >= Day) { return FailRestore($"日 {day} は過ぎた日ではありません", out error); }
            var s = _stats[day - 1];
            var visitors = DayPlan.Create(Rules, Seed, day).Visitors.Count;
            if (browsed < 0 || walked < 0 || (long)s.Sold + browsed + walked != visitors)
            {
                return FailRestore($"{day} 日目の客の集計（売れた {s.Sold}・見るだけ {browsed}・決まらず {walked}）が来店 {visitors} 人と合いません", out error);
            }

            s.Visitors = visitors;
            s.Browsed = browsed;
            s.Walked = walked;
            error = "";
            return true;
        }

        /// <summary>再生用：値札を入れる。</summary>
        internal void RestoreTag(int item, int percent) => _tags[item] = percent;

        private static ShopRun? Fail(string message, out string error)
        {
            error = message;
            return null;
        }

        private static bool FailRestore(string message, out string error)
        {
            error = message;
            return false;
        }
    }
}
