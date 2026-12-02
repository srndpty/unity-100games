using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役・測定・ビルド前の検証が使う、既定の地図の配置（建設の命令の列）。
    /// コンベヤは直線だけで書き、横なら横が先・縦なら縦が先、向きは並べる方向にする（人がドラッグしたときに Flow が作る命令と同じになる）。
    /// </summary>
    public static class Blueprints
    {
        public enum Plan
        {
            /// <summary>比を合わせた配置：鉄の採掘機 3・精錬炉 2、銅の採掘機 2・精錬炉 1、組立機 2。</summary>
            Balanced,

            /// <summary>鉄の精錬炉が 1 台だけ（精錬（鉄）がボトルネック）。</summary>
            IronShort,

            /// <summary>組立機が 1 台だけ（組立がボトルネック）。</summary>
            OneAssembler,

            /// <summary>何も置かない。</summary>
            Nothing,
        }

        public static IReadOnlyList<Plan> All { get; } = Array.AsReadOnly(new[] { Plan.Balanced, Plan.IronShort, Plan.OneAssembler, Plan.Nothing });

        public static string NameOf(Plan plan) => plan switch
        {
            Plan.Balanced => "比を合わせる",
            Plan.IronShort => "鉄の精錬が 1 台",
            Plan.OneAssembler => "組立機が 1 台",
            _ => "何もしない",
        };

        /// <summary>配置の命令の列。地図は既定の地図（<see cref="FactoryConfig.MapRows"/> の既定値）を前提にする。</summary>
        public static IReadOnlyList<FactoryCommand> Commands(FactoryMap map, Plan plan)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var b = new Builder(map);
            if (plan == Plan.Nothing) { return b.Done(); }

            // 鉄：採掘機 3 → (1..5,10) → 分岐 (6,10) → 精錬炉 (6,11)(6,9) → (7,9..11) → (7..11,10) → (12,10) → 分岐 (12,9) → 左右の組立機の上
            b.Machine(BuildingKind.Miner, 1, 11, Dir.Down);
            b.Machine(BuildingKind.Miner, 2, 11, Dir.Down);
            b.Machine(BuildingKind.Miner, 3, 11, Dir.Down);
            b.Line(1, 10, 5, 10);
            b.Machine(BuildingKind.Splitter, 6, 10, Dir.Right);
            b.Machine(BuildingKind.Smelter, 6, 11, Dir.Right);
            if (plan != Plan.IronShort) { b.Machine(BuildingKind.Smelter, 6, 9, Dir.Right); }
            b.Single(7, 11, Dir.Down);
            b.Single(7, 9, Dir.Up);
            b.Line(7, 10, 11, 10);
            b.Single(12, 10, Dir.Down);
            b.Machine(BuildingKind.Splitter, 12, 9, Dir.Down);
            b.Single(11, 9, Dir.Left);
            b.Line(10, 9, 10, 8);
            b.Single(13, 9, Dir.Right);
            b.Line(14, 9, 14, 8);

            // 組立機：左 (10,7) は右向き、右 (14,7) は左向きで、間のコンベヤから納品口 (12,7) へ
            b.Machine(BuildingKind.Assembler, 10, 7, Dir.Right);
            b.Single(11, 7, Dir.Right);
            if (plan != Plan.OneAssembler)
            {
                b.Machine(BuildingKind.Assembler, 14, 7, Dir.Left);
                b.Single(13, 7, Dir.Left);
            }

            // 銅：採掘機 2 → (1..5,1) → 精錬炉 (6,1) → (7..11,1) → (12,1..3) → 分岐 (12,4) → 左右の組立機の下
            b.Machine(BuildingKind.Miner, 1, 2, Dir.Down);
            b.Machine(BuildingKind.Miner, 2, 2, Dir.Down);
            b.Line(1, 1, 5, 1);
            b.Machine(BuildingKind.Smelter, 6, 1, Dir.Right);
            b.Line(7, 1, 11, 1);
            b.Line(12, 1, 12, 3);
            b.Machine(BuildingKind.Splitter, 12, 4, Dir.Up);
            b.Single(11, 4, Dir.Left);
            b.Line(10, 4, 10, 6);
            b.Single(13, 4, Dir.Right);
            b.Line(14, 4, 14, 6);
            return b.Done();
        }

        private sealed class Builder
        {
            private readonly FactoryMap _map;
            private readonly List<FactoryCommand> _list = new();

            public Builder(FactoryMap map) => _map = map;

            public void Machine(BuildingKind kind, int x, int y, Dir dir) => _list.Add(FactoryCommand.Place(kind, _map.CellOf(x, y), dir));

            public void Single(int x, int y, Dir dir)
            {
                var c = _map.CellOf(x, y);
                _list.Add(FactoryCommand.PlaceBelts(c, c, true, dir));
            }

            /// <summary>直線のコンベヤ（向きは並べる方向）。</summary>
            public void Line(int x0, int y0, int x1, int y1)
            {
                if (x0 != x1 && y0 != y1) { throw new ArgumentException("直線だけ"); }
                var horizontal = Math.Abs(x1 - x0) >= Math.Abs(y1 - y0);
                var dir = x1 > x0 ? Dir.Right : x1 < x0 ? Dir.Left : y1 > y0 ? Dir.Up : Dir.Down;
                _list.Add(FactoryCommand.PlaceBelts(_map.CellOf(x0, y0), _map.CellOf(x1, y1), horizontal, dir));
            }

            public System.Collections.ObjectModel.ReadOnlyCollection<FactoryCommand> Done() => _list.AsReadOnly();
        }
    }
}
