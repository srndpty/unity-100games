using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 依頼ごとの設計図（操縦役が人と同じ入力で建てる命令の列）。床 → 壁 → 扉・窓 → 家具 の順。
    /// 依頼の予算はこの設計図の費用の約 1.3 倍に決めた（README の測定）。
    /// </summary>
    public static class Blueprints
    {
        /// <summary>設計図のある依頼の数（依頼 0〜2）。</summary>
        public const int Count = 3;

        public static IReadOnlyList<Command> For(HouseRules rules, int brief)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var b = new List<Command>();
            switch (brief)
            {
                case 0:
                    Studio(b, rules);
                    break;
                case 1:
                    Couple(b, rules);
                    break;
                case 2:
                    Family(b, rules);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(brief));
            }

            return b.AsReadOnly();
        }

        /// <summary>ひとり暮らし：床 (2,2)〜(9,7)。下が台所（玄関）、左上が寝室、右上が浴室。</summary>
        private static void Studio(List<Command> b, HouseRules rules)
        {
            b.Add(Command.PaintFloor(V(2, 2), V(9, 7), FloorKind.Wood));
            b.Add(Command.PaintFloor(V(6, 5), V(9, 7), FloorKind.Tile));
            Box(b, 2, 2, 9, 7);
            b.Add(Command.BuildWalls(V(2, 5), V(10, 5)));
            b.Add(Command.BuildWalls(V(6, 5), V(6, 8)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(4, 2)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(3, 5)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(7, 5)));
            b.Add(Command.PlaceWindow(Edge.Vertical(2, 6)));
            b.Add(Place(rules, "シングルベッド", 2, 6, 0));
            b.Add(Place(rules, "冷蔵庫", 2, 4, 0));
            b.Add(Place(rules, "コンロ", 4, 4, 0));
            b.Add(Place(rules, "流し台", 5, 4, 0));
            b.Add(Place(rules, "トイレ", 9, 7, 0));
            b.Add(Place(rules, "洗面台", 8, 7, 0));
        }

        /// <summary>ふたり暮らし：床 (2,2)〜(11,8)。下が台所と居間（玄関）、左上が寝室（窓）、右上が浴室。</summary>
        private static void Couple(List<Command> b, HouseRules rules)
        {
            b.Add(Command.PaintFloor(V(2, 2), V(11, 8), FloorKind.Wood));
            b.Add(Command.PaintFloor(V(2, 6), V(7, 8), FloorKind.Tatami));
            b.Add(Command.PaintFloor(V(8, 6), V(11, 8), FloorKind.Tile));
            Box(b, 2, 2, 11, 8);
            b.Add(Command.BuildWalls(V(2, 6), V(12, 6)));
            b.Add(Command.BuildWalls(V(8, 6), V(8, 9)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(5, 2)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(3, 6)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(9, 6)));
            b.Add(Command.PlaceWindow(Edge.Horizontal(4, 9)));
            b.Add(Command.PlaceWindow(Edge.Vertical(2, 3)));
            b.Add(Place(rules, "ダブルベッド", 5, 7, 0));
            b.Add(Place(rules, "トイレ", 11, 8, 0));
            b.Add(Place(rules, "浴槽", 9, 8, 0));
            b.Add(Place(rules, "冷蔵庫", 2, 5, 0));
            b.Add(Place(rules, "コンロ", 4, 5, 0));
            b.Add(Place(rules, "流し台", 5, 5, 0));
            b.Add(Place(rules, "テレビ台", 8, 2, 2));
            b.Add(Place(rules, "ソファ", 7, 4, 0));
        }

        /// <summary>4 人家族：床 (1,1)〜(12,9)。下が台所と居間（玄関）、上が寝室 2 つ（窓）と浴室。</summary>
        private static void Family(List<Command> b, HouseRules rules)
        {
            b.Add(Command.PaintFloor(V(1, 1), V(12, 9), FloorKind.Wood));
            b.Add(Command.PaintFloor(V(1, 6), V(9, 9), FloorKind.Tatami));
            b.Add(Command.PaintFloor(V(10, 6), V(12, 9), FloorKind.Tile));
            Box(b, 1, 1, 12, 9);
            b.Add(Command.BuildWalls(V(1, 6), V(13, 6)));
            b.Add(Command.BuildWalls(V(6, 6), V(6, 10)));
            b.Add(Command.BuildWalls(V(10, 6), V(10, 10)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(6, 1)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(2, 6)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(7, 6)));
            b.Add(Command.PlaceDoor(Edge.Horizontal(11, 6)));
            b.Add(Command.PlaceWindow(Edge.Horizontal(3, 10)));
            b.Add(Command.PlaceWindow(Edge.Horizontal(8, 10)));
            b.Add(Place(rules, "ダブルベッド", 3, 8, 0));
            b.Add(Place(rules, "シングルベッド", 8, 8, 0));
            b.Add(Place(rules, "シングルベッド", 9, 8, 0));
            b.Add(Place(rules, "トイレ", 12, 9, 0));
            b.Add(Place(rules, "浴槽", 10, 9, 0));
            b.Add(Place(rules, "冷蔵庫", 1, 5, 0));
            b.Add(Place(rules, "コンロ", 3, 5, 0));
            b.Add(Place(rules, "流し台", 4, 5, 0));
            b.Add(Place(rules, "食卓", 2, 2, 0));
            b.Add(Place(rules, "テレビ台", 8, 1, 2));
            b.Add(Place(rules, "ソファ", 7, 3, 0));
        }

        private static Vec2i V(int x, int y) => new(x, y);

        /// <summary>マス (x0, y0)〜(x1, y1) を囲む 4 本の壁。</summary>
        private static void Box(List<Command> b, int x0, int y0, int x1, int y1)
        {
            b.Add(Command.BuildWalls(V(x0, y0), V(x1 + 1, y0)));
            b.Add(Command.BuildWalls(V(x1 + 1, y0), V(x1 + 1, y1 + 1)));
            b.Add(Command.BuildWalls(V(x1 + 1, y1 + 1), V(x0, y1 + 1)));
            b.Add(Command.BuildWalls(V(x0, y1 + 1), V(x0, y0)));
        }

        private static Command Place(HouseRules rules, string name, int x, int y, int rotation)
        {
            foreach (var f in rules.Furniture)
            {
                if (f.Name == name) { return Command.PlaceFurniture(f.Index, V(x, y), rotation); }
            }

            throw new ArgumentException($"カタログに {name} がありません", nameof(name));
        }
    }
}
