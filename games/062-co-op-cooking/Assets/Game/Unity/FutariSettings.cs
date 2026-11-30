#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（時間・速さ・工程の Tick・点・注文・目標・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Futari/Settings", fileName = "FutariSettings")]
    public sealed class FutariSettings : ScriptableObject
    {
        [Header("営業（60 Tick/秒）")]
        [Tooltip("営業の長さ（Tick）")]
        public int DurationTicks = new ShiftConfig().DurationTicks;

        [Tooltip("人物の速さ（1 Tick の単位、1 マス = 256）")]
        public int ChefSpeed = new ShiftConfig().ChefSpeed;

        [Header("工程（Tick）")]
        public int ChopTicks = new ShiftConfig().ChopTicks;
        public int GrillTicks = new ShiftConfig().GrillTicks;

        [Tooltip("焼き上がってから焦げるまで")]
        public int BurnTicks = new ShiftConfig().BurnTicks;

        [Header("点")]
        public int SaladPoints = new ShiftConfig().SaladPoints;
        public int DonPoints = new ShiftConfig().DonPoints;
        public int FishPoints = new ShiftConfig().FishPoints;
        public int TipMax = new ShiftConfig().TipMax;
        public int ExpirePenalty = new ShiftConfig().ExpirePenalty;

        [Header("注文")]
        public int OrderIntervalTicks = new ShiftConfig().OrderIntervalTicks;
        public int OrderLifetimeTicks = new ShiftConfig().OrderLifetimeTicks;

        [Tooltip("同時に並ぶ注文の数（HUD の札は 4 枚まで）")]
        public int MaxOrders = new ShiftConfig().MaxOrders;

        [Header("目標")]
        public int TargetScore = new ShiftConfig().TargetScore;
        public int TwoStarScore = new ShiftConfig().TwoStarScore;
        public int ThreeStarScore = new ShiftConfig().ThreeStarScore;

        [Header("画面")]
        public int ReadyTicks = new FlowSettings().ReadyTicks;
        public int FinishTicks = new FlowSettings().FinishTicks;
        public int NoticeTicks = new FlowSettings().NoticeTicks;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public ShiftConfig ToConfig() => new()
        {
            DurationTicks = DurationTicks,
            ChefSpeed = ChefSpeed,
            ChopTicks = ChopTicks,
            GrillTicks = GrillTicks,
            BurnTicks = BurnTicks,
            SaladPoints = SaladPoints,
            DonPoints = DonPoints,
            FishPoints = FishPoints,
            TipMax = TipMax,
            ExpirePenalty = ExpirePenalty,
            OrderIntervalTicks = OrderIntervalTicks,
            OrderLifetimeTicks = OrderLifetimeTicks,
            MaxOrders = MaxOrders,
            TargetScore = TargetScore,
            TwoStarScore = TwoStarScore,
            ThreeStarScore = ThreeStarScore,
        };

        public FlowSettings ToFlowSettings() => new() { ReadyTicks = ReadyTicks, FinishTicks = FinishTicks, NoticeTicks = NoticeTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする（遊べるかはビルド前の検証で操縦役を走らせて確かめる）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            errors.AddRange(ToConfig().Validate());
            errors.AddRange(ToFlowSettings().Validate());
            if (MaxOrders > FutariHud.OrderCards) { errors.Add($"MaxOrders は HUD の注文の札の数 {FutariHud.OrderCards} まで（{MaxOrders}）"); }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// キッチンのマス・Core の単位と世界の座標の対応。1 マス = 1 単位、行 0 が下（Core と同じ向き）、地図の中心が原点。
    /// 描画（Stage）と Prefab の照合は同じ関数を使う（018）。
    /// </summary>
    public static class StageLayout
    {
        public static int Width => KitchenLayout.DefaultRows[0].Length;

        public static int Height => KitchenLayout.DefaultRows.Count;

        /// <summary>カメラの位置（地図の上に注文の帯、下に操作の帯を空ける）。</summary>
        public static readonly Vector3 CameraPosition = new(0f, 0.25f, -10f);

        /// <summary>16:9 のカメラの縦の半分の大きさ（地図 9 マス ＋ 上下の帯）。</summary>
        public const float CameraSize = 5.85f;

        /// <summary>マスの中心。</summary>
        public static Vector3 Cell(int column, int row) => new(column + 0.5f - (Width / 2f), row + 0.5f - (Height / 2f), 0f);

        /// <summary>Core の単位の位置。</summary>
        public static Vector3 Units(int x, int y) => new((x / (float)TileMotion.Units.Tile) - (Width / 2f), (y / (float)TileMotion.Units.Tile) - (Height / 2f), 0f);

        /// <summary>人物の当たりの箱の中心。</summary>
        public static Vector3 ChefCenter(Box b) => Units(b.X + (b.Width / 2), b.Y + (b.Height / 2));

        /// <summary>横長の範囲で、16:9 より縦長でも地図の左右が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var needHalfWidth = (Width / 2f) + 0.3f;
            return Mathf.Max(CameraSize, needHalfWidth / Mathf.Max(0.1f, aspect));
        }
    }
}
