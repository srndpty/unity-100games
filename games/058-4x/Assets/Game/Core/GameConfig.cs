using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 遊んで決める数値（Unity 側は設定アセットから作る）。公開フィールドは Unity のシリアライズのため。
    /// 検証して変更できない <see cref="GameRules"/> にしてから使う（056・057）。
    /// </summary>
    public sealed class GameConfig
    {
        /// <summary>盤の幅と高さ（描画の Prefab は 16 × 10 に合わせる。高さは点対称のため偶数）。</summary>
        public int Width = 16;
        public int Height = 10;

        /// <summary>試合のターン数（このターンの文明 1 の精算の後にスコアで決める）。</summary>
        public int Turns = 30;

        /// <summary>遺跡の数（点対称の組なので偶数）と、最初に入った文明の研究の加算。</summary>
        public int Ruins = 4;
        public int RuinScience = 15;

        /// <summary>都市どうしの最小の距離。</summary>
        public int CityMinDistance = 3;

        /// <summary>視界（部隊・都市）。</summary>
        public int UnitSight = 2;
        public int CitySight = 2;

        /// <summary>人口 1 が食べる食料、成長に要る食料 = 基本 + 人口 × 1 人あたり。</summary>
        public int FoodPerPop = 2;
        public int GrowthBase = 8;
        public int GrowthPerPop = 4;

        /// <summary>都市の中心のマスの最低の食料と生産。</summary>
        public int CenterFood = 3;
        public int CenterProduction = 2;

        /// <summary>穀物庫の食料・図書館の研究・人口 1 あたりの研究。</summary>
        public int GranaryFood = 2;
        public int LibraryScience = 3;
        public int SciencePerPop = 1;

        /// <summary>都市の守りの強さ = 基本 + 人口 × 1 人あたり。城壁・丘の守りの加算（%）。</summary>
        public int CityStrengthBase = 6;
        public int CityStrengthPerPop = 2;
        public int WallsPercent = 50;

        /// <summary>回復：都市・動かなかった部隊・自分の都市にいる部隊。占領した直後の都市の体力。</summary>
        public int CityHeal = 15;
        public int UnitHeal = 10;
        public int UnitHealInCity = 20;
        public int CapturedCityHp = 50;

        /// <summary>ダメージ = clamp(基本 × 攻 ÷ 守, 最小, 最大)。</summary>
        public int DamageBase = 30;
        public int DamageMin = 5;
        public int DamageMax = 60;

        public GameConfig Copy() => (GameConfig)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(Width), Width, 8, 32);
            Range(nameof(Height), Height, 6, 20);
            if (Height % 2 != 0) { e.Add($"Height は偶数（{Height}、点対称のため）"); }
            Range(nameof(Turns), Turns, 1, 200);
            Range(nameof(Ruins), Ruins, 0, 12);
            if (Ruins % 2 != 0) { e.Add($"Ruins は偶数（{Ruins}、点対称の組）"); }
            Range(nameof(RuinScience), RuinScience, 0, 200);
            Range(nameof(CityMinDistance), CityMinDistance, 2, 6);
            Range(nameof(UnitSight), UnitSight, 1, 4);
            Range(nameof(CitySight), CitySight, 1, 4);
            Range(nameof(FoodPerPop), FoodPerPop, 1, 5);
            Range(nameof(GrowthBase), GrowthBase, 1, 100);
            Range(nameof(GrowthPerPop), GrowthPerPop, 0, 50);
            Range(nameof(CenterFood), CenterFood, 0, 10);
            Range(nameof(CenterProduction), CenterProduction, 0, 10);
            Range(nameof(GranaryFood), GranaryFood, 0, 10);
            Range(nameof(LibraryScience), LibraryScience, 0, 20);
            Range(nameof(SciencePerPop), SciencePerPop, 0, 5);
            Range(nameof(CityStrengthBase), CityStrengthBase, 1, 50);
            Range(nameof(CityStrengthPerPop), CityStrengthPerPop, 0, 20);
            Range(nameof(WallsPercent), WallsPercent, 0, 300);
            Range(nameof(CityHeal), CityHeal, 0, 100);
            Range(nameof(UnitHeal), UnitHeal, 0, 100);
            Range(nameof(UnitHealInCity), UnitHealInCity, 0, 100);
            Range(nameof(CapturedCityHp), CapturedCityHp, 1, 100);
            Range(nameof(DamageBase), DamageBase, 1, 100);
            Range(nameof(DamageMin), DamageMin, 1, 100);
            Range(nameof(DamageMax), DamageMax, 1, 100);
            if (DamageMin > DamageMax) { e.Add($"DamageMin（{DamageMin}）は DamageMax（{DamageMax}）以下"); }
            if (e.Count == 0) { ValidateMapShape(e); }
            return e;
        }

        /// <summary>
        /// 盤の大きさとの組み合わせの検証：両方の開始地点に最初の都市を建てられる（開始地点どうしが都市の間の距離以上離れている）こと。
        /// 範囲の中の組み合わせで地図ができ両方が建てられることはテスト（MapShapeTests）で総当たりに確かめる。
        /// </summary>
        private void ValidateMapShape(List<string> e)
        {
            var board = new Board(Width, Height);
            var start = MapGen.StartOf(Width, Height);
            var other = board.Mirror(start);
            var gap = board.Distance(start, other);
            if (gap < CityMinDistance) { e.Add($"開始地点どうしの距離 {gap} が CityMinDistance（{CityMinDistance}）より小さい（{Width} × {Height} の盤では両方が最初の都市を建てられない）"); }
        }
    }

    /// <summary>検証済みの規則の写し（変更できない。試合・複製・AI の見積もりで共有してよい）。</summary>
    public sealed class GameRules
    {
        private GameRules(GameConfig c)
        {
            Width = c.Width;
            Height = c.Height;
            Turns = c.Turns;
            Ruins = c.Ruins;
            RuinScience = c.RuinScience;
            CityMinDistance = c.CityMinDistance;
            UnitSight = c.UnitSight;
            CitySight = c.CitySight;
            FoodPerPop = c.FoodPerPop;
            GrowthBase = c.GrowthBase;
            GrowthPerPop = c.GrowthPerPop;
            CenterFood = c.CenterFood;
            CenterProduction = c.CenterProduction;
            GranaryFood = c.GranaryFood;
            LibraryScience = c.LibraryScience;
            SciencePerPop = c.SciencePerPop;
            CityStrengthBase = c.CityStrengthBase;
            CityStrengthPerPop = c.CityStrengthPerPop;
            WallsPercent = c.WallsPercent;
            CityHeal = c.CityHeal;
            UnitHeal = c.UnitHeal;
            UnitHealInCity = c.UnitHealInCity;
            CapturedCityHp = c.CapturedCityHp;
            DamageBase = c.DamageBase;
            DamageMin = c.DamageMin;
            DamageMax = c.DamageMax;
            Board = new Board(Width, Height);
        }

        public static GameRules From(GameConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors), nameof(config)); }
            return new GameRules(config);
        }

        public Board Board { get; }

        public int Width { get; }
        public int Height { get; }
        public int Turns { get; }
        public int Ruins { get; }
        public int RuinScience { get; }
        public int CityMinDistance { get; }
        public int UnitSight { get; }
        public int CitySight { get; }
        public int FoodPerPop { get; }
        public int GrowthBase { get; }
        public int GrowthPerPop { get; }
        public int CenterFood { get; }
        public int CenterProduction { get; }
        public int GranaryFood { get; }
        public int LibraryScience { get; }
        public int SciencePerPop { get; }
        public int CityStrengthBase { get; }
        public int CityStrengthPerPop { get; }
        public int WallsPercent { get; }
        public int CityHeal { get; }
        public int UnitHeal { get; }
        public int UnitHealInCity { get; }
        public int CapturedCityHp { get; }
        public int DamageBase { get; }
        public int DamageMin { get; }
        public int DamageMax { get; }

        /// <summary>成長に要る食料。</summary>
        public int GrowthCost(int pop) => GrowthBase + (pop * GrowthPerPop);

        public void MixInto(ref StateHash h)
        {
            foreach (var v in new[]
            {
                Width, Height, Turns, Ruins, RuinScience, CityMinDistance, UnitSight, CitySight, FoodPerPop, GrowthBase, GrowthPerPop, CenterFood, CenterProduction,
                GranaryFood, LibraryScience, SciencePerPop, CityStrengthBase, CityStrengthPerPop, WallsPercent, CityHeal, UnitHeal,
                UnitHealInCity, CapturedCityHp, DamageBase, DamageMin, DamageMax,
            })
            {
                h.Mix(v);
            }
        }
    }
}
