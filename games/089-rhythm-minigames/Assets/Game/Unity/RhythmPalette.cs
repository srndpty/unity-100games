#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>色。ゲームごとに背景と主役の色を変える。HUD とステージで同じ値を使う。</summary>
    public static class RhythmPalette
    {
        public static readonly Color Background = new(0.07f, 0.07f, 0.10f);
        public static readonly Color Ink = new(0.10f, 0.10f, 0.14f);
        public static readonly Color Light = new(1f, 0.97f, 0.90f);
        public static readonly Color Dim = new(1f, 1f, 1f, 0.18f);
        public static readonly Color Good = new(1f, 0.85f, 0.30f);
        public static readonly Color Fair = new(0.55f, 0.85f, 1f);
        public static readonly Color Miss = new(0.95f, 0.35f, 0.35f);

        public static Color Backdrop(GameKind kind) => kind switch
        {
            GameKind.Mimic => new Color(0.42f, 0.70f, 0.86f),
            GameKind.Hold => new Color(0.30f, 0.52f, 0.36f),
            GameKind.Side => new Color(0.86f, 0.60f, 0.36f),
            GameKind.Pose => new Color(0.36f, 0.32f, 0.56f),
            _ => new Color(0.16f, 0.14f, 0.22f),
        };

        public static Color Floor(GameKind kind) => Color.Lerp(Backdrop(kind), Color.black, 0.35f);

        public static Color Accent(GameKind kind) => kind switch
        {
            GameKind.Mimic => new Color(1f, 0.82f, 0.30f),
            GameKind.Hold => new Color(0.55f, 0.90f, 0.40f),
            GameKind.Side => new Color(1f, 0.96f, 0.86f),
            GameKind.Pose => new Color(0.95f, 0.45f, 0.70f),
            _ => new Color(1f, 0.55f, 0.25f),
        };

        public static Color Of(Grade grade) => grade switch
        {
            Grade.Good => Good,
            Grade.Fair => Fair,
            Grade.Miss => Miss,
            _ => Dim,
        };
    }
}
