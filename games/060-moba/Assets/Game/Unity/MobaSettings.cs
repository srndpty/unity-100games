#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 遊んで決める値：規則の全ての数値（<see cref="GameConfig"/>、英雄・スキル・ミニオン・建物を含む）・CPU の強さ・演出・音量。
    /// 試合と同じ検証（Core・App の Validate）を通し、範囲の外の値は全て挙げて例外にする。
    /// </summary>
    [CreateAssetMenu(menuName = "Moba/Settings", fileName = "MobaSettings")]
    public sealed class MobaSettings : ScriptableObject
    {
        [Header("規則（距離は 1 マス = 1024、時間は Tick = 1/20 秒）")]
        public GameConfig Rules = new();

        [Header("CPU の英雄")]
        [Tooltip("考え直す間隔（Tick）")]
        public int CpuThinkTicks = 10;

        [Tooltip("考え直す間隔の揺らぎ（Tick）")]
        public int CpuThinkJitter = 3;

        [Tooltip("この体力の割合（%）を切ったら泉へ退く")]
        public int CpuRetreatHpPercent = 35;

        [Tooltip("退いた後、この割合まで回復したら戻る")]
        public int CpuReturnHpPercent = 90;

        [Tooltip("仕掛ける有利の差（体力の割合の差 ＋ レベルの差 × 10）")]
        public int CpuEngageMargin = 20;

        [Tooltip("この額を貯めたら泉へ戻って強化を買う")]
        public int CpuRecallGold = 800;

        [Tooltip("スキルの狙いのずれ（1 マス = 1024）")]
        public int CpuAimError = 640;

        [Tooltip("使える攻撃のスキルを使う確率（%）")]
        public int CpuSkillChance = 50;

        [Header("演出")]
        [Tooltip("1 フレームで進める Tick の上限")]
        public int MaxTicksPerFrame = 6;

        [Tooltip("決着から結果の画面までの Tick")]
        public int FinishTicks = 60;

        [Range(0f, 1f)]
        public float Volume = 0.05f;

        public GameRules ToRules() => GameRules.From(Rules);

        public CpuSettings ToCpu() => new()
        {
            ThinkInterval = CpuThinkTicks,
            ThinkJitter = CpuThinkJitter,
            RetreatHpPercent = CpuRetreatHpPercent,
            ReturnHpPercent = CpuReturnHpPercent,
            EngageMargin = CpuEngageMargin,
            RecallGold = CpuRecallGold,
            AimError = CpuAimError,
            SkillChance = CpuSkillChance,
        };

        public FlowSettings ToFlowSettings() => new() { MaxTicksPerFrame = MaxTicksPerFrame, FinishTicks = FinishTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Rules == null) { errors.Add("Rules がない"); }
            else { errors.AddRange(Rules.Validate()); }
            errors.AddRange(ToCpu().Validate());
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 画面の配置：1 単位 = 1080p の 1 ピクセル、1 マス = 64 ピクセル。レーン（72 × 12 マス）の左下が世界の原点で、
    /// カメラはレーンの縦全体と下の HUD の帯（252 ピクセル）が入る高さに固定し、横は自分の英雄を追う。
    /// レーンの座標（1 マス = 1024、y 上向き）と世界の座標の変換を同じ式で持つ。
    /// </summary>
    public static class MobaLayout
    {
        public const float ScreenWidth = 1920f;
        public const float ScreenHeight = 1080f;
        public const float CellPixels = 64f;
        public const float Scale = CellPixels / Lane.Cell;
        public const float LaneWidth = Lane.WidthCells * CellPixels;
        public const float LaneHeight = Lane.HeightCells * CellPixels;

        /// <summary>上の帯と下の HUD の高さ（パネルの座標）。</summary>
        public const float TopBand = 60f;
        public const float BottomBand = ScreenHeight - TopBand - LaneHeight;

        public const float CameraSize = ScreenHeight / 2f;

        /// <summary>カメラの中心の高さ（レーンの下端が画面の下から <see cref="BottomBand"/> の所に来る）。</summary>
        public const float CameraY = CameraSize - BottomBand;

        public static Vector3 World(Vec2i p) => new(p.X * Scale, p.Y * Scale, 0f);

        public static Vector3 World(Vec2i a, Vec2i b, float t) => Vector3.LerpUnclamped(World(a), World(b), t);

        /// <summary>世界の点をレーンの座標にする（レーンの外も変換する）。</summary>
        public static Vec2i Core(Vector2 world) => new(Mathf.RoundToInt(world.x / Scale), Mathf.RoundToInt(world.y / Scale));

        /// <summary>横長の範囲でレーンと HUD が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect) => Mathf.Max(CameraSize, ScreenWidth / 2f / Mathf.Max(0.1f, aspect));

        /// <summary>英雄の世界の x を追うカメラの x（レーンの端の外を見せない）。</summary>
        public static float CameraX(float heroX, float aspect, float size)
        {
            var half = size * Mathf.Max(0.1f, aspect);
            return half * 2f >= LaneWidth ? LaneWidth / 2f : Mathf.Clamp(heroX, half, LaneWidth - half);
        }
    }
}
