using Game.Core;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>置き方の規則（不正配置の阻止）・予算・命令の境界・申告の後。</summary>
    public sealed class RuleTests
    {
        [Test]
        public void FloorSkipsSameKindAndChargesTheDifference()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(2, 1), FloorKind.Wood));
            Assert.That(b.Spent, Is.EqualTo(6 * 10));
            AssertRejectedUnchanged(b, Command.PaintFloor(V(2, 1), V(0, 0), FloorKind.Wood), Refusal.Nothing);
            Ok(b, Command.PaintFloor(V(1, 0), V(3, 0), FloorKind.Tile));
            Assert.That(b.Spent, Is.EqualTo((4 * 10) + (3 * 15)));
            Ok(b, Command.ClearFloor(V(0, 0), V(5, 5)));
            Assert.That(b.Spent, Is.Zero);
            AssertRejectedUnchanged(b, Command.ClearFloor(V(0, 0), V(5, 5)), Refusal.Nothing);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(0, 0), V(Lot.Width, 0), FloorKind.Wood), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(-1, 0), V(0, 0), FloorKind.Wood), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(0, 0), V(0, 0), FloorKind.None), Refusal.Unknown);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(0, 0), V(0, 0), (FloorKind)9), Refusal.Unknown);
        }

        [Test]
        public void WallLinesMustBeStraightAndInside()
        {
            var b = Rich();
            AssertRejectedUnchanged(b, Command.BuildWalls(V(0, 0), V(2, 1)), Refusal.NotStraight);
            AssertRejectedUnchanged(b, Command.BuildWalls(V(3, 3), V(3, 3)), Refusal.Nothing);
            AssertRejectedUnchanged(b, Command.BuildWalls(V(0, 0), V(Lot.Width + 1, 0)), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.RemoveWalls(V(0, 0), V(3, 0)), Refusal.Nothing);
            Ok(b, Command.BuildWalls(V(Lot.Width, Lot.Height), V(Lot.Width, 0)));
            Assert.That(b.Spent, Is.EqualTo(Lot.Height * 20));
            Ok(b, Command.BuildWalls(V(0, 5), V(Lot.Width, 5)));
            AssertRejectedUnchanged(b, Command.BuildWalls(V(2, 5), V(9, 5)), Refusal.Nothing);
            Ok(b, Command.RemoveWalls(V(3, 5), V(5, 5)));
            Assert.That(b.House.EdgeAt(Edge.Horizontal(3, 5)), Is.EqualTo(EdgeFill.None));
            Assert.That(b.House.EdgeAt(Edge.Horizontal(5, 5)), Is.EqualTo(EdgeFill.Wall));
            AssertInvariants(b);
        }

        [Test]
        public void FurnitureNeedsFloorAndNoWallInside()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(5, 5), FloorKind.Wood));
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("食卓"), V(0, Lot.Height - 1), 0), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("食卓"), V(Lot.Width - 1, 0), 0), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("食卓"), V(6, 0), 0), Refusal.NoFloor);
            Walls(b, V(2, 0), V(2, 2));
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("食卓"), V(1, 0), 0), Refusal.SplitByWall);
            var t = Place(b, "食卓", 3, 0);

            // 置いた家具を割る壁・下の床をはがすのも拒否。
            AssertRejectedUnchanged(b, Command.BuildWalls(V(4, 0), V(4, 1)), Refusal.SplitByWall);
            AssertRejectedUnchanged(b, Command.BuildWalls(V(3, 1), V(5, 1)), Refusal.SplitByWall);
            AssertRejectedUnchanged(b, Command.ClearFloor(V(4, 1), V(4, 1)), Refusal.NoFloor);

            // 張り替えはできる（床はある）。
            Ok(b, Command.PaintFloor(V(3, 0), V(4, 1), FloorKind.Tatami));
            Assert.That(b.House.OccupantAt(V(4, 1)), Is.EqualTo(t));

            AssertRejectedUnchanged(b, Command.PlaceFurniture(-1, V(0, 4), 0), Refusal.Unknown);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(b.Rules.Furniture.Count, V(0, 4), 0), Refusal.Unknown);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("椅子"), V(0, 4), 4), Refusal.Unknown);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("椅子"), V(0, 4), -1), Refusal.Unknown);
        }

        [Test]
        public void FrontMustBeFreeFloorWithoutWall()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(5, 5), FloorKind.Wood));

            // ソファ（3 × 1、正面は南）。正面が敷地の外・床なし・家具・壁。
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("ソファ"), V(0, 0), 0), Refusal.FrontBlocked);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("ソファ"), V(0, 5), 2), Refusal.FrontBlocked);
            var chair = Place(b, "椅子", 2, 1);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("ソファ"), V(2, 2), 0), Refusal.FrontBlocked);
            Walls(b, V(4, 2), V(5, 2));
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("ソファ"), V(3, 2), 0), Refusal.FrontBlocked);

            var sofa = Place(b, "ソファ", 2, 3, 0);
            Assert.That(b.House.OccupantAt(V(2, 3)), Is.EqualTo(sofa));

            // 置いた家具の正面をふさぐ家具・壁・床はがしも拒否。
            AssertRejectedUnchanged(b, Command.MoveFurniture(chair, V(2, 2), 0), Refusal.FrontBlocked);
            AssertRejectedUnchanged(b, Command.BuildWalls(V(2, 3), V(3, 3)), Refusal.FrontBlocked);
            AssertRejectedUnchanged(b, Command.ClearFloor(V(2, 2), V(2, 2)), Refusal.FrontBlocked);
        }

        [Test]
        public void WallBackedNeedsWallOrWindowBehind()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(5, 5), FloorKind.Tile));

            // 本棚（2 × 1、正面は南、背面は北）。
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("本棚"), V(1, 3), 0), Refusal.NeedsWallBehind);
            Walls(b, V(1, 4), V(2, 4));
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("本棚"), V(1, 3), 0), Refusal.NeedsWallBehind);
            Walls(b, V(2, 4), V(3, 4));
            Ok(b, Command.PlaceWindow(Edge.Horizontal(2, 4)));
            var shelf = Place(b, "本棚", 1, 3, 0);

            // 背面の壁は壊せず、背面を外へ向けて動かすこともできない。
            AssertRejectedUnchanged(b, Command.RemoveWalls(V(1, 4), V(2, 4)), Refusal.NeedsWallBehind);
            AssertRejectedUnchanged(b, Command.MoveFurniture(shelf, V(1, 2), 0), Refusal.NeedsWallBehind);

            // 回転 1（正面は西、背面は東）。
            Walls(b, V(5, 0), V(5, 2));
            Ok(b, Command.PlaceFurniture(Kind("本棚"), V(4, 0), 1));
            AssertInvariants(b);
        }

        [Test]
        public void WallBackedWithoutFrontNeedsAnyOneSideAgainstWall()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(7, 7), FloorKind.Tile));

            // 浴槽（2 × 1、正面なし・壁付け）。どの辺も壁に付いていなければ拒否、1 辺の途中までの壁でも拒否。
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("浴槽"), V(3, 3), 0), Refusal.NeedsWallSide);
            Walls(b, V(3, 3), V(4, 3));
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("浴槽"), V(3, 3), 0), Refusal.NeedsWallSide);

            // 南の長辺・北の長辺・東の短辺・西の短辺のどれでもよく、向き（回転 0 と 2）も問わない。
            Walls(b, V(4, 3), V(5, 3));
            var bath = Place(b, "浴槽", 3, 3, 0);
            Ok(b, Command.MoveFurniture(bath, V(3, 3), 2));
            Ok(b, Command.MoveFurniture(bath, V(3, 2), 0));
            Walls(b, V(6, 5), V(6, 6));
            Ok(b, Command.MoveFurniture(bath, V(4, 5), 0));
            Walls(b, V(1, 0), V(1, 2));
            Ok(b, Command.MoveFurniture(bath, V(1, 0), 1));

            // 最後の 1 辺の壁は壊せない。
            AssertRejectedUnchanged(b, Command.RemoveWalls(V(1, 0), V(1, 2)), Refusal.NeedsWallSide);
            AssertInvariants(b);
        }

        [Test]
        public void BedsHaveNoFrontSoAnyRotationFitsAgainstWalls()
        {
            var b = Rich();
            Ok(b, Command.PaintFloor(V(0, 0), V(3, 3), FloorKind.Wood));

            // 敷地の隅で、足元が敷地の外に向いていても置ける（回転 0 と 2 は同じ形）。
            var bed = Place(b, "シングルベッド", 0, 0, 0);
            Ok(b, Command.MoveFurniture(bed, V(0, 0), 2));
            Ok(b, Command.MoveFurniture(bed, V(0, 0), 1));
            Ok(b, Command.MoveFurniture(bed, V(2, 2), 3));
            AssertInvariants(b);
        }

        [Test]
        public void BudgetBoundaryIsInclusive()
        {
            var b = WithBudget(100);
            Ok(b, Command.PaintFloor(V(0, 0), V(8, 0), FloorKind.Wood));
            Assert.That(b.Remaining, Is.EqualTo(10));
            AssertRejectedUnchanged(b, Command.PaintFloor(V(9, 0), V(9, 0), FloorKind.Tile), Refusal.OverBudget);
            Assert.That(b.Preview(Command.PaintFloor(V(9, 0), V(9, 0), FloorKind.Tile)).Cost, Is.EqualTo(15));
            Ok(b, Command.PaintFloor(V(9, 0), V(9, 0), FloorKind.Wood));
            Assert.That(b.Remaining, Is.Zero);

            // 張り替えで安くなるなら予算がなくても受け付け、撤去は全額戻る。
            Ok(b, Command.ClearFloor(V(0, 0), V(0, 0)));
            Assert.That(b.Remaining, Is.EqualTo(10));
        }

        [Test]
        public void RefusalOrderPrefersValidityOverBudget()
        {
            var b = WithBudget(10);
            AssertRejectedUnchanged(b, Command.PlaceFurniture(Kind("食卓"), V(0, 0), 0), Refusal.NoFloor);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(0, 0), V(1, 0), FloorKind.Wood), Refusal.OverBudget);
        }

        [Test]
        public void PieceCommandsNeedAnExistingPiece()
        {
            var b = Rich();
            AssertRejectedUnchanged(b, Command.RemoveFurniture(1), Refusal.NoSuchPiece);
            AssertRejectedUnchanged(b, Command.MoveFurniture(1, V(0, 0), 0), Refusal.NoSuchPiece);
            Ok(b, Command.PaintFloor(V(0, 0), V(3, 3), FloorKind.Wood));
            var p = Place(b, "椅子", 1, 1);
            AssertRejectedUnchanged(b, Command.MoveFurniture(p, V(1, 1), 0), Refusal.Nothing);
            AssertRejectedUnchanged(b, Command.MoveFurniture(p, V(1, 1), 5), Refusal.Unknown);
            AssertRejectedUnchanged(b, Command.MoveFurniture(p, V(-1, 1), 0), Refusal.OutOfLot);
            AssertRejectedUnchanged(b, Command.RemoveOpening(Edge.Horizontal(1, 1)), Refusal.Nothing);
            AssertRejectedUnchanged(b, Command.RemoveOpening(Edge.Horizontal(99, 1)), Refusal.OutOfLot);
            Ok(b, Command.RemoveFurniture(p));
            AssertRejectedUnchanged(b, Command.RemoveFurniture(p), Refusal.NoSuchPiece);
            Assert.That(b.House.NextId, Is.EqualTo(p + 1), "撤去しても番号は使い回さない");
        }

        [Test]
        public void SubmitPassingFinishesEditing()
        {
            var b = Rich();
            Assert.That(b.Submit().Passed, Is.False);
            Assert.That(b.Finished, Is.False);
            Studio(b);
            var e = b.Submit();
            Assert.That(e.Passed, Is.True);
            Assert.That(b.Finished, Is.True);
            AssertRejectedUnchanged(b, Command.PaintFloor(V(12, 0), V(12, 0), FloorKind.Wood), Refusal.Finished);
            AssertRejectedUnchanged(b, Command.RemoveFurniture(1), Refusal.Finished);
            var hash = b.StateHash();
            Assert.That(b.Undo(), Is.False);
            Assert.That(b.Redo(), Is.False);
            Assert.That(b.Submit().Passed, Is.True);
            Assert.That(b.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void CloneIsIndependent()
        {
            var b = Rich();
            Studio(b);
            var c = b.Clone();
            Assert.That(c.StateHash(), Is.EqualTo(b.StateHash()));
            Ok(c, Command.RemoveFurniture(1));
            Assert.That(c.HouseHash(), Is.Not.EqualTo(b.HouseHash()));
            Assert.That(b.House.TryGetPiece(1, out _), Is.True);
            Assert.That(b.Undo(), Is.True);
            Assert.That(c.House.TryGetPiece(1, out _), Is.False);
        }

        /// <summary>同じ命令の列は同じハッシュ（Mono と .NET で固定値と照合する）。</summary>
        [Test]
        public void StudioHashIsFixed()
        {
            var b = new Builder(HouseRules.Default, 0);
            Studio(b);
            Assert.That(b.Spent, Is.EqualTo(3440));
            Assert.That(b.HouseHash(), Is.EqualTo(0x501129A0u), $"0x{b.HouseHash():X8}");
        }
    }
}
