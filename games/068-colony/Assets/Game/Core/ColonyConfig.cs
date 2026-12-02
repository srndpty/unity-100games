using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>地面。Unity の <c>Terrain</c> と名前を重ねない（059）。</summary>
    public enum Ground
    {
        Grass = 0,

        /// <summary>肥沃な土。畑はここにだけ作れる。</summary>
        Soil = 1,

        /// <summary>岩。通れない・何も置けない。</summary>
        Rock = 2,

        /// <summary>水。通れない・何も置けない。</summary>
        Water = 3,
    }

    /// <summary>品目。</summary>
    public enum ItemKind
    {
        None = 0,
        Wood = 1,

        /// <summary>作物。調理の材料。飢餓のときだけそのまま食べる。</summary>
        Crop = 2,
        Meal = 3,
    }

    /// <summary>設備（10 種）。1 マスに 1 つ。区画（資材置き場・畑）は置いた時点で完成する。</summary>
    public enum StructureKind
    {
        None = 0,
        Bed = 1,
        Stove = 2,
        Shelf = 3,
        Stockpile = 4,
        Field = 5,
        Wall = 6,
        Door = 7,
        Torch = 8,
        Table = 9,
        Floor = 10,
    }

    /// <summary>仕事の種類（5 種）。優先度表の列。</summary>
    public enum JobKind
    {
        Build = 0,
        Haul = 1,
        Chop = 2,
        Grow = 3,
        Cook = 4,
    }

    public static class Kinds
    {
        public const int StructureCount = 10;
        public const int JobCount = 5;
        public const int ItemCount = 4;

        public static bool IsZone(StructureKind k) => k == StructureKind.Stockpile || k == StructureKind.Field;

        public static bool IsValidStructure(StructureKind k) => k >= StructureKind.Bed && k <= StructureKind.Floor;

        public static bool IsValidJob(JobKind j) => j >= JobKind.Build && j <= JobKind.Cook;

        public static bool IsItem(ItemKind k) => k >= ItemKind.Wood && k <= ItemKind.Meal;
    }

    /// <summary>
    /// コロニーの規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="ColonyRules.Create"/> が受け付ける。
    /// 時間は Tick（30 Tick/秒）。欲求は 0〜<see cref="NeedMax"/> の整数。作業量は「点」で、明るい所では 1 Tick に 2 点、夜の暗い所では 1 点進む。
    /// 地図は文字の行で、先頭の行が一番上：<c>.</c> 草地・<c>,</c> 肥沃な土・<c>#</c> 岩・<c>~</c> 水・<c>T</c> 木（草地）・
    /// <c>@</c> 住民の開始位置（草地）・<c>w</c> 木材の山（草地）・<c>m</c> 食事の山（草地）。
    /// </summary>
    [Serializable]
    public sealed class ColonyConfig
    {
        public const int TicksPerSecond = 30;
        public const int ColonistCount = 3;
        public const int MaxWidth = 64;
        public const int MaxHeight = 40;

        /// <summary>明るい所の作業の進み（点/Tick）。</summary>
        public const int LitWorkRate = 2;

        /// <summary>夜の暗い所の作業の進み（点/Tick）。</summary>
        public const int DarkWorkRate = 1;

        /// <summary>既定の地図（40 × 24）。開始地点は中央の左、肥沃な土はその下、木は右と上に固まる。</summary>
        public string[] MapRows =
        {
            "......TTTT.........TTTTT................",
            ".....TTTTTT.......TTTTTTT.....##........",
            "......TTTT.........TTTTT.....###....TT..",
            "..............................#....TTTT.",
            "...##..............................TTTT.",
            "...###..............................TT..",
            "....#...................................",
            "..................~~~~..................",
            ".................~~~~~~.................",
            "..........w......~~~~~.............TTT..",
            "........@...m.....~~~.............TTTTT.",
            ".........@.........................TTT..",
            "........@...w...........................",
            "........................................",
            "......,,,,,,,,..........................",
            "......,,,,,,,,..............##..........",
            "......,,,,,,,,..............###.........",
            "......,,,,,,,,...............#....TT....",
            "...........................TT....TTTT...",
            "..TT......................TTTT....TT....",
            ".TTTT......................TT...........",
            "..TT....................................",
            "..............~~~.......................",
            ".............~~~~~......................",
        };

        public string[] Names = { "ハル", "ミナ", "ソウ" };

        /// <summary>1 日の長さ（Tick）。</summary>
        public int DayTicks = 3600;

        /// <summary>夜が始まる、1 日の中の Tick。この Tick から 1 日の終わりまで夜。</summary>
        public int NightStart = 2400;

        /// <summary>生き延びる日数。この日数ぶんの Tick に達したら勝敗を決める。</summary>
        public int Days = 7;

        /// <summary>欲求の上限。</summary>
        public int NeedMax = 10000;

        /// <summary>空腹の減り（/Tick）。</summary>
        public int HungerDecay = 3;

        /// <summary>休息の減り（/Tick、寝ていない間）。</summary>
        public int RestDecay = 2;

        /// <summary>ベッドで寝たときの休息の回復（/Tick）。</summary>
        public int BedRestGain = 8;

        /// <summary>床で寝たときの休息の回復（/Tick）。</summary>
        public int GroundRestGain = 4;

        /// <summary>空腹：この値を下回ると、食べるが仕事に勝つ（今の仕事は終えてから）。</summary>
        public int HungryBelow = 4000;

        /// <summary>飢餓：この値を下回ると、今の行動を中断して食べに行く。作物もそのまま食べる。</summary>
        public int StarvingBelow = 1500;

        /// <summary>疲れ：この値を下回ると寝る候補が出る。0 になるとその場で倒れ込んで眠る。</summary>
        public int TiredBelow = 3000;

        /// <summary>空腹 0 がこの Tick 続くと倒れる（戻らない）。</summary>
        public int StarveTicks = 1800;

        /// <summary>食事 1 つの栄養。</summary>
        public int MealNutrition = 6000;

        /// <summary>作物 1 つの栄養（飢餓のときだけ食べる）。</summary>
        public int CropNutrition = 2000;

        /// <summary>食べるのにかかる Tick。</summary>
        public int EatTicks = 90;

        /// <summary>隣にテーブルがあるときの食べる Tick。</summary>
        public int TableEatTicks = 45;

        /// <summary>1 マス歩く Tick。</summary>
        public int MoveTicks = 10;

        /// <summary>床の上へ 1 マス歩く Tick。</summary>
        public int FloorMoveTicks = 6;

        /// <summary>扉を通るときに足す Tick。</summary>
        public int DoorExtraTicks = 10;

        /// <summary>一度に運べる数。</summary>
        public int CarryCap = 10;

        /// <summary>地面（資材置き場を含む）の 1 マスの山の上限。</summary>
        public int PileCap = 30;

        /// <summary>食料棚の 1 マスの上限。</summary>
        public int ShelfCap = 60;

        /// <summary>伐採の作業量（点）。</summary>
        public int ChopWork = 400;

        /// <summary>木 1 本の木材。</summary>
        public int ChopYield = 12;

        /// <summary>植える作業量（点）。</summary>
        public int PlantWork = 100;

        /// <summary>収穫の作業量（点）。</summary>
        public int HarvestWork = 100;

        /// <summary>作物が育つ Tick の中心。</summary>
        public int GrowTicks = 2400;

        /// <summary>育つ Tick のぶれ（± この値、試合のシードで決まる）。</summary>
        public int GrowJitter = 300;

        /// <summary>1 マスの収穫の数。</summary>
        public int CropYield = 4;

        /// <summary>調理の作業量（点）。</summary>
        public int CookWork = 360;

        /// <summary>食事 1 つに使う作物。</summary>
        public int CropsPerMeal = 2;

        /// <summary>たいまつの明かりの届く範囲（チェビシェフ距離）。</summary>
        public int TorchRadius = 3;

        /// <summary>設備ごとの木材の費用（<see cref="StructureKind"/> の順、Bed から Floor）。区画は 0 であること。</summary>
        public int[] StructureCost = { 30, 40, 20, 0, 0, 5, 10, 5, 20, 2 };

        /// <summary>設備ごとの建設の作業量（点、Bed から Floor）。区画は 0 であること。</summary>
        public int[] StructureWork = { 600, 800, 400, 0, 0, 240, 400, 120, 400, 80 };

        /// <summary>優先度 1〜4 の仕事の効用（高い順）。</summary>
        public int[] PriorityUtility = { 500, 400, 300, 200 };

        /// <summary>仕事の効用から引く距離の費用：歩く Tick ÷ この値。</summary>
        public int DistanceDivisor = 20;

        /// <summary>食べるの効用：空腹 <see cref="HungryBelow"/> で この値、<see cref="StarvingBelow"/> で <see cref="EatStarvingUtility"/>、0 で <see cref="EatMaxUtility"/>（区分線形）。</summary>
        public int EatHungryUtility = 600;
        public int EatStarvingUtility = 900;
        public int EatMaxUtility = 1000;

        /// <summary>寝るの効用：休息 <see cref="TiredBelow"/> で この値、0 で <see cref="SleepMaxUtility"/>。</summary>
        public int SleepTiredUtility = 550;
        public int SleepMaxUtility = 850;

        /// <summary>やることがないときに待つ Tick。</summary>
        public int IdleTicks = 60;

        /// <summary>住民ごとの初期の優先度（住民 × 仕事 5 種、0 はしない・1 が高い）。</summary>
        public int[] InitialPriorities =
        {
            1, 2, 3, 3, 3,
            3, 2, 1, 3, 3,
            3, 3, 3, 1, 1,
        };

        /// <summary>初期の木材の山 1 つの数。</summary>
        public int InitialWood = 30;

        /// <summary>初期の食事の山 1 つの数。</summary>
        public int InitialMeals = 12;

        /// <summary>初期の欲求のぶれ（上限からこの範囲だけ下げる、試合のシードで決まる）。</summary>
        public int InitialNeedJitter = 2000;

        /// <summary>星 3 に要る、勝った時点の食料の備蓄（食事 ＋ 作物 ÷ 食事 1 つの作物）。</summary>
        public int ThreeStarFood = 10;

        public ColonyConfig Copy()
        {
            var c = (ColonyConfig)MemberwiseClone();
            c.MapRows = (string[])MapRows.Clone();
            c.Names = (string[])Names.Clone();
            c.StructureCost = (int[])StructureCost.Clone();
            c.StructureWork = (int[])StructureWork.Clone();
            c.PriorityUtility = (int[])PriorityUtility.Clone();
            c.InitialPriorities = (int[])InitialPriorities.Clone();
            return c;
        }

        /// <summary>範囲の外の値を理由付きで返す（空なら正しい）。積と和は long で確かめる（041・043）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(DayTicks), DayTicks, 300, 1_000_000);
            Range(nameof(NightStart), NightStart, 1, DayTicks);
            Range(nameof(Days), Days, 1, 100);
            Range("総 Tick（Days × DayTicks）", (long)Days * DayTicks, 1, 100_000_000);
            Range(nameof(NeedMax), NeedMax, 100, 1_000_000);
            Range(nameof(HungerDecay), HungerDecay, 1, NeedMax);
            Range(nameof(RestDecay), RestDecay, 1, NeedMax);
            Range(nameof(BedRestGain), BedRestGain, 1, NeedMax);
            Range(nameof(GroundRestGain), GroundRestGain, 1, BedRestGain);
            Range(nameof(StarvingBelow), StarvingBelow, 1, (long)HungryBelow - 1);
            Range(nameof(HungryBelow), HungryBelow, (long)StarvingBelow + 1, NeedMax);
            Range(nameof(TiredBelow), TiredBelow, 1, NeedMax);
            Range(nameof(StarveTicks), StarveTicks, 1, 1_000_000);
            Range(nameof(MealNutrition), MealNutrition, 1, NeedMax);
            Range(nameof(CropNutrition), CropNutrition, 1, NeedMax);
            Range(nameof(EatTicks), EatTicks, 1, 10_000);
            Range(nameof(TableEatTicks), TableEatTicks, 1, EatTicks);
            Range(nameof(MoveTicks), MoveTicks, 1, 1000);
            Range(nameof(FloorMoveTicks), FloorMoveTicks, 1, MoveTicks);
            Range(nameof(DoorExtraTicks), DoorExtraTicks, 0, 1000);
            Range(nameof(CarryCap), CarryCap, 1, 1000);
            Range(nameof(PileCap), PileCap, CarryCap, 10_000);
            Range(nameof(ShelfCap), ShelfCap, PileCap, 10_000);
            Range(nameof(ChopWork), ChopWork, 1, 1_000_000);
            Range(nameof(ChopYield), ChopYield, 1, PileCap);
            Range(nameof(PlantWork), PlantWork, 1, 1_000_000);
            Range(nameof(HarvestWork), HarvestWork, 1, 1_000_000);
            Range(nameof(GrowJitter), GrowJitter, 0, 1_000_000);
            Range(nameof(GrowTicks), GrowTicks, (long)GrowJitter + 1, 10_000_000);
            Range(nameof(CropYield), CropYield, 1, PileCap);
            Range(nameof(CookWork), CookWork, 1, 1_000_000);
            Range(nameof(CropsPerMeal), CropsPerMeal, 1, CarryCap);
            Range(nameof(TorchRadius), TorchRadius, 0, 20);
            Range(nameof(DistanceDivisor), DistanceDivisor, 1, 1_000_000);
            Range(nameof(IdleTicks), IdleTicks, 1, 10_000);
            Range(nameof(InitialWood), InitialWood, 0, PileCap);
            Range(nameof(InitialMeals), InitialMeals, 0, PileCap);
            Range(nameof(InitialNeedJitter), InitialNeedJitter, 0, (long)NeedMax - HungryBelow);
            Range(nameof(ThreeStarFood), ThreeStarFood, 0, 1_000_000);

            if (Names == null || Names.Length != ColonistCount) { e.Add($"{nameof(Names)} は {ColonistCount} 人ぶん"); }

            ArrayErrors(e, nameof(StructureCost), StructureCost, Kinds.StructureCount, 0, 10_000);
            ArrayErrors(e, nameof(StructureWork), StructureWork, Kinds.StructureCount, 0, 1_000_000);
            if (StructureCost != null && StructureWork != null && StructureCost.Length == Kinds.StructureCount && StructureWork.Length == Kinds.StructureCount)
            {
                for (var i = 0; i < Kinds.StructureCount; i++)
                {
                    var kind = (StructureKind)(i + 1);
                    if (Kinds.IsZone(kind))
                    {
                        if (StructureCost[i] != 0 || StructureWork[i] != 0) { e.Add($"区画（{kind}）の費用と作業量は 0"); }
                    }
                    else if (StructureWork[i] < 1)
                    {
                        e.Add($"{kind} の作業量は 1 以上");
                    }
                }
            }

            ArrayErrors(e, nameof(PriorityUtility), PriorityUtility, 4, 1, 100_000);
            if (PriorityUtility != null && PriorityUtility.Length == 4)
            {
                for (var i = 1; i < 4; i++)
                {
                    if (PriorityUtility[i] >= PriorityUtility[i - 1]) { e.Add($"{nameof(PriorityUtility)} は高い順（優先度 1 が一番大きい）"); }
                }

                // 空腹・疲れの効用は、どの仕事にも勝つ（距離の費用を引く前の最大の仕事の効用より大きい）
                if (EatHungryUtility <= PriorityUtility[0]) { e.Add($"{nameof(EatHungryUtility)} は優先度 1 の効用より大きい"); }
                if (SleepTiredUtility <= PriorityUtility[0]) { e.Add($"{nameof(SleepTiredUtility)} は優先度 1 の効用より大きい"); }
            }

            Range(nameof(EatStarvingUtility), EatStarvingUtility, EatHungryUtility, EatMaxUtility);
            Range(nameof(EatMaxUtility), EatMaxUtility, 1, 1_000_000);
            Range(nameof(SleepMaxUtility), SleepMaxUtility, SleepTiredUtility, 1_000_000);

            // 飢餓は寝るにも勝つ（眠っている住民も飢餓で起きる）
            if (EatStarvingUtility <= SleepMaxUtility) { e.Add($"{nameof(EatStarvingUtility)} は {nameof(SleepMaxUtility)} より大きい"); }

            ArrayErrors(e, nameof(InitialPriorities), InitialPriorities, ColonistCount * Kinds.JobCount, 0, 4);
            MapErrors(e);
            return e;
        }

        private static void ArrayErrors(List<string> e, string name, int[]? values, int length, int min, int max)
        {
            if (values == null || values.Length != length)
            {
                e.Add($"{name} は {length} 個");
                return;
            }

            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] < min || values[i] > max) { e.Add($"{name}[{i}] は {min}〜{max}（{values[i]}）"); }
            }
        }

        private void MapErrors(List<string> e)
        {
            if (MapRows == null || MapRows.Length == 0)
            {
                e.Add("地図がありません");
                return;
            }

            var h = MapRows.Length;
            var w = MapRows[0] == null ? 0 : MapRows[0].Length;
            if (h < 4 || h > MaxHeight) { e.Add($"地図の高さは 4〜{MaxHeight}（{h}）"); }
            if (w < 4 || w > MaxWidth) { e.Add($"地図の幅は 4〜{MaxWidth}（{w}）"); }
            var starts = 0;
            var soil = 0;
            var trees = 0;
            for (var r = 0; r < h; r++)
            {
                var row = MapRows[r];
                if (row == null || row.Length != w)
                {
                    e.Add($"地図の {r} 行目の幅が {w} ではない");
                    return;
                }

                for (var x = 0; x < w; x++)
                {
                    var c = row[x];
                    if (!ColonyMap.IsKnown(c))
                    {
                        e.Add($"地図の {r} 行目 {x} 列目の文字が不明（{c}）");
                        continue;
                    }

                    if (c == '@') { starts++; }
                    if (c == ',') { soil++; }
                    if (c == 'T') { trees++; }
                }
            }

            if (starts != ColonistCount) { e.Add($"住民の開始位置（@）は {ColonistCount} つ（{starts}）"); }
            if (soil == 0) { e.Add("肥沃な土（,）がありません"); }
            if (trees == 0) { e.Add("木（T）がありません"); }
            if (e.Count > 0) { return; }

            // 開始位置から、全ての肥沃な土と少なくとも 1 本の木へ歩いて届く
            var map = new ColonyMap(MapRows);
            var reach = map.ReachableFrom(map.Starts[0]);
            for (var i = 0; i < map.CellCount; i++)
            {
                if (map.GroundAt(i) == Ground.Soil && !reach[i]) { e.Add($"肥沃な土（{map.XOf(i)},{map.YOf(i)}）へ開始位置から届かない"); }
            }

            foreach (var s in map.Starts)
            {
                if (!reach[s]) { e.Add("住民の開始位置どうしが歩いてつながっていない"); }
            }

            var treeReached = false;
            for (var i = 0; i < map.CellCount; i++)
            {
                if (!map.TreeAt(i)) { continue; }
                foreach (var n in map.Neighbors(i))
                {
                    if (n >= 0 && reach[n]) { treeReached = true; }
                }
            }

            if (!treeReached) { e.Add("開始位置から届く木がありません"); }
        }
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュに混ぜる（040）。</summary>
    public sealed class ColonyRules
    {
        private readonly int[] _cost;
        private readonly int[] _work;
        private readonly int[] _priorityUtility;
        private readonly int[] _initialPriorities;
        private readonly string[] _names;

        private ColonyRules(ColonyConfig c)
        {
            Map = new ColonyMap(c.MapRows);
            _names = (string[])c.Names.Clone();
            DayTicks = c.DayTicks;
            NightStart = c.NightStart;
            Days = c.Days;
            NeedMax = c.NeedMax;
            HungerDecay = c.HungerDecay;
            RestDecay = c.RestDecay;
            BedRestGain = c.BedRestGain;
            GroundRestGain = c.GroundRestGain;
            HungryBelow = c.HungryBelow;
            StarvingBelow = c.StarvingBelow;
            TiredBelow = c.TiredBelow;
            StarveTicks = c.StarveTicks;
            MealNutrition = c.MealNutrition;
            CropNutrition = c.CropNutrition;
            EatTicks = c.EatTicks;
            TableEatTicks = c.TableEatTicks;
            MoveTicks = c.MoveTicks;
            FloorMoveTicks = c.FloorMoveTicks;
            DoorExtraTicks = c.DoorExtraTicks;
            CarryCap = c.CarryCap;
            PileCap = c.PileCap;
            ShelfCap = c.ShelfCap;
            ChopWork = c.ChopWork;
            ChopYield = c.ChopYield;
            PlantWork = c.PlantWork;
            HarvestWork = c.HarvestWork;
            GrowTicks = c.GrowTicks;
            GrowJitter = c.GrowJitter;
            CropYield = c.CropYield;
            CookWork = c.CookWork;
            CropsPerMeal = c.CropsPerMeal;
            TorchRadius = c.TorchRadius;
            _cost = (int[])c.StructureCost.Clone();
            _work = (int[])c.StructureWork.Clone();
            _priorityUtility = (int[])c.PriorityUtility.Clone();
            DistanceDivisor = c.DistanceDivisor;
            EatHungryUtility = c.EatHungryUtility;
            EatStarvingUtility = c.EatStarvingUtility;
            EatMaxUtility = c.EatMaxUtility;
            SleepTiredUtility = c.SleepTiredUtility;
            SleepMaxUtility = c.SleepMaxUtility;
            IdleTicks = c.IdleTicks;
            _initialPriorities = (int[])c.InitialPriorities.Clone();
            InitialWood = c.InitialWood;
            InitialMeals = c.InitialMeals;
            InitialNeedJitter = c.InitialNeedJitter;
            ThreeStarFood = c.ThreeStarFood;
            Fingerprint = ComputeFingerprint();
        }

        public static ColonyRules Default { get; } = Create(new ColonyConfig());

        public ColonyMap Map { get; }
        public int DayTicks { get; }
        public int NightStart { get; }
        public int Days { get; }
        public long TotalTicks => (long)Days * DayTicks;
        public int NeedMax { get; }
        public int HungerDecay { get; }
        public int RestDecay { get; }
        public int BedRestGain { get; }
        public int GroundRestGain { get; }
        public int HungryBelow { get; }
        public int StarvingBelow { get; }
        public int TiredBelow { get; }
        public int StarveTicks { get; }
        public int MealNutrition { get; }
        public int CropNutrition { get; }
        public int EatTicks { get; }
        public int TableEatTicks { get; }
        public int MoveTicks { get; }
        public int FloorMoveTicks { get; }
        public int DoorExtraTicks { get; }
        public int CarryCap { get; }
        public int PileCap { get; }
        public int ShelfCap { get; }
        public int ChopWork { get; }
        public int ChopYield { get; }
        public int PlantWork { get; }
        public int HarvestWork { get; }
        public int GrowTicks { get; }
        public int GrowJitter { get; }
        public int CropYield { get; }
        public int CookWork { get; }
        public int CropsPerMeal { get; }
        public int TorchRadius { get; }
        public int DistanceDivisor { get; }
        public int EatHungryUtility { get; }
        public int EatStarvingUtility { get; }
        public int EatMaxUtility { get; }
        public int SleepTiredUtility { get; }
        public int SleepMaxUtility { get; }
        public int IdleTicks { get; }
        public int InitialWood { get; }
        public int InitialMeals { get; }
        public int InitialNeedJitter { get; }
        public int ThreeStarFood { get; }
        public uint Fingerprint { get; }

        public static ColonyRules Create(ColonyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new ColonyRules(config);
        }

        public string NameOf(int colonist) => _names[colonist];

        public int CostOf(StructureKind kind) => _cost[(int)kind - 1];

        public int WorkOf(StructureKind kind) => _work[(int)kind - 1];

        /// <summary>優先度（1〜4）の仕事の効用。</summary>
        public int PriorityUtility(int priority) => _priorityUtility[priority - 1];

        public int InitialPriority(int colonist, JobKind job) => _initialPriorities[(colonist * Kinds.JobCount) + (int)job];

        /// <summary>食べるの効用（空腹が <see cref="HungryBelow"/> 以上なら 0 ＝ 候補にしない）。区分線形の整数。</summary>
        public int EatUtility(int hunger)
        {
            if (hunger >= HungryBelow) { return 0; }
            if (hunger >= StarvingBelow)
            {
                return Lerp(HungryBelow, EatHungryUtility, StarvingBelow, EatStarvingUtility, hunger);
            }

            return Lerp(StarvingBelow, EatStarvingUtility, 0, EatMaxUtility, hunger);
        }

        /// <summary>寝るの効用（休息が <see cref="TiredBelow"/> 以上なら 0）。</summary>
        public int SleepUtility(int rest) => rest >= TiredBelow ? 0 : Lerp(TiredBelow, SleepTiredUtility, 0, SleepMaxUtility, rest);

        /// <summary>仕事の効用：優先度の値 − 歩く Tick ÷ 距離の割る数（少なくとも 1）。</summary>
        public int WorkUtility(int priority, int walkTicks)
        {
            var u = PriorityUtility(priority) - (walkTicks / DistanceDivisor);
            return u < 1 ? 1 : u;
        }

        /// <summary>勝った時点の生存者と備蓄から星（1〜3）。</summary>
        public int StarsFor(int alive, int meals, int crops)
        {
            if (alive < ColonyConfig.ColonistCount) { return 1; }
            var food = (long)meals + (crops / CropsPerMeal);
            return food >= ThreeStarFood ? 3 : 2;
        }

        /// <summary>a から b へ（a の値 va、b の値 vb）、x の値を整数で補間する（x は a と b の間）。</summary>
        private static int Lerp(int a, int va, int b, int vb, int x) =>
            (int)(va + (((long)vb - va) * (a - x) / (a - b)));

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x434F_4C4F); // "COLO"
            foreach (var v in new long[]
            {
                DayTicks, NightStart, Days, NeedMax, HungerDecay, RestDecay, BedRestGain, GroundRestGain, HungryBelow, StarvingBelow,
                TiredBelow, StarveTicks, MealNutrition, CropNutrition, EatTicks, TableEatTicks, MoveTicks, FloorMoveTicks, DoorExtraTicks,
                CarryCap, PileCap, ShelfCap, ChopWork, ChopYield, PlantWork, HarvestWork, GrowTicks, GrowJitter, CropYield, CookWork,
                CropsPerMeal, TorchRadius, DistanceDivisor, EatHungryUtility, EatStarvingUtility, EatMaxUtility, SleepTiredUtility,
                SleepMaxUtility, IdleTicks, InitialWood, InitialMeals, InitialNeedJitter, ThreeStarFood,
            })
            {
                h.Mix(v);
            }

            foreach (var v in _cost) { h.Mix(v); }
            foreach (var v in _work) { h.Mix(v); }
            foreach (var v in _priorityUtility) { h.Mix(v); }
            foreach (var v in _initialPriorities) { h.Mix(v); }
            h.Mix(Map.Width);
            h.Mix(Map.Height);
            for (var i = 0; i < Map.CellCount; i++)
            {
                h.Mix((int)Map.GroundAt(i));
                h.Mix(Map.TreeAt(i));
                h.Mix((int)Map.InitialPileAt(i));
            }

            foreach (var s in Map.Starts) { h.Mix(s); }
            return h.Value;
        }
    }

    /// <summary>地図（変更できない初期の地形）。マスの番号 ＝ y × 幅 ＋ x、y は上が正。</summary>
    public sealed class ColonyMap
    {
        private readonly Ground[] _ground;
        private readonly bool[] _tree;
        private readonly ItemKind[] _pile;
        private readonly int[] _starts;

        internal ColonyMap(string[] rows)
        {
            Height = rows.Length;
            Width = rows[0].Length;
            var n = Width * Height;
            _ground = new Ground[n];
            _tree = new bool[n];
            _pile = new ItemKind[n];
            var starts = new List<int>();
            for (var r = 0; r < Height; r++)
            {
                var y = Height - 1 - r;
                for (var x = 0; x < Width; x++)
                {
                    var cell = (y * Width) + x;
                    var c = rows[r][x];
                    _ground[cell] = c switch
                    {
                        ',' => Ground.Soil,
                        '#' => Ground.Rock,
                        '~' => Ground.Water,
                        _ => Ground.Grass,
                    };
                    _tree[cell] = c == 'T';
                    _pile[cell] = c switch { 'w' => ItemKind.Wood, 'm' => ItemKind.Meal, _ => ItemKind.None };
                    if (c == '@') { starts.Add(cell); }
                }
            }

            // 開始位置は文字の並び（上の行から）ではなく、マスの番号の順に住民へ割り当てる
            starts.Sort();
            _starts = starts.ToArray();
        }

        public int Width { get; }
        public int Height { get; }
        public int CellCount => _ground.Length;

        /// <summary>住民の開始位置（マスの番号の順）。</summary>
        public IReadOnlyList<int> Starts => Array.AsReadOnly(_starts);

        public static bool IsKnown(char c) => c is '.' or ',' or '#' or '~' or 'T' or '@' or 'w' or 'm';

        public int CellOf(int x, int y) => (y * Width) + x;

        public int XOf(int cell) => cell % Width;

        public int YOf(int cell) => cell / Width;

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool IsCell(int cell) => cell >= 0 && cell < _ground.Length;

        public Ground GroundAt(int cell) => _ground[cell];

        /// <summary>初期の木。</summary>
        public bool TreeAt(int cell) => _tree[cell];

        /// <summary>初期の山の品目。</summary>
        public ItemKind InitialPileAt(int cell) => _pile[cell];

        /// <summary>岩・水でない（木・建物は見ない）。</summary>
        public bool IsOpenGround(int cell) => _ground[cell] is Ground.Grass or Ground.Soil;

        /// <summary>上・右・下・左の隣（地図の外は −1）。</summary>
        public int[] Neighbors(int cell)
        {
            var x = XOf(cell);
            var y = YOf(cell);
            return new[]
            {
                y + 1 < Height ? cell + Width : -1,
                x + 1 < Width ? cell + 1 : -1,
                y > 0 ? cell - Width : -1,
                x > 0 ? cell - 1 : -1,
            };
        }

        /// <summary>上・右・下・左の d 番目の隣（地図の外は −1）。</summary>
        public int Neighbor(int cell, int d)
        {
            var x = XOf(cell);
            var y = YOf(cell);
            return d switch
            {
                0 => y + 1 < Height ? cell + Width : -1,
                1 => x + 1 < Width ? cell + 1 : -1,
                2 => y > 0 ? cell - Width : -1,
                _ => x > 0 ? cell - 1 : -1,
            };
        }

        /// <summary>初期の地形（木を障害とする）で歩いて届くマス。</summary>
        internal bool[] ReachableFrom(int start)
        {
            var seen = new bool[CellCount];
            var queue = new Queue<int>();
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                for (var d = 0; d < 4; d++)
                {
                    var n = Neighbor(c, d);
                    if (n < 0 || seen[n] || !IsOpenGround(n) || _tree[n]) { continue; }
                    seen[n] = true;
                    queue.Enqueue(n);
                }
            }

            return seen;
        }
    }
}
