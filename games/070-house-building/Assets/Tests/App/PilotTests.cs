using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PilotTests
    {
        [Test]
        public void EveryEdgePointPointsAtItsEdge()
        {
            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var e = Edge.FromIndex(i);
                Assert.That(LotPoint.NearestEdge(LotPoint.EdgePoint(e), out var d), Is.EqualTo(e), e.ToString());
                Assert.That(d, Is.LessThanOrEqualTo(LotPoint.EdgeGrab));
            }
        }

        [Test]
        public void CellsAndCornersRoundDownAndToNearest()
        {
            Assert.That(LotPoint.Cell(new Vec2i(-1, -1)), Is.EqualTo(new Vec2i(-1, -1)));
            Assert.That(LotPoint.Cell(new Vec2i(63, 64)), Is.EqualTo(new Vec2i(0, 1)));
            Assert.That(LotPoint.Corner(new Vec2i(31, 32)), Is.EqualTo(new Vec2i(0, 1)));
            Assert.That(LotPoint.Corner(new Vec2i(-33, 0)), Is.EqualTo(new Vec2i(-1, 0)));
            for (var x = 0; x <= Lot.Width; x++)
            {
                for (var y = 0; y <= Lot.Height; y++)
                {
                    var c = new Vec2i(x, y);
                    Assert.That(LotPoint.Corner(LotPoint.CornerPoint(c)), Is.EqualTo(c));
                    if (Lot.Contains(c)) { Assert.That(LotPoint.Cell(LotPoint.CellCenter(c)), Is.EqualTo(c)); }
                }
            }
        }

        [Test]
        public void WallLineSnapsToLongerAxis()
        {
            var from = new Vec2i(2, 2);
            Assert.That(LotPoint.LineEnd(from, LotPoint.CornerPoint(new Vec2i(6, 3))), Is.EqualTo(new Vec2i(6, 2)));
            Assert.That(LotPoint.LineEnd(from, LotPoint.CornerPoint(new Vec2i(3, 7))), Is.EqualTo(new Vec2i(2, 7)));
            Assert.That(LotPoint.LineEnd(from, LotPoint.CornerPoint(new Vec2i(5, 5))), Is.EqualTo(new Vec2i(5, 2)), "同じ長さなら横");
        }

        [Test]
        public void ArchitectReportsRejectedCommand()
        {
            var flow = FlowTests.Editing(0);
            var pilot = new Architect(new[] { Command.PlaceDoor(Edge.Horizontal(3, 3)) });
            Assert.That(pilot.Step(flow), Is.True);
            Assert.That(pilot.Confirmed, Is.Zero);
            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
            Assert.That(pilot.Failures[0].Contains("NoWall", System.StringComparison.Ordinal), Is.True, pilot.Failures[0]);
            Assert.That(pilot.Step(flow), Is.False);
        }

        [Test]
        public void ArchitectNoticesLostInput()
        {
            var flow = FlowTests.Editing(0);
            var pilot = new Architect(Blueprints.For(flow.Rules, 0));
            pilot.Step(flow);
            flow.OnFocusChanged(false);
            Assert.That(pilot.Step(flow), Is.False);
            Assert.That(pilot.Confirmed, Is.EqualTo(1));
            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
        }

        [Test]
        public void ArchitectNoticesCommandItDidNotMean()
        {
            // 人が床の種類を替えていても、操縦役はカタログの札から選び直す。ずれた命令は照合で見つかる
            var flow = FlowTests.Editing(0);
            var c = Command.PaintFloor(new Vec2i(2, 2), new Vec2i(3, 3), FloorKind.Tile);
            var intents = Architect.Gesture(flow, c);
            Assert.That(intents[0].Kind, Is.EqualTo(IntentKind.Pick));
            Assert.That(intents[0].Target, Is.EqualTo(PickTarget.Floor));

            var pilot = new Architect(new[] { c });
            flow.Enqueue(Intent.Pick(PickTarget.Floor, (int)FloorKind.Tatami, flow.PickVersion));
            flow.Enqueue(Intent.Press(LotPoint.CellCenter(new Vec2i(2, 2)), flow.PickVersion));
            pilot.Step(flow);
            Assert.That(pilot.Confirmed, Is.Zero, "人が先に押したドラッグに操縦役の離しが当たった");
            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
        }

        [Test]
        public void RotationIsReachedByPressingR()
        {
            var flow = FlowTests.Editing(1);
            var tv = Blueprints.For(flow.Rules, 1)[^2];
            Assert.That(tv.Rotation, Is.EqualTo(2));
            var intents = Architect.Gesture(flow, tv);
            var r = 0;
            foreach (var i in intents)
            {
                if (i.Kind == IntentKind.Key && i.Key == InputKey.Rotate) { r++; }
            }

            Assert.That(r, Is.EqualTo(2));
        }
    }
}
