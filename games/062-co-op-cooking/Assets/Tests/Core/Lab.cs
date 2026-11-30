using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの補助。人物を台の前まで歩かせ、押す・切る・待つを Tick で進める。</summary>
    internal static class Lab
    {
        public static ShiftConfig Config() => new();

        public static Shift Create(int seed = 1, ShiftConfig? config = null) => Shift.Create(config ?? Config(), seed);

        /// <summary>種類の n 番目の台（地図の下の行から、左から）。</summary>
        public static int Station(Shift s, StationKind kind, int nth = 0)
        {
            var n = 0;
            for (var i = 0; i < s.Stations.Count; i++)
            {
                if (s.Stations[i].Kind != kind) { continue; }
                if (n == nth) { return i; }
                n++;
            }

            throw new ArgumentException($"台 {kind} の {nth} 番目はありません");
        }

        public static int Crate(Shift s, string nodeId)
        {
            var node = s.Book.Node(nodeId);
            for (var i = 0; i < s.Stations.Count; i++)
            {
                if (s.Stations[i].Kind == StationKind.Crate && s.Stations[i].Spot.CrateNode == node) { return i; }
            }

            throw new ArgumentException($"{nodeId} の箱はありません");
        }

        /// <summary>人物を台の前まで歩かせて向ける（相手は止まったまま）。</summary>
        public static void GoTo(Shift s, int chef, int station, int limit = 900)
        {
            for (var i = 0; i < limit; i++)
            {
                var input = Steering.Toward(s, chef, station, out var facing);
                if (facing) { return; }
                Step(s, chef, input);
            }

            Assert.Fail($"人物 {chef} が台 {station} に {limit} Tick で着きません");
        }

        public static void Step(Shift s, int chef, ChefInput input)
        {
            if (chef == 0) { s.Step(input, ChefInput.None); }
            else { s.Step(ChefInput.None, input); }
        }

        /// <summary>持つ・置くを 1 回押す。拒否の理由を返す。</summary>
        public static Refusal Press(Shift s, int chef)
        {
            Step(s, chef, new ChefInput(0, 0, true, false));
            foreach (var e in s.Events)
            {
                if (e.Kind == ShiftEventKind.Refused && e.Chef == chef) { return e.Refusal; }
            }

            return Refusal.None;
        }

        /// <summary>台へ行って押す。拒否なら失敗にする。</summary>
        public static void Use(Shift s, int chef, int station)
        {
            GoTo(s, chef, station);
            var r = Press(s, chef);
            Assert.That(r, Is.EqualTo(Refusal.None), $"人物 {chef} が台 {station}（{s.Stations[station].Kind}）で拒否された");
        }

        /// <summary>まな板の物が切れるまで作業を押し続ける。</summary>
        public static void Chop(Shift s, int chef, int board)
        {
            GoTo(s, chef, board);
            for (var i = 0; i < 10_000; i++)
            {
                var item = s.Stations[board].Item;
                if (!item.IsFood || s.Book.Next(item.Node)?.Station != StationKind.Board) { return; }
                Step(s, chef, new ChefInput(0, 0, false, true));
            }

            Assert.Fail("切り終わりません");
        }

        public static void Wait(Shift s, int ticks)
        {
            for (var i = 0; i < ticks && !s.IsOver; i++) { s.Step(ChefInput.None, ChefInput.None); }
        }

        /// <summary>箱から取ってまな板で切り、手に持つ。</summary>
        public static void TakeCut(Shift s, int chef, string raw, int board)
        {
            Use(s, chef, Crate(s, raw));
            Use(s, chef, board);
            Chop(s, chef, board);
            Use(s, chef, board);
        }

        public static int Node(Shift s, string id) => s.Book.Node(id);

        /// <summary>マスの台（下から row、左から column）。</summary>
        public static int At(Shift s, int column, int row)
        {
            var i = s.Layout.StationAt(column, row);
            Assert.That(i, Is.GreaterThanOrEqualTo(0), $"({column}, {row}) に台がありません");
            return i;
        }

        /// <summary>部品 <paramref name="part"/> を箱から工程どおりに作って手に持つ。</summary>
        public static void Prepare(Shift s, int chef, int part)
        {
            var crate = -1;
            for (var i = 0; i < s.Stations.Count && crate < 0; i++)
            {
                var spot = s.Stations[i].Spot;
                if (spot.Kind == StationKind.Crate && s.Book.Leads(spot.CrateNode, part)) { crate = i; }
            }

            Assert.That(crate, Is.GreaterThanOrEqualTo(0));
            Use(s, chef, crate);
            for (var guard = 0; s.Chefs[chef].Hand.Node != part; guard++)
            {
                Assert.That(guard, Is.LessThan(10));
                var node = s.Chefs[chef].Hand.Node;
                var p = s.Book.Next(node)!.Value;
                var st = Station(s, p.Station);
                Use(s, chef, st);
                if (p.Station == StationKind.Board)
                {
                    Chop(s, chef, st);
                }
                else
                {
                    for (var i = 0; s.Stations[st].Item.Node == node; i++)
                    {
                        Assert.That(i, Is.LessThan(10_000));
                        Wait(s, 1);
                    }
                }

                Use(s, chef, st);
            }
        }

        /// <summary>レシピの皿を作業台 <paramref name="counter"/> の上で組み立て、手に持つ。</summary>
        public static void MakeDish(Shift s, int chef, int recipe, int counter)
        {
            Use(s, chef, Station(s, StationKind.PlateRack));
            Use(s, chef, counter);
            var parts = s.Book.RecipeParts(recipe);
            for (var i = 0; i < parts.Count; i++)
            {
                Prepare(s, chef, parts[i]);
                Use(s, chef, counter);
            }

            Use(s, chef, counter);
            Assert.That(s.Book.Match(s.Chefs[chef].Hand.Plate), Is.EqualTo(recipe));
        }

        /// <summary>島の台に 2 方向から届く地図（2 人が同じ台を同時に使うテスト用）。</summary>
        public static IReadOnlyList<string> TwinRows { get; } = new[]
        {
            "#T=L=R=M=F==P=W#",
            "=..............=",
            "=..............=",
            "B.....=BWS=....S",
            "=..............=",
            "=..1......2....X",
            "=..............=",
            "=..............=",
            "#==============#",
        };

        public static Shift Twin(ShiftConfig? config = null, int seed = 1)
        {
            var c = config ?? Config();
            var book = DefaultMenu.Build(c);
            return Shift.Create(KitchenLayout.Parse(TwinRows, book), book, c, seed);
        }

        /// <summary>人物を台の前の決まったマスまで歩かせ、台へ向ける。</summary>
        public static void GoToCell(Shift s, int chef, Vec cell, int station)
        {
            for (var i = 0; i < 900; i++)
            {
                if (s.CellOf(chef) == cell)
                {
                    var input = Steering.TowardCell(s.Chefs[chef].Body, cell, s.ChefSpeed);
                    if (input == ChefInput.None) { break; }
                    Step(s, chef, input);
                    continue;
                }

                var next = PathStep(s, chef, cell);
                Step(s, chef, Steering.TowardCell(s.Chefs[chef].Body, next, s.ChefSpeed));
            }

            Assert.That(s.CellOf(chef), Is.EqualTo(cell));
            var spot = s.Stations[station].Spot;
            for (var i = 0; i < 60 && s.TargetStation(chef) != station; i++)
            {
                Step(s, chef, new ChefInput(spot.Column - cell.X, spot.Row - cell.Y, false, false));
            }

            Assert.That(s.TargetStation(chef), Is.EqualTo(station));
        }

        private static Vec PathStep(Shift s, int chef, Vec goal)
        {
            var w = s.Layout.Width;
            var dist = new int[w * s.Layout.Height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var queue = new Queue<Vec>();
            dist[(goal.Y * w) + goal.X] = 0;
            queue.Enqueue(goal);
            var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                foreach (var (dx, dy) in dirs)
                {
                    var n = new Vec(v.X + dx, v.Y + dy);
                    if (!s.Layout.IsFloor(n.X, n.Y) || dist[(n.Y * w) + n.X] >= 0) { continue; }
                    dist[(n.Y * w) + n.X] = dist[(v.Y * w) + v.X] + 1;
                    queue.Enqueue(n);
                }
            }

            var at = s.CellOf(chef);
            var best = at;
            var bestD = int.MaxValue;
            foreach (var (dx, dy) in dirs)
            {
                var n = new Vec(at.X + dx, at.Y + dy);
                if (!s.Layout.IsFloor(n.X, n.Y)) { continue; }
                var d = dist[(n.Y * w) + n.X];
                if (d >= 0 && d < bestD)
                {
                    bestD = d;
                    best = n;
                }
            }

            return best;
        }

        /// <summary>乱数の入力（移動・押す・作業）。</summary>
        public static ChefInput RandomInput(RandomSeries r)
        {
            return new ChefInput(r.Next(3) - 1, r.Next(3) - 1, r.Chance(15), r.Chance(40));
        }

        /// <summary>試合の全ての不変条件。</summary>
        public static void CheckInvariants(Shift s)
        {
            long sum = 0;
            foreach (var r in s.History) { sum += r.Points; }
            Assert.That(s.Score, Is.EqualTo(sum), "得点 ＝ 注文履歴の点の合計");
            Assert.That(s.FoodsInKitchen(), Is.EqualTo(s.FoodsTaken - s.FoodsTrashed - s.FoodsServed), "食材の数");
            Assert.That(s.Chefs[0].Body.Overlaps(s.Chefs[1].Body), Is.False, "人物どうしは重ならない");
            var pending = 0;
            foreach (var r in s.History)
            {
                if (r.Outcome == OrderOutcome.Pending) { pending++; }
            }

            Assert.That(pending, Is.LessThanOrEqualTo(s.MaxOrders));
            foreach (var st in s.Stations)
            {
                if (st.Item.IsPlate) { Assert.That(s.Book.FitsSomeRecipe(st.Item.Plate), Is.True, "皿の中身はいずれかのレシピの部分"); }
                if (st.Kind == StationKind.Board && st.Worker >= 0) { Assert.That(s.Chefs[st.Worker].Work, Is.EqualTo(WorkState.Working)); }
            }

            foreach (var c in s.Chefs)
            {
                if (c.Hand.IsPlate) { Assert.That(s.Book.FitsSomeRecipe(c.Hand.Plate), Is.True); }
                Assert.That(s.Layout.IsFloor(s.CellOf(c.Index).X, s.CellOf(c.Index).Y), Is.True, "人物は床の上");
            }
        }

        public static IEnumerable<int> Seeds(int count)
        {
            for (var i = 1; i <= count; i++) { yield return i; }
        }
    }
}
