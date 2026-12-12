using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;

namespace Game.Unity
{
    internal sealed class PortalWalkthrough
    {
        private readonly PortalGame game;

        public PortalWalkthrough(PortalGame game) => this.game = game;

        public IEnumerable<string> Run()
        {
            game.StartRun();
            yield return "room-intro";
            FinishTransition();
            Shoot(0, 0, 1.28f, -3);
            Shoot(1, 0, 1.28f, 22);
            game.AimAt(At(0, 1.28f, -3));
            yield return "01-linked-apertures";
            WalkUntil(() => game.PlayerCrossings == 1, At(0, 0.78f, -4), "first crossing");
            GoTo(0, 15, () => game.Screen == PortalScreen.RoomClear);
            yield return "room-clear";
            FinishTransition();
            Check(game.RoomIndex == 1, "first exit");

            Shoot(0, 0, 1.28f, -3);
            Shoot(1, 0, 1.28f, 22);
            PickUp();
            game.AimAt(At(0, 1.37f, -3));
            WalkUntil(() => game.PlayerCrossings == 1, At(0, 0.78f, -4), "cargo crossing");
            Check(game.CrateCrossings == 1 && game.Holding && !game.CargoOverlapsPlayer, "held box crossing without overlap");
            GoTo(0, 20.3f);
            AimHorizontal(Vector3.back);
            Wait(9);
            game.Command(PortalGame.Action.Carry);
            Wait(60);
            Check(game.GateOpen, "second pad");
            game.AimAt(game.CratePosition);
            yield return "02-cargo-interlock";
            GoTo(1.4f, 20.3f);
            GoTo(0, 15, () => game.Screen == PortalScreen.RoomClear);
            FinishTransition();
            Check(game.RoomIndex == 2, "second exit");

            SetLaunchPair();
            Fall();
            game.AimAt(At(16, 0.7f, 5.9f));
            yield return "03-momentum";
            Land();
            GoTo(22.2f, 5.9f, () => game.Screen == PortalScreen.RoomClear);
            FinishTransition();
            Check(game.RoomIndex == 3, "third exit");

            Shoot(0, 0, 1.28f, -3);
            Shoot(1, 0, 1.28f, 18);
            WalkUntil(() => game.PlayerCrossings == 1, At(0, 0.78f, -4), "relay first crossing");
            GoTo(3.25f, 16.8f);
            Shoot(0, 6, 1.28f, 53);
            GoTo(0, 16.8f);
            WalkUntil(() => game.PlayerCrossings == 2, At(0, 0.78f, 19), "relay second crossing");
            GoTo(6, 47, () => game.Screen == PortalScreen.RoomClear);
            FinishTransition();
            Check(game.RoomIndex == 4, "fourth exit");

            SetLaunchPair();
            PickUp();
            AimHorizontal(Vector3.forward);
            Wait(12);
            game.Command(PortalGame.Action.Carry);
            Wait(86);
            Check(game.CrateCrossings == 1 && !game.Holding, "independent box crossing");
            Fall();
            Land();
            PickUp();
            GoTo(16.25f, 5.9f);
            AimHorizontal(Vector3.right);
            Wait(10);
            game.Command(PortalGame.Action.Carry);
            Wait(60);
            Check(game.GateOpen, "final pad");
            game.AimAt(game.CratePosition);
            yield return "04-dispatch";
            GoTo(16.25f, 4.1f);
            GoTo(22.2f, 5.9f, () => game.Screen == PortalScreen.RoomClear);
            FinishTransition();
            Check(game.Screen == PortalScreen.Result, "result");
            yield return "05-result";
        }

        private void FinishTransition()
        {
            for (var i = 0; i < PortalFlow.ClearTicks + PortalFlow.IntroTicks &&
                game.Screen is PortalScreen.RoomClear or PortalScreen.RoomIntro; i++)
            {
                game.Step(Vector2.zero);
            }
        }

        private void SetLaunchPair()
        {
            AimHorizontal(Vector3.forward);
            Wait(1);
            for (var i = 0; i < 41; i++)
            {
                game.Step(Vector2.up);
            }

            Shoot(0, 0, 0, 5.9f);
            Shoot(1, -4.4f, 8.7f, 5.9f);
        }

