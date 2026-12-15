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
            // 既定の向きは +Z。1 秒で約 4 m 進む（地形の段差で多少変わる）。
            Assert.That(z - startZ, Is.InRange(2 * VoxelConfig.UnitsPerBlock, 6 * VoxelConfig.UnitsPerBlock));
            Assert.That(Math.Abs(x - startX), Is.LessThan(VoxelConfig.UnitsPerBlock));
            var stoppedZ = z;
            for (var i = 0; i < 60; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.PlayerPosition(out _, out _, out var afterZ);
            Assert.That(Math.Abs(afterZ - stoppedZ), Is.LessThan(VoxelConfig.UnitsPerBlock));
        }

        /// <summary>
        /// 向きは描画する Unity と同じ左手系：Yaw 0 で +Z、Yaw を増やすと +X（右）へ回る。
        /// 前へ歩くと視線の水平の向きへ、右へ歩くと Unity の右（Cross(上, 前)）へ進む。
        /// </summary>
        [TestCase(0)]
        [TestCase(4096)]
        [TestCase(8192)]
        [TestCase(-5000)]
        public void DirectionsMatchUnityLeftHandedAxes(int yaw)
        {
            var run = SettledRun();
            run.Step(Input(yawDelta: yaw - run.Yaw));
            run.LookDirection(out var lookX, out _, out var lookZ);
            if (yaw == 0)
            {
                Assert.That((lookX, lookZ), Is.EqualTo((0, Trig.One)), "Yaw 0 は +Z");
            }

            var forward = Walk(run.Clone(), forward: 1, strafe: 0);
            var right = Walk(run.Clone(), forward: 0, strafe: 1);
            // 進んだ向きと視線の水平成分が同じ向き（内積が正で、外積がほぼ 0）。
            Assert.That((forward.X * (long)lookX) + (forward.Z * (long)lookZ), Is.GreaterThan(0), "前");
            Assert.That(Math.Abs((forward.X * (long)lookZ) - (forward.Z * (long)lookX)),
                Is.LessThan(Math.Abs((forward.X * (long)lookX) + (forward.Z * (long)lookZ)) / 20), "前は視線の向き");
            // Unity の右 = Cross(上, 前) = (前.z, 0, -前.x)。
            Assert.That((right.X * (long)lookZ) - (right.Z * (long)lookX), Is.GreaterThan(0), "右");
        }

        private static (int X, int Z) Walk(VoxelRun run, int forward, int strafe)
        {
            run.PlayerPosition(out var startX, out _, out var startZ);
            for (var i = 0; i < 20; i++)
            {
                run.Step(Input(forward: forward, strafe: strafe));
            }

            run.PlayerPosition(out var x, out _, out var z);
            return (x - startX, z - startZ);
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
        public void PlaceRefusalPredictsTheStep()
        {
            // 乱数で歩く・跳ぶ・向きを変える・掘る間の全ての Tick で、予告と実際の結果を照合する。
            var random = new SeededRandom(91);
            var run = SettledRun();
            var seen = new bool[(int)EditRefusal.OccupiedByBlock + 1];
            for (var i = 0; i < 1000; i++)
            {
                var probe = run.Clone();
                var predicted = probe.PlaceRefusal(out var x, out var y, out var z);
                probe.Step(Input(placePressed: true));
                seen[(int)predicted] = true;
                if (predicted == EditRefusal.None)
                {
                    Assert.That(probe.PlacedCount, Is.EqualTo(run.PlacedCount + 1), $"Tick {i}");
                    Assert.That(probe.BlockAt(x, y, z), Is.Not.EqualTo(BlockKind.Air), $"Tick {i}");
                }
                else
                {
                    Assert.That(probe.PlacedCount, Is.EqualTo(run.PlacedCount), $"Tick {i}");
                    Assert.That(probe.Events[0].Kind, Is.EqualTo(RunEventKind.Refused), $"Tick {i}");
                    Assert.That(probe.Events[0].Refusal, Is.EqualTo(predicted), $"Tick {i}");
                }

                run.Step(Input(
                    strafe: random.Range(-1, 2), forward: random.Range(-1, 2),
                    jumpHeld: random.Next(4) == 0, jumpPressed: random.Next(8) == 0,
                    minePressed: random.Next(10) == 0, placePressed: random.Next(10) == 0,
                    yawDelta: random.Range(-300, 301), pitchDelta: random.Range(-200, 201)));
            }

            Assert.That(seen[(int)EditRefusal.None], Is.True, "置ける場面を通った");
            Assert.That(seen[(int)EditRefusal.OccupiedByPlayer], Is.True, "体と重なる場面を通った");
            Assert.That(seen[(int)EditRefusal.NoTarget], Is.True, "照準がない場面を通った");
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
