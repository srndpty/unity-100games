using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>時刻付きの指示 1 つ（この Tick 以降に出す）。</summary>
    public readonly struct TimedOrder
    {
        public TimedOrder(long tick, ColonyCommand command)
        {
            Tick = tick;
            Command = command;
        }

        public long Tick { get; }
        public ColonyCommand Command { get; }

        public override string ToString() => $"Tick {Tick}：{Command}";
    }

    /// <summary>
    /// 既定の地図（40 × 24）に対する指示の計画。操縦役・Playability・測定で使う。地図を変えたら座標を見直す（置けない指示は拒否として数える）。
    /// </summary>
    public static class Plans
    {
        public enum Plan
        {
            /// <summary>素直：畑・資材置き場・伐採の印・調理台・ベッド 3・食料棚・テーブル・たいまつを最初に全て出す。</summary>
            Straight,

            /// <summary>畑なし（他は素直と同じ）。作物がないので初期の食事が尽きると飢える。</summary>
            NoField,

            /// <summary>調理台なし（他は素直と同じ）。作物はあるが、飢餓になるまで食べない。</summary>
            NoStove,

            /// <summary>何もしない。</summary>
            Nothing,
        }

        public static string NameOf(Plan plan) => plan switch
        {
            Plan.Straight => "素直",
            Plan.NoField => "畑なし",
            Plan.NoStove => "調理台なし",
            _ => "何もしない",
        };

        public static IReadOnlyList<TimedOrder> Orders(ColonyMap map, Plan plan)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var list = new List<TimedOrder>();
            if (plan == Plan.Nothing) { return list; }
            void Rect(StructureKind kind, int x0, int y0, int x1, int y1) =>
                list.Add(new TimedOrder(0, ColonyCommand.Place(kind, map.CellOf(x0, y0), map.CellOf(x1, y1))));
            void Chop(int x0, int y0, int x1, int y1) => list.Add(new TimedOrder(0, ColonyCommand.Chop(map.CellOf(x0, y0), map.CellOf(x1, y1))));

            if (plan != Plan.NoField) { Rect(StructureKind.Field, 6, 7, 13, 9); }
            Rect(StructureKind.Stockpile, 14, 11, 16, 13);
            Chop(5, 21, 10, 23);
            Chop(1, 2, 4, 4);
            if (plan != Plan.NoStove) { Rect(StructureKind.Stove, 12, 10, 12, 10); }
            Rect(StructureKind.Bed, 5, 11, 5, 13);
            Rect(StructureKind.Shelf, 14, 10, 15, 10);
            Rect(StructureKind.Table, 17, 12, 17, 12);
            Rect(StructureKind.Torch, 10, 10, 10, 10);
            return list;
        }
    }
}
