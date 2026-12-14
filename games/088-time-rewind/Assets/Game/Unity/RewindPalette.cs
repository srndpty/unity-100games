#nullable enable
using UnityEngine;

namespace Game.Unity
{
    /// <summary>色。絵の生成（Editor）と描画・HUD で同じ値を使う。緑（時間免疫）は時限物と見分けがつく色にそろえる。</summary>
    public static class RewindPalette
    {
        public static readonly Color Background = new(0.06f, 0.07f, 0.11f);
        public static readonly Color Backdrop = new(0.10f, 0.11f, 0.17f);
        public static readonly Color Stone = new(0.36f, 0.37f, 0.46f);
        public static readonly Color StoneDark = new(0.20f, 0.20f, 0.27f);
        public static readonly Color Spike = new(0.86f, 0.88f, 0.92f);

        /// <summary>トゲの刃先と台の色（触れると倒れることを示す）。</summary>
        public static readonly Color SpikeDanger = new(0.95f, 0.28f, 0.30f);
        public static readonly Color Crumble = new(0.66f, 0.50f, 0.32f);
        public static readonly Color Timed = new(0.96f, 0.66f, 0.22f);
        public static readonly Color Immune = new(0.30f, 0.95f, 0.52f);
        public static readonly Color ImmuneDark = new(0.10f, 0.45f, 0.24f);
        public static readonly Color Walker = new(0.92f, 0.32f, 0.36f);
        public static readonly Color Player = new(0.88f, 0.92f, 1.00f);
        public static readonly Color Goal = new(0.98f, 0.86f, 0.36f);

        /// <summary>巻き戻している間、時限物（自機・地形・敵）に掛ける色。緑の物には掛けない。</summary>
        public static readonly Color RewindTint = new(0.55f, 0.62f, 0.95f, 1f);

        /// <summary>HUD の巻き戻しの色。</summary>
        public static readonly Color RewindHud = new(0.55f, 0.70f, 1.00f, 1f);
    }
}
