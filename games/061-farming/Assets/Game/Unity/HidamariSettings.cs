#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（作物・日数・お金・体力・天気・歩き・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Hidamari/Settings", fileName = "HidamariSettings")]
    public sealed class HidamariSettings : ScriptableObject
    {
        [Header("作物（5 種）")]
        [Tooltip("名前・種の値段・実るまでの夜（水が入った夜の数）・再収穫の夜（0 ならなし）・売値")]
        public CropConfig[] Crops = new FarmConfig().Crops;

        [Header("日数とお金")]
        [Tooltip("遊ぶ日数")]
        public int Days = 7;

        public int StartMoney = 200;

        [Tooltip("最後の日の夜の精算の後、この金額以上なら成功")]
        public int GoalMoney = 800;

        [Header("体力")]
        public int MaxEnergy = 100;
        public int TillCost = 2;
        public int WaterCost = 1;
        public int PlantCost = 1;

        [Header("天気")]
        [Tooltip("2 日目以降の朝に雨になる確率（%）。雨の日は耕した全てのマスに水が入る")]
        public int RainPercent = 25;

        [Header("歩き（60 Tick/秒）")]
        [Tooltip("1 マス歩く Tick")]
        public int StepTicks = 8;

        [Tooltip("違う方向を押したとき、この Tick 押し続けたら歩き始める（短く押すと向くだけ）")]
        public int TurnTicks = 10;

        [Header("画面")]
        [Tooltip("案内（拒否の理由など）を出しておく Tick")]
        public int NoticeTicks = 150;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public FarmConfig ToConfig() => new()
        {
            Crops = Crops == null ? Array.Empty<CropConfig>() : Array.ConvertAll(Crops, c => c?.Copy()!),
            Days = Days,
            StartMoney = StartMoney,
            GoalMoney = GoalMoney,
            MaxEnergy = MaxEnergy,
            TillCost = TillCost,
            WaterCost = WaterCost,
            PlantCost = PlantCost,
            RainPercent = RainPercent,
            StepTicks = StepTicks,
            TurnTicks = TurnTicks,
        };

        public FlowSettings ToFlowSettings() => new() { NoticeTicks = NoticeTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            var config = ToConfig();
            errors.AddRange(config.Validate());
            errors.AddRange(ToFlowSettings().Validate());

            // 製品として遊べるか（最初の日に植えられる・買える種がある）。目標に届くかは、ビルド前の検証で操縦役を走らせて確かめる
            if (errors.Count == 0) { errors.AddRange(Playability.Check(config)); }

            // 画面の HUD は 7 日の帳簿を 1 列に並べる大きさ
            if (Days > 7) { errors.Add($"Days は画面の帳簿の大きさに合わせて 7 まで（{Days}）"); }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 地図のマスと世界の座標の対応。1 マス = 1 単位、Core の y は上から下へ増え、世界の y は上へ増える。地図の中心が原点。
    /// 描画（Stage）と Prefab の照合は同じ関数を使う（018）。
    /// </summary>
    public static class StageLayout
    {
        public const int Width = FarmMap.Width;
        public const int Height = FarmMap.Height;

        /// <summary>カメラの位置（地図の下に道具の帯、上に日付の帯を空ける）。</summary>
        public static readonly Vector3 CameraPosition = new(0f, -0.45f, -10f);

        /// <summary>16:9 のカメラの縦の半分の大きさ（地図 11 マス ＋ 上下の帯）。</summary>
        public const float CameraSize = 6.75f;

        public static Vector3 World(int x, int y) => new(x - ((Width - 1) / 2f), ((Height - 1) / 2f) - y, 0f);

        /// <summary>歩いている途中の人物の位置（その Tick の歩きの残りから決める。Tick の間は補間しない）。</summary>
        public static Vector3 FarmerWorld(Farmer f, int stepTicks)
        {
            var to = World(f.X, f.Y);
            if (f.StepLeft <= 0) { return to; }
            var from = World(f.FromX, f.FromY);
            return Vector3.Lerp(to, from, f.StepLeft / (float)stepTicks);
        }

        /// <summary>地図の中心（地面の 1 枚絵の位置）。</summary>
        public static Vector3 MapCenter => Vector3.zero;

        /// <summary>横長の範囲で、16:9 より縦長でも地図の左右が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var needHalfWidth = (Width / 2f) + 0.3f;
            return Mathf.Max(CameraSize, needHalfWidth / Mathf.Max(0.1f, aspect));
        }
    }
}
