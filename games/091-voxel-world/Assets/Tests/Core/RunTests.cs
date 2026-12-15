using System;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>1 世界の進行：移動・跳躍・採掘/設置・目標・編集差分・ハッシュ。</summary>
    public sealed class RunTests
    {
        private static VoxelInput Input(
            int strafe = 0, int forward = 0,
            bool jumpHeld = false, bool jumpPressed = false,
            bool minePressed = false, bool placePressed = false,
            int select = 0, int yawDelta = 0, int pitchDelta = 0, bool respawn = false,
            bool mineHeld = false, bool placeHeld = false) =>
            new(strafe, forward, jumpHeld, jumpPressed, mineHeld, minePressed,
                placeHeld, placePressed, select, yawDelta, pitchDelta, respawn);

        private static VoxelRun SettledRun(int seed = 42)
        {
            var run = new VoxelRun(new VoxelConfig(), seed);
            for (var i = 0; i < 120 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            Assert.That(run.PlayerGrounded, Is.True);
            return run;
        }

        [Test]
        public void WalksForwardAndStops()
        {
            var run = SettledRun();
            run.PlayerPosition(out var startX, out _, out var startZ);
            for (var i = 0; i < 60; i++)
            {
                run.Step(Input(forward: 1));
            }

            run.PlayerPosition(out var x, out _, out var z);
            // 既定の向きは北（-Z）。1 秒で約 4 m 進む（地形の段差で多少変わる）。
            Assert.That(startZ - z, Is.InRange(2 * VoxelConfig.UnitsPerBlock, 6 * VoxelConfig.UnitsPerBlock));
            Assert.That(Math.Abs(x - startX), Is.LessThan(VoxelConfig.UnitsPerBlock));
            var stoppedZ = z;
            for (var i = 0; i < 60; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.PlayerPosition(out _, out _, out var afterZ);
            Assert.That(Math.Abs(afterZ - stoppedZ), Is.LessThan(VoxelConfig.UnitsPerBlock));
        }

        [Test]
        public void JumpClearsOneBlock()
        {
            var run = SettledRun();
            run.PlayerPosition(out _, out var startY, out _);
            var peak = startY;
            run.Step(Input(jumpHeld: true, jumpPressed: true));
            for (var i = 0; i < 90; i++)
            {
                run.Step(Input(jumpHeld: true));
                run.PlayerPosition(out _, out var y, out _);
                peak = Math.Max(peak, y);
            }

            Assert.That(peak - startY, Is.GreaterThan(VoxelConfig.UnitsPerBlock));
            Assert.That(run.PlayerGrounded, Is.True);
        }

        [Test]
        public void ShortJumpIsLower()
        {
            var held = SettledRun();
            var tapped = SettledRun();
            var heldPeak = JumpPeak(held, holdTicks: 90);
            var tappedPeak = JumpPeak(tapped, holdTicks: 1);
            Assert.That(tappedPeak, Is.LessThan(heldPeak));
        }

        private static int JumpPeak(VoxelRun run, int holdTicks)
        {
            run.PlayerPosition(out _, out var startY, out _);
            var peak = startY;
            run.Step(Input(jumpHeld: true, jumpPressed: true));
            for (var i = 0; i < 90; i++)
            {
                run.Step(Input(jumpHeld: i < holdTicks));
                run.PlayerPosition(out _, out var y, out _);
                peak = Math.Max(peak, y);
            }

            return peak - startY;
        }

        [Test]
        public void MinesBlockInFrontAndPlacesSelected()
        {
            var run = SettledRun();
            // 真下を向いて足元のブロックを掘る（落下する前に 1 Tick）。
            run.Step(Input(pitchDelta: -(Trig.FullTurn / 4)));
            Assert.That(run.TryTarget(out var hit), Is.True);
            var before = run.BlockAt(hit.X, hit.Y, hit.Z);
            Assert.That(before, Is.Not.EqualTo(BlockKind.Air));
            run.Step(Input(minePressed: true));
            Assert.That(run.BlockAt(hit.X, hit.Y, hit.Z), Is.EqualTo(BlockKind.Air));
            Assert.That(run.MinedCount, Is.EqualTo(1));
            Assert.That(run.HasMined(before), Is.True);
            Assert.That(run.Edits.Count, Is.EqualTo(1));

            // 掘った場所へ置き直すと、生成時の地形に戻って差分が消える。
            run.Step(Input(select: (int)before));
            Assert.That(run.Selected, Is.EqualTo(before));
            // 穴に落ちたら、跳んで体が穴から出たところで置き直す。
            for (var i = 0; i < 120 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.Step(Input(jumpHeld: true, jumpPressed: true));
            var placed = false;
            for (var i = 0; i < 30 && !placed; i++)
            {
                run.Step(Input(jumpHeld: true, placePressed: true));
                placed = run.PlacedCount == 1;
            }

            Assert.That(placed, Is.True);
        }

        [Test]
        public void PlacingIntoOwnBodyIsRefused()
        {
            var run = SettledRun();
            // 足元を掘って落ち、穴の底から真下へ置こうとすると体と重なる。
            run.Step(Input(pitchDelta: -(Trig.FullTurn / 4)));
            run.Step(Input(minePressed: true));
            for (var i = 0; i < 120 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.Step(Input(placePressed: true));
            var refused = false;
            foreach (var runEvent in run.Events)
            {
                if (runEvent.Kind == RunEventKind.Refused && runEvent.Refusal == EditRefusal.OccupiedByPlayer)
                {
                    refused = true;
                }
            }

            Assert.That(refused, Is.True);
            Assert.That(run.PlacedCount, Is.EqualTo(0));
        }

        [Test]
        public void MiningSkyIsRefused()
        {
            var run = SettledRun();
            run.Step(Input(pitchDelta: Trig.FullTurn / 4));
            run.Step(Input(minePressed: true));
            Assert.That(run.MinedCount, Is.EqualTo(0));
            Assert.That(run.Events[0].Refusal, Is.EqualTo(EditRefusal.NoTarget));
        }

        [Test]
        public void HoldToMineRepeats()
        {
            var run = SettledRun();
            run.Step(Input(pitchDelta: -(Trig.FullTurn / 4)));
            for (var i = 0; i < 35; i++)
            {
                run.Step(Input(mineHeld: true));
            }

            // 押し続けで繰り返し掘れる（間隔 10 Tick）。
            Assert.That(run.MinedCount, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void RespawnReturnsToSpawn()
        {
            var run = SettledRun();
            for (var i = 0; i < 60; i++)
            {
                run.Step(Input(forward: 1));
            }

            run.Step(Input(respawn: true));
            run.PlayerPosition(out var x, out _, out var z);
            var unit = VoxelConfig.UnitsPerBlock;
            Assert.That(x, Is.EqualTo((TerrainGenerator.SpawnX * unit) + (unit / 2)));
            Assert.That(z, Is.EqualTo((TerrainGenerator.SpawnZ * unit) + (unit / 2)));
        }

        [Test]
        public void SameInputsSameHash()
        {
            var a = new VoxelRun(new VoxelConfig(), 777);
            var b = new VoxelRun(new VoxelConfig(), 777);
            var random = new SeededRandom(9);
            for (var i = 0; i < 600; i++)
            {
                var input = Input(
                    strafe: random.Next(3) - 1,
                    forward: random.Next(3) - 1,
                    jumpHeld: random.Next(2) == 0,
                    jumpPressed: random.Next(10) == 0,
                    minePressed: random.Next(10) == 0,
                    placePressed: random.Next(10) == 0,
                    select: random.Next(7),
                    yawDelta: random.Next(2001) - 1000,
                    pitchDelta: random.Next(401) - 200);
                a.Step(input);
                b.Step(input);
                Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()), $"tick={i}");
            }
        }

        [Test]
        public void CloneContinuesIdentically()
        {
            var run = SettledRun();
            run.Step(Input(pitchDelta: -(Trig.FullTurn / 4), minePressed: true));
            var clone = run.Clone();
            Assert.That(clone.StateHash(), Is.EqualTo(run.StateHash()));
            for (var i = 0; i < 120; i++)
            {
                var input = Input(forward: 1, jumpHeld: i % 30 == 0, jumpPressed: i % 30 == 0);
                run.Step(input);
                clone.Step(input);
            }

            Assert.That(clone.StateHash(), Is.EqualTo(run.StateHash()));
            Assert.That(clone.WorldHash(), Is.EqualTo(run.WorldHash()));
        }

        [Test]
        public void ConfigValidationRejectsBadValues()
        {
            var config = new VoxelConfig { WalkSpeed = 0 };
            Assert.That(() => config.Validate(), Throws.TypeOf<ArgumentOutOfRangeException>());
            config = new VoxelConfig { ReachUnits = VoxelConfig.MaxReachUnits + 1 };
            Assert.That(() => new VoxelRun(config, 1), Throws.TypeOf<ArgumentOutOfRangeException>());
            // 指紋は値で変わる。
            Assert.That(new VoxelConfig().Fingerprint(), Is.Not.EqualTo(new VoxelConfig { WalkSpeed = 295 }.Fingerprint()));
        }

        [Test]
        public void PitchIsClamped()
        {
            var run = SettledRun();
            run.Step(Input(pitchDelta: Trig.FullTurn));
            Assert.That(run.Pitch, Is.LessThan(Trig.FullTurn / 4));
            run.Step(Input(pitchDelta: -Trig.FullTurn * 2));
            Assert.That(run.Pitch, Is.GreaterThan(-Trig.FullTurn / 4));
        }
    }
}
