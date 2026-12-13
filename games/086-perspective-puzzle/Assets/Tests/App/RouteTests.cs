using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class RouteTests
    {
        [Test]
        public void PilotClearsAllFiveRoomsThroughTheFlow()
        {
            var flow = Play(out var pilot);
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Result));
            Assert.That(pilot.Clean, Is.True);
            Assert.That(pilot.Sent, Is.GreaterThanOrEqualTo(14));
            foreach (var record in flow.Records)
            {
                Assert.That(record.Cleared, Is.True);
                Assert.That(record.Resets, Is.Zero);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void EachRoomRouteClearsAndEndsWithTheSameHash(int room)
        {
            var first = RunRoom(room, out var ticks);
            var second = RunRoom(room, out var again);
            Assert.That(again, Is.EqualTo(ticks));
            Assert.That(second, Is.EqualTo(first), "同じ手順は同じ最終状態");
        }

        [Test]
        public void FinalRoomHashesAreFixed()
        {
            // .NET と Mono の両方で同じ値になる（整数と Tick だけで書いた規則）。
            var hashes = new uint[RoomCatalog.Count];
            for (var i = 0; i < hashes.Length; i++)
            {
                hashes[i] = RunRoom(i, out _);
            }

            TestContext.WriteLine(string.Join(", ", Array.ConvertAll(hashes, h => $"0x{h:X8}u")));
            Assert.That(hashes, Is.EqualTo(_expectedHashes));
        }

        private static readonly uint[] _expectedHashes = { 0x2F991745u, 0xA7663C49u, 0xF0F4B66Fu, 0x65438D51u, 0x08EACFDAu };

        internal static PerspectiveFlow Play(out RoutePilot pilot)
        {
            PerspectiveFlow flow = new(new());
            pilot = new(flow);
            Assert.That(flow.Start(0), Is.True);
            for (var i = 0; i < 40000 && flow.Screen != PerspectiveScreen.Result; i++)
            {
                pilot.Step();
            }

            pilot.Finish();
            return flow;
        }

        private static uint RunRoom(int index, out long ticks)
        {
            var definition = RoomCatalog.Rooms[index];
            PerspectiveFlow flow = new(new(), new[] { definition });
            RoutePilot pilot = new(flow, _ => RouteBook.For(index));
            Assert.That(flow.Start(0), Is.True);
            uint hash = 0;
            ticks = 0;
            for (var i = 0; i < 20000 && flow.Screen != PerspectiveScreen.Result; i++)
            {
                if (flow.Screen == PerspectiveScreen.Playing)
                {
                    pilot.Step();
                    var room = flow.Room!;
                    if (room.Outcome == RoomOutcome.Cleared)
                    {
                        hash = room.ComputeHash();
                        ticks = room.Tick;
                    }
                }
                else
                {
                    pilot.Step();
                }
            }

            pilot.Finish();
            Assert.That(pilot.Failures, Is.Empty, string.Join("\n", pilot.Failures));
            Assert.That(flow.Records[0].Cleared, Is.True);
            return hash;
        }
    }
}
