#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（試合の長さ・経済の初期値・AI・演出の間隔・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Hexa/Settings", fileName = "HexSettings")]
    public sealed class HexSettings : ScriptableObject
    {
        [Header("試合")]
        [Tooltip("試合のターン数")]
        public int Turns = 30;

        [Tooltip("遺跡で得る研究")]
        public int RuinScience = 15;

        [Header("経済")]
        [Tooltip("都市の中心のマスの最低の食料")]
        public int CenterFood = 3;

        [Tooltip("都市の中心のマスの最低の生産")]
        public int CenterProduction = 2;

        [Tooltip("成長に要る食料 = 基本 + 人口 × 1 人あたり")]
        public int GrowthBase = 8;

        public int GrowthPerPop = 4;

        [Header("AI")]
        [Tooltip("目指す都市の数")]
        public int AiCityTarget = 4;

        [Tooltip("都市 1 つあたりに持つ軍の数（敵を見た後）")]
        public int AiArmyPerCity = 2;

        [Tooltip("敵の都市へ攻め込む軍の数（守りを除く）")]
        public int AiAttackArmy = 3;

        [Tooltip("このターン以後は軍の数に依らず攻め込む")]
        public int AiAttackTurn = 14;

        [Header("演出")]
        [Tooltip("AI の命令の間隔（Tick、60 Tick/秒）")]
        public int AiStepTicks = 12;

        [Tooltip("決着から結果の画面までの Tick")]
        public int FinishTicks = 90;

        [Range(0f, 1f)]
        public float Volume = 0.05f;

        public GameConfig ToConfig() => new()
        {
            Turns = Turns,
            RuinScience = RuinScience,
            CenterFood = CenterFood,
            CenterProduction = CenterProduction,
            GrowthBase = GrowthBase,
            GrowthPerPop = GrowthPerPop,
        };

        public AiSettings ToAi() => new()
        {
            CityTarget = AiCityTarget,
            ArmyPerCity = AiArmyPerCity,
            AttackArmy = AiAttackArmy,
            AttackTurn = AiAttackTurn,
        };

        public FlowSettings ToFlowSettings() => new() { AiStepTicks = AiStepTicks, FinishTicks = FinishTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする。描画は 16 × 10 の盤だけを支える（010 の知見）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            var config = ToConfig();
            errors.AddRange(config.Validate());
            if (config.Width != HexLayout.Columns || config.Height != HexLayout.Rows) { errors.Add($"盤は {HexLayout.Columns} × {HexLayout.Rows} だけ"); }
            errors.AddRange(ToAi().Validate());
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 画面の配置：1 単位 = 1080p の 1 ピクセル。六角形はとがった上で外接円の半径 <see cref="Size"/>、奇数行を右へ半マスずらす。
    /// 行 0 が上。盤のマスの中心と、画面の点からマスへの逆変換（立方座標の丸め）を同じ式で持つ。
    /// </summary>
    public static class HexLayout
    {
        public const int Columns = 16;
        public const int Rows = 10;
        public const float Size = 42f;
        public const float OriginX = 56f;

        /// <summary>六角形の絵（外接円の半径 44 ピクセルで描く）を <see cref="Size"/> に縮める倍率。</summary>
        public const float SpriteScale = Size / 44f;
        public const float OriginY = 950f;
        public const float ScreenWidth = 1920f;
        public const float ScreenHeight = 1080f;

        public static readonly float Width = Mathf.Sqrt(3f) * Size;

        public static readonly Vector3 CameraPosition = new(ScreenWidth / 2f, ScreenHeight / 2f, -10f);

        public const float CameraSize = ScreenHeight / 2f;

        /// <summary>マスの中心（世界の座標）。</summary>
        public static Vector3 Center(int tile)
        {
            int col = tile % Columns, row = tile / Columns;
            return new Vector3(OriginX + (Width * (col + (0.5f * (row & 1)))), OriginY - (1.5f * Size * row), 0f);
        }

        /// <summary>世界の点のマス（盤の外は −1）。</summary>
        public static int TileAt(Vector2 world)
        {
            var lx = world.x - OriginX;
            var ly = OriginY - world.y;
            var r = ly / (1.5f * Size);
            var q = (lx / Width) - (r / 2f);
            var s = -q - r;
            var rq = Mathf.Round(q);
            var rr = Mathf.Round(r);
            var rs = Mathf.Round(s);
            var dq = Mathf.Abs(rq - q);
            var dr = Mathf.Abs(rr - r);
            var ds = Mathf.Abs(rs - s);
            if (dq > dr && dq > ds) { rq = -rr - rs; }
            else if (dr > ds) { rr = -rq - rs; }
            var hex = new Hex((int)rq, (int)rr);
            var (col, row) = hex.ToOffset();
            return col < 0 || col >= Columns || row < 0 || row >= Rows ? -1 : (row * Columns) + col;
        }

        /// <summary>横長の範囲で盤と HUD が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect) => Mathf.Max(CameraSize, ScreenWidth / 2f / Mathf.Max(0.1f, aspect));
    }
}
