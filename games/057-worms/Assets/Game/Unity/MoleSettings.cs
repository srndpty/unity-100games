#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using Terrain = Game.Core.Terrain;

namespace Game.Unity
{
    /// <summary>遊んで決める値（時間・弾の速さと溜め・風・武器の威力・CPU・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Mole/Settings", fileName = "MoleSettings")]
    public sealed class MoleSettings : ScriptableObject
    {
        [Header("ターン")]
        [Tooltip("構えの時間（秒）")]
        public int TurnSeconds = 30;

        [Tooltip("撃った後の退避の時間（Tick、60 Tick/秒）")]
        public int RetreatTicks = 180;

        [Tooltip("このターン数で、残りの体力の合計で決着")]
        public int MaxTurns = 60;

        [Header("弾")]
        [Tooltip("強さ 100 の撃ち出しの速さ（単位/Tick、1 ピクセル = 256）")]
        public int MaxShotSpeed = 2300;

        [Tooltip("Space を押してから強さ 100 になるまでの Tick")]
        public int PowerTicks = 60;

        [Tooltip("重力（単位/Tick²）")]
        public int Gravity = 20;

        [Tooltip("風 1 段の加速（バズーカだけ）")]
        public int WindAccel = 1;

        public int MaxWind = 10;

        [Header("武器の威力（半径はピクセル）")]
        public int BazookaRadius = 40;
        public int BazookaDamage = 50;
        public int GrenadeRadius = 40;
        public int GrenadeDamage = 50;
        public int ShotgunRadius = 12;
        public int ShotgunDamage = 25;
        public int DynamiteRadius = 60;
        public int DynamiteDamage = 75;

        [Tooltip("爆発の中心での吹き飛ばしの速さ")]
        public int KnockSpeed = 1400;

        [Header("CPU")]
        [Tooltip("1 ターンに評価する撃ち方の数")]
        public int CpuCandidates = 120;

        [Tooltip("1 Tick に評価する数")]
        public int CpuEvalPerTick = 6;

        [Tooltip("撃つまでの最小の Tick")]
        public int CpuThinkTicks = 45;

        [Tooltip("狙いのぶれ（± 度）")]
        public int CpuAimError = 2;

        [Tooltip("強さのぶれ（±）")]
        public int CpuPowerError = 3;

        [Header("画面の流れ")]
        public int FinishTicks = 150;

        [Tooltip("↑↓ で狙いを 1 度動かす Tick")]
        public int AimTicksPerDegree = 2;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public BattleConfig ToConfig() => new()
        {
            TurnTicks = TurnSeconds * FlowSettings.TickRate,
            RetreatTicks = RetreatTicks,
            MaxTurns = MaxTurns,
            MaxShotSpeed = MaxShotSpeed,
            PowerTicks = PowerTicks,
            Gravity = Gravity,
            WindAccel = WindAccel,
            MaxWind = MaxWind,
            BazookaRadius = BazookaRadius,
            BazookaDamage = BazookaDamage,
            GrenadeRadius = GrenadeRadius,
            GrenadeDamage = GrenadeDamage,
            ShotgunRadius = ShotgunRadius,
            ShotgunDamage = ShotgunDamage,
            DynamiteRadius = DynamiteRadius,
            DynamiteDamage = DynamiteDamage,
            KnockSpeed = KnockSpeed,
        };

        public CpuSettings ToCpu() => new()
        {
            Candidates = CpuCandidates,
            EvalPerTick = CpuEvalPerTick,
            ThinkTicks = CpuThinkTicks,
            AimError = CpuAimError,
            PowerError = CpuPowerError,
        };

        public FlowSettings ToFlowSettings() => new() { FinishTicks = FinishTicks, AimTicksPerDegree = AimTicksPerDegree };

        /// <summary>対戦と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (TurnSeconds < 1 || TurnSeconds > 600) { errors.Add($"TurnSeconds は 1〜600（{TurnSeconds}）"); }
            else { errors.AddRange(ToConfig().Validate()); }
            errors.AddRange(ToCpu().Validate());
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 世界の座標：1 単位 = 地形の 1 ピクセル。盤の左下 (0, 0) が原点。人物と弾の位置（1 ピクセル = 256 単位）も同じ式で写す。
    /// カメラは盤の全体を映す（16:9 でちょうど、横長の範囲で盤が切れない大きさ）。
    /// </summary>
    public static class FieldLayout
    {
        public static readonly Vector3 CameraPosition = new(Terrain.Width / 2f, Terrain.Height / 2f, -10f);

        public const float CameraSize = Terrain.Height / 2f;

        /// <summary>同時に描く人物の数の上限（チームの人数の上限 6 × 2）。</summary>
        public const int WormSlots = 12;

        public const int ProjectileSlots = 8;

        /// <summary>位置（1 ピクセル = 256 単位）の世界の座標。人物と弾の位置はピクセルの中心（px × 256 + 128）なので px + 0.5 になる。</summary>
        public static Vector3 World(int x, int y) => new(x / 256f, y / 256f, 0f);

        public static float CameraSizeFor(float aspect) => Mathf.Max(CameraSize, Terrain.Width / 2f / Mathf.Max(0.1f, aspect));
    }
}
