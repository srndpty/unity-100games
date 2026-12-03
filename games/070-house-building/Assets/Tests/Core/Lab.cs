using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テスト用の場面。座標は y が上、マス (x, y)、壁は角 (x, y) から角へ。</summary>
    internal static class Lab
    {
        public static HouseRules Rules => HouseRules.Default;

        /// <summary>予算が十分な依頼（予算が他の拒否に混ざらないようにする）。</summary>
        public static Builder Rich(int historyLimit = 200)
        {
            var c = new HouseConfig { HistoryLimit = historyLimit };
            c.Briefs[0].Budget = HouseConfig.MaxBudget;
            return new Builder(HouseRules.Create(c), 0);
        }

        public static Builder WithBudget(int budget)
        {
            var c = new HouseConfig();
            c.Briefs[0].Budget = budget;
            return new Builder(HouseRules.Create(c), 0);
        }

        public static int Kind(string name)
        {
            foreach (var f in Rules.Furniture)
            {
                if (f.Name == name) { return f.Index; }
            }

            throw new ArgumentException(name);
        }

        public static Vec2i V(int x, int y) => new(x, y);

        public static void Ok(Builder b, Command c)
        {
            Assert.That(b.Apply(c), Is.EqualTo(Refusal.None), c.ToString());
            AssertInvariants(b);
        }

        /// <summary>マス (x0, y0)〜(x1, y1) に床を張り、周りを壁で囲む。</summary>
        public static void Box(Builder b, int x0, int y0, int x1, int y1, FloorKind floor = FloorKind.Wood)
        {
            Ok(b, Command.PaintFloor(V(x0, y0), V(x1, y1), floor));
            Walls(b, V(x0, y0), V(x1 + 1, y0));
            Walls(b, V(x1 + 1, y0), V(x1 + 1, y1 + 1));
            Walls(b, V(x0, y1 + 1), V(x1 + 1, y1 + 1));
            Walls(b, V(x0, y0), V(x0, y1 + 1));
        }

        /// <summary>壁の線（全て既にあるなら何もしない）。</summary>
        public static void Walls(Builder b, Vec2i from, Vec2i to)
        {
            var r = b.Apply(Command.BuildWalls(from, to));
            Assert.That(r, Is.EqualTo(Refusal.None).Or.EqualTo(Refusal.Nothing), $"壁 {from}-{to}");
        }

        public static int Place(Builder b, string name, int x, int y, int rotation = 0)
        {
            Ok(b, Command.PlaceFurniture(Kind(name), V(x, y), rotation));
            return b.House.NextId - 1;
        }

        /// <summary>
        /// ひとり暮らしの依頼を満たす小さな家。床 (2,2)〜(9,7)、外壁、y=5 の横の壁と x=6 の縦の壁。
        /// 下：台所（玄関 H(4,2)）、左上：寝室（扉 H(3,5)・窓 V(2,6)）、右上：浴室（扉 H(7,5)）。
        /// </summary>
        public static void Studio(Builder b)
        {
            Box(b, 2, 2, 9, 7);
            Walls(b, V(2, 5), V(10, 5));
            Walls(b, V(6, 5), V(6, 8));
            Ok(b, Command.PlaceDoor(Edge.Horizontal(4, 2)));
            Ok(b, Command.PlaceDoor(Edge.Horizontal(3, 5)));
            Ok(b, Command.PlaceDoor(Edge.Horizontal(7, 5)));
            Ok(b, Command.PlaceWindow(Edge.Vertical(2, 6)));
            Place(b, "シングルベッド", 2, 6);
            Place(b, "冷蔵庫", 2, 4);
            Place(b, "コンロ", 4, 4);
            Place(b, "流し台", 5, 4);
            Place(b, "トイレ", 9, 7);
            Place(b, "洗面台", 8, 7);
        }

        /// <summary>拒否が状態を変えないこと：家・使った額・履歴・ハッシュ・版が前と同じ。</summary>
        public static void AssertRejectedUnchanged(Builder b, Command c, Refusal reason)
        {
            var state = b.StateHash();
            var house = b.HouseHash();
            var occupancy = b.House.OccupancySnapshot();
            var spent = b.Spent;
            var undo = b.UndoCount;
            var redo = b.RedoCount;
            var version = b.Version;
            Assert.That(b.Check(c), Is.EqualTo(reason), "見積もり " + c);
            Assert.That(b.Apply(c), Is.EqualTo(reason), c.ToString());
            Assert.That(b.StateHash(), Is.EqualTo(state));
            Assert.That(b.HouseHash(), Is.EqualTo(house));
            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(occupancy));
            Assert.That(b.Spent, Is.EqualTo(spent));
            Assert.That(b.UndoCount, Is.EqualTo(undo));
            Assert.That(b.RedoCount, Is.EqualTo(redo));
            Assert.That(b.Version, Is.EqualTo(version));
        }

        /// <summary>不変条件：占有の索引 ＝ 一覧から作った索引、使った額 ＝ 置いた物の価格の合計、家の規則が全て成り立つ、番号は昇順で次の番号より小さい。</summary>
        public static void AssertInvariants(Builder b)
        {
            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(b.House.RebuildOccupancy(b.Rules)), "占有の索引");
            Assert.That(b.Spent, Is.EqualTo(b.House.TotalPrice(b.Rules)), "使った額");
            Assert.That(Builder.Validate(b.House, b.Rules), Is.EqualTo(Refusal.None), "家の規則");
            Assert.That(b.Spent, Is.LessThanOrEqualTo(b.Budget), "予算");
            var last = 0;
            foreach (var p in b.House.Pieces)
            {
                Assert.That(p.Id, Is.GreaterThan(last));
                Assert.That(p.Id, Is.LessThan(b.House.NextId));
                last = p.Id;
            }
        }

        /// <summary>素朴な参照：家具の占めるマス（回転が奇数なら幅と奥行きを入れ替えた矩形）。</summary>
        public static HashSet<(int, int)> NaiveCells(int kind, Vec2i origin, int rotation)
        {
            var t = Rules.Furniture[kind];
            var w = rotation % 2 == 0 ? t.Width : t.Depth;
            var d = rotation % 2 == 0 ? t.Depth : t.Width;
            var set = new HashSet<(int, int)>();
            for (var dx = 0; dx < w; dx++)
            {
                for (var dy = 0; dy < d; dy++) { set.Add((origin.X + dx, origin.Y + dy)); }
            }

            return set;
        }
    }
}
