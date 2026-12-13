using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class PuzzleRoomTests
    {
        private const int M = Vec3i.Meter;

        private static readonly PerspectiveConfig _config = new();

        [Test]
        public void CatalogHasFiveValidRooms()
        {
            Assert.That(RoomCatalog.Count, Is.EqualTo(5));
            foreach (var room in RoomCatalog.Rooms)
            {
                Assert.That(room.Validate(_config), Is.Empty, room.Id);
            }
        }

        /// <summary>第4区画は箱を使わないと渡れない：掴まずに、踏み切りの Tick・横の入力・押しっぱなしを全て試しても向こう岸に立てない。</summary>
        [Test]
        public void BridgeCannotBeCrossedWithoutTheBox()
        {
            var bridge = RoomCatalog.Rooms[3];
            var farZ = Vec3i.ToUnits(RoomCatalog.PitFarZ);
            for (var right = -1; right <= 1; right++)
            {
                foreach (var keepJumping in new[] { false, true })
                {
                    for (var takeoff = 0; takeoff <= 160; takeoff++)
                    {
                        PuzzleRoom room = new(bridge, _config);
                        for (var tick = 0; tick < 400 && room.Outcome == RoomOutcome.Playing; tick++)
                        {
                            var jump = tick == takeoff || (keepJumping && tick > takeoff);
                            room.Step(new(1, right, jump, 0, 0));
                            var where = $"横 {right}・踏み切り {takeoff}・押しっぱなし {keepJumping}・Tick {tick}";
                            Assert.That(room.Grounded && room.Feet.Y == 0 && room.Body.Max.Z > farZ, Is.False, where);
                        }

                        Assert.That(room.Outcome, Is.Not.EqualTo(RoomOutcome.Cleared));
                    }
                }
            }
        }

        [Test]
        public void PlayerSettlesOnTheFloorAndWalksForward()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[0], _config);
            Run(room, 3, Still(room));
            Assert.That(room.Grounded, Is.True);
            Assert.That(room.Feet.Y, Is.Zero);
            var z = room.Feet.Z;
            Run(room, 60, new(1, 0, false, 0, 0));
            Assert.That(room.Feet.Z - z, Is.EqualTo(60 * _config.WalkSpeed));
        }

        [Test]
        public void GrabRefusesSkyWallAndSecondGrab()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[0], _config);
            Run(room, 3, Still(room));
            Assert.That(Command(room, ActionKind.Grab, 0, ViewAngle.MaxPitch).Refusal, Is.EqualTo(ActionRefusal.NothingInReach));
            Assert.That(Command(room, ActionKind.Grab, ViewAngle.Degrees(90), 0).Refusal, Is.EqualTo(ActionRefusal.NotABox));
            Assert.That(Command(room, ActionKind.Release, 0, 0).Refusal, Is.EqualTo(ActionRefusal.NotHolding));
            LookAtBox(room, 0, out var yaw, out var pitch);
            var grab = Command(room, ActionKind.Grab, yaw, pitch);
            Assert.That(grab.Accepted, Is.True);
            Assert.That(grab.Box, Is.Zero);
            Assert.That(room.Held, Is.Zero);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Refusal, Is.EqualTo(ActionRefusal.AlreadyHolding));
        }

        [Test]
        public void LookingFartherMakesTheBoxBiggerAndItLandsAfterRelease()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[0], _config);
            Run(room, 3, Still(room));
            var before = room.BoxAt(0).Size.X;
            LookAtBox(room, 0, out var yaw, out var pitch);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Accepted, Is.True);

            // 段の手前の床（z = 9 m）を見る。
            ViewAngle.LookAt(room.Eye, Vec3i.Meters(0, 0, 9), out yaw, out pitch);
            Run(room, 1, new(0, 0, false, yaw, pitch));
            Assert.That(room.HoldStatus, Is.EqualTo(HoldStatus.Ok));
            var held = room.BoxAt(0);
            Assert.That(held.Size.X, Is.GreaterThan(before * 13 / 10));
            Assert.That(Command(room, ActionKind.Release, yaw, pitch).Accepted, Is.True);
            Assert.That(room.Held, Is.EqualTo(-1));
            Run(room, 120, new(0, 0, false, yaw, pitch));
            var landed = room.BoxAt(0);
            Assert.That(landed.Size, Is.EqualTo(held.Size), "離しても大きさは変わらない");
            Assert.That(landed.Min.Y, Is.Zero, "床に着く");
            foreach (var solid in room.Definition.Solids)
            {
                Assert.That(landed.Overlaps(solid), Is.False);
            }
        }

        [Test]
        public void FacingAWallUpCloseBlocksTheHoldAndRelease()
        {
            var definition = TestRoom(Vec3i.Meters(3.6, 0, 1), new[] { new BoxSpawn(Vec3i.Meters(1.5, 0.3, 4), Vec3i.ToUnits(0.3)) });
            PuzzleRoom room = new(definition, _config);
            Run(room, 3, Still(room));
            LookAtBox(room, 0, out var yaw, out var pitch);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Accepted, Is.True);
            Run(room, 1, new(0, 0, false, yaw, pitch));
            var kept = room.BoxAt(0);

            // 0.1 m 先の壁を見る：最小の箱でも食い込む。
            var wall = ViewAngle.Degrees(90);
            Run(room, 1, new(0, 0, false, wall, 0));
            Assert.That(room.HoldStatus, Is.EqualTo(HoldStatus.Blocked));
            Assert.That(room.BoxAt(0), Is.EqualTo(kept), "置けない間は直前の姿勢のまま");
            var release = Command(room, ActionKind.Release, wall, 0);
            Assert.That(release.Refusal, Is.EqualTo(ActionRefusal.Blocked));
            Assert.That(room.Held, Is.Zero);

            // 置ける向きへ戻せば離せる。
            Assert.That(Command(room, ActionKind.Release, yaw, pitch).Accepted, Is.True);
        }

        [Test]
        public void CannotGrabTheBoxUnderFootOrOneTooClose()
        {
            var standing = TestRoom(Vec3i.Meters(0, 1, 3), new[] { new BoxSpawn(Vec3i.Meters(0, 0.5, 3), Vec3i.ToUnits(0.5)) });
            PuzzleRoom room = new(standing, _config);
            Run(room, 3, Still(room));
            Assert.That(room.StandingOn(), Is.Zero);
            Assert.That(Command(room, ActionKind.Grab, 0, -ViewAngle.Degrees(80)).Refusal, Is.EqualTo(ActionRefusal.StandingOnIt));

            var close = TestRoom(Vec3i.Meters(0, 0, 3), new[] { new BoxSpawn(Vec3i.Meters(0, 1.55, 3.45), Vec3i.ToUnits(0.1)) });
            PuzzleRoom near = new(close, _config);
            Assert.That(Command(near, ActionKind.Grab, 0, 0).Refusal, Is.EqualTo(ActionRefusal.TooClose));
            Assert.That(near.Held, Is.EqualTo(-1));
        }

        [Test]
        public void PlateOpensTheDoorOnlyWithABigEnoughBox()
        {
            var plate = new PlateDefinition(-M, 5 * M, M, 7 * M, 0, M / 2);
            var door = new DoorDefinition(Box3i.Meters(-1, 0, 9, 1, 2.5, 9.3), 0);
            var definition = TestRoom(
                Vec3i.Meters(0, 0, 1),
                new[] { new BoxSpawn(Vec3i.Meters(0, 0.5, 6), Vec3i.ToUnits(0.5)), new BoxSpawn(Vec3i.Meters(3, 0.4, 6), Vec3i.ToUnits(0.4)) },
                new[] { plate },
                new[] { door });
            PuzzleRoom room = new(definition, _config);
            Run(room, 1, Still(room));
            Assert.That(room.IsDoorOpen(0), Is.True, "0.5 m の箱が乗っている");

            LookAtBox(room, 0, out var yaw, out var pitch);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Accepted, Is.True);
            Run(room, 1, new(0, 0, false, yaw, pitch));
            Assert.That(room.IsDoorOpen(0), Is.False, "持ち上げると閉じる");

            // 小さい箱（0.4 m）を受け皿に載せても開かない。
            Assert.That(plate.Supports(Box3i.Cube(Vec3i.Meters(0, 0.4, 6), Vec3i.ToUnits(0.4))), Is.False);
            Assert.That(plate.Supports(Box3i.Cube(Vec3i.Meters(0, 0.5, 6), Vec3i.ToUnits(0.5))), Is.True);
            Assert.That(plate.Supports(Box3i.Cube(Vec3i.Meters(0, 0.6, 6), Vec3i.ToUnits(0.5))), Is.False, "浮いている");
            Assert.That(plate.Supports(Box3i.Cube(Vec3i.Meters(1.2, 0.5, 6), Vec3i.ToUnits(0.5))), Is.False, "中心が外");
        }

        [Test]
        public void DoorStaysOpenWhileTheBodyIsInTheDoorway()
        {
            var plate = new PlateDefinition(-M, 5 * M, M, 7 * M, 0, M / 2);
            var door = new DoorDefinition(Box3i.Meters(-1, 0, 0.8, 1, 2.5, 1.2), 0);
            var definition = TestRoom(
                Vec3i.Meters(0, 0, 1),
                new[] { new BoxSpawn(Vec3i.Meters(0, 0.5, 6), Vec3i.ToUnits(0.5)) },
                new[] { plate },
                Array.Empty<DoorDefinition>());

            // 開始位置は扉の中なので、扉付きの部屋は直接作れない（検証で拒否）。
            var invalid = TestRoom(definition.Start, definition.Boxes, definition.Plates, new[] { door });
            Assert.That(invalid.Validate(_config), Is.Not.Empty);

            var shifted = TestRoom(Vec3i.Meters(0, 0, 2.5), definition.Boxes, definition.Plates, new[] { door });
            PuzzleRoom room = new(shifted, _config);
            Run(room, 1, Still(room));
            Assert.That(room.IsDoorOpen(0), Is.True);

            // 扉の中へ下がってから箱を持ち上げる：体が扉にある間は閉じない。
            Run(room, 16, new(-1, 0, false, 0, 0));
            Assert.That(room.Body.Overlaps(door.Box), Is.True);
            LookAtBox(room, 0, out var yaw, out var pitch);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Accepted, Is.True);
            Run(room, 1, new(0, 0, false, yaw, pitch));
            Assert.That(room.IsDoorOpen(0), Is.True);
            Run(room, 30, new(1, 0, false, 0, 0));
            Assert.That(room.Body.Overlaps(door.Box), Is.False);
            Assert.That(room.IsDoorOpen(0), Is.False);
        }

        [Test]
        public void ReleasedBoxStacksOnAnotherBox()
        {
            // 大きい箱の上に棚。棚の下面に押し当てて離すと、大きい箱の上に落ちる。
            var definition = TestRoom(
                Vec3i.Meters(0, 0, 1),
                new[] { new BoxSpawn(Vec3i.Meters(0, 1, 6), Vec3i.ToUnits(1)), new BoxSpawn(Vec3i.Meters(2, 0.3, 3), Vec3i.ToUnits(0.3)) },
                extra: Box3i.Meters(-2, 3.6, 4, 2, 3.7, 8));
            PuzzleRoom room = new(definition, _config);
            Run(room, 3, Still(room));
            LookAtBox(room, 1, out var yaw, out var pitch);
            Assert.That(Command(room, ActionKind.Grab, yaw, pitch).Accepted, Is.True);
            ViewAngle.LookAt(room.Eye, Vec3i.Meters(0, 3.6, 6), out yaw, out pitch);
            Assert.That(Command(room, ActionKind.Release, yaw, pitch).Accepted, Is.True);
            Run(room, 120, new(0, 0, false, yaw, pitch));
            Assert.That(room.BoxAt(1).Min.Y, Is.EqualTo(room.BoxAt(0).Max.Y));
            Assert.That(room.BoxAt(1).OverlapsXZ(room.BoxAt(0)), Is.True);
        }

        [Test]
        public void ReachingTheExitClearsAndLaterCommandsAreRefused()
        {
            var definition = TestRoom(Vec3i.Meters(0, 0, 1), Array.Empty<BoxSpawn>(), exit: Box3i.Meters(-1, 0, 4, 1, 2, 5));
            PuzzleRoom room = new(definition, _config);
            var ticks = 0;
            while (room.Outcome == RoomOutcome.Playing && ticks++ < 200)
            {
                room.Step(new(1, 0, false, 0, 0));
            }

            Assert.That(room.Outcome, Is.EqualTo(RoomOutcome.Cleared));
            var hash = room.ComputeHash();
            Assert.That(room.Step(new(1, 0, true, 0, 0), new[] { new RoomCommand(ActionKind.Grab, 0, 0), new RoomCommand(ActionKind.Release, 0, 0) }), Is.False);
            Assert.That(room.Results.Count, Is.EqualTo(2));
            Assert.That(room.Results[0].Refusal, Is.EqualTo(ActionRefusal.NotPlaying));
            Assert.That(room.Results[1].Refusal, Is.EqualTo(ActionRefusal.NotPlaying));
            Assert.That(room.ComputeHash(), Is.EqualTo(hash));
        }

        [Test]
        public void WalkingIntoThePitFails()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[3], _config);
            var ticks = 0;
            while (room.Outcome == RoomOutcome.Playing && ticks++ < 600)
            {
                room.Step(new(1, 0, false, 0, 0));
            }

            Assert.That(room.Outcome, Is.EqualTo(RoomOutcome.Failed));
            Assert.That(room.Feet.Z, Is.InRange(7 * M, 10 * M));
        }

        [Test]
        public void JumpReachesAboutOnePointThreeMeters()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[0], _config);
            Run(room, 3, Still(room));
            room.Step(new(0, 0, true, 0, 0));
            var top = 0;
            for (var i = 0; i < 80; i++)
            {
                room.Step(new(0, 0, false, 0, 0));
                top = Math.Max(top, room.Feet.Y);
            }

            Assert.That(top, Is.InRange((int)(1.25 * M), (int)(1.4 * M)));
            Assert.That(room.Grounded, Is.True);
        }

        [Test]
        public void CloneIsIndependentAndHashFollowsTheFuture()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[1], _config);
            Run(room, 3, Still(room));
            var copy = room.Clone();
            Assert.That(copy.ComputeHash(), Is.EqualTo(room.ComputeHash()));
            room.Step(new(1, 0, false, 0, 0));
            copy.Step(new(1, 0, false, 0, 0));
            Assert.That(copy.ComputeHash(), Is.EqualTo(room.ComputeHash()));

            // 跳んだ直後（位置はまだ近い）でも以後が分かれるので違うハッシュ。
            var jumped = room.Clone();
            jumped.Step(new(0, 0, true, 0, 0));
            room.Step(new(0, 0, false, 0, 0));
            Assert.That(jumped.ComputeHash(), Is.Not.EqualTo(room.ComputeHash()));
            Assert.That(copy.Tick, Is.EqualTo(room.Tick - 1), "複製は元に引きずられない");

            // 持っているかどうかだけが違う組も違うハッシュ。
            var holder = copy.Clone();
            LookAtBox(holder, 0, out var yaw, out var pitch);
            holder.Step(new(0, 0, false, yaw, pitch), new[] { new RoomCommand(ActionKind.Grab, yaw, pitch) });
            var idle = copy.Clone();
            idle.Step(new(0, 0, false, yaw, pitch));
            Assert.That(holder.Held, Is.Zero);
            Assert.That(holder.ComputeHash(), Is.Not.EqualTo(idle.ComputeHash()));
        }

        [Test]
        public void ConfigCopyDoesNotChangeTheRoom()
        {
            PuzzleRoom room = new(RoomCatalog.Rooms[0], _config);
            var copy = room.Config;
            copy.WalkSpeed = 1;
            Assert.That(room.Config.WalkSpeed, Is.EqualTo(_config.WalkSpeed));
        }

        [Test]
        public void InvalidConfigAndRoomsAreRejected()
        {
            PerspectiveConfig bad = new() { MinHalf = 9000, MaxHalf = 8000, NearDistance = 0, WalkSpeed = 2000 };
            Assert.That(bad.Validate().Count, Is.GreaterThanOrEqualTo(3));
            Assert.Throws<ArgumentException>(() => _ = new PuzzleRoom(RoomCatalog.Rooms[0], bad));
            Assert.That(new PerspectiveConfig { GrabReach = 50 * M }.Validate(), Is.Not.Empty);
            Assert.That(new PerspectiveConfig { FarDistance = 300 * M, GrabReach = M }.Validate(), Is.Not.Empty, "積が long を超えうる");

            var inWall = TestRoom(Vec3i.Meters(0, 0, 1), new[] { new BoxSpawn(Vec3i.Meters(0, 0.2, 6), Vec3i.ToUnits(0.5)) });
            Assert.That(inWall.Validate(_config), Is.Not.Empty, "床に食い込む箱");
            var tooBig = TestRoom(Vec3i.Meters(0, 0, 1), new[] { new BoxSpawn(Vec3i.Meters(0, 3, 6), Vec3i.ToUnits(3)) });
            Assert.That(tooBig.Validate(_config), Is.Not.Empty, "上限を超える箱");
            var badDoor = TestRoom(Vec3i.Meters(0, 0, 1), Array.Empty<BoxSpawn>(), Array.Empty<PlateDefinition>(), new[] { new DoorDefinition(Box3i.Meters(-1, 0, 9, 1, 2, 9.3), 0) });
            Assert.That(badDoor.Validate(_config), Is.Not.Empty, "無い受け皿");
            var far = TestRoom(Vec3i.Meters(0, 0, 1), new[] { new BoxSpawn(Vec3i.Meters(0, 0.5, 70), Vec3i.ToUnits(0.5)) });
            Assert.That(far.Validate(_config), Is.Not.Empty, "座標の上限");
        }

        private static RoomDefinition TestRoom(
            Vec3i start,
            IEnumerable<BoxSpawn> boxes,
            IEnumerable<PlateDefinition>? plates = null,
            IEnumerable<DoorDefinition>? doors = null,
            Box3i? exit = null,
            Box3i? extra = null)
        {
            List<Box3i> solids = new()
            {
                Box3i.Meters(-4, -1, 0, 4, 0, 12),
                Box3i.Meters(-4.3, -1, -0.3, -4, 7, 12.3),
                Box3i.Meters(4, -1, -0.3, 4.3, 7, 12.3),
                Box3i.Meters(-4, -1, -0.3, 4, 7, 0),
                Box3i.Meters(-4, -1, 12, 4, 7, 12.3),
            };
            if (extra.HasValue)
            {
                solids.Add(extra.Value);
            }

            return new(
                "test",
                "test",
                "test",
                "test",
                start,
                0,
                solids,
                boxes,
                plates ?? Array.Empty<PlateDefinition>(),
                doors ?? Array.Empty<DoorDefinition>(),
                exit ?? Box3i.Meters(-1, 0, 11, 1, 2, 12),
                Vec3i.ToUnits(-2));
        }

        private static TickInput Still(PuzzleRoom room) => new(0, 0, false, room.Yaw, room.Pitch);

        private static void Run(PuzzleRoom room, int ticks, TickInput input)
        {
            for (var i = 0; i < ticks; i++)
            {
                room.Step(input);
            }
        }

        private static void LookAtBox(PuzzleRoom room, int index, out int yaw, out int pitch)
        {
            var box = room.BoxAt(index);
            ViewAngle.LookAt(room.Eye, new((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2, (box.Min.Z + box.Max.Z) / 2), out yaw, out pitch);
        }

        private static ActionResult Command(PuzzleRoom room, ActionKind kind, int yaw, int pitch)
        {
            room.Step(new(0, 0, false, yaw, pitch), new[] { new RoomCommand(kind, yaw, pitch) });
            Assert.That(room.Results.Count, Is.EqualTo(1));
            return room.Results[0];
        }
    }
}
