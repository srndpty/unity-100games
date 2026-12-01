using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 都市の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="CityRules.Create"/> が受け付ける。
    /// 金額は 1 単位を「円」と呼ぶ整数、需要は千分率（−1000〜1000）。
    /// </summary>
    [Serializable]
    public sealed class CityConfig
    {
        public const int Width = 32;
        public const int Height = 24;
        public const int Levels = 4;
        public const int MaxDemand = 1000;

        /// <summary>固定マップ（上の行から。'.' 陸、'~' 水、'E' 外部の道路の入口）。地形編集はしない。</summary>
        public static readonly IReadOnlyList<string> DefaultLayout = Array.AsReadOnly(new[]
        {
            "...................~~...........",
            "...................~~...........",
            "....................~~..........",
            "....................~~..........",
            "....................~~..........",
            ".....................~~.........",
            "................................",
            ".....................~~.........",
            ".....................~~.........",
            "......................~~........",
            "......................~~........",
            "......................~~........",
            "E.....................~~........",
            ".....................~~.........",
            ".....................~~.........",
            "....................~~..........",
            "....................~~..........",
            "................................",
            "...................~~...........",
            "...................~~...........",
            "..................~~............",
            "..................~~............",
            ".................~~.............",
            ".................~~.............",
        });

        /// <summary>1 か月の Tick 数（1 倍で 10 Tick/秒）。</summary>
        public int TicksPerMonth = 30;

        /// <summary>期限（月）。</summary>
        public int Months = 120;

        public int StartFunds = 10000;

        /// <summary>勝利の人口。</summary>
        public int GoalPopulation = 2000;

        /// <summary>この月までに勝てば星 2（1 から数えた月）。</summary>
        public int TwoStarMonth = 72;

        /// <summary>この月までに勝てば星 3。</summary>
        public int ThreeStarMonth = 48;

        /// <summary>資金が負のままこの月数続くと破産。</summary>
        public int BankruptMonths = 12;

        public int RoadCost = 10;
        public int LineCost = 5;
        public int ZoneCost = 20;
        public int PlantCost = 3000;
        public int BulldozeCost = 1;

        public int RoadUpkeep = 1;
        public int LineUpkeep;
        public int PlantUpkeep = 50;

        /// <summary>発電所 1 つが通電できる区画の数。</summary>
        public int PlantCapacity = 60;

        /// <summary>通勤できる道路の距離（マス）。</summary>
        public int CommuteDistance = 20;

        /// <summary>段階 0〜3 の住人。</summary>
        public int[] ResidentsPerLevel = { 0, 8, 20, 40 };

        /// <summary>段階 0〜3 の仕事（商業・工業）。</summary>
        public int[] JobsPerLevel = { 0, 5, 12, 24 };

        /// <summary>住人 1 人の月の税。</summary>
        public int ResidentTax = 1;

        /// <summary>埋まった仕事 1 つの月の税。</summary>
        public int JobTax = 1;

        /// <summary>働き口がなくても来る住人。</summary>
        public int BaseResidents = 80;

        /// <summary>仕事 1 つが呼ぶ住人（千分率）。</summary>
        public int ResidentsPerJob = 1400;

        /// <summary>住人 1 人が求める商業の仕事（千分率）。</summary>
        public int CommercePerResident = 300;

        /// <summary>外から求められる工業の仕事。</summary>
        public int BaseIndustry = 60;

        /// <summary>住人 1 人が求める工業の仕事（千分率）。</summary>
        public int IndustryPerResident = 450;

        /// <summary>需要の比の分母の下限（小さい街で需要が振り切れない）。</summary>
        public int DemandScale = 200;

        /// <summary>外の景気の 1 か月の変化の最大（千分率）。</summary>
        public int EconomyStep = 60;

        /// <summary>外の景気の上下限（千分率）。</summary>
        public int EconomyMax = 300;

        /// <summary>外の景気が毎月 0 へ戻る割合（%）。不況・好況は続くが、いつかは戻る。</summary>
        public int EconomyRevert = 15;

        /// <summary>外の景気が住宅の需要に効く割合（千分率）。</summary>
        public int EconomyToResidential = 500;

        /// <summary>1 段階育つごとに使う需要（千分率）。</summary>
        public int DemandPerGrowth = 40;

        /// <summary>条件がそろった区画が 1 か月に育つ確率（%）。</summary>
        public int GrowthPercent = 30;

        /// <summary>停電・道路なしの区画が 1 か月に衰える確率（%）。</summary>
        public int DecayPercent = 25;

        /// <summary>需要が負のときに区画が衰える確率（%）。</summary>
        public int DeclinePercent = 10;

        /// <summary>上の行から書いたマップ。</summary>
        public string[] Layout = new List<string>(DefaultLayout).ToArray();

        public CityConfig Copy()
        {
            var c = (CityConfig)MemberwiseClone();
            c.ResidentsPerLevel = (int[])ResidentsPerLevel.Clone();
            c.JobsPerLevel = (int[])JobsPerLevel.Clone();
            c.Layout = (string[])Layout.Clone();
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

            Range(nameof(TicksPerMonth), TicksPerMonth, 1, 600);
            Range(nameof(Months), Months, 1, 600);
            Range(nameof(StartFunds), StartFunds, 0, 100_000_000);
            Range(nameof(GoalPopulation), GoalPopulation, 1, 10_000_000);
            Range(nameof(ThreeStarMonth), ThreeStarMonth, 1, TwoStarMonth);
            Range(nameof(TwoStarMonth), TwoStarMonth, ThreeStarMonth, Months);
            Range(nameof(BankruptMonths), BankruptMonths, 1, 600);
            Range(nameof(RoadCost), RoadCost, 0, 1_000_000);
            Range(nameof(LineCost), LineCost, 0, 1_000_000);
            Range(nameof(ZoneCost), ZoneCost, 0, 1_000_000);
            Range(nameof(PlantCost), PlantCost, 0, 10_000_000);
            Range(nameof(BulldozeCost), BulldozeCost, 0, 1_000_000);
            Range(nameof(RoadUpkeep), RoadUpkeep, 0, 100_000);
            Range(nameof(LineUpkeep), LineUpkeep, 0, 100_000);
            Range(nameof(PlantUpkeep), PlantUpkeep, 0, 1_000_000);
            Range(nameof(PlantCapacity), PlantCapacity, 1, Width * Height);
            Range(nameof(CommuteDistance), CommuteDistance, 1, Width * Height);
            Range(nameof(ResidentTax), ResidentTax, 0, 100_000);
            Range(nameof(JobTax), JobTax, 0, 100_000);
            Range(nameof(BaseResidents), BaseResidents, 0, 1_000_000);
            Range(nameof(ResidentsPerJob), ResidentsPerJob, 0, 100_000);
            Range(nameof(CommercePerResident), CommercePerResident, 0, 100_000);
            Range(nameof(BaseIndustry), BaseIndustry, 0, 1_000_000);
            Range(nameof(IndustryPerResident), IndustryPerResident, 0, 100_000);
            Range(nameof(DemandScale), DemandScale, 1, 1_000_000);
            Range(nameof(EconomyMax), EconomyMax, 0, MaxDemand);
            Range(nameof(EconomyStep), EconomyStep, 0, MaxDemand);
            Range(nameof(EconomyRevert), EconomyRevert, 0, 100);
            Range(nameof(EconomyToResidential), EconomyToResidential, 0, 1000);
            Range(nameof(DemandPerGrowth), DemandPerGrowth, 1, 2 * MaxDemand);
            Range(nameof(GrowthPercent), GrowthPercent, 0, 100);
            Range(nameof(DecayPercent), DecayPercent, 0, 100);
            Range(nameof(DeclinePercent), DeclinePercent, 0, 100);
            LevelErrors(nameof(ResidentsPerLevel), ResidentsPerLevel, e);
            LevelErrors(nameof(JobsPerLevel), JobsPerLevel, e);
            LayoutErrors(Layout, e);

            // 実行時の積と和の上限：区画が全て最大の段階でも人口・仕事・税・維持費が int・long に収まる
            if (e.Count == 0)
            {
                long tiles = Width * Height;
                var people = tiles * ResidentsPerLevel[Levels - 1];
                var jobs = tiles * JobsPerLevel[Levels - 1];
                if (people > int.MaxValue / 2 || jobs > int.MaxValue / 2) { e.Add("最大の段階の住人・仕事が多すぎます"); }
                if ((people * ResidentTax) + (jobs * JobTax) > int.MaxValue) { e.Add("最大の税収が int を超えます"); }
                if (tiles * ((long)RoadUpkeep + LineUpkeep + PlantUpkeep) > int.MaxValue) { e.Add("最大の維持費が int を超えます"); }
                if ((long)ResidentsPerJob * jobs / 1000 > int.MaxValue / 2) { e.Add("仕事が呼ぶ住人が多すぎます"); }
            }

            return e;
        }

        private static void LevelErrors(string name, int[]? values, List<string> e)
        {
            if (values == null || values.Length != Levels)
            {
                e.Add($"{name} は {Levels} 段階");
                return;
            }

            if (values[0] != 0) { e.Add($"{name} の段階 0 は 0（{values[0]}）"); }
            for (var i = 1; i < Levels; i++)
            {
                if (values[i] <= values[i - 1] || values[i] > 10_000) { e.Add($"{name} は段階ごとに増え 10000 以下（段階 {i}：{values[i]}）"); }
            }
        }

        private static void LayoutErrors(string[]? layout, List<string> e)
        {
            if (layout == null || layout.Length != Height)
            {
                e.Add($"マップは {Height} 行");
                return;
            }

            var entrances = 0;
            for (var r = 0; r < Height; r++)
            {
                var row = layout[r];
                if (row == null || row.Length != Width)
                {
                    e.Add($"マップの {r + 1} 行目は {Width} 文字");
                    return;
                }

                for (var x = 0; x < Width; x++)
                {
                    var ch = row[x];
                    if (ch is not ('.' or '~' or 'E')) { e.Add($"マップの {r + 1} 行 {x + 1} 文字目が不明（{ch}）"); }
                    if (ch != 'E') { continue; }
                    entrances++;
                    if (x != 0 && x != Width - 1 && r != 0 && r != Height - 1) { e.Add($"入口はマップの端に置く（{r + 1} 行 {x + 1} 文字目）"); }
                }
            }

            if (entrances != 1) { e.Add($"入口はちょうど 1 つ（{entrances}）"); }
        }
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュに混ぜる（040）。</summary>
    public sealed class CityRules
    {
        private readonly int[] _residents;
        private readonly int[] _jobs;
        private readonly Ground[] _ground;

        private CityRules(CityConfig c)
        {
            TicksPerMonth = c.TicksPerMonth;
            Months = c.Months;
            StartFunds = c.StartFunds;
            GoalPopulation = c.GoalPopulation;
            TwoStarMonth = c.TwoStarMonth;
            ThreeStarMonth = c.ThreeStarMonth;
            BankruptMonths = c.BankruptMonths;
            RoadCost = c.RoadCost;
            LineCost = c.LineCost;
            ZoneCost = c.ZoneCost;
            PlantCost = c.PlantCost;
            BulldozeCost = c.BulldozeCost;
            RoadUpkeep = c.RoadUpkeep;
            LineUpkeep = c.LineUpkeep;
            PlantUpkeep = c.PlantUpkeep;
            PlantCapacity = c.PlantCapacity;
            CommuteDistance = c.CommuteDistance;
            ResidentTax = c.ResidentTax;
            JobTax = c.JobTax;
            BaseResidents = c.BaseResidents;
            ResidentsPerJob = c.ResidentsPerJob;
            CommercePerResident = c.CommercePerResident;
            BaseIndustry = c.BaseIndustry;
            IndustryPerResident = c.IndustryPerResident;
            DemandScale = c.DemandScale;
            EconomyStep = c.EconomyStep;
            EconomyMax = c.EconomyMax;
            EconomyRevert = c.EconomyRevert;
            EconomyToResidential = c.EconomyToResidential;
            DemandPerGrowth = c.DemandPerGrowth;
            GrowthPercent = c.GrowthPercent;
            DecayPercent = c.DecayPercent;
            DeclinePercent = c.DeclinePercent;
            _residents = (int[])c.ResidentsPerLevel.Clone();
            _jobs = (int[])c.JobsPerLevel.Clone();
            _ground = new Ground[CityConfig.Width * CityConfig.Height];
            for (var r = 0; r < CityConfig.Height; r++)
            {
                var y = CityConfig.Height - 1 - r;
                for (var x = 0; x < CityConfig.Width; x++)
                {
                    var ch = c.Layout[r][x];
                    var i = Index(x, y);
                    _ground[i] = ch == '~' ? Ground.Water : Ground.Land;
                    if (ch == 'E') { Entrance = i; }
                }
            }

            Fingerprint = ComputeFingerprint();
        }

        public static CityRules Default { get; } = Create(new CityConfig());

        public int TicksPerMonth { get; }
        public int Months { get; }
        public int StartFunds { get; }
        public int GoalPopulation { get; }
        public int TwoStarMonth { get; }
        public int ThreeStarMonth { get; }
        public int BankruptMonths { get; }
        public int RoadCost { get; }
        public int LineCost { get; }
        public int ZoneCost { get; }
        public int PlantCost { get; }
        public int BulldozeCost { get; }
        public int RoadUpkeep { get; }
        public int LineUpkeep { get; }
        public int PlantUpkeep { get; }
        public int PlantCapacity { get; }
        public int CommuteDistance { get; }
        public int ResidentTax { get; }
        public int JobTax { get; }
        public int BaseResidents { get; }
        public int ResidentsPerJob { get; }
        public int CommercePerResident { get; }
        public int BaseIndustry { get; }
        public int IndustryPerResident { get; }
        public int DemandScale { get; }
        public int EconomyStep { get; }
        public int EconomyMax { get; }
        public int EconomyRevert { get; }
        public int EconomyToResidential { get; }
        public int DemandPerGrowth { get; }
        public int GrowthPercent { get; }
        public int DecayPercent { get; }
        public int DeclinePercent { get; }

        /// <summary>外部の道路の入口のマス。</summary>
        public int Entrance { get; }

        public uint Fingerprint { get; }

        public static CityRules Create(CityConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new CityRules(config);
        }

        public static int Index(int x, int y) => (y * CityConfig.Width) + x;

        public static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < CityConfig.Width && y < CityConfig.Height;

        public Ground GroundAt(int index) => _ground[index];

        public int Residents(int level) => _residents[level];

        public int Jobs(int level) => _jobs[level];

        /// <summary>道具の 1 マス（発電所は 1 基）の費用。</summary>
        public int CostOf(BuildTool tool) => tool switch
        {
            BuildTool.Road => RoadCost,
            BuildTool.Line => LineCost,
            BuildTool.Residential or BuildTool.Commercial or BuildTool.Industrial => ZoneCost,
            BuildTool.Plant => PlantCost,
            BuildTool.Bulldoze => BulldozeCost,
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x43495459); // "CITY"
            h.Mix(TicksPerMonth);
            h.Mix(Months);
            h.Mix(StartFunds);
            h.Mix(GoalPopulation);
            h.Mix(TwoStarMonth);
            h.Mix(ThreeStarMonth);
            h.Mix(BankruptMonths);
            h.Mix(RoadCost);
            h.Mix(LineCost);
            h.Mix(ZoneCost);
            h.Mix(PlantCost);
            h.Mix(BulldozeCost);
            h.Mix(RoadUpkeep);
            h.Mix(LineUpkeep);
            h.Mix(PlantUpkeep);
            h.Mix(PlantCapacity);
            h.Mix(CommuteDistance);
            h.Mix(ResidentTax);
            h.Mix(JobTax);
            h.Mix(BaseResidents);
            h.Mix(ResidentsPerJob);
            h.Mix(CommercePerResident);
            h.Mix(BaseIndustry);
            h.Mix(IndustryPerResident);
            h.Mix(DemandScale);
            h.Mix(EconomyStep);
            h.Mix(EconomyMax);
            h.Mix(EconomyRevert);
            h.Mix(EconomyToResidential);
            h.Mix(DemandPerGrowth);
            h.Mix(GrowthPercent);
            h.Mix(DecayPercent);
            h.Mix(DeclinePercent);
            foreach (var v in _residents) { h.Mix(v); }
            foreach (var v in _jobs) { h.Mix(v); }
            foreach (var g in _ground) { h.Mix((int)g); }
            h.Mix(Entrance);
            return h.Value;
        }
    }
}
