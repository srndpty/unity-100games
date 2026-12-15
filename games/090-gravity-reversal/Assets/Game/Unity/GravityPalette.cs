#nullable enable
using UnityEngine;

namespace Game.Unity
{
    /// <summary>色。絵の生成（Editor）と描画・HUD で同じ値を使う。灰色の床は普通の壁と明るさと模様で見分ける。</summary>
    public static class GravityPalette
    {
        public static readonly Color Background = new(0.04f, 0.05f, 0.09f);
        public static readonly Color Backdrop = new(0.09f, 0.11f, 0.18f);
        public static readonly Color Wall = new(0.26f, 0.42f, 0.66f);
        public static readonly Color WallDark = new(0.13f, 0.22f, 0.38f);
        public static readonly Color Lock = new(0.55f, 0.56f, 0.58f);
        public static readonly Color LockDark = new(0.30f, 0.30f, 0.32f);
        public static readonly Color Spike = new(0.95f, 0.30f, 0.32f);
        public static readonly Color SpikeLight = new(1.00f, 0.70f, 0.66f);
        public static readonly Color Goal = new(0.98f, 0.86f, 0.36f);
        public static readonly Color Player = new(0.92f, 0.95f, 1.00f);
        public static readonly Color PlayerAccent = new(0.35f, 0.95f, 0.80f);

        /// <summary>HUD の強調色（重力の切り替え）。</summary>
        public static readonly Color Accent = new(0.45f, 0.90f, 0.85f);
    }
}
