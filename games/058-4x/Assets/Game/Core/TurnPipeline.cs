using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>精算の段が読み書きする状態の種類（宣言は実際に読み書きする値と一致させる）。</summary>
    [Flags]
    public enum Facet
    {
        None = 0,

        /// <summary>都市の有無・位置・持ち主。</summary>
        Cities = 1 << 0,

        /// <summary>マスの地形。</summary>
        Terrain = 1 << 1,

        /// <summary>研究済みの技術と研究している技術。</summary>
        Techs = 1 << 2,

        Buildings = 1 << 3,
        Population = 1 << 4,

        /// <summary>都市の今回の収穫（LastYield）と文明の収入（LastIncome）。</summary>
        Yields = 1 << 5,

        ScienceStock = 1 << 6,
        ProductionProgress = 1 << 7,
        FoodStock = 1 << 8,

        /// <summary>部隊の有無・位置・種類。</summary>
        Units = 1 << 9,

        /// <summary>部隊がこの手番に動いたか。</summary>
        Acted = 1 << 10,

        /// <summary>部隊と都市の体力。</summary>
        Health = 1 << 11,

        Vision = 1 << 12,
        Explored = 1 << 13,
        Score = 1 << 14,

        /// <summary>都市の収穫の記録（収穫したターン・そのときの持ち主・働いたマス）。生産・成長は「この精算で収穫した都市」だけを扱う。</summary>
        Harvest = 1 << 15,

        /// <summary>霧の中の記憶（最後に見た都市の持ち主・遺跡）。</summary>
        Memory = 1 << 16,
    }

    /// <summary>
    /// 精算の 1 段：名前・読むもの・「この精算で後の段が書く前の値」として読むもの・書くもの・処理。
    /// </summary>
    public sealed class Stage
    {
        public Stage(string name, Facet reads, Facet readsPrevious, Facet writes, Action<Match, int> run)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Reads = reads;
            ReadsPrevious = readsPrevious;
            Writes = writes;
            Run = run ?? throw new ArgumentNullException(nameof(run));
        }

        public string Name { get; }

        public Facet Reads { get; }

        /// <summary>後の段が書く値を、書かれる前（前のターンの値・この段の時点の値）として読むもの。<see cref="Reads"/> の一部。</summary>
        public Facet ReadsPrevious { get; }

        public Facet Writes { get; }

        public Action<Match, int> Run { get; }
    }

    /// <summary>
    /// 文明の手番の終わりの精算：段の並びと、その依存の検証（ターンの依存順序を明示する）。
    /// 規則：段 s が読む f を別の段 t が書くなら、t は s より前（s が f を「前の値」として読むと宣言したなら、t は s より後）。
    /// 依存の検証は任意の段の並びに使える。試合に使う並びは、さらに <see cref="RequiredStages"/> の段が全て揃っていること（<see cref="MissingStages"/>）。
    /// </summary>
    public sealed class TurnPipeline
    {
        public TurnPipeline(IReadOnlyList<Stage> stages)
        {
            if (stages == null) { throw new ArgumentNullException(nameof(stages)); }
            Stages = new ReadOnlyCollection<Stage>(new List<Stage>(stages));
            var errors = Validate(Stages);
            if (errors.Count > 0) { throw new ArgumentException("精算の段の順が依存に合いません：" + string.Join("／", errors), nameof(stages)); }
        }

        public ReadOnlyCollection<Stage> Stages { get; }

        /// <summary>試合の精算に要る段（欠けた並びは試合に使えない）。</summary>
        public static IReadOnlyList<string> RequiredStages { get; } = Array.AsReadOnly(new[] { "収穫", "研究", "生産", "成長", "回復", "視界", "スコア" });

        /// <summary>試合の精算に要る段のうち欠けている物（揃っていれば空）。</summary>
        public static IReadOnlyList<string> MissingStages(IReadOnlyList<Stage> stages)
        {
            if (stages == null) { throw new ArgumentNullException(nameof(stages)); }
            var names = new HashSet<string>();
            foreach (var s in stages) { names.Add(s.Name); }
            var missing = new List<string>();
            foreach (var r in RequiredStages)
            {
                if (!names.Contains(r)) { missing.Add(r); }
            }

            return missing;
        }

        /// <summary>段の並びが依存に合うかを確かめ、合わない理由を返す。</summary>
        public static IReadOnlyList<string> Validate(IReadOnlyList<Stage> stages)
        {
            if (stages == null) { throw new ArgumentNullException(nameof(stages)); }
            var errors = new List<string>();
            var names = new HashSet<string>();
            for (var s = 0; s < stages.Count; s++)
            {
                var stage = stages[s];
                if (!names.Add(stage.Name)) { errors.Add($"段「{stage.Name}」が 2 回ある"); }
                if ((stage.ReadsPrevious & ~stage.Reads) != 0) { errors.Add($"「{stage.Name}」の前の値 {stage.ReadsPrevious & ~stage.Reads} が読むものに無い"); }
                for (var t = 0; t < stages.Count; t++)
                {
                    if (t == s) { continue; }
                    var shared = stages[t].Writes & stage.Reads;
                    if (shared == Facet.None) { continue; }
                    foreach (Facet f in Enum.GetValues(typeof(Facet)))
                    {
                        if (f == Facet.None || (shared & f) == 0) { continue; }
                        var previous = (stage.ReadsPrevious & f) != 0;
                        if (!previous && t > s) { errors.Add($"「{stage.Name}」は {f} を読むが、書く「{stages[t].Name}」が後にある"); }
                        if (previous && t < s) { errors.Add($"「{stage.Name}」は {f} を前の値として読むが、書く「{stages[t].Name}」が前にある"); }
                    }
                }
            }

            return errors;
        }

        /// <summary>文明 <paramref name="civ"/> の精算を段の順に行う。</summary>
        public void Run(Match match, int civ)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            foreach (var stage in Stages)
            {
                match.AddStageEvent(civ, stage.Name);
                stage.Run(match, civ);
                if (match.IsOver) { return; }
            }
        }

        /// <summary>既定の 7 段：収穫 → 研究 → 生産 → 成長 → 回復 → 視界 → スコア。</summary>
        public static TurnPipeline Default { get; } = new(new[]
        {
            // 収穫：収穫の記録（このターンに収穫済みか）を読み、収穫と記録を書く。技術・建物・人口は後の段が書く前（前の精算までの値）を読む
            new Stage("収穫", Facet.Cities | Facet.Terrain | Facet.Techs | Facet.Buildings | Facet.Population | Facet.Harvest, Facet.Techs | Facet.Buildings | Facet.Population, Facet.Yields | Facet.Harvest, (m, c) => m.RunHarvest(c)),
            new Stage("研究", Facet.Yields | Facet.ScienceStock, Facet.None, Facet.Techs | Facet.ScienceStock, (m, c) => m.RunResearch(c)),

            // 生産：この精算で収穫した都市だけ。部隊を置くマスは地形・都市・部隊から決める
            new Stage("生産", Facet.Yields | Facet.Harvest | Facet.Techs | Facet.Population | Facet.ProductionProgress | Facet.Units | Facet.Buildings | Facet.Cities | Facet.Terrain, Facet.Population, Facet.ProductionProgress | Facet.Units | Facet.Population | Facet.Buildings, (m, c) => m.RunProduction(c)),
            new Stage("成長", Facet.Yields | Facet.Harvest | Facet.Population | Facet.FoodStock, Facet.None, Facet.Population | Facet.FoodStock, (m, c) => m.RunGrowth(c)),
            new Stage("回復", Facet.Units | Facet.Acted | Facet.Cities | Facet.Health, Facet.None, Facet.Health, (m, c) => m.RunHealing(c)),
            new Stage("視界", Facet.Units | Facet.Cities, Facet.None, Facet.Vision | Facet.Explored | Facet.Memory, (g, c) => Sight.Update(g, c)),
            new Stage("スコア", Facet.Cities | Facet.Population | Facet.Techs | Facet.Buildings | Facet.Explored, Facet.None, Facet.Score, (m, c) => m.RunScore(c)),
        });
    }
}