        private void Fall()
        {
            var before = game.PlayerCrossings;
            AimHorizontal(Vector3.forward);
            for (var i = 0; i < 8; i++)
            {
                game.Step(Vector2.up);
            }

            for (var i = 0; i < 90 && game.PlayerCrossings == before; i++)
            {
                game.Step(Vector2.zero);
            }

            Check(game.PlayerCrossings == before + 1 && game.PlayerVelocity.x > 12, "floor to wall launch");
            var x = game.PlayerPosition.x;
            var speed = game.PlayerVelocity.x;
            for (var i = 0; i < 4; i++)
            {
                game.Step(Vector2.zero);
            }

            Check(Mathf.Abs(game.PlayerVelocity.x - speed) < 0.001f &&
                game.PlayerPosition.x - x > speed * 3 * PortalFlow.TickSeconds, "launch speed persists");
        }

        private void Land()
        {
            for (var i = 0; i < 90 && game.PlayerPosition.y > 0.9f; i++)
            {
                game.Step(Vector2.zero);
            }

            Check((game.PlayerPosition - game.Room.transform.position).x > 10.7f, "landing across the gap");
        }

        private void PickUp()
        {
            var delta = game.CratePosition - game.PlayerPosition;
            delta.y = 0;
            if (delta.magnitude > 2.6f)
            {
                var target = game.CratePosition - game.Room.transform.position - delta.normalized * 1.65f;
                GoTo(target.x, target.z);
            }

            game.AimAt(game.CratePosition);
            game.Command(PortalGame.Action.Carry);
            Wait(8);
            Check(game.Holding, "pick up cargo");
        }

        private void Shoot(int index, float x, float y, float z)
        {
            var target = At(x, y, z);
            var previous = game.Placement(index);
            game.AimAt(target);
            game.Command(index == 0 ? PortalGame.Action.Blue : PortalGame.Action.Orange);
            game.Step(Vector2.zero);
            var placed = game.Placement(index);
            Check(placed.HasValue, $"place color {index}");
            var expectedCenter = target;
            if (placed.Value.Surface.AlignToFloor)
            {
                expectedCenter.y = placed.Value.Surface.Center.y - placed.Value.Surface.Bounds.y + 1.15f;
            }

            Check(Vector3.Distance(placed.Value.Center, expectedCenter) < 0.005f &&
                (!previous.HasValue || previous.Value.Surface != placed.Value.Surface),
                $"place color {index} on the intended surface");
        }

        private void GoTo(float x, float z, Func<bool> finished = null)
        {
            var target = At(x, 0, z);
            WalkUntil(() => (finished?.Invoke() ?? false) || FlatDistance(target) < 0.07f, target, "reach waypoint");
        }

        private void WalkUntil(Func<bool> condition, Vector3 target, string operation)
        {
            for (var i = 0; i < 450 && !condition(); i++)
            {
                var direction = target - game.PlayerPosition;
                direction.y = 0;
                if (direction.sqrMagnitude > 0.0001f)
                {
                    AimHorizontal(direction.normalized);
                    game.Step(Vector2.up * Mathf.Min(1, direction.magnitude * 8));
                }
            }

            Check(condition(), operation);
        }

        private float FlatDistance(Vector3 target)
        {
            var offset = target - game.PlayerPosition;
            offset.y = 0;
            return offset.magnitude;
        }

        private void AimHorizontal(Vector3 direction) => game.AimAt(game.View.transform.position + direction * 10);
        private Vector3 At(float x, float y, float z) => game.Room.transform.position + new Vector3(x, y, z);

        private void Wait(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                game.Step(Vector2.zero);
            }
        }

        private void Check(bool value, string operation)
        {
            if (!value)
            {
                var offset = game.Room.transform.position;
                throw new InvalidOperationException($"Room {game.RoomIndex + 1}, tick {game.TickCount}: {operation}; " +
                    $"player {game.PlayerPosition - offset}, speed {game.PlayerVelocity}, box {game.CratePosition - offset}");
            }
        }
    }
}
