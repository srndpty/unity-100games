#nullable enable
using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>語の色。文字ブロックの絵（Editor の生成）と HUD の規則の一覧で同じ色を使う。</summary>
    public static class RulePalette
    {
        public static readonly Color Noun = new(1.00f, 0.56f, 0.69f);
        public static readonly Color Is = new(0.96f, 0.96f, 0.96f);
        public static readonly Color Background = new(0.07f, 0.07f, 0.11f);
        public static readonly Color Floor = new(0.13f, 0.13f, 0.19f);
        public static readonly Color TextTile = new(0.10f, 0.09f, 0.15f);

        /// <summary>性質の語の色。複数の特性を指す語は、最も先の特性の色にする。</summary>
        public static Color Property(Trait traits)
        {
            foreach (var trait in WordBook.AllTraits)
            {
                if ((traits & trait) != 0) { return Of(trait); }
            }

            return Is;
        }

        public static Color Of(Trait trait) => trait switch
        {
            Trait.Controlled => new Color(1.00f, 0.86f, 0.30f),
            Trait.Win => new Color(0.55f, 1.00f, 0.45f),
            Trait.Stop => new Color(0.55f, 0.68f, 0.82f),
            Trait.Push => new Color(0.86f, 0.66f, 0.42f),
            Trait.Defeat => new Color(1.00f, 0.32f, 0.32f),
            Trait.Sink => new Color(0.36f, 0.62f, 1.00f),
            Trait.Hot => new Color(1.00f, 0.56f, 0.18f),
            Trait.Melt => new Color(0.50f, 0.92f, 1.00f),
            _ => Is,
        };

        public static Color Word(Word word, WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            return word.Kind switch
            {
                WordKind.Noun => Noun,
                WordKind.Is => Is,
                _ => Property(words.TraitsOf(word.Index)),
            };
        }

        public static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);
    }
}
