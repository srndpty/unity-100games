#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（速さ・導火線・炎・壁とアイテム・CPU の 3 段階・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Hanabi/Settings", fileName = "HanabiSettings")]
    public sealed class HanabiSettings : ScriptableObject
    {
        [Header("盤")]
        [Tooltip("壊せる壁を置く割合（%）")]
        public int SoftWallPercent = 75;

        [Tooltip("壁の下に隠す火力 +1 の数")]
        public int FireItems = 8;

        [Tooltip("壁の下に隠す爆弾数 +1 の数")]
        public int BombItems = 8;

        [Header("人物と爆弾")]
        [Tooltip("移動の速さ（単位/Tick、1 マス = 256）")]
        public int Speed = 15;

        [Tooltip("角の補助：曲がるときに通路の中心へ寄せる最大のずれ（単位）")]
        public int CornerAssist = 96;

        [Tooltip("置いてから爆発するまでの Tick（60 Tick/秒）")]
        public int FuseTicks = 150;

        [Tooltip("爆風のマスが燃える Tick")]
        public int FireTicks = 30;

        public int InitialRange = 2;
        public int MaxRange = 8;
        public int InitialBombs = 1;
        public int MaxBombs = 8;

        [Tooltip("試合の制限時間（秒）。過ぎたら引き分け")]
        public int TimeLimitSeconds = 180;

        [Header("CPU（弱い・普通・強い）")]
        public int WeakThinkInterval = 20;
        public int WeakBombChance = 40;
        public int NormalThinkInterval = 8;
        public int NormalBombChance = 80;
        public int NormalHuntDistance = 4;
        public int StrongThinkInterval = 2;
        public int StrongBombChance = 100;
        public int StrongHuntDistance = 12;

        [Header("画面の流れ")]
        [Tooltip("試合の始めの「よーい」の Tick")]
        public int ReadyTicks = 90;

        [Tooltip("決着してから結果の画面へ移るまでの Tick")]
        public int FinishTicks = 150;

        [Tooltip("観戦中の早送りの倍率")]
        public int FastForward = 4;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public MatchConfig ToConfig() => new()
        {
            SoftWallPercent = SoftWallPercent,
            FireItems = FireItems,
            BombItems = BombItems,
            Speed = Speed,
            CornerAssist = CornerAssist,
            FuseTicks = FuseTicks,
            FireTicks = FireTicks,
            InitialRange = InitialRange,
            MaxRange = MaxRange,
            InitialBombs = InitialBombs,
            MaxBombs = MaxBombs,
            TimeLimitTicks = TimeLimitSeconds * FlowSettings.TickRate,
        };

        public CpuConfig ToCpu() => new()
        {
            Weak = new CpuProfile { ThinkInterval = WeakThinkInterval, ChainAware = false, Watchful = false, BombChance = WeakBombChance, HuntDistance = 0 },
            Normal = new CpuProfile { ThinkInterval = NormalThinkInterval, ChainAware = true, Watchful = true, BombChance = NormalBombChance, HuntDistance = NormalHuntDistance },
            Strong = new CpuProfile { ThinkInterval = StrongThinkInterval, ChainAware = true, Watchful = true, BombChance = StrongBombChance, HuntDistance = StrongHuntDistance, Cornering = true },
        };

        public FlowSettings ToFlowSettings() => new() { ReadyTicks = ReadyTicks, FinishTicks = FinishTicks, FastForward = FastForward };

        /// <summary>対戦と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (TimeLimitSeconds < 1 || TimeLimitSeconds > 600) { errors.Add($"TimeLimitSeconds は 1〜600（{TimeLimitSeconds}）"); }
            else { errors.AddRange(ToConfig().Validate()); }
            errors.AddRange(ToCpu().Validate());
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 盤のマスと世界の座標の対応。1 マス = 1 単位、盤の中心のマス（7, 6）が原点。人物の箱（1 マス = 256 単位）も同じ式で写す。
    /// 描画（Stage）と Prefab の照合は同じ関数を使う（018）。
    /// </summary>
    public static class StageLayout
    {
        public const int Width = Arena.StandardWidth;
        public const int Height = Arena.StandardHeight;
        public const int CellCount = Width * Height;

        /// <summary>同時に置ける爆弾の最大（4 人 × 爆弾数の上限）。</summary>
        public const int BombSlots = Match.Seats * 10;

        /// <summary>カメラの位置（盤を左に寄せ、右側を HUD の板に空ける）。</summary>
        public static readonly Vector3 CameraPosition = new(4.7f, 0f, -10f);

        /// <summary>16:9 のカメラの縦の半分の大きさ。</summary>
        public const float CameraSize = 7.1f;

        public static Vector3 World(int column, int row) => new(column - ((Width - 1) / 2f), row - ((Height - 1) / 2f), 0f);

        public static Vector3 WorldOfCell(int cell) => World(cell % Width, cell / Width);

        /// <summary>人物の箱（左下の角、1 マス = 256 単位）の中心の世界の座標。</summary>
        public static Vector3 WorldOfBody(int x, int y) => new((x / 256f) - ((Width - 1) / 2f), (y / 256f) - ((Height - 1) / 2f), 0f);

        /// <summary>横長の範囲で、16:9 より縦長でも盤の左端が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var needHalfWidth = CameraPosition.x + (Width / 2f) + 0.4f;
            return Mathf.Max(CameraSize, needHalfWidth / Mathf.Max(0.1f, aspect));
        }
    }
}
