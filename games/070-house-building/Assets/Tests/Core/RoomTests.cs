using System.Linq;
using Game.Core;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>部屋（閉じているか・種類）と玄関からの接続、依頼の要件の評価（接続制約）。</summary>
    public sealed class RoomTests
    {
        [Test]
        public void ClosedBoxIsOneClosedRoom()
        {
            var b = Rich();
            Box(b, 1, 1, 3, 2);
            var rooms = b.Rooms;
            Assert.That(rooms.Rooms, Has.Count.EqualTo(1));
            Assert.That(rooms.Rooms[0].Closed, Is.True);
            Assert.That(rooms.Rooms[0].CellCount, Is.EqualTo(6));
            Assert.That(rooms.RoomAt(V(2, 2)), Is.EqualTo(0));
            Assert.That(rooms.RoomAt(V(0, 0)), Is.EqualTo(-1));
        }

        [Test]
        public void MissingWallOrMissingFloorLeaks()
        {
            var b = Rich();
            Box(b, 1, 1, 3, 2);
            Ok(b, Command.RemoveWalls(V(2, 3), V(3, 3)));
            Assert.That(b.Rooms.Rooms[0].Closed, Is.False, "壁が 1 辺欠ける");
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.None));
            Assert.That(b.Undo(), Is.True);
            Assert.That(b.Rooms.Rooms[0].Closed, Is.True, "取り消すと閉じる（部屋は版ごとに作り直す）");

            // 囲いの中の床を 1 マスはがすと、その穴へ漏れる。
            Ok(b, Command.ClearFloor(V(2, 2), V(2, 2)));
            Assert.That(b.Rooms.Rooms.All(r => !r.Closed), Is.True);

            // 敷地の端に沿った床は、外周に壁がなければ漏れる。
            var c = Rich();
            Ok(c, Command.PaintFloor(V(0, 0), V(1, 1), FloorKind.Wood));
            Walls(c, V(2, 0), V(2, 2));
            Walls(c, V(0, 2), V(2, 2));
            Assert.That(c.Rooms.Rooms[0].Closed, Is.False);
            Walls(c, V(0, 0), V(2, 0));
            Walls(c, V(0, 0), V(0, 2));
            Assert.That(c.Rooms.Rooms[0].Closed, Is.True);
        }

        [Test]
        public void DoorsSeparateRoomsAndConnectThemFromTheEntrance()
        {
            var b = Rich();
            Studio(b);
            var map = b.Rooms;
            Assert.That(map.Rooms, Has.Count.EqualTo(3));
            Assert.That(map.EntranceCount, Is.EqualTo(1));
            var kitchen = map.Rooms[map.RoomAt(V(3, 3))];
            var bedroom = map.Rooms[map.RoomAt(V(3, 6))];
            var bath = map.Rooms[map.RoomAt(V(8, 6))];
            Assert.That(kitchen.Kinds, Is.EqualTo(RoomKind.Kitchen));
            Assert.That(bedroom.Kinds, Is.EqualTo(RoomKind.Bedroom));
            Assert.That(bath.Kinds, Is.EqualTo(RoomKind.Bathroom));
            Assert.That(kitchen.HasEntrance, Is.True);
            Assert.That(bedroom.HasEntrance, Is.False);
            Assert.That(new[] { kitchen, bedroom, bath }.All(r => r.Reachable && r.Closed), Is.True);
            Assert.That(bedroom.Windows, Is.EqualTo(1));
            Assert.That(bedroom.Sleeps, Is.EqualTo(1));

            // 浴室の扉を外すと浴室だけが玄関から切れる。
            Ok(b, Command.RemoveOpening(Edge.Horizontal(7, 5)));
            map = b.Rooms;
            Assert.That(map.Rooms[map.RoomAt(V(8, 6))].Reachable, Is.False);
            Assert.That(map.Rooms[map.RoomAt(V(3, 6))].Reachable, Is.True);

            // 玄関を外すとどこにも行けない。
            Ok(b, Command.RemoveOpening(Edge.Horizontal(4, 2)));
            Assert.That(b.Rooms.EntranceCount, Is.Zero);
            Assert.That(b.Rooms.Rooms.Any(r => r.Reachable), Is.False);
        }

        [Test]
        public void KindsNeedTheWholeSetOfFurniture()
        {
            var b = Rich();
            Box(b, 0, 0, 9, 5);
            Place(b, "コンロ", 0, 5, 0);
            Place(b, "流し台", 1, 5, 0);
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.None), "冷蔵庫がない");
            Place(b, "冷蔵庫", 3, 5, 0);
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.Kitchen));
            Place(b, "トイレ", 9, 5, 0);
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.Kitchen));
            Place(b, "浴槽", 7, 5, 0);
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.Kitchen | RoomKind.Bathroom));
            Place(b, "ソファ", 0, 2, 0);
            Place(b, "テレビ台", 4, 0, 2);
            Place(b, "ダブルベッド", 7, 0, 2);
            Assert.That(b.Rooms.Rooms[0].Kinds, Is.EqualTo(RoomKind.Kitchen | RoomKind.Bathroom | RoomKind.Living | RoomKind.Bedroom));
            Assert.That(b.Rooms.Rooms[0].Sleeps, Is.EqualTo(2));
        }

        [Test]
        public void StudioPassesTheFirstBriefAndEachBreakFailsTheMatchingRequirement()
        {
            var b = Rich();
            Studio(b);
            var e = b.Evaluate();
            Assert.That(e.Passed, Is.True);
            Assert.That(e.RoomCount, Is.EqualTo(3));
            Assert.That(e.Spent, Is.EqualTo(b.Spent));

            AssertOnlyFails(b, Command.RemoveOpening(Edge.Horizontal(7, 5)), (RequirementKind.Connected, RoomKind.None));
            AssertOnlyFails(b, Command.RemoveWalls(V(10, 6), V(10, 7)), (RequirementKind.Enclosed, RoomKind.None), (RequirementKind.Rooms, RoomKind.Bathroom));
            AssertOnlyFails(b, Command.RemoveFurniture(1), (RequirementKind.Rooms, RoomKind.Bedroom), (RequirementKind.Sleeps, RoomKind.None));
            AssertOnlyFails(b, Command.PlaceFurniture(Kind("シングルベッド"), V(6, 6), 0), (RequirementKind.SeparateBath, RoomKind.None));
        }

        [Test]
        public void SecondBriefNeedsBedroomWindows()
        {
            var c = new HouseConfig();
            c.Briefs[1].Budget = HouseConfig.MaxBudget;
            var b = new Builder(HouseRules.Create(c), 1);
            Studio(b);
            Ok(b, Command.RemoveOpening(Edge.Vertical(2, 6)));
            var e = b.Evaluate();
            var windows = e.Results.Single(r => r.Requirement.Kind == RequirementKind.BedroomWindows);
            Assert.That(windows.Passed, Is.False);
            Assert.That(windows.Actual, Is.EqualTo(1));
            var sleeps = e.Results.Single(r => r.Requirement.Kind == RequirementKind.Sleeps);
            Assert.That(sleeps.Passed, Is.False, "ふたり暮らしはシングルベッド 1 台では足りない");
            Assert.That(sleeps.Actual, Is.EqualTo(1));
        }

        /// <summary>命令の後で、指定した要件（種類と部屋の種類）だけが不合格になり、取り消すと全て合格に戻る。</summary>
        private static void AssertOnlyFails(Builder b, Command c, params (RequirementKind Kind, RoomKind Room)[] fails)
        {
            Ok(b, c);
            foreach (var r in b.Evaluate().Results)
            {
                var expectFail = fails.Contains((r.Requirement.Kind, r.Requirement.Room));
                Assert.That(r.Passed, Is.EqualTo(!expectFail), $"{c}: {r.Requirement.Kind} {r.Requirement.Room}");
            }

            Assert.That(b.Undo(), Is.True);
            Assert.That(b.Evaluate().Passed, Is.True);
        }

        /// <summary>
        /// 部屋の成立条件の表（判定と要件の説明が共用する）を、役割の有無の全ての組み合わせ（2^9）で素朴な論理式と照合する。
        /// 寝室＝ベッド、台所＝コンロ∧流し台∧冷蔵庫、浴室＝トイレ∧（浴槽∨洗面台）、居間＝ソファ∧テレビ台。
        /// </summary>
        [Test]
        public void RoomDefinitionMatchesTheWrittenRules()
        {
            var tags = new[] { FurnitureTag.Bed, FurnitureTag.Stove, FurnitureTag.Sink, FurnitureTag.Fridge, FurnitureTag.Toilet, FurnitureTag.Bath, FurnitureTag.Washbasin, FurnitureTag.Sofa, FurnitureTag.Television };
            for (var mask = 0; mask < 1 << tags.Length; mask++)
            {
                bool Has(FurnitureTag t) => (mask & (1 << System.Array.IndexOf(tags, t))) != 0;
                var expected = new System.Collections.Generic.Dictionary<RoomKind, bool>
                {
                    [RoomKind.Bedroom] = Has(FurnitureTag.Bed),
                    [RoomKind.Kitchen] = Has(FurnitureTag.Stove) && Has(FurnitureTag.Sink) && Has(FurnitureTag.Fridge),
                    [RoomKind.Bathroom] = Has(FurnitureTag.Toilet) && (Has(FurnitureTag.Bath) || Has(FurnitureTag.Washbasin)),
                    [RoomKind.Living] = Has(FurnitureTag.Sofa) && Has(FurnitureTag.Television),
                };
                Assert.That(RoomDefinition.Kinds.Count, Is.EqualTo(expected.Count));
                foreach (var kind in RoomDefinition.Kinds)
                {
                    Assert.That(RoomDefinition.Satisfied(kind, Has), Is.EqualTo(expected[kind]), $"{kind} 組み合わせ {mask}");
                }

                Assert.That(RoomDefinition.Satisfied(RoomKind.Bedroom, _ => false), Is.False);
            }
        }
    }
}
