#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;
using Space = Game.Core.Space;

namespace Game.Unity
{
    /// <summary>
    /// 遊んで決める値：規則の全ての数値（<see cref="GameConfig"/>、ユニット・建物ごとの値を含む）・CPU の強さ・演出・音量。
    /// 試合と同じ検証（Core・App の Validate）を通し、範囲の外の値は全て挙げて例外にする。
    /// </summary>
    [CreateAssetMenu(menuName = "Rts/Settings", fileName = "RtsSettings")]
    public sealed class RtsSettings : ScriptableObject
    {
        [Header("規則（距離は 1 マス = 1024、時間は Tick = 1/20 秒）")]
        public GameConfig Rules = new();

        [Header("CPU")]
        [Tooltip("判断の間隔（Tick）")]
        public int CpuThinkTicks = 10;

        [Tooltip("作業員の目標の数")]
        public int CpuWorkerTarget = 12;

        [Tooltip("作業員のうち木材を集める割合（%）")]
        public int CpuWoodPercent = 35;

        [Tooltip("最初の攻撃の兵の数")]
        public int CpuFirstWave = 6;

        [Tooltip("攻撃ごとに増やす兵の数")]
        public int CpuWaveGrowth = 2;

        [Tooltip("攻撃の兵の数の上限")]
        public int CpuMaxWave = 24;

        [Tooltip("この Tick より前には攻めない（3600 = 3 分）")]
        public int CpuFirstAttackTicks = 3600;

        [Tooltip("本拠地からこの距離（マス）に入った敵を迎え撃つ")]
        public int CpuDefendCells = 12;

        [Tooltip("2 つ目の兵舎を建て始める Tick")]
        public int CpuSecondBarracksTicks = 6000;

        [Tooltip("人口の余りがこれ以下なら補給所を建てる")]
        public int CpuSupplyMargin = 4;

        [Tooltip("この Tick のあいだ攻撃を始めなければ、そろっていなくても自陣の兵で攻める（膠着から抜ける）")]
        public int CpuStallTicks = 3600;

        [Header("演出")]
        [Tooltip("1 フレームで進める Tick の上限")]
        public int MaxTicksPerFrame = 6;

        [Tooltip("決着から結果の画面までの Tick")]
        public int FinishTicks = 60;

        [Tooltip("「攻撃を受けています」を知らせる間隔（Tick）")]
        public int AlertTicks = 160;

        [Range(0f, 1f)]
        public float Volume = 0.05f;

        public GameRules ToRules() => GameRules.From(Rules);

        public CpuSettings ToCpu() => new()
        {
            ThinkTicks = CpuThinkTicks,
            WorkerTarget = CpuWorkerTarget,
            WoodPercent = CpuWoodPercent,
            FirstWave = CpuFirstWave,
            WaveGrowth = CpuWaveGrowth,
            MaxWave = CpuMaxWave,
            FirstAttackTicks = CpuFirstAttackTicks,
            DefendRange = CpuDefendCells * Space.Cell,
            SecondBarracksTicks = CpuSecondBarracksTicks,
            SupplyMargin = CpuSupplyMargin,
            StallTicks = CpuStallTicks,
        };

        public FlowSettings ToFlowSettings() => new() { MaxTicksPerFrame = MaxTicksPerFrame, FinishTicks = FinishTicks, AlertTicks = AlertTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Rules == null) { errors.Add("Rules がない"); }
            else
            {
                errors.AddRange(Rules.Validate());

                // 画面が支える範囲（描画の置き場・HUD の行）に、規則の範囲を揃える（010）。
                if (Rules.MaxBuildings * 2 > RtsStage.BuildingSlots) { errors.Add($"Rules.MaxBuildings は {RtsStage.BuildingSlots / 2} 以下（{Rules.MaxBuildings}、建物の描画の置き場 {RtsStage.BuildingSlots} を両陣営で分ける）"); }
                if (Rules.MaxSupply * 2 > RtsStage.UnitSlots) { errors.Add($"Rules.MaxSupply は {RtsStage.UnitSlots / 2} 以下（{Rules.MaxSupply}、ユニットの描画の置き場 {RtsStage.UnitSlots} を両陣営で分ける）"); }
                if (Rules.QueueLimit > RtsHud.QueueRows) { errors.Add($"Rules.QueueLimit は {RtsHud.QueueRows} 以下（{Rules.QueueLimit}、HUD の生産キューの行の数）"); }
            }
            if (CpuDefendCells < 1 || CpuDefendCells > 40) { errors.Add($"CpuDefendCells は 1〜40（{CpuDefendCells}）"); }
            else { errors.AddRange(ToCpu().Validate()); }
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 画面の配置：1 単位 = 1080p の 1 ピクセル。面（40 × 22 マス、1 マス 36 ピクセル）を左上に置き、上に資源の帯、下に出来事の欄、右に選んだ物の板。
    /// 面の座標（1 マス = 1024、y 上向き）と世界の座標の変換を同じ式で持つ。
    /// </summary>
    public static class RtsLayout
    {
        public const float ScreenWidth = 1920f;
        public const float ScreenHeight = 1080f;
        public const float CellPixels = 36f;
        public const int Columns = 40;
        public const int Rows = 22;

        /// <summary>面の左下（世界の座標）。</summary>
        public const float MapLeft = 24f;
        public const float MapBottom = 216f;

        public const float MapWidth = Columns * CellPixels;
        public const float MapHeight = Rows * CellPixels;

        /// <summary>パネルの座標（左上が原点）での面の上端と下端。</summary>
        public const float MapPanelTop = ScreenHeight - MapBottom - MapHeight;
        public const float MapPanelBottom = ScreenHeight - MapBottom;

        public const float Scale = CellPixels / Space.Cell;

        public static readonly Vector3 CameraPosition = new(ScreenWidth / 2f, ScreenHeight / 2f, -10f);

        public const float CameraSize = ScreenHeight / 2f;

        public static Vector3 World(Vec2i p) => new(MapLeft + (p.X * Scale), MapBottom + (p.Y * Scale), 0f);

        public static Vector3 World(Vec2i a, Vec2i b, float t) => Vector3.LerpUnclamped(World(a), World(b), t);

        /// <summary>世界の点を面の座標にする（面の外も変換する）。</summary>
        public static Vec2i Core(Vector2 world) => new(Mathf.RoundToInt((world.x - MapLeft) / Scale), Mathf.RoundToInt((world.y - MapBottom) / Scale));

        public static bool InsideMap(Vector2 world) => world.x >= MapLeft && world.x < MapLeft + MapWidth && world.y >= MapBottom && world.y < MapBottom + MapHeight;

        /// <summary>マスの矩形の中心（世界の座標）。</summary>
        public static Vector3 Center(CellRect r) => World(r.CenterUnits);

        /// <summary>横長の範囲で面と HUD が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect) => Mathf.Max(CameraSize, ScreenWidth / 2f / Mathf.Max(0.1f, aspect));
    }
}
