using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>欲求（4 種）。</summary>
    public enum NeedKind
    {
        Hunger = 0,
        Energy = 1,
        Hygiene = 2,
        Fun = 3,
    }

    /// <summary>生活目標の種類。</summary>
    public enum GoalKind
    {
        /// <summary>料理を量の回数だけ最後まで作る。</summary>
        Cook = 0,

        /// <summary>本を読み終える（本棚で読んだ Tick の累計が量に届く）。</summary>
        Read = 1,

        /// <summary>出勤：出勤の時刻までに玄関を出る（帰りの時刻まで家の外）。</summary>
        Work = 2,

        /// <summary>1 日の終わりにベッドで眠っている。</summary>
        Bedtime = 3,
    }

    /// <summary>目標 1 つ（種類と量）。量は料理の回数・読む Tick。出勤と就寝は 1。</summary>
    public readonly struct GoalSpec : IEquatable<GoalSpec>
    {
        public GoalSpec(GoalKind kind, int amount)
        {
            Kind = kind;
            Amount = amount;
        }

        public GoalKind Kind { get; }
        public int Amount { get; }

        public bool Equals(GoalSpec other) => Kind == other.Kind && Amount == other.Amount;

        public override bool Equals(object? obj) => obj is GoalSpec other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 100_000) + Amount;

        public override string ToString() => $"{Kind}:{Amount}";

        public static bool operator ==(GoalSpec left, GoalSpec right) => left.Equals(right);

        public static bool operator !=(GoalSpec left, GoalSpec right) => !left.Equals(right);
    }

    public static class Kinds
    {
        public const int NeedCount = 4;
        public const int FurnitureCount = 5;

        /// <summary>家具が満たす欲求。</summary>
        public static NeedKind NeedOf(FurnitureKind kind) => kind switch
        {
            FurnitureKind.Stove => NeedKind.Hunger,
            FurnitureKind.Bed => NeedKind.Energy,
            FurnitureKind.Shower => NeedKind.Hygiene,
            _ => NeedKind.Fun,
        };
    }

    /// <summary>
    /// 生活の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="LifeRules.Create"/> が受け付ける。
    /// 1 Tick ＝ ゲーム内 1 分。欲求は 0〜<see cref="NeedMax"/> の整数。家具ごとの配列は <see cref="FurnitureKind"/> の順、住人ごとの欲求の配列は「住人 × 4 ＋ 欲求」。
    /// 目標は住人ごとに空白区切りの文字列：<c>cook:2</c>・<c>read:120</c>・<c>work</c>・<c>bed</c>。
    /// </summary>
    [Serializable]
    public sealed class LifeConfig
    {
        public const int MaxGoalsPerResident = 4;

        /// <summary>既定の間取り（24 × 14）。左上が台所、中央が居間、右上が浴室、右下が寝室、左下が玄関。</summary>
        public string[] MapRows =
        {
            "########################",
            "#SS.....#...KK..#HH....#",
            "#s......#...k...#h.....#",
            "#.......#.......#......#",
            "#...........TT.........#",
            "#...........tt.........#",
            "#......................#",
            "#.......#######..#######",
            "#.......#..............#",
            "#.......#..BB......BB..#",
            "#.......#..b.......b...#",
            "#.......#..............#",
            "#@@.....#..............#",
            "####E###################",
        };

        public string[] Names = { "アオイ", "ユウ" };

        /// <summary>1 日の始まりの時刻（分）。</summary>
        public int StartMinute = 360;

        /// <summary>1 日の長さ（Tick ＝ 分）。この Tick 数を進めた終わりに勝敗を決める。</summary>
        public int DayTicks = 1080;

        /// <summary>欲求の上限。</summary>
        public int NeedMax = 10000;

        /// <summary>欲求の減り（/Tick）。住人 × 4 ＋ 欲求。</summary>
        public int[] Decay = { 14, 8, 8, 10, 12, 12, 10, 16 };

        /// <summary>開始時の欲求の下限・上限（シードの乱数）。</summary>
        public int InitialNeedMin = 5000;

        public int InitialNeedMax = 9000;

        /// <summary>この値以上の欲求には効用がない。</summary>
        public int ContentAbove = 7000;

        /// <summary>この値で曲線が <see cref="CurveLow"/> になり、下ではもっと急に上がる。</summary>
        public int LowBelow = 3000;

        public int CurveLow = 100;

        /// <summary>欲求 0 のときの曲線の値。</summary>
        public int CurveMax = 400;

        /// <summary>飢餓：空腹がこの値を下回ると、今の行動を中断して料理しに行く。</summary>
        public int StarvingBelow = 1000;

        /// <summary>行動の長さ（Tick）。ベッドは眠りの最長。</summary>
        public int[] Duration = { 40, 480, 15, 60, 45 };

        /// <summary>使っている間の欲求の回復（/Tick）。</summary>
        public int[] Gain = { 220, 25, 700, 70, 40 };

        /// <summary>家具の効用の広告（%）。</summary>
        public int[] Advert = { 100, 100, 100, 100, 70 };

        /// <summary>料理している間の衛生の減り（/Tick、ふだんの減りに足す）。</summary>
        public int CookHygieneCost = 10;

        /// <summary>同じテレビを 2 人で見ている間の楽しみの追加の回復（/Tick）。</summary>
        public int TogetherGain = 30;

        /// <summary>もう 1 人が見ているテレビの効用の加点。</summary>
        public int TogetherBonus = 40;

        /// <summary>睡眠 0 でその場に眠り込んだときの回復（/Tick）。睡眠が <see cref="LowBelow"/> に届いたら起きる。</summary>
        public int NapGain = 30;

        /// <summary>眠っている（眠る・眠り込む）間の、睡眠以外の欲求の減りの割合（%）。</summary>
        public int SleepDecayPercent = 25;

        /// <summary>1 Tick に歩くマス。</summary>
        public int WalkPerTick = 2;

        /// <summary>移動の費用（効用 / マス）。</summary>
        public int DistanceCost = 2;

        /// <summary>まだ達成していない目標に向く行動の加点。</summary>
        public int GoalBonus = 80;

        /// <summary>行動キューの先頭の効用。</summary>
        public int QueueUtility = 700;

        /// <summary>出勤の呼び出しの間の出勤の効用。</summary>
        public int WorkUtility = 1500;

        /// <summary>飢餓の料理の効用。</summary>
        public int StarvingUtility = 3000;

        /// <summary>出勤の呼び出しが始まる時刻（分）。ここから今の行動を中断して玄関へ向かう。</summary>
        public int WorkCallMinute = 480;

        /// <summary>この時刻（分）までに玄関を出れば出勤の目標を達成する。</summary>
        public int WorkStartMinute = 540;

        /// <summary>帰ってくる時刻（分）。</summary>
        public int WorkEndMinute = 960;

        /// <summary>出勤している間の衛生の減り（/Tick、ふだんの減りに足す）。</summary>
        public int WorkHygieneCost = 4;

        /// <summary>この時刻（分）から、就寝の目標がある住人の眠るに加点する。</summary>
        public int BedtimeMinute = 1320;

        /// <summary>待つ（うろうろ）の長さ（Tick）と歩く範囲（マス、チェビシェフ）。</summary>
        public int IdleTicks = 5;

        public int IdleRadius = 4;

        /// <summary>行動キューの上限（住人ごと）。</summary>
        public int QueueCapacity = 3;

        /// <summary>住人ごとの目標。</summary>
        public string[] Goals = { "work cook:1 bed", "cook:2 read:180 bed" };

        /// <summary>読む量のぶれ（± Tick、シードの乱数）。</summary>
        public int ReadJitter = 20;

        /// <summary>勝利に許す、欲求が 0 だった Tick の合計（2 人 × 4 欲求）。</summary>
        public int ZeroLimit = 60;

        /// <summary>星 3 に要る、1 日の欲求の平均。</summary>
        public int ThreeStarAverage = 6000;

        public LifeConfig Clone()
        {
            var c = (LifeConfig)MemberwiseClone();
            c.MapRows = (string[])MapRows.Clone();
            c.Names = (string[])Names.Clone();
            c.Decay = (int[])Decay.Clone();
            c.Duration = (int[])Duration.Clone();
            c.Gain = (int[])Gain.Clone();
            c.Advert = (int[])Advert.Clone();
            c.Goals = (string[])Goals.Clone();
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

            Range(nameof(StartMinute), StartMinute, 0, 1439);
            Range(nameof(DayTicks), DayTicks, 60, 1440);
            Range("1 日の終わりの時刻（StartMinute ＋ DayTicks）", (long)StartMinute + DayTicks, 1, 1440);
            Range(nameof(NeedMax), NeedMax, 100, 1_000_000);
            Range(nameof(InitialNeedMin), InitialNeedMin, 1, NeedMax);
            Range(nameof(InitialNeedMax), InitialNeedMax, InitialNeedMin, NeedMax);
            Range(nameof(StarvingBelow), StarvingBelow, 1, (long)LowBelow - 1);
            Range(nameof(LowBelow), LowBelow, (long)StarvingBelow + 1, (long)ContentAbove - 1);
            Range(nameof(ContentAbove), ContentAbove, (long)LowBelow + 1, NeedMax);
            Range(nameof(CurveLow), CurveLow, 1, 1_000_000);
            Range(nameof(CurveMax), CurveMax, CurveLow, 1_000_000);
            Range(nameof(CookHygieneCost), CookHygieneCost, 0, NeedMax);
            Range(nameof(TogetherGain), TogetherGain, 0, NeedMax);
            Range(nameof(TogetherBonus), TogetherBonus, 0, 1_000_000);
            Range(nameof(NapGain), NapGain, 1, NeedMax);
            Range(nameof(SleepDecayPercent), SleepDecayPercent, 0, 100);
            Range(nameof(WalkPerTick), WalkPerTick, 1, 16);
            Range(nameof(DistanceCost), DistanceCost, 0, 10_000);
            Range(nameof(GoalBonus), GoalBonus, 0, 1_000_000);
            Range(nameof(IdleTicks), IdleTicks, 1, 120);
            Range(nameof(IdleRadius), IdleRadius, 1, 20);
            Range(nameof(QueueCapacity), QueueCapacity, 1, 8);
            Range(nameof(ReadJitter), ReadJitter, 0, 10_000);
            Range(nameof(ZeroLimit), ZeroLimit, 0, (long)DayTicks * HouseMap.ResidentCount * Kinds.NeedCount);
            Range(nameof(ThreeStarAverage), ThreeStarAverage, 0, NeedMax);

            var end = (long)StartMinute + DayTicks;
            Range(nameof(WorkCallMinute), WorkCallMinute, StartMinute, end);
            Range(nameof(WorkStartMinute), WorkStartMinute, (long)WorkCallMinute + 1, end);
            Range(nameof(WorkEndMinute), WorkEndMinute, (long)WorkStartMinute + 1, end);
            Range(nameof(WorkHygieneCost), WorkHygieneCost, 0, NeedMax);
            Range(nameof(BedtimeMinute), BedtimeMinute, StartMinute, end);

            ArrayErrors(e, nameof(Decay), Decay, HouseMap.ResidentCount * Kinds.NeedCount, 1, NeedMax);
            ArrayErrors(e, nameof(Duration), Duration, Kinds.FurnitureCount, 1, DayTicks);
            ArrayErrors(e, nameof(Gain), Gain, Kinds.FurnitureCount, 1, NeedMax);
            ArrayErrors(e, nameof(Advert), Advert, Kinds.FurnitureCount, 1, 1000);
            // 眠る・眠り込むの回復が睡眠の減りより大きくないと、起きる条件に届かない
            if (Decay != null && Decay.Length == HouseMap.ResidentCount * Kinds.NeedCount && Gain != null && Gain.Length == Kinds.FurnitureCount)
            {
                for (var r = 0; r < HouseMap.ResidentCount; r++)
                {
                    var energy = Decay[(r * Kinds.NeedCount) + (int)NeedKind.Energy];
                    if (NapGain <= energy) { e.Add($"{nameof(NapGain)}（{NapGain}）は住人 {r} の睡眠の減り（{energy}）より大きく"); }
                    if (Gain[(int)FurnitureKind.Bed] <= energy) { e.Add($"ベッドの回復（{Gain[(int)FurnitureKind.Bed]}）は住人 {r} の睡眠の減り（{energy}）より大きく"); }
                }
            }

            if (Names == null || Names.Length != HouseMap.ResidentCount) { e.Add($"{nameof(Names)} は {HouseMap.ResidentCount} 人ぶん"); }

            // 効用の大小関係：飢餓 ＞ 出勤 ＞ キュー ＞ ふだんの行動の最大（曲線の最大 × 広告の最大 ＋ 目標 ＋ 2 人で見る）
            if (Advert != null && Advert.Length == Kinds.FurnitureCount)
            {
                var maxAdvert = 0;
                foreach (var a in Advert) { maxAdvert = Math.Max(maxAdvert, a); }
                var normalMax = ((long)CurveMax * maxAdvert / 100) + GoalBonus + TogetherBonus;
                Range(nameof(QueueUtility), QueueUtility, normalMax + 1, 10_000_000);
            }

            Range(nameof(WorkUtility), WorkUtility, (long)QueueUtility + 1, 10_000_000);
            Range(nameof(StarvingUtility), StarvingUtility, (long)WorkUtility + 1, 10_000_000);

            var mapErrors = HouseMap.Errors(MapRows);
            e.AddRange(mapErrors);
            if (mapErrors.Count == 0 && e.Count == 0) { FeasibilityErrors(e); }

            GoalErrors(e);
            return e;
        }

        /// <summary>目標の文字列を読む（誤りは <paramref name="errors"/> に足して null）。</summary>
        public static GoalSpec[]? ParseGoals(string? text, List<string>? errors = null)
        {
            var list = new List<GoalSpec>();
            if (string.IsNullOrWhiteSpace(text))
            {
                errors?.Add("目標がありません");
                return null;
            }

            foreach (var word in text!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = word.Split(':');
                GoalKind kind;
                switch (parts[0])
                {
                    case "cook": kind = GoalKind.Cook; break;
                    case "read": kind = GoalKind.Read; break;
                    case "work": kind = GoalKind.Work; break;
                    case "bed": kind = GoalKind.Bedtime; break;
                    default:
                        errors?.Add($"目標の種類が不明（{word}）");
                        return null;
                }

                var amount = 1;
                var needsAmount = kind == GoalKind.Cook || kind == GoalKind.Read;
                if (needsAmount != (parts.Length == 2) || parts.Length > 2)
                {
                    errors?.Add(needsAmount ? $"目標 {parts[0]} には量（:数）が要る（{word}）" : $"目標 {parts[0]} に量は付けない（{word}）");
                    return null;
                }

                if (needsAmount && (!int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out amount) || amount < 1 || amount > 10_000))
                {
                    errors?.Add($"目標の量は 1〜10000（{word}）");
                    return null;
                }

                foreach (var g in list)
                {
                    if (g.Kind == kind)
                    {
                        errors?.Add($"同じ種類の目標が 2 つ（{word}）");
                        return null;
                    }
                }

                list.Add(new GoalSpec(kind, amount));
            }

            if (list.Count > MaxGoalsPerResident)
            {
                errors?.Add($"目標は {MaxGoalsPerResident} つまで（{list.Count}）");
                return null;
            }

            return list.ToArray();
        }

        private void GoalErrors(List<string> e)
        {
            if (Goals == null || Goals.Length != HouseMap.ResidentCount)
            {
                e.Add($"{nameof(Goals)} は {HouseMap.ResidentCount} 人ぶん");
                return;
            }

            for (var r = 0; r < Goals.Length; r++)
            {
                var goals = ParseGoals(Goals[r], e);
                if (goals == null || Duration == null || Duration.Length != Kinds.FurnitureCount) { continue; }

                // 目標が 1 日の長さで達成できる（必要な Tick の和 ≤ 1 日。移動は数えない下限の見積もり）
                long need = 0;
                foreach (var g in goals)
                {
                    need += g.Kind switch
                    {
                        GoalKind.Cook => (long)g.Amount * Duration[(int)FurnitureKind.Stove],
                        GoalKind.Read => (long)g.Amount + ReadJitter,
                        GoalKind.Work => (long)WorkEndMinute - WorkCallMinute,
                        _ => 0,
                    };
                }

                if (need > DayTicks) { e.Add($"住人 {r} の目標に要る Tick（{need}）が 1 日（{DayTicks}）を超える"); }
            }
        }

        /// <summary>出勤の呼び出しから出勤の時刻までに、どの席からでも玄関へ歩いて着ける。</summary>
        private void FeasibilityErrors(List<string> e)
        {
            var map = HouseMap.Parse(MapRows);
            var field = new PathField(map.CellCount);
            field.Compute(new MapGrid(map), map.Entrance);
            var far = 0;
            for (var s = 0; s < map.SeatCount; s++) { far = Math.Max(far, field.DistanceTo(map.SeatCell(s))); }
            foreach (var s in map.Starts) { far = Math.Max(far, field.DistanceTo(s)); }
            var walk = ((long)far + WalkPerTick - 1) / WalkPerTick;
            if (walk >= (long)WorkStartMinute - WorkCallMinute)
            {
                e.Add($"出勤の呼び出しから出勤の時刻まで（{WorkStartMinute - WorkCallMinute} Tick）に、一番遠い所から玄関まで歩けない（{walk} Tick）");
            }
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
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュに混ぜる（040）。</summary>
    public sealed class LifeRules
    {
        private readonly string[] _names;
        private readonly int[] _decay;
        private readonly int[] _duration;
        private readonly int[] _gain;
        private readonly int[] _advert;
        private readonly GoalSpec[][] _goals;

        private LifeRules(LifeConfig c)
        {
            Map = HouseMap.Parse(c.MapRows);
            _names = (string[])c.Names.Clone();
            StartMinute = c.StartMinute;
            DayTicks = c.DayTicks;
            NeedMax = c.NeedMax;
            _decay = (int[])c.Decay.Clone();
            InitialNeedMin = c.InitialNeedMin;
            InitialNeedMax = c.InitialNeedMax;
            ContentAbove = c.ContentAbove;
            LowBelow = c.LowBelow;
            CurveLow = c.CurveLow;
            CurveMax = c.CurveMax;
            StarvingBelow = c.StarvingBelow;
            _duration = (int[])c.Duration.Clone();
            _gain = (int[])c.Gain.Clone();
            _advert = (int[])c.Advert.Clone();
            CookHygieneCost = c.CookHygieneCost;
            TogetherGain = c.TogetherGain;
            TogetherBonus = c.TogetherBonus;
            NapGain = c.NapGain;
            SleepDecayPercent = c.SleepDecayPercent;
            WalkPerTick = c.WalkPerTick;
            DistanceCost = c.DistanceCost;
            GoalBonus = c.GoalBonus;
            QueueUtility = c.QueueUtility;
            WorkUtility = c.WorkUtility;
            StarvingUtility = c.StarvingUtility;
            WorkCallMinute = c.WorkCallMinute;
            WorkStartMinute = c.WorkStartMinute;
            WorkEndMinute = c.WorkEndMinute;
            WorkHygieneCost = c.WorkHygieneCost;
            BedtimeMinute = c.BedtimeMinute;
            IdleTicks = c.IdleTicks;
            IdleRadius = c.IdleRadius;
            QueueCapacity = c.QueueCapacity;
            _goals = new GoalSpec[HouseMap.ResidentCount][];
            for (var r = 0; r < _goals.Length; r++) { _goals[r] = LifeConfig.ParseGoals(c.Goals[r])!; }
            ReadJitter = c.ReadJitter;
            ZeroLimit = c.ZeroLimit;
            ThreeStarAverage = c.ThreeStarAverage;
            Fingerprint = ComputeFingerprint(c);
        }

        public static LifeRules Default { get; } = Create(new LifeConfig());

        public HouseMap Map { get; }
        public int StartMinute { get; }
        public int DayTicks { get; }
        public int NeedMax { get; }
        public int InitialNeedMin { get; }
        public int InitialNeedMax { get; }
        public int ContentAbove { get; }
        public int LowBelow { get; }
        public int CurveLow { get; }
        public int CurveMax { get; }
        public int StarvingBelow { get; }
        public int CookHygieneCost { get; }
        public int TogetherGain { get; }
        public int TogetherBonus { get; }
        public int NapGain { get; }
        public int SleepDecayPercent { get; }
        public int WalkPerTick { get; }
        public int DistanceCost { get; }
        public int GoalBonus { get; }
        public int QueueUtility { get; }
        public int WorkUtility { get; }
        public int StarvingUtility { get; }
        public int WorkCallMinute { get; }
        public int WorkStartMinute { get; }
        public int WorkEndMinute { get; }
        public int WorkHygieneCost { get; }
        public int BedtimeMinute { get; }
        public int IdleTicks { get; }
        public int IdleRadius { get; }
        public int QueueCapacity { get; }
        public int ReadJitter { get; }
        public int ZeroLimit { get; }
        public int ThreeStarAverage { get; }
        public uint Fingerprint { get; }

        public static LifeRules Create(LifeConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new LifeRules(config);
        }

        public string NameOf(int resident) => _names[resident];

        public int DecayOf(int resident, NeedKind need) => _decay[(resident * Kinds.NeedCount) + (int)need];

        public int DurationOf(FurnitureKind kind) => _duration[(int)kind];

        public int GainOf(FurnitureKind kind) => _gain[(int)kind];

        public int AdvertOf(FurnitureKind kind) => _advert[(int)kind];

        /// <summary>住人の目標の表（量のぶれの前）。</summary>
        public IReadOnlyList<GoalSpec> GoalsOf(int resident) => Array.AsReadOnly(_goals[resident]);

        /// <summary>
        /// 欲求の曲線（区分線形の整数）：<see cref="ContentAbove"/> 以上は 0、<see cref="LowBelow"/> で <see cref="CurveLow"/>、0 で <see cref="CurveMax"/>。
        /// 低いほど急に大きくなる。
        /// </summary>
        public int Curve(int value)
        {
            if (value >= ContentAbove) { return 0; }
            if (value >= LowBelow) { return Lerp(ContentAbove, 0, LowBelow, CurveLow, value); }
            return Lerp(LowBelow, CurveLow, 0, CurveMax, Math.Max(0, value));
        }

        private static int Lerp(int x0, int y0, int x1, int y1, int x) =>
            (int)(y0 + (((long)(y1 - y0) * (x0 - x)) / (x0 - x1)));

        private static uint ComputeFingerprint(LifeConfig c)
        {
            var h = StateHash.Start();
            foreach (var row in c.MapRows)
            {
                foreach (var ch in row) { h.Mix(ch); }
            }

            long[] scalars =
            {
                c.StartMinute, c.DayTicks, c.NeedMax, c.InitialNeedMin, c.InitialNeedMax, c.ContentAbove, c.LowBelow, c.CurveLow, c.CurveMax,
                c.StarvingBelow, c.CookHygieneCost, c.TogetherGain, c.TogetherBonus, c.NapGain, c.SleepDecayPercent, c.WalkPerTick, c.DistanceCost, c.GoalBonus,
                c.QueueUtility, c.WorkUtility, c.StarvingUtility, c.WorkCallMinute, c.WorkStartMinute, c.WorkEndMinute, c.WorkHygieneCost,
                c.BedtimeMinute, c.IdleTicks, c.IdleRadius, c.QueueCapacity, c.ReadJitter, c.ZeroLimit, c.ThreeStarAverage,
            };
            foreach (var v in scalars) { h.Mix(v); }
            foreach (var arr in new[] { c.Decay, c.Duration, c.Gain, c.Advert })
            {
                foreach (var v in arr) { h.Mix(v); }
            }

            foreach (var g in c.Goals)
            {
                foreach (var ch in g) { h.Mix(ch); }
                h.Mix(-1);
            }

            return h.Value;
        }
    }

    /// <summary>間取りだけで歩く距離を測る（家具のマスは通れない、住人どうしはすれ違える）。</summary>
    internal sealed class MapGrid : IWalkGrid
    {
        private readonly HouseMap _map;

        public MapGrid(HouseMap map) => _map = map;

        public int CellCount => _map.CellCount;

        public bool Walkable(int cell) => _map.Walkable(cell);

        public int EnterCost(int cell) => 1;

        public int Neighbor(int cell, int d) => _map.Neighbor(cell, d);
    }
}
