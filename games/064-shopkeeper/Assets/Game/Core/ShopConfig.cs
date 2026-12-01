using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>商品の分類。客のタイプごとの好みはこの単位で決める。</summary>
    public enum Category
    {
        Tool,
        Medicine,
        Food,
        Accessory,
    }

    /// <summary>商品 1 種の調整値。Unity の設定アセットから写す。</summary>
    [Serializable]
    public sealed class ItemConfig
    {
        public string Name = "";
        public Category Category;

        /// <summary>基準価格（相場）。値札・卸値・評価額はこれの百分率・千分率で決める。</summary>
        public int BasePrice;

        /// <summary>問屋がその日に出せる数（朝ごとに戻る）。</summary>
        public int Supply;

        public ItemConfig Copy() => (ItemConfig)MemberwiseClone();
    }

    /// <summary>客 1 タイプの調整値。</summary>
    [Serializable]
    public sealed class CustomerTypeConfig
    {
        public string Name = "";

        /// <summary>払える上限。値札がこれを超える品は手に取らない。</summary>
        public int Budget;

        /// <summary>分類ごとの好み（千分率、1000 で普通）。評価額と品を選ぶ重みの両方に掛ける。</summary>
        public int[] Likes = { 1000, 1000, 1000, 1000 };

        /// <summary>「この値なら買う」額の範囲（評価額の %）。客ごとに乱数で引く。</summary>
        public int ExpectMin;
        public int ExpectMax;

        /// <summary>「ここまでなら言い返して粘る」上限の範囲（評価額の %）。</summary>
        public int ToleranceMin;
        public int ToleranceMax;

        /// <summary>言い返しの強さ（%）。言い返す額 = 提示 − (提示 − 期待) × 強さ ÷ 100。</summary>
        public int Haggle;

        /// <summary>機嫌の段数。上限を超える提示・前より高い提示で 1 段下がり、0 で帰る。</summary>
        public int Patience;

        /// <summary>来店の重み。</summary>
        public int Weight;

        public CustomerTypeConfig Copy()
        {
            var c = (CustomerTypeConfig)MemberwiseClone();
            c.Likes = Likes == null ? null! : (int[])Likes.Clone();
            return c;
        }
    }

    /// <summary>
    /// 店の規則の調整値（全て整数）。範囲は <see cref="Validate"/> で検証し、試合は検証を通った写し（<see cref="ShopRules"/>）だけを使う。
    /// </summary>
    public sealed class ShopConfig
    {
        public const int ItemCount = 10;
        public const int TypeCount = 5;
        public const int CategoryCount = 4;

        /// <summary>棚に同時に並べられる品の種類（HUD の棚の枠と同じ）。</summary>
        public const int ShelfKinds = 8;

        /// <summary>1 人の客に値段を出せる回数。</summary>
        public const int MaxOffers = 3;

        public const int MaxDays = 14;
        public const long MaxMoney = 999_999_999L;
        public const int MaxPrice = 99_999;

        public const int MinTag = 50;
        public const int MaxTag = 200;
        public const int TagStep = 5;

        /// <summary>
        /// 1 日の朝に台帳へ書ける取引（仕入れ・陳列・下げる）の数。棚と倉庫の往復で台帳を際限なく伸ばせないようにし、
        /// セーブの行数の上限（<see cref="MaxLedgerEntries"/>）を超えないことを保証する。
        /// </summary>
        public const int MaxMorningEntries = 1000;

        /// <summary>1 日の客の数の上限（設定の検証と同じ値）。</summary>
        public const int MaxCustomers = 30;

        /// <summary>台帳の行数の上限：全ての日に朝の取引を上限まで書き、全ての客に売っても収まる。セーブの読み書きで同じ値を使う。</summary>
        public const int MaxLedgerEntries = MaxDays * (MaxMorningEntries + MaxCustomers);

        /// <summary>提示できる額の上限（基準価格の %）。</summary>
        public const int MaxOfferPercent = 300;

        public ItemConfig[] Items = DefaultItems();
        public CustomerTypeConfig[] Types = DefaultTypes();

        public int Days = 7;
        public int StartFunds = 1500;

        /// <summary>7 日後の利益（最終資金 − 初期資金）の目標と、星 2・3 の閾値。</summary>
        public int GoalProfit = 3000;
        public int TwoStarProfit = 4500;
        public int ThreeStarProfit = 6000;

        /// <summary>棚に置ける 1 種あたりの数。</summary>
        public int ShelfPerItem = 6;

        /// <summary>倉庫に置ける総数。</summary>
        public int WarehouseCapacity = 60;

        /// <summary>卸値の範囲（基準価格の %）。品と日ごとに乱数で決める。</summary>
        public int WholesaleMin = 50;
        public int WholesaleMax = 70;

        public int CustomersMin = 8;
        public int CustomersMax = 12;

        /// <summary>流行・不人気の需要の倍率（千分率）。</summary>
        public int HotPermille = 1500;
        public int ColdPermille = 700;

        /// <summary>品を選ぶ抽選で「何も買わない」の重み（品の重みは千分率の積で 1000 前後）。</summary>
        public int BrowseWeight = 300;

        /// <summary>はじめの値札（%）。</summary>
        public int DefaultTag = 100;

        public static ItemConfig[] DefaultItems() => new ItemConfig[]
        {
            new() { Name = "薬草", Category = Category.Medicine, BasePrice = 40, Supply = 8 },
            new() { Name = "回復薬", Category = Category.Medicine, BasePrice = 120, Supply = 6 },
            new() { Name = "パン", Category = Category.Food, BasePrice = 30, Supply = 8 },
            new() { Name = "チーズ", Category = Category.Food, BasePrice = 90, Supply = 6 },
            new() { Name = "ロープ", Category = Category.Tool, BasePrice = 80, Supply = 6 },
            new() { Name = "ナイフ", Category = Category.Tool, BasePrice = 150, Supply = 5 },
            new() { Name = "ランタン", Category = Category.Tool, BasePrice = 260, Supply = 4 },
            new() { Name = "ブローチ", Category = Category.Accessory, BasePrice = 350, Supply = 3 },
            new() { Name = "香水", Category = Category.Accessory, BasePrice = 450, Supply = 3 },
            new() { Name = "指輪", Category = Category.Accessory, BasePrice = 600, Supply = 2 },
        };

        /// <summary>道具・薬・食品・装飾の順の好み。</summary>
        public static CustomerTypeConfig[] DefaultTypes() => new CustomerTypeConfig[]
        {
            new() { Name = "子ども", Budget = 150, Likes = new[] { 800, 900, 1300, 1100 }, ExpectMin = 70, ExpectMax = 85, ToleranceMin = 100, ToleranceMax = 115, Haggle = 30, Patience = 2, Weight = 20 },
            new() { Name = "冒険者", Budget = 600, Likes = new[] { 1300, 1300, 1000, 700 }, ExpectMin = 75, ExpectMax = 90, ToleranceMin = 105, ToleranceMax = 125, Haggle = 50, Patience = 2, Weight = 30 },
            new() { Name = "貴婦人", Budget = 3000, Likes = new[] { 800, 900, 1000, 1400 }, ExpectMin = 85, ExpectMax = 95, ToleranceMin = 115, ToleranceMax = 150, Haggle = 20, Patience = 3, Weight = 15 },
            new() { Name = "商人", Budget = 2000, Likes = new[] { 1000, 1000, 1000, 1000 }, ExpectMin = 70, ExpectMax = 80, ToleranceMin = 100, ToleranceMax = 110, Haggle = 70, Patience = 3, Weight = 15 },
            new() { Name = "お年寄り", Budget = 800, Likes = new[] { 900, 1300, 1200, 900 }, ExpectMin = 80, ExpectMax = 90, ToleranceMin = 105, ToleranceMax = 125, Haggle = 40, Patience = 3, Weight = 20 },
        };

        public ShopConfig Copy()
        {
            var c = (ShopConfig)MemberwiseClone();
            c.Items = Items == null ? null! : Array.ConvertAll(Items, x => x?.Copy()!);
            c.Types = Types == null ? null! : Array.ConvertAll(Types, x => x?.Copy()!);
            return c;
        }

        /// <summary>範囲の外の値と、値の組み合わせの誤りを全て挙げる（空なら有効）。積と和は long で数える。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(Days), Days, 1, MaxDays);
            Range(nameof(StartFunds), StartFunds, 0, 9_999_999);
            Range(nameof(GoalProfit), GoalProfit, 1, 9_999_999);
            Range(nameof(TwoStarProfit), TwoStarProfit, 1, 9_999_999);
            Range(nameof(ThreeStarProfit), ThreeStarProfit, 1, 9_999_999);
            if (!(GoalProfit <= TwoStarProfit && TwoStarProfit <= ThreeStarProfit))
            {
                e.Add($"目標と星の閾値は {nameof(GoalProfit)} ≤ {nameof(TwoStarProfit)} ≤ {nameof(ThreeStarProfit)}（{GoalProfit}・{TwoStarProfit}・{ThreeStarProfit}）");
            }

            Range(nameof(ShelfPerItem), ShelfPerItem, 1, 99);
            Range(nameof(WarehouseCapacity), WarehouseCapacity, 1, 999);
            Range(nameof(WholesaleMin), WholesaleMin, 1, 100);
            Range(nameof(WholesaleMax), WholesaleMax, 1, 100);
            if (WholesaleMin > WholesaleMax) { e.Add($"{nameof(WholesaleMin)}（{WholesaleMin}）は {nameof(WholesaleMax)}（{WholesaleMax}）以下"); }
            Range(nameof(CustomersMin), CustomersMin, 1, MaxCustomers);
            Range(nameof(CustomersMax), CustomersMax, 1, MaxCustomers);
            if (CustomersMin > CustomersMax) { e.Add($"{nameof(CustomersMin)}（{CustomersMin}）は {nameof(CustomersMax)}（{CustomersMax}）以下"); }
            Range(nameof(HotPermille), HotPermille, 1000, 3000);
            Range(nameof(ColdPermille), ColdPermille, 100, 1000);
            Range(nameof(BrowseWeight), BrowseWeight, 0, 100_000);
            Range(nameof(DefaultTag), DefaultTag, MinTag, MaxTag);
            if (DefaultTag % TagStep != 0) { e.Add($"{nameof(DefaultTag)}（{DefaultTag}）は {TagStep} の倍数"); }

            ValidateItems(e, Range);
            ValidateTypes(e, Range);

            // 1 日の売上の上限：全ての客が最も高い品を提示の上限で買っても所持金の上限を超えない
            long maxBase = 0;
            if (Items != null)
            {
                foreach (var it in Items)
                {
                    if (it != null) { maxBase = Math.Max(maxBase, it.BasePrice); }
                }
            }

            var dayMax = (long)Math.Max(0, CustomersMax) * maxBase * MaxOfferPercent / 100;
            var total = (long)Math.Max(0, StartFunds) + (dayMax * Math.Max(0, Days));
            if (total > MaxMoney) { e.Add($"資金の上限の見積もり（{total}）が {MaxMoney} を超えます"); }
            return e;
        }

        private void ValidateItems(List<string> e, Action<string, long, long, long> range)
        {
            if (Items == null || Items.Length != ItemCount)
            {
                e.Add($"商品は {ItemCount} 種（{Items?.Length ?? 0}）");
                return;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Items.Length; i++)
            {
                var it = Items[i];
                var p = $"商品 {i + 1}";
                if (it == null)
                {
                    e.Add($"{p} がありません");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(it.Name)) { e.Add($"{p} の名前が空です"); }
                else if (!names.Add(it.Name)) { e.Add($"{p} の名前 {it.Name} が重複しています"); }
                range($"{p} の分類", (int)it.Category, 0, CategoryCount - 1);
                range($"{p} の基準価格", it.BasePrice, 10, MaxPrice / (MaxOfferPercent / 100));
                range($"{p} の問屋の数", it.Supply, 0, 99);
            }
        }

        private void ValidateTypes(List<string> e, Action<string, long, long, long> range)
        {
            if (Types == null || Types.Length != TypeCount)
            {
                e.Add($"客のタイプは {TypeCount} 種（{Types?.Length ?? 0}）");
                return;
            }

            long weights = 0;
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Types.Length; i++)
            {
                var t = Types[i];
                var p = $"客のタイプ {i + 1}";
                if (t == null)
                {
                    e.Add($"{p} がありません");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(t.Name)) { e.Add($"{p} の名前が空です"); }
                else if (!names.Add(t.Name)) { e.Add($"{p} の名前 {t.Name} が重複しています"); }
                range($"{p} の予算", t.Budget, 1, MaxPrice);
                if (t.Likes == null || t.Likes.Length != CategoryCount) { e.Add($"{p} の好みは {CategoryCount} 分類（{t.Likes?.Length ?? 0}）"); }
                else
                {
                    for (int c = 0; c < t.Likes.Length; c++) { range($"{p} の好み {(Category)c}", t.Likes[c], 100, 3000); }
                }

                range($"{p} の期待の下限", t.ExpectMin, 10, 100);
                range($"{p} の期待の上限", t.ExpectMax, 10, 100);
                if (t.ExpectMin > t.ExpectMax) { e.Add($"{p} の期待は下限 ≤ 上限（{t.ExpectMin}・{t.ExpectMax}）"); }
                range($"{p} の上限の下限", t.ToleranceMin, 100, 300);
                range($"{p} の上限の上限", t.ToleranceMax, 100, 300);
                if (t.ToleranceMin > t.ToleranceMax) { e.Add($"{p} の上限は下限 ≤ 上限（{t.ToleranceMin}・{t.ToleranceMax}）"); }
                range($"{p} の言い返しの強さ", t.Haggle, 0, 100);
                range($"{p} の機嫌", t.Patience, 1, 5);
                range($"{p} の来店の重み", t.Weight, 0, 10_000);
                weights += Math.Max(0, t.Weight);
            }

            if (weights <= 0) { e.Add("来店の重みの合計が 0 です"); }
        }
    }

    /// <summary>検証済みの商品（変更できない）。</summary>
    public sealed class ItemRule
    {
        internal ItemRule(int id, ItemConfig c)
        {
            Id = id;
            Name = c.Name;
            Category = c.Category;
            BasePrice = c.BasePrice;
            Supply = c.Supply;
        }

        public int Id { get; }
        public string Name { get; }
        public Category Category { get; }
        public int BasePrice { get; }
        public int Supply { get; }

        /// <summary>基準価格の percent % の額（1 以上、切り捨て）。</summary>
        public int PriceAt(int percent) => (int)Math.Max(1L, (long)BasePrice * percent / 100);

        /// <summary>提示できる額の上限。</summary>
        public int MaxOffer => PriceAt(ShopConfig.MaxOfferPercent);
    }

    /// <summary>検証済みの客のタイプ（変更できない）。</summary>
    public sealed class CustomerType
    {
        private readonly int[] _likes;

        internal CustomerType(int id, CustomerTypeConfig c)
        {
            Id = id;
            Name = c.Name;
            Budget = c.Budget;
            _likes = (int[])c.Likes.Clone();
            ExpectMin = c.ExpectMin;
            ExpectMax = c.ExpectMax;
            ToleranceMin = c.ToleranceMin;
            ToleranceMax = c.ToleranceMax;
            Haggle = c.Haggle;
            Patience = c.Patience;
            Weight = c.Weight;
        }

        public int Id { get; }
        public string Name { get; }
        public int Budget { get; }
        public int ExpectMin { get; }
        public int ExpectMax { get; }
        public int ToleranceMin { get; }
        public int ToleranceMax { get; }
        public int Haggle { get; }
        public int Patience { get; }
        public int Weight { get; }

        public int Like(Category c) => _likes[(int)c];

        internal int[] LikesCopy() => (int[])_likes.Clone();
    }

    /// <summary>
    /// 検証済みの規則の写し（変更できない）。<see cref="ShopRun"/> は作るときにこれを持ち、複製とも共有する。
    /// </summary>
    public sealed class ShopRules
    {
        private readonly ItemRule[] _items;
        private readonly CustomerType[] _types;

        private ShopRules(ShopConfig c)
        {
            _items = new ItemRule[c.Items.Length];
            for (int i = 0; i < _items.Length; i++) { _items[i] = new ItemRule(i, c.Items[i]); }
            _types = new CustomerType[c.Types.Length];
            for (int i = 0; i < _types.Length; i++) { _types[i] = new CustomerType(i, c.Types[i]); }
            Items = Array.AsReadOnly(_items);
            Types = Array.AsReadOnly(_types);
            Days = c.Days;
            StartFunds = c.StartFunds;
            GoalProfit = c.GoalProfit;
            TwoStarProfit = c.TwoStarProfit;
            ThreeStarProfit = c.ThreeStarProfit;
            ShelfPerItem = c.ShelfPerItem;
            WarehouseCapacity = c.WarehouseCapacity;
            WholesaleMin = c.WholesaleMin;
            WholesaleMax = c.WholesaleMax;
            CustomersMin = c.CustomersMin;
            CustomersMax = c.CustomersMax;
            HotPermille = c.HotPermille;
            ColdPermille = c.ColdPermille;
            BrowseWeight = c.BrowseWeight;
            DefaultTag = c.DefaultTag;
            Fingerprint = ComputeFingerprint();
        }

        public static ShopRules Default { get; } = Create(new ShopConfig());

        public IReadOnlyList<ItemRule> Items { get; }
        public IReadOnlyList<CustomerType> Types { get; }
        public int Days { get; }
        public int StartFunds { get; }
        public int GoalProfit { get; }
        public int TwoStarProfit { get; }
        public int ThreeStarProfit { get; }
        public int ShelfPerItem { get; }
        public int WarehouseCapacity { get; }
        public int WholesaleMin { get; }
        public int WholesaleMax { get; }
        public int CustomersMin { get; }
        public int CustomersMax { get; }
        public int HotPermille { get; }
        public int ColdPermille { get; }
        public int BrowseWeight { get; }
        public int DefaultTag { get; }

        /// <summary>規則の全ての値から決まる指紋。セーブとハッシュに混ぜる。</summary>
        public uint Fingerprint { get; }

        /// <summary>検証を通らなければ例外（理由を全て含める）。</summary>
        public static ShopRules Create(ShopConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var c = config.Copy();
            var errors = c.Validate();
            if (errors.Count > 0) { throw new ArgumentException("店の設定が不正です：" + string.Join("／", errors), nameof(config)); }
            return new ShopRules(c);
        }

        public ItemRule Item(int id) => _items[id];

        public CustomerType Type(int id) => _types[id];

        public ShopConfig ToConfig() => new()
        {
            Items = Array.ConvertAll(_items, x => new ItemConfig { Name = x.Name, Category = x.Category, BasePrice = x.BasePrice, Supply = x.Supply }),
            Types = Array.ConvertAll(_types, x => new CustomerTypeConfig
            {
                Name = x.Name,
                Budget = x.Budget,
                Likes = x.LikesCopy(),
                ExpectMin = x.ExpectMin,
                ExpectMax = x.ExpectMax,
                ToleranceMin = x.ToleranceMin,
                ToleranceMax = x.ToleranceMax,
                Haggle = x.Haggle,
                Patience = x.Patience,
                Weight = x.Weight,
            }),
            Days = Days,
            StartFunds = StartFunds,
            GoalProfit = GoalProfit,
            TwoStarProfit = TwoStarProfit,
            ThreeStarProfit = ThreeStarProfit,
            ShelfPerItem = ShelfPerItem,
            WarehouseCapacity = WarehouseCapacity,
            WholesaleMin = WholesaleMin,
            WholesaleMax = WholesaleMax,
            CustomersMin = CustomersMin,
            CustomersMax = CustomersMax,
            HotPermille = HotPermille,
            ColdPermille = ColdPermille,
            BrowseWeight = BrowseWeight,
            DefaultTag = DefaultTag,
        };

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x53484F50); // "SHOP"
            foreach (var it in _items)
            {
                MixText(ref h, it.Name);
                h.Mix((int)it.Category);
                h.Mix(it.BasePrice);
                h.Mix(it.Supply);
            }

            foreach (var t in _types)
            {
                MixText(ref h, t.Name);
                h.Mix(t.Budget);
                for (int c = 0; c < ShopConfig.CategoryCount; c++) { h.Mix(t.Like((Category)c)); }
                h.Mix(t.ExpectMin);
                h.Mix(t.ExpectMax);
                h.Mix(t.ToleranceMin);
                h.Mix(t.ToleranceMax);
                h.Mix(t.Haggle);
                h.Mix(t.Patience);
                h.Mix(t.Weight);
            }

            h.Mix(Days);
            h.Mix(StartFunds);
            h.Mix(GoalProfit);
            h.Mix(TwoStarProfit);
            h.Mix(ThreeStarProfit);
            h.Mix(ShelfPerItem);
            h.Mix(WarehouseCapacity);
            h.Mix(WholesaleMin);
            h.Mix(WholesaleMax);
            h.Mix(CustomersMin);
            h.Mix(CustomersMax);
            h.Mix(HotPermille);
            h.Mix(ColdPermille);
            h.Mix(BrowseWeight);
            h.Mix(DefaultTag);
            return h.Value;
        }

        private static void MixText(ref StateHash h, string s)
        {
            h.Mix(s.Length);
            foreach (var ch in s) { h.Mix(ch); }
        }
    }
}
