using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有テスト：扉は壁にだけ／家具の重なり検出／Undo・Redo で占有情報を復元。</summary>
    public sealed class SubjectTests
    {
        // ---- 扉が壁以外に設置不可 ----

        [Test]
        public void DoorNeedsWall()
        {
            var b = Rich();
            Studio(b);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(4, 4)), Refusal.NoWall);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Vertical(4, 3)), Refusal.NoWall);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(12, 6)), Refusal.NoWall);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(-1, 0)), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Vertical(Lot.Width + 1, 0)), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(0, Lot.Height + 1)), Refusal.OutOfLot);

            // 既に扉・窓のある辺。
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(4, 2)), Refusal.HasOpening);
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Vertical(2, 6)), Refusal.HasOpening);
            AssertRejectedUnchanged(b, Command.PlaceWindow(Edge.Horizontal(3, 5)), Refusal.HasOpening);

            // 壁のある辺なら置ける（外壁の東側）。
            Ok(b, Command.PlaceDoor(Edge.Vertical(10, 3)));
            Assert.That(b.House.EdgeAt(Edge.Vertical(10, 3)), Is.EqualTo(EdgeFill.Door));
        }

        [Test]
        public void EveryEdgeWithoutWallRefusesDoorAndWindow()
        {
            var b = Rich();
            Studio(b);
            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var e = Edge.FromIndex(i);
                var before = b.House.EdgeAt(e);
                foreach (var cmd in new[] { Command.PlaceDoor(e), Command.PlaceWindow(e) })
                {
                    var r = b.Check(cmd);
                    if (before == EdgeFill.None) { Assert.That(r, Is.EqualTo(Refusal.NoWall), cmd.ToString()); }
                    else if (before != EdgeFill.Wall) { Assert.That(r, Is.EqualTo(Refusal.HasOpening), cmd.ToString()); }
                    if (r == Refusal.None) { Assert.That(before, Is.EqualTo(EdgeFill.Wall), cmd.ToString()); }
                }
            }
        }

        [Test]
        public void DoorKeepsItsWallAndItsDoorway()
        {
            var b = Rich();
            Studio(b);

            // 扉のある壁は壊せない（線の途中に扉があれば線ごと拒否）。
            AssertRejectedUnchanged(b, Command.RemoveWalls(V(2, 5), V(6, 5)), Refusal.HasOpening);
            AssertRejectedUnchanged(b, Command.RemoveWalls(V(4, 2), V(5, 2)), Refusal.HasOpening);

            // 扉の前のマス（両側）に家具は置けない。
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("観葉植物"), V(3, 4), 0), Refusal.BlocksDoor);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("観葉植物"), V(3, 5), 0), Refusal.BlocksDoor);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("観葉植物"), V(4, 2), 0), Refusal.BlocksDoor);

            // 両側とも床のない辺の扉は置けず、扉の床をはがして両側とも床なしにもできない。
            Walls(b, V(12, 8), V(14, 8));
            AssertRejectedUnchanged(b, Command.PlaceDoor(Edge.Horizontal(12, 8)), Refusal.DoorNeedsFloor);
            AssertRejectedUnchanged(b, Command.ClearFloor(V(4, 2), V(4, 2)), Refusal.DoorNeedsFloor);

            // 扉を外すと壁に戻り、壁を壊せる。
            Ok(b, Command.RemoveOpening(Edge.Horizontal(4, 2)));
            Assert.That(b.House.EdgeAt(Edge.Horizontal(4, 2)), Is.EqualTo(EdgeFill.Wall));
            Ok(b, Command.RemoveWalls(V(4, 2), V(5, 2)));
            Assert.That(b.House.EdgeAt(Edge.Horizontal(4, 2)), Is.EqualTo(EdgeFill.None));
        }

        // ---- 家具の重なり検出 ----

        [Test]
        public void OverlapMatchesNaiveIntersectionForEveryKindAndRotation()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(Lot.Width - 1, Lot.Height - 1), FloorKind.Wood));
            var table = Place(b, "食卓", 6, 5);
            b.House.TryGetPiece(table, out var t);
            var occupied = NaiveCells(t.Kind, t.Origin, t.Rotation);
            var checkedOverlap = 0;
            for (var kind = 0; kind < b.Rules.Furniture.Count; kind++)
            {
                for (var rot = 0; rot < 4; rot++)
                {
                    for (var y = 0; y < Lot.Height; y++)
                    {
                        for (var x = 0; x < Lot.Width; x++)
                        {
                            var origin = V(x, y);
                            var cells = NaiveCells(kind, origin, rot);
                            var inside = true;
                            foreach (var (cx, cy) in cells) { inside &= Lot.Contains(V(cx, cy)); }
                            var r = b.Check(Command.PlaceFurniture(kind, origin, rot));
                            if (!inside)
                            {
                                Assert.That(r, Is.EqualTo(Refusal.OutOfLot));
                                continue;
                            }

                            var overlaps = cells.Overlaps(occupied);
                            Assert.That(r == Refusal.Overlap, Is.EqualTo(overlaps), $"種類 {kind} 向き {rot} {origin} → {r}");
                            if (overlaps) { checkedOverlap++; }
                        }
                    }
                }
            }

            Assert.That(checkedOverlap, Is.GreaterThan(300));
        }

        [Test]
        public void OverlapAgainstRandomLayoutsMatchesNaiveCells()
        {
            for (var seed = 1; seed <= 10; seed++)
            {
                var rng = new SeededRandom(seed);
                var b = Rich();
                Ok(b, Command.PaintFloor(V(0, 0), V(Lot.Width - 1, Lot.Height - 1), FloorKind.Tile));
                for (var step = 0; step < 300; step++)
                {
                    var kind = rng.Next(b.Rules.Furniture.Count);
                    var rot = rng.Next(4);
                    var origin = V(rng.Next(Lot.Width), rng.Next(Lot.Height));
                    var cells = NaiveCells(kind, origin, rot);
                    var occupied = new HashSet<(int, int)>();
                    foreach (var p in b.House.Pieces) { occupied.UnionWith(NaiveCells(p.Kind, p.Origin, p.Rotation)); }
                    var r = b.Apply(Command.PlaceFurniture(kind, origin, rot));
                    if (r == Refusal.OutOfLot) { continue; }
                    Assert.That(r == Refusal.Overlap, Is.EqualTo(cells.Overlaps(occupied)), $"シード {seed} 手 {step} {r}");
                    if (r == Refusal.None) { Assert.That(cells.Overlaps(occupied), Is.False); }
                    AssertInvariants(b);
                }

                Assert.That(b.House.Pieces.Count, Is.GreaterThan(10), $"シード {seed}");
            }
        }

        [Test]
        public void MoveIntoAnotherPieceIsOverlapAndKeepsBoth()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(9, 9), FloorKind.Wood));
            var a = Place(b, "食卓", 2, 2);
            var c = Place(b, "机", 6, 2);
            AssertRejectedUnchanged(b, Command.MoveFurniture(c, V(3, 3), 0), Refusal.Overlap);
            AssertRejectedUnchanged(b, Command.MoveFurniture(c, V(3, 2), 1), Refusal.Overlap);
            Ok(b, Command.MoveFurniture(c, V(4, 2), 0));
            Assert.That(b.House.OccupantAt(V(4, 2)), Is.EqualTo(c));
            Assert.That(b.House.OccupantAt(V(3, 2)), Is.EqualTo(a));
            Assert.That(b.House.OccupantAt(V(6, 2)), Is.Zero);
        }

        [Test]
        public void RotationSwapsSizeAndFourTurnsReturn()
        {
            var cells = new List<Vec2i>();
            var again = new List<Vec2i>();
            foreach (var t in Rules.Furniture)
            {
                for (var r = 0; r < 4; r++)
                {
                    var size = Footprint.Size(t, r);
                    Assert.That(size, Is.EqualTo(r % 2 == 0 ? V(t.Width, t.Depth) : V(t.Depth, t.Width)));
                    Footprint.Cells(t, V(3, 3), r, cells);
                    Footprint.Cells(t, V(3, 3), (r + 2) % 4, again);
                    Assert.That(again, Is.EqualTo(cells), "180° 回すと同じマス");
                    Assert.That(cells.Count, Is.EqualTo(t.Width * t.Depth));
                }
            }
        }

        // ---- Undo/Redo で占有情報を復元 ----

        [Test]
        public void UndoRestoresOccupancyAndRedoReappliesIt()
        {
            var b = Rich();
            Studio(b);
            var start = b.HouseHash();
            var occupancy = b.House.OccupancySnapshot();
            var bed = b.House.Pieces[0].Id;

            Ok(b, Command.MoveFurniture(bed, V(5, 6), 0));
            var moved = b.HouseHash();
            var movedOccupancy = b.House.OccupancySnapshot();
            Assert.That(movedOccupancy, Is.Not.EqualTo(occupancy));

            Assert.That(b.Undo(), Is.True);
            AssertInvariants(b);
            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(occupancy));
            Assert.That(b.HouseHash(), Is.EqualTo(start));

            Assert.That(b.Redo(), Is.True);
            AssertInvariants(b);
            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(movedOccupancy));
            Assert.That(b.HouseHash(), Is.EqualTo(moved));
        }

        [Test]
        public void UndoOfRemovalRestoresSameIdAndRefund()
        {
            var b = Rich();
            Studio(b);
            var before = b.HouseHash();
            var spent = b.Spent;
            var stove = b.House.OccupantAt(V(4, 4));
            Ok(b, Command.RemoveFurniture(stove));
            Assert.That(b.Spent, Is.EqualTo(spent - b.Rules.Furniture[Kind("コンロ")].Price));
            Assert.That(b.House.OccupantAt(V(4, 4)), Is.Zero);
            Assert.That(b.Undo(), Is.True);
            Assert.That(b.House.OccupantAt(V(4, 4)), Is.EqualTo(stove));
            Assert.That(b.Spent, Is.EqualTo(spent));
            Assert.That(b.HouseHash(), Is.EqualTo(before));
        }

        [Test]
        public void OneDragIsOneUndo()
        {
            var b = Rich();
            var empty = b.HouseHash();
            Ok(b, Command.PaintFloor(V(1, 1), V(8, 6), FloorKind.Tatami));
            Ok(b, Command.BuildWalls(V(1, 1), V(9, 1)));
            Assert.That(b.UndoCount, Is.EqualTo(2));
            Assert.That(b.Undo(), Is.True);
            for (var x = 1; x < 9; x++) { Assert.That(b.House.EdgeAt(Edge.Horizontal(x, 1)), Is.EqualTo(EdgeFill.None)); }
            Assert.That(b.Undo(), Is.True);
            Assert.That(b.HouseHash(), Is.EqualTo(empty));
            Assert.That(b.Spent, Is.Zero);
            Assert.That(b.Undo(), Is.False);
        }

        [Test]
        public void NewCommandDropsRedoAndHistoryHasALimit()
        {
            var b = Rich(historyLimit: 3);
            Ok(b, Command.PaintFloor(V(0, 0), V(0, 0), FloorKind.Wood));
            Ok(b, Command.PaintFloor(V(1, 0), V(1, 0), FloorKind.Wood));
            Assert.That(b.Undo(), Is.True);
            Assert.That(b.RedoCount, Is.EqualTo(1));
            Ok(b, Command.PaintFloor(V(2, 0), V(2, 0), FloorKind.Wood));
            Assert.That(b.RedoCount, Is.Zero);
            Assert.That(b.Redo(), Is.False);

            for (var x = 3; x < 8; x++) { Ok(b, Command.PaintFloor(V(x, 0), V(x, 0), FloorKind.Wood)); }
            Assert.That(b.UndoCount, Is.EqualTo(3));
            while (b.Undo()) { AssertInvariants(b); }

            // 上限を超えた古い操作は取り消せない（床 (0,0)・(2,0)・(3,0)・(4,0) が残る）。
            Assert.That(b.House.FloorAt(V(4, 0)), Is.EqualTo(FloorKind.Wood));
            Assert.That(b.House.FloorAt(V(5, 0)), Is.EqualTo(FloorKind.None));
        }

        /// <summary>
        /// 乱択の命令（拒否を含む）と Undo・Redo を混ぜた長い通し。受け付けるたびに前の家のハッシュと占有の索引を積み、
        /// Undo で積んだ値と、Redo で取り消す前の値と一致するかを毎手確かめる。不変条件も毎手確かめる。
        /// </summary>
        [Test]
        public void RandomCommandsWithUndoRedoKeepOccupancyConsistent()
        {
            for (var seed = 1; seed <= 12; seed++)
            {
                var rng = new SeededRandom(seed);
                var b = Rich(historyLimit: 1000);
                Ok(b, Command.PaintFloor(V(1, 1), V(14, 10), FloorKind.Wood));
                Box(b, 3, 3, 8, 7, FloorKind.Tile);
                b.ClearHistory();
                var start = b.HouseHash();
                var undoStack = new List<(uint, int[])>();
                var redoStack = new List<(uint, int[])>();
                var accepted = 0;
                var refused = 0;
                for (var step = 0; step < 1500; step++)
                {
                    var roll = rng.Next(100);
                    var now = (b.HouseHash(), b.House.OccupancySnapshot());
                    if (roll < 12)
                    {
                        var did = b.Undo();
                        Assert.That(did, Is.EqualTo(undoStack.Count > 0));
                        if (did)
                        {
                            var (hash, occ) = undoStack[undoStack.Count - 1];
                            undoStack.RemoveAt(undoStack.Count - 1);
                            Assert.That(b.HouseHash(), Is.EqualTo(hash), $"シード {seed} 手 {step} Undo");
                            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(occ));
                            redoStack.Add(now);
                        }
                    }
                    else if (roll < 20)
                    {
                        var did = b.Redo();
                        Assert.That(did, Is.EqualTo(redoStack.Count > 0));
                        if (did)
                        {
                            var (hash, occ) = redoStack[redoStack.Count - 1];
                            redoStack.RemoveAt(redoStack.Count - 1);
                            Assert.That(b.HouseHash(), Is.EqualTo(hash), $"シード {seed} 手 {step} Redo");
                            Assert.That(b.House.OccupancySnapshot(), Is.EqualTo(occ));
                            undoStack.Add(now);
                        }
                    }
                    else
                    {
                        var cmd = RandomCommand(rng, b);
                        if (b.Apply(cmd) == Refusal.None)
                        {
                            accepted++;
                            undoStack.Add(now);
                            redoStack.Clear();
                        }
                        else
                        {
                            refused++;
                            Assert.That(b.HouseHash(), Is.EqualTo(now.Item1));
                        }
                    }

                    AssertInvariants(b);
                    Assert.That(b.UndoCount, Is.EqualTo(undoStack.Count));
                    Assert.That(b.RedoCount, Is.EqualTo(redoStack.Count));
                }

                Assert.That(accepted, Is.GreaterThan(200), $"シード {seed}");
                Assert.That(refused, Is.GreaterThan(200), $"シード {seed}");
                var end = b.HouseHash();
                var redoTo = b.UndoCount;
                while (b.Undo()) { AssertInvariants(b); }
                Assert.That(b.HouseHash(), Is.EqualTo(start), $"シード {seed} 全て取り消す");
                for (var i = 0; i < redoTo; i++) { Assert.That(b.Redo(), Is.True); }
                Assert.That(b.HouseHash(), Is.EqualTo(end), $"シード {seed} 全てやり直す");
            }
        }

        internal static Command RandomCommand(SeededRandom rng, Builder b)
        {
            var at = V(rng.Next(Lot.Width), rng.Next(Lot.Height));
            var near = V(at.X + rng.Range(-2, 2), at.Y + rng.Range(-2, 2));
            var corner = V(rng.Next(Lot.Width + 1), rng.Next(Lot.Height + 1));
            var len = rng.Range(-4, 4);
            var to = rng.Next(2) == 0 ? V(corner.X + len, corner.Y) : V(corner.X, corner.Y + len);
            var edge = Edge.FromIndex(rng.Next(Lot.EdgeCount));
            var pieces = b.House.Pieces;
            var piece = pieces.Count > 0 ? pieces[rng.Next(pieces.Count)].Id : 1;
            return rng.Next(11) switch
            {
                0 => Command.PaintFloor(at, near, (FloorKind)rng.Range(1, 3)),
                1 => Command.ClearFloor(at, near),
                2 => Command.BuildWalls(corner, to),
                3 => Command.RemoveWalls(corner, to),
                4 => Command.PlaceDoor(edge),
                5 => Command.PlaceWindow(edge),
                6 => Command.RemoveOpening(edge),
                7 => Command.MoveFurniture(piece, at, rng.Next(4)),
                8 => Command.RemoveFurniture(piece),
                _ => Command.PlaceFurniture(rng.Next(b.Rules.Furniture.Count), at, rng.Next(4)),
            };
        }
    }
}
