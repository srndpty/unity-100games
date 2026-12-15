using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>物質。空気は物質ではない（5 物質＋空気）。</summary>
    public enum Material : byte
    {
        Air = 0,
        Sand = 1,
        Water = 2,
        Fire = 3,
        Wood = 4,
        Stone = 5,
    }

    /// <summary>物質の性質表。判定と説明文はこの表から作る。</summary>
    public static class Materials
    {
        public const int KindCount = 5;

        /// <summary>密度。大きいほど沈む（砂が水に沈み、火が水に浮く）。</summary>
        public static int Density(Material material) => material switch
        {
            Material.Air => 0,
            Material.Fire => 1,
            Material.Water => 2,
            Material.Sand => 3,
            Material.Wood => 10,
            Material.Stone => 10,
            _ => throw new ArgumentOutOfRangeException(nameof(material)),
        };

        /// <summary>動かない固体か。</summary>
        public static bool IsSolid(Material material) =>
            material == Material.Wood || material == Material.Stone;

        /// <summary>ブラシで置ける物質か（空気は消しゴム）。</summary>
        public static bool IsPaintable(Material material) =>
            material >= Material.Sand && material <= Material.Stone;
    }

    /// <summary>
    /// 反応表の 1 行。隣り合う 2 セル（A, B）が確率（千分率）で（AfterA, AfterB）になる。
    /// 生成・消費はこの表の行でだけ起き、総量保存のテストはこの表と照合する。
    /// </summary>
    public readonly struct Reaction
    {
        public Reaction(Material a, Material b, Material afterA, Material afterB, int chancePermille, string description)
        {
            A = a;
            B = b;
            AfterA = afterA;
            AfterB = afterB;
            ChancePermille = chancePermille;
            Description = description;
        }

        public Material A { get; }

        public Material B { get; }

        public Material AfterA { get; }

        public Material AfterB { get; }

        public int ChancePermille { get; }

        public string Description { get; }
    }

    /// <summary>物質反応表（データ）。新しい反応はここに 1 行足す。</summary>
    public static class ReactionTable
    {
        private static readonly Reaction[] _table =
        {
            new(Material.Fire, Material.Water, Material.Air, Material.Air, 1000, "火と水は両方消える"),
            new(Material.Fire, Material.Wood, Material.Fire, Material.Fire, 500, "火は木に燃え移る"),
        };

        private static readonly IReadOnlyList<Reaction> _readOnly = Array.AsReadOnly(_table);

        /// <summary>反応表（読み取り専用。配列へキャストして書き換えられない）。</summary>
        public static IReadOnlyList<Reaction> All => _readOnly;

        /// <summary>順序によらず反応を探す。見つかれば A 側がどちらかも返す。</summary>
        public static bool TryFind(Material x, Material y, out Reaction reaction, out bool swapped)
        {
            foreach (var entry in _table)
            {
                if (entry.A == x && entry.B == y)
                {
                    reaction = entry;
                    swapped = false;
                    return true;
                }

                if (entry.A == y && entry.B == x)
                {
                    reaction = entry;
                    swapped = true;
                    return true;
                }
            }

            reaction = default;
            swapped = false;
            return false;
        }
    }
}
