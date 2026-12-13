using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>5 区画の解答の手順。箱を置く向きは区画の複製で「離して落ち着いた後」を試して決める。</summary>
    public static class RouteBook
    {
        private const int M = Vec3i.Meter;

        public static IReadOnlyList<RouteStep> For(int room) => room switch
        {
            0 => Climb(),
            1 => Window(),
            2 => Weight(),
            3 => Bridge(),
            4 => Finale(),
            _ => throw new ArgumentOutOfRangeException(nameof(room)),
        };

        private static RouteStep[] Climb() => new RouteStep[]
        {
            new GrabStep(0),
            new PlaceStep("踏み台を段の前へ", Vec3i.Meters(0, 0, 10.5), r => IsStep(r, 0, 11, -3.5, 3.5)),
            new GotoStep("箱の手前へ", r => Before(r.BoxAt(0), 0.9)),
            new JumpStep("箱に乗る", r => TopCenter(r.BoxAt(0)), r => r.BoxAt(0).Max.Y),
            new JumpStep("段に登る", r => new(r.BoxAt(0).Min.X + (r.BoxAt(0).Size.X / 2), 2 * M, 13 * M), _ => 2 * M),
            new GotoStep("出口へ", _ => Vec3i.Meters(0, 2, 17.2)),
        };

        private static RouteStep[] Window() => new RouteStep[]
        {
            new GrabStep(0),
            new PlaceStep("足元に置いて小さくする", Vec3i.Meters(-1, 0, 3), r => IsResting(r, 0) && Half(r, 0) <= Vec3i.ToUnits(0.24)),
            new GotoStep("離れる", _ => Vec3i.Meters(0, 0, 0.5)),
            new GrabStep(0),
            new GotoStep("小窓の前へ", _ => Vec3i.Meters(0, 0, 8.3)),
            new PlaceStep("小窓越しに受け皿へ", Vec3i.Meters(0, 0, 16), r => r.IsDoorOpen(0), yawSpan: 6),
            new GotoStep("扉の前へ", _ => Vec3i.Meters(3.75, 0, 8.0)),
            new GotoStep("出口へ", _ => Vec3i.Meters(3.75, 0, 21)),
        };

        private static RouteStep[] Weight() => new RouteStep[]
        {
            new GrabStep(0),
            new PlaceStep("大きくして受け皿へ", Vec3i.Meters(0, 0, 11.5), r => r.IsDoorOpen(0)),
            new GotoStep("箱を避ける", _ => Vec3i.Meters(-4.5, 0, 6)),
            new GotoStep("箱の横を通る", _ => Vec3i.Meters(-4.5, 0, 15.5)),
            new GotoStep("扉の前へ", _ => Vec3i.Meters(0, 0, 16)),
            new GotoStep("出口へ", _ => Vec3i.Meters(0, 0, 24.5)),
        };

        private static RouteStep[] Bridge() => new RouteStep[]
        {
            new GotoStep("箱の近くへ", _ => Vec3i.Meters(2, 0, 2.3)),
            new GrabStep(0),
            new GotoStep("穴の手前へ", _ => Vec3i.Meters(0, 0, 6.6)),
            new PlaceStep("穴に落とす", Vec3i.Meters(0, -1.5, RoomCatalog.PitFarZ - 0.5), InPit),
            new GotoStep("穴の縁へ", _ => Vec3i.Meters(0, 0, 6.8)),
            new JumpStep("箱へ跳び乗る", r => TopCenter(r.BoxAt(0)), r => _pitFloor + r.BoxAt(0).Size.Y),
            new GotoStep("箱の奥の端へ", r => new(TopCenter(r.BoxAt(0)).X, 0, r.BoxAt(0).Max.Z - Vec3i.ToUnits(0.4))),
            new JumpStep("向こう岸へ", _ => Vec3i.Meters(0, 0, RoomCatalog.PitFarZ + 1.2), _ => 0),
            new GotoStep("出口へ", _ => Vec3i.Meters(0, 0, 18.8)),
        };

        private static RouteStep[] Finale() => new RouteStep[]
        {
            new GrabStep(0),
            new GotoStep("小窓の前へ", _ => Vec3i.Meters(-2, 0, 7.4)),
            new PlaceStep("小窓越しに受け皿へ", Vec3i.Meters(-2, 0, 13), r => r.IsDoorOpen(0), yawSpan: 6),
            new GotoStep("箱 B の前へ", _ => Vec3i.Meters(3.5, 0, 3.5)),
            new GrabStep(1),
            new GotoStep("段へ近づく", _ => Vec3i.Meters(3.5, 0, 9)),
            new PlaceStep("踏み台を段の前へ", Vec3i.Meters(3, 0, 15.8), r => IsStep(r, 1, 16 + RoomCatalog.WallThickness, 1.6, 4.4)),
            new GotoStep("箱の手前へ", r => Before(r.BoxAt(1), 0.9)),
            new JumpStep("箱に乗る", r => TopCenter(r.BoxAt(1)), r => r.BoxAt(1).Max.Y),
            new JumpStep("段に登る", _ => Vec3i.Meters(3, 2, 18), _ => 2 * M),
            new GotoStep("扉を抜ける", _ => Vec3i.Meters(3, 2, 22.5)),
            new GotoStep("出口へ", _ => Vec3i.Meters(3, 2, 25)),
        };

        private static int Half(PuzzleRoom room, int box) => room.BoxAt(box).Size.X / 2;

        private static bool IsResting(PuzzleRoom room, int box) => room.Held != box && room.BoxAt(box).Min.Y == 0;

        /// <summary>段（手前の面が <paramref name="ledgeZ"/>）の前の床に、乗れて段に跳べる高さの箱がある。</summary>
        private static bool IsStep(PuzzleRoom room, int box, double ledgeZ, double minX, double maxX)
        {
            var b = room.BoxAt(box);
            var half = Half(room, box);
            var centerX = b.Min.X + half;
            return IsResting(room, box)
                && half >= Vec3i.ToUnits(0.4) && half <= Vec3i.ToUnits(0.6)
                && b.Max.Z <= Vec3i.ToUnits(ledgeZ) && b.Max.Z >= Vec3i.ToUnits(ledgeZ - 0.4)
                && centerX >= Vec3i.ToUnits(minX) && centerX <= Vec3i.ToUnits(maxX);
        }

        /// <summary>穴の底の奥寄り（向こう岸まで 1.1 m 以内）に、上面が床から 1.2 m 以内の箱がある。</summary>
        /// <summary>第4区画の穴の底の高さ（落とした箱が止まる面）。</summary>
        private static readonly int _pitFloor = Vec3i.ToUnits(-2.5);

        private static bool InPit(PuzzleRoom room)
        {
            var b = room.BoxAt(0);
            return room.Held != 0 && b.Min.Y == _pitFloor && b.Max.Y >= Vec3i.ToUnits(-1.2) && b.Max.Y <= 0
                && b.Max.Z >= Vec3i.ToUnits(RoomCatalog.PitFarZ - 0.1);
        }

        private static Vec3i TopCenter(Box3i box) => new(box.Min.X + (box.Size.X / 2), box.Max.Y, box.Min.Z + (box.Size.Z / 2));

        private static Vec3i Before(Box3i box, double meters) =>
            new(box.Min.X + (box.Size.X / 2), 0, box.Min.Z - Vec3i.ToUnits(meters));
    }

    /// <summary>箱の中心を見て掴む。</summary>
    public sealed class GrabStep : RouteStep
    {
        private readonly int _box;
        private bool _sent;

        public GrabStep(int box) => _box = box;

        public override string Name => $"箱 {_box} を掴む";

        public override void Begin(RoutePilot pilot) => _sent = false;

        public override bool Act(RoutePilot pilot, ref PilotInput input)
        {
            if (_sent)
            {
                return true;
            }

            var box = pilot.Room.BoxAt(_box);
            pilot.LookAt(new((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2, (box.Min.Z + box.Max.Z) / 2));
            pilot.Expected = (ActionKind.Grab, _box);
            input.Use = true;
            _sent = true;
            return false;
        }
    }

    /// <summary>平らに見て歩き、目標の水平位置に着いて足が着いたら終わる。</summary>
    public sealed class GotoStep : RouteStep
    {
        private readonly string _name;
        private readonly Func<PuzzleRoom, Vec3i> _target;
        private readonly int _tolerance;

        public GotoStep(string name, Func<PuzzleRoom, Vec3i> target, double tolerance = 0.1)
        {
            _name = name;
            _target = target;
            _tolerance = Vec3i.ToUnits(tolerance);
        }

        public override string Name => _name;

        public override bool Act(RoutePilot pilot, ref PilotInput input)
        {
            var room = pilot.Room;
            var target = _target(room);
            long dx = target.X - room.Feet.X;
            long dz = target.Z - room.Feet.Z;
            var arrived = (dx * dx) + (dz * dz) <= (long)_tolerance * _tolerance;
            if (arrived && room.Grounded)
            {
                return true;
            }

            if (arrived)
            {
                // 着いたが落ちている途中：着地を待つ。
                return false;
            }

            ViewAngle.LookAt(room.Eye, new(target.X, room.Eye.Y, target.Z), out var yaw, out _);
            pilot.SetView(yaw, room.Held >= 0 ? -ViewAngle.Degrees(15) : 0);
            input.Forward = 1;
            return false;
        }
    }

    /// <summary>目標の上へ跳ぶ。空中では目標の真上に来たら前進をやめ、着地の高さを確かめる。</summary>
    public sealed class JumpStep : RouteStep
    {
        private readonly string _name;
        private readonly Func<PuzzleRoom, Vec3i> _target;
        private readonly Func<PuzzleRoom, int> _landing;
        private int _ticks;
        private Vec3i _goal;
        private int _expectedY;

        public JumpStep(string name, Func<PuzzleRoom, Vec3i> target, Func<PuzzleRoom, int> landing)
        {
            _name = name;
            _target = target;
            _landing = landing;
        }

        public override string Name => _name;

        public override int TickLimit => 180;

        public override void Begin(RoutePilot pilot)
        {
            _ticks = 0;
            _goal = _target(pilot.Room);
            _expectedY = _landing(pilot.Room);
        }

        public override bool Act(RoutePilot pilot, ref PilotInput input)
        {
            var room = pilot.Room;
            if (_ticks > 2 && room.Grounded)
            {
                if (room.Feet.Y != _expectedY)
                {
                    pilot.Fail($"着地の高さ {room.Feet.Y}（{_expectedY} を期待）");
                }

                return true;
            }

            long dx = _goal.X - room.Feet.X;
            long dz = _goal.Z - room.Feet.Z;
            var far = (dx * dx) + (dz * dz) > (long)Vec3i.ToUnits(0.15) * Vec3i.ToUnits(0.15);
            if (far)
            {
                ViewAngle.LookAt(room.Eye, new(_goal.X, room.Eye.Y, _goal.Z), out var yaw, out _);
                pilot.SetView(yaw, 0);
            }

            input.Forward = far ? 1 : 0;
            input.Jump = _ticks == 0;
            _ticks++;
            return false;
        }
    }

    /// <summary>
    /// 持っている箱を、条件を満たすように置ける向きを探して離す。
    /// 候補の向きごとに区画を複製し、その向きで離して 90 Tick 落ち着かせた結果を <c>goal</c> で確かめる。
    /// </summary>
    public sealed class PlaceStep : RouteStep
    {
        private const int SettleTicks = 90;

        private readonly string _name;
        private readonly Vec3i _aim;
        private readonly Func<PuzzleRoom, bool> _goal;
        private readonly int _yawSpan;
        private int _yaw;
        private int _pitch;
        private bool _found;
        private bool _aimed;
        private bool _sent;

        public PlaceStep(string name, Vec3i aim, Func<PuzzleRoom, bool> goal, int yawSpan = 24)
        {
            _name = name;
            _aim = aim;
            _goal = goal;
            _yawSpan = yawSpan;
        }

        public override string Name => _name;

        public override bool Aiming => _aimed && !_sent;

        public override void Begin(RoutePilot pilot)
        {
            _sent = false;
            _aimed = false;
            _found = Search(pilot.Room, _aim, _goal, _yawSpan, out _yaw, out _pitch);
            if (!_found)
            {
                pilot.Fail("条件を満たす置き方が見つからない");
            }
        }

        public override bool Act(RoutePilot pilot, ref PilotInput input)
        {
            if (_sent)
            {
                return true;
            }

            var room = pilot.Room;
            if (room.Held < 0)
            {
                pilot.Fail("箱を持っていない");
                return false;
            }

            // 向けた Tick に 1 回描かれてから離す（人が向けてから押すのと同じ順）。
            pilot.SetView(_yaw, _pitch);
            if (!_aimed)
            {
                _aimed = true;
                return false;
            }

            pilot.Expected = (ActionKind.Release, room.Held);
            input.Use = true;
            _sent = true;
            return false;
        }

        /// <summary>狙いの向きの近くから順に、離した結果が条件を満たす向きを探す（Yaw は 2 度、Pitch は 1 度刻み）。</summary>
        public static bool Search(PuzzleRoom room, Vec3i aim, Func<PuzzleRoom, bool> goal, int yawSpan, out int yaw, out int pitch)
        {
            ViewAngle.LookAt(room.Eye, aim, out var aimYaw, out var aimPitch);
            var aimDegrees = ViewAngle.ToDegrees(aimPitch);
            for (var dy = 0; dy <= yawSpan; dy += 2)
            {
                for (var sign = 1; sign >= -1; sign -= 2)
                {
                    if (dy == 0 && sign < 0)
                    {
                        continue;
                    }

                    var candidateYaw = ViewAngle.NormalizeYaw(aimYaw + (sign * ViewAngle.Degrees(dy)));
                    for (var dp = 0; dp <= 90; dp++)
                    {
                        for (var ps = 1; ps >= -1; ps -= 2)
                        {
                            if (dp == 0 && ps < 0)
                            {
                                continue;
                            }

                            var degrees = aimDegrees + (ps * dp);
                            if (degrees < -85 || degrees > 30)
                            {
                                continue;
                            }

                            var candidatePitch = ViewAngle.ClampPitch(ViewAngle.Degrees(degrees));
                            if (Works(room, candidateYaw, candidatePitch, goal))
                            {
                                yaw = candidateYaw;
                                pitch = candidatePitch;
                                return true;
                            }
                        }
                    }
                }
            }

            yaw = aimYaw;
            pitch = aimPitch;
            return false;
        }

        private static bool Works(PuzzleRoom room, int yaw, int pitch, Func<PuzzleRoom, bool> goal)
        {
            var copy = room.Clone();
            copy.Step(new(0, 0, false, yaw, pitch), new[] { new RoomCommand(ActionKind.Release, yaw, pitch) });
            if (copy.Results.Count != 1 || !copy.Results[0].Accepted)
            {
                return false;
            }

            TickInput still = new(0, 0, false, yaw, pitch);
            for (var i = 0; i < SettleTicks && copy.Outcome == RoomOutcome.Playing; i++)
            {
                copy.Step(still);
            }

            return copy.Outcome == RoomOutcome.Playing && goal(copy);
        }
    }

    /// <summary>何もせずに待つ。</summary>
    public sealed class WaitStep : RouteStep
    {
        private readonly int _ticks;
        private int _left;

        public WaitStep(int ticks) => _ticks = ticks;

        public override string Name => $"{_ticks} Tick 待つ";

        public override void Begin(RoutePilot pilot) => _left = _ticks;

        public override bool Act(RoutePilot pilot, ref PilotInput input) => --_left < 0;
    }
}
