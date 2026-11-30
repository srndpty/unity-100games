#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（営業の時間・給仕の速さ・客の来方・客 5 タイプ・目標・画面・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Komanezumi/Settings", fileName = "KomaSettings")]
    public sealed class KomaSettings : ScriptableObject
    {
        [Header("営業（60 Tick/秒）")]
        [Tooltip("営業時間（この間だけ客が来る）")]
        public int OpenTicks = new DinerConfig().OpenTicks;

        [Tooltip("閉店後に残った客を待つ上限")]
        public int OvertimeTicks = new DinerConfig().OvertimeTicks;

        [Header("給仕")]
        [Tooltip("歩く速さ（1 Tick の単位、1 マス = 256）")]
        public int WaiterSpeed = new DinerConfig().WaiterSpeed;

        [Tooltip("着いてから次へ動けるまでの手間")]
        public int ActionTicks = new DinerConfig().ActionTicks;

        [Header("来店")]
        public int BaseIntervalTicks = new DinerConfig().BaseIntervalTicks;
        public int PeakIntervalTicks = new DinerConfig().PeakIntervalTicks;
        public int JitterTicks = new DinerConfig().JitterTicks;

        [Header("客 5 タイプ（学生・会社員・カップル・家族・お年寄りの順）")]
        public CustomerTypeConfig[] Types = DinerConfig.DefaultTypes();

        [Header("目標")]
        public int TargetSales = new DinerConfig().TargetSales;
        public int TwoStarSales = new DinerConfig().TwoStarSales;
        public int ThreeStarSales = new DinerConfig().ThreeStarSales;

        [Header("画面")]
        public int ClosingTicks = new FlowSettings().ClosingTicks;
        public int NoticeTicks = new FlowSettings().NoticeTicks;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public DinerConfig ToConfig()
        {
            var c = new DinerConfig
            {
                OpenTicks = OpenTicks,
                OvertimeTicks = OvertimeTicks,
                WaiterSpeed = WaiterSpeed,
                ActionTicks = ActionTicks,
                BaseIntervalTicks = BaseIntervalTicks,
                PeakIntervalTicks = PeakIntervalTicks,
                JitterTicks = JitterTicks,
                TargetSales = TargetSales,
                TwoStarSales = TwoStarSales,
                ThreeStarSales = ThreeStarSales,
            };
            c.Types = Types == null ? null! : Array.ConvertAll(Types, t => t?.Copy()!);
            return c;
        }

        public FlowSettings ToFlowSettings() => new() { ClosingTicks = ClosingTicks, NoticeTicks = NoticeTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする（遊べるかはビルド前の検証で操縦役を走らせて確かめる）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            var config = ToConfig();
            errors.AddRange(config.Validate(DinerLayout.Default()));
            errors.AddRange(ToFlowSettings().Validate());
            if (config.TaskCapacity > KomaHud.TaskCards) { errors.Add($"TaskCapacity は HUD の予約の札の数 {KomaHud.TaskCards} まで（{config.TaskCapacity}）"); }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 店の Core の単位と世界の座標の対応。1 マス = 1 単位、店の中心が原点（y は上向きで Core と同じ）。
    /// 描画（Stage）・クリック・Prefab の照合は同じ関数を使う（018）。
    /// </summary>
    public static class KomaLayout
    {
        private static DinerLayout? _layout;

        public static DinerLayout Layout => _layout ??= DinerLayout.Default();

        public const float Width = DinerLayout.Columns;
        public const float Height = DinerLayout.Rows;

        /// <summary>カメラの位置（上に営業の帯、下に案内の帯を空ける）。</summary>
        public static readonly Vector3 CameraPosition = new(0f, 0.25f, -10f);

        /// <summary>16:9 のカメラの縦の半分の大きさ（店 9 マス ＋ 上下の帯）。</summary>
        public const float CameraSize = 5.6f;

        public static Vector3 World(Vec2i p) => new((p.X / (float)DinerLayout.Cell) - (Width / 2f), (p.Y / (float)DinerLayout.Cell) - (Height / 2f), 0f);

        public static Vec2i Core(Vector3 world) =>
            new(Mathf.RoundToInt((world.x + (Width / 2f)) * DinerLayout.Cell), Mathf.RoundToInt((world.y + (Height / 2f)) * DinerLayout.Cell));

        /// <summary>横長の範囲で、16:9 より縦長でも店の左右が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var needHalfWidth = (Width / 2f) + 0.3f;
            return Mathf.Max(CameraSize, needHalfWidth / Mathf.Max(0.1f, aspect));
        }
    }
}
