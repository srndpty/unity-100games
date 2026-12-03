using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>床の種類。<see cref="None"/> は床なし。</summary>
    public enum FloorKind : byte
    {
        None,
        Wood,
        Tile,
        Tatami,
    }

    /// <summary>辺の中身。扉と窓は壁に付く（扉・窓のある辺には壁もある）。</summary>
    public enum EdgeFill : byte
    {
        None,
        Wall,
        Door,
        Window,
    }

    /// <summary>部屋の種類を決める家具の印。</summary>
    public enum FurnitureTag
    {
        None,
        Bed,
        Stove,
        Sink,
        Fridge,
        Toilet,
        Bath,
        Washbasin,
        Sofa,
        Television,
    }

    /// <summary>部屋の種類（1 つの部屋が複数を兼ねうる）。</summary>
    [Flags]
    public enum RoomKind
    {
        None = 0,
        Bedroom = 1,
        Kitchen = 2,
        Bathroom = 4,
        Living = 8,
    }

    public enum RequirementKind
    {
        /// <summary>種類 <see cref="RequirementSpec.Room"/> の閉じた部屋が <see cref="RequirementSpec.Count"/> 以上。</summary>
        Rooms,

        /// <summary>寝室のベッドで寝られる人数が <see cref="RequirementSpec.Count"/> 以上。</summary>
        Sleeps,

        /// <summary>玄関があり、閉じた部屋の全てに玄関から扉を通って行ける。</summary>
        Connected,

        /// <summary>閉じていない床（壁で囲まれていない床）がない。</summary>
        Enclosed,

        /// <summary>寝室の全てに窓がある。</summary>
        BedroomWindows,

        /// <summary>浴室は他の種類を兼ねない。</summary>
        SeparateBath,
    }

    /// <summary>家具 1 種の定義（回転 0 で幅 = x、奥行き = y、正面は南）。</summary>
    [Serializable]
    public sealed class FurnitureSpec
    {
        public string Name = "";
        public int Width = 1;
        public int Depth = 1;

        /// <summary>正面の列のマスが空いた床で、間に壁がないこと（使うための場所）。</summary>
        public bool HasFront;

        /// <summary>背面の辺が全て壁（窓も可）であること。</summary>
        public bool WallBacked;

        public int Price = 100;
        public FurnitureTag Tag;

        /// <summary>寝られる人数（ベッドだけ 1 以上）。</summary>
        public int Sleeps;

        public FurnitureSpec Clone() => (FurnitureSpec)MemberwiseClone();

        internal static FurnitureSpec Of(string name, int width, int depth, bool front, bool wall, int price, FurnitureTag tag = FurnitureTag.None, int sleeps = 0) =>
            new() { Name = name, Width = width, Depth = depth, HasFront = front, WallBacked = wall, Price = price, Tag = tag, Sleeps = sleeps };
    }

    [Serializable]
    public sealed class RequirementSpec
    {
        public RequirementKind Kind;
        public RoomKind Room;
        public int Count;

        public RequirementSpec Clone() => (RequirementSpec)MemberwiseClone();

        internal static RequirementSpec Of(RequirementKind kind, int count = 0, RoomKind room = RoomKind.None) => new() { Kind = kind, Count = count, Room = room };
    }

    [Serializable]
    public sealed class BriefSpec
    {
        public string Name = "";
        public string Summary = "";
        public int Budget = 1000;
        public RequirementSpec[] Requirements = Array.Empty<RequirementSpec>();

        public BriefSpec Clone()
        {
            var c = (BriefSpec)MemberwiseClone();
            c.Requirements = Array.ConvertAll(Requirements ?? Array.Empty<RequirementSpec>(), r => r?.Clone()!);
            return c;
        }
    }

    /// <summary>
    /// 建築の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="HouseRules.Create"/> が受け付ける。
    /// 金額は整数の「円」。
    /// </summary>
    [Serializable]
    public sealed class HouseConfig
    {
        public const int MaxFurnitureKinds = 32;
        public const int MaxSize = 4;
        public const int MaxPrice = 100000;
        public const int MaxBudget = 10000000;
        public const int MaxBriefs = 8;
        public const int MaxRequirements = 16;

        /// <summary>床 1 マスの価格（板・タイル・畳の順）。</summary>
        public int[] FloorPrices = { 10, 15, 12 };

        /// <summary>壁 1 辺の価格。</summary>
        public int WallPrice = 20;

        /// <summary>扉 1 つの価格（壁の価格とは別）。</summary>
        public int DoorPrice = 100;

        public int WindowPrice = 80;

        /// <summary>取り消せる操作の数（超えたら古いものから捨てる）。</summary>
        public int HistoryLimit = 200;

        public FurnitureSpec[] Furniture = DefaultFurniture();

        public BriefSpec[] Briefs = DefaultBriefs();

        public static FurnitureSpec[] DefaultFurniture() => new[]
        {
            FurnitureSpec.Of("シングルベッド", 1, 2, false, false, 300, FurnitureTag.Bed, 1),
            FurnitureSpec.Of("ダブルベッド", 2, 2, false, false, 500, FurnitureTag.Bed, 2),
            FurnitureSpec.Of("タンス", 2, 1, true, true, 200),
            FurnitureSpec.Of("机", 2, 1, false, false, 150),
            FurnitureSpec.Of("椅子", 1, 1, false, false, 40),
            FurnitureSpec.Of("ソファ", 3, 1, true, false, 400, FurnitureTag.Sofa),
            FurnitureSpec.Of("ローテーブル", 2, 1, false, false, 100),
            FurnitureSpec.Of("食卓", 2, 2, false, false, 300),
            FurnitureSpec.Of("食卓の椅子", 1, 1, false, false, 50),
            FurnitureSpec.Of("テレビ台", 2, 1, true, true, 250, FurnitureTag.Television),
            FurnitureSpec.Of("本棚", 2, 1, true, true, 180),
            FurnitureSpec.Of("コンロ", 1, 1, true, true, 350, FurnitureTag.Stove),
            FurnitureSpec.Of("冷蔵庫", 1, 1, true, true, 400, FurnitureTag.Fridge),
            FurnitureSpec.Of("流し台", 2, 1, true, true, 300, FurnitureTag.Sink),
            FurnitureSpec.Of("調理台", 1, 1, true, true, 120),
            FurnitureSpec.Of("トイレ", 1, 1, true, true, 250, FurnitureTag.Toilet),
            FurnitureSpec.Of("浴槽", 2, 1, false, true, 450, FurnitureTag.Bath),
            FurnitureSpec.Of("洗面台", 1, 1, true, true, 200, FurnitureTag.Washbasin),
            FurnitureSpec.Of("観葉植物", 1, 1, false, false, 60),
            FurnitureSpec.Of("照明スタンド", 1, 1, false, false, 80),
        };

        public static BriefSpec[] DefaultBriefs() => new[]
        {
            new BriefSpec
            {
                Name = "ひとり暮らし",
                Summary = "寝室・台所・浴室のある小さな家",
                Budget = 4500,
                Requirements = new[]
                {
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Bedroom),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Kitchen),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Bathroom),
                    RequirementSpec.Of(RequirementKind.Sleeps, 1),
                    RequirementSpec.Of(RequirementKind.SeparateBath),
                    RequirementSpec.Of(RequirementKind.Enclosed),
                    RequirementSpec.Of(RequirementKind.Connected),
                },
            },
            new BriefSpec
            {
                Name = "ふたり暮らし",
                Summary = "居間のある家。寝室には窓を",
                Budget = 6500,
                Requirements = new[]
                {
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Bedroom),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Kitchen),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Bathroom),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Living),
                    RequirementSpec.Of(RequirementKind.Sleeps, 2),
                    RequirementSpec.Of(RequirementKind.BedroomWindows),
                    RequirementSpec.Of(RequirementKind.SeparateBath),
                    RequirementSpec.Of(RequirementKind.Enclosed),
                    RequirementSpec.Of(RequirementKind.Connected),
                },
            },
            new BriefSpec
            {
                Name = "4 人家族",
                Summary = "寝室 2 つで 4 人が眠れる家",
                Budget = 8500,
                Requirements = new[]
                {
                    RequirementSpec.Of(RequirementKind.Rooms, 2, RoomKind.Bedroom),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Kitchen),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Bathroom),
                    RequirementSpec.Of(RequirementKind.Rooms, 1, RoomKind.Living),
                    RequirementSpec.Of(RequirementKind.Sleeps, 4),
                    RequirementSpec.Of(RequirementKind.BedroomWindows),
                    RequirementSpec.Of(RequirementKind.SeparateBath),
                    RequirementSpec.Of(RequirementKind.Enclosed),
                    RequirementSpec.Of(RequirementKind.Connected),
                },
            },
        };

        public HouseConfig Clone()
        {
            var c = (HouseConfig)MemberwiseClone();
            c.FloorPrices = (int[])(FloorPrices ?? Array.Empty<int>()).Clone();
            c.Furniture = Array.ConvertAll(Furniture ?? Array.Empty<FurnitureSpec>(), f => f?.Clone()!);
            c.Briefs = Array.ConvertAll(Briefs ?? Array.Empty<BriefSpec>(), b => b?.Clone()!);
            return c;
        }

        /// <summary>範囲外の値の説明の一覧（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            if (FloorPrices == null || FloorPrices.Length != 3) { e.Add("床の価格は 3 つ（板・タイル・畳）"); }
            else
            {
                for (var i = 0; i < FloorPrices.Length; i++) { Range(e, $"床の価格 {i + 1}", FloorPrices[i], 1, MaxPrice); }
            }

            Range(e, "壁の価格", WallPrice, 1, MaxPrice);
            Range(e, "扉の価格", DoorPrice, 1, MaxPrice);
            Range(e, "窓の価格", WindowPrice, 1, MaxPrice);
            Range(e, "取り消しの数", HistoryLimit, 1, 10000);
            FurnitureErrors(e);
            BriefErrors(e);
            return e;
        }

        private static void Range(List<string> e, string name, long value, long min, long max)
        {
            if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
        }

        private void FurnitureErrors(List<string> e)
        {
            if (Furniture == null || Furniture.Length == 0 || Furniture.Length > MaxFurnitureKinds)
            {
                e.Add($"家具の種類は 1〜{MaxFurnitureKinds}（{Furniture?.Length ?? 0}）");
                return;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < Furniture.Length; i++)
            {
                var f = Furniture[i];
                var at = $"家具 {i + 1}";
                if (f == null) { e.Add($"{at} がありません"); continue; }
                if (string.IsNullOrWhiteSpace(f.Name)) { e.Add($"{at} の名前が空です"); }
                else if (!names.Add(f.Name)) { e.Add($"{at} の名前 {f.Name} が重複しています"); }
                Range(e, $"{at} の幅", f.Width, 1, MaxSize);
                Range(e, $"{at} の奥行き", f.Depth, 1, MaxSize);
                Range(e, $"{at} の価格", f.Price, 1, MaxPrice);
                if (!Enum.IsDefined(typeof(FurnitureTag), f.Tag)) { e.Add($"{at} の印 {(int)f.Tag} は未知です"); }
                if (f.Tag == FurnitureTag.Bed) { Range(e, $"{at} の寝られる人数", f.Sleeps, 1, 4); }
                else if (f.Sleeps != 0) { e.Add($"{at} はベッドでないので寝られる人数は 0（{f.Sleeps}）"); }
            }
        }

        private void BriefErrors(List<string> e)
        {
            if (Briefs == null || Briefs.Length == 0 || Briefs.Length > MaxBriefs)
            {
                e.Add($"依頼は 1〜{MaxBriefs}（{Briefs?.Length ?? 0}）");
                return;
            }

            for (var i = 0; i < Briefs.Length; i++)
            {
                var b = Briefs[i];
                var at = $"依頼 {i + 1}";
                if (b == null) { e.Add($"{at} がありません"); continue; }
                if (string.IsNullOrWhiteSpace(b.Name)) { e.Add($"{at} の名前が空です"); }
                Range(e, $"{at} の予算", b.Budget, 1, MaxBudget);
                if (b.Requirements == null || b.Requirements.Length == 0 || b.Requirements.Length > MaxRequirements)
                {
                    e.Add($"{at} の要件は 1〜{MaxRequirements}（{b.Requirements?.Length ?? 0}）");
                    continue;
                }

                for (var j = 0; j < b.Requirements.Length; j++) { RequirementErrors(e, $"{at} の要件 {j + 1}", b.Requirements[j]); }
            }
        }

        private static void RequirementErrors(List<string> e, string at, RequirementSpec? r)
        {
            if (r == null) { e.Add($"{at} がありません"); return; }
            switch (r.Kind)
            {
                case RequirementKind.Rooms:
                    if (r.Room is not (RoomKind.Bedroom or RoomKind.Kitchen or RoomKind.Bathroom or RoomKind.Living)) { e.Add($"{at} の部屋の種類 {(int)r.Room} は 1 つの種類にする"); }
                    Range(e, $"{at} の部屋の数", r.Count, 1, 16);
                    break;
                case RequirementKind.Sleeps:
                    if (r.Room != RoomKind.None) { e.Add($"{at} に部屋の種類は不要"); }
                    Range(e, $"{at} の人数", r.Count, 1, 32);
                    break;
                case RequirementKind.Connected:
                case RequirementKind.Enclosed:
                case RequirementKind.BedroomWindows:
                case RequirementKind.SeparateBath:
                    if (r.Room != RoomKind.None || r.Count != 0) { e.Add($"{at} に部屋の種類と数は不要"); }
                    break;
                default:
                    e.Add($"{at} の種類 {(int)r.Kind} は未知です");
                    break;
            }
        }
    }

    /// <summary>家具 1 種（検証済みの写し）。</summary>
    public sealed class FurnitureType
    {
        internal FurnitureType(int index, FurnitureSpec s)
        {
            Index = index;
            Name = s.Name;
            Width = s.Width;
            Depth = s.Depth;
            HasFront = s.HasFront;
            WallBacked = s.WallBacked;
            Price = s.Price;
            Tag = s.Tag;
            Sleeps = s.Sleeps;
        }

        public int Index { get; }
        public string Name { get; }
        public int Width { get; }
        public int Depth { get; }
        public bool HasFront { get; }
        public bool WallBacked { get; }
        public int Price { get; }
        public FurnitureTag Tag { get; }
        public int Sleeps { get; }
    }

    public readonly struct Requirement : IEquatable<Requirement>
    {
        public Requirement(RequirementKind kind, RoomKind room, int count)
        {
            Kind = kind;
            Room = room;
            Count = count;
        }

        public RequirementKind Kind { get; }
        public RoomKind Room { get; }
        public int Count { get; }

        public bool Equals(Requirement other) => Kind == other.Kind && Room == other.Room && Count == other.Count;

        public override bool Equals(object? obj) => obj is Requirement other && Equals(other);

        public override int GetHashCode() => unchecked((((int)Kind * 31) + (int)Room) * 31) + Count;

        public static bool operator ==(Requirement left, Requirement right) => left.Equals(right);

        public static bool operator !=(Requirement left, Requirement right) => !left.Equals(right);
    }

    /// <summary>依頼（検証済みの写し）。</summary>
    public sealed class Brief
    {
        internal Brief(int index, BriefSpec s)
        {
            Index = index;
            Name = s.Name;
            Summary = s.Summary ?? "";
            Budget = s.Budget;
            Requirements = Array.AsReadOnly(Array.ConvertAll(s.Requirements, r => new Requirement(r.Kind, r.Room, r.Count)));
        }

        public int Index { get; }
        public string Name { get; }
        public string Summary { get; }
        public int Budget { get; }
        public IReadOnlyList<Requirement> Requirements { get; }
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュとセーブに混ぜる（040・041）。</summary>
    public sealed class HouseRules
    {
        private readonly int[] _floorPrices;

        private HouseRules(HouseConfig c)
        {
            _floorPrices = (int[])c.FloorPrices.Clone();
            WallPrice = c.WallPrice;
            DoorPrice = c.DoorPrice;
            WindowPrice = c.WindowPrice;
            HistoryLimit = c.HistoryLimit;
            var furniture = new FurnitureType[c.Furniture.Length];
            for (var i = 0; i < furniture.Length; i++) { furniture[i] = new FurnitureType(i, c.Furniture[i]); }
            Furniture = Array.AsReadOnly(furniture);
            var briefs = new Brief[c.Briefs.Length];
            for (var i = 0; i < briefs.Length; i++) { briefs[i] = new Brief(i, c.Briefs[i]); }
            Briefs = Array.AsReadOnly(briefs);
            Fingerprint = ComputeFingerprint();
        }

        public static HouseRules Default { get; } = Create(new HouseConfig());

        public int WallPrice { get; }
        public int DoorPrice { get; }
        public int WindowPrice { get; }
        public int HistoryLimit { get; }
        public IReadOnlyList<FurnitureType> Furniture { get; }
        public IReadOnlyList<Brief> Briefs { get; }
        public uint Fingerprint { get; }

        public static HouseRules Create(HouseConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new HouseRules(config);
        }

        public int FloorPrice(FloorKind kind) => kind == FloorKind.None ? 0 : _floorPrices[(int)kind - 1];

        /// <summary>辺の中身の価格（扉・窓は壁の価格を含む）。</summary>
        public int EdgePrice(EdgeFill fill) => fill switch
        {
            EdgeFill.None => 0,
            EdgeFill.Wall => WallPrice,
            EdgeFill.Door => WallPrice + DoorPrice,
            EdgeFill.Window => WallPrice + WindowPrice,
            _ => throw new ArgumentOutOfRangeException(nameof(fill)),
        };

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x484F5553); // "HOUS"
            h.Mix(Lot.Width);
            h.Mix(Lot.Height);
            foreach (var p in _floorPrices) { h.Mix(p); }
            h.Mix(WallPrice);
            h.Mix(DoorPrice);
            h.Mix(WindowPrice);
            h.Mix(HistoryLimit);
            h.Mix(Furniture.Count);
            foreach (var f in Furniture)
            {
                MixText(ref h, f.Name);
                h.Mix(f.Width);
                h.Mix(f.Depth);
                h.Mix(f.HasFront);
                h.Mix(f.WallBacked);
                h.Mix(f.Price);
                h.Mix((int)f.Tag);
                h.Mix(f.Sleeps);
            }

            h.Mix(Briefs.Count);
            foreach (var b in Briefs)
            {
                MixText(ref h, b.Name);
                h.Mix(b.Budget);
                h.Mix(b.Requirements.Count);
                foreach (var r in b.Requirements)
                {
                    h.Mix((int)r.Kind);
                    h.Mix((int)r.Room);
                    h.Mix(r.Count);
                }
            }

            return h.Value;
        }

        private static void MixText(ref StateHash h, string s)
        {
            h.Mix(s.Length);
            foreach (var ch in s) { h.Mix(ch); }
        }
    }
}
