using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class AcousticsTests
    {
        private static Maze OpenMaze() => Maze.Generate(2026, 0);

        [Test]
        public void EchoReturnIsEarlierAndLouderForNearerWalls()
        {
            var near = Acoustics.ReturnOf(Acoustics.UnitsPerMeter);
            var far = Acoustics.ReturnOf(Acoustics.UnitsPerMeter * 6);
            Assert.That(near.DelayMs, Is.EqualTo(Acoustics.EchoBaseDelayMs + Acoustics.EchoDelayPerMeterMs));
            Assert.That(far.DelayMs, Is.EqualTo(Acoustics.EchoBaseDelayMs + (6 * Acoustics.EchoDelayPerMeterMs)));
            Assert.That(near.GainPermille, Is.GreaterThan(far.GainPermille));
            Assert.That(far.Audible, Is.True);

            // 届く範囲の直前は鳴り、範囲ちょうど（壁なし）・まだ鳴らしていない（-1）は鳴らない。
            Assert.That(Acoustics.ReturnOf(Acoustics.PingRangeUnits - 1).Audible, Is.True);
            Assert.That(Acoustics.ReturnOf(Acoustics.PingRangeUnits).Audible, Is.False);
            Assert.That(Acoustics.ReturnOf(-1).Audible, Is.False);
        }

        [Test]
        public void PanMovesWithSourceSide()
        {
            var config = new EchoConfig();
            var maze = OpenMaze();
            var x = Maze.CenterOf(1);
            var z = Maze.CenterOf(1);
            // 前（+Z）の音源は中央、右（+X）は右、左は左。
            var front = Acoustics.Cue(config, maze, x, z, 0, x, z + 8192);
            var right = Acoustics.Cue(config, maze, x, z, 0, x + 8192, z);
            var left = Acoustics.Cue(config, maze, x, z, 0, x - 8192, z);
            Assert.That(front.PanPermille, Is.EqualTo(0).Within(30));
            Assert.That(right.PanPermille, Is.GreaterThan(900));
            Assert.That(left.PanPermille, Is.LessThan(-900));

            // 右を向けば、前の音源は左に聞こえる。
            var turned = Acoustics.Cue(config, maze, x, z, Trig.FullTurn / 4, x, z + 8192);
            Assert.That(turned.PanPermille, Is.LessThan(-900));
        }

        [Test]
        public void GainFallsWithDistance()
        {
            var config = new EchoConfig();
            var maze = OpenMaze();
            var x = Maze.CenterOf(1);
            var z = Maze.CenterOf(1);
            var near = Acoustics.Cue(config, maze, x, z, 0, x, z + 4096);
            var far = Acoustics.Cue(config, maze, x, z, 0, x, z + 32768);
            Assert.That(near.GainPermille, Is.GreaterThan(far.GainPermille));
        }

        [Test]
        public void OcclusionReducesGainAndBandwidth()
        {
            var config = new EchoConfig();
            // 壁で隔てられた配置を探す：スタートからゴールは必ず遮蔽がある。
            var run = new EchoRun(config, 2026);
            var cue = run.GoalCue();
            Assert.That(cue.Occlusions, Is.GreaterThan(0), "ゴールまでは壁がある");

            var maze = run.Maze;
            var open = Acoustics.Cue(
                config, maze, run.PlayerX, run.PlayerZ, 0,
                run.PlayerX, run.PlayerZ + 4096);
            var sameDistanceOccluded = Acoustics.Cue(
                config, maze, run.PlayerX, run.PlayerZ, 0,
                run.GoalX, run.GoalZ);
            Assert.That(sameDistanceOccluded.CutoffHz, Is.LessThan(open.CutoffHz), "遮蔽でこもる");

            // 遮蔽が増えるほど音量と帯域は単調に下がる（同じ距離で比べる）。
            var previousGain = int.MaxValue;
            var previousCutoff = int.MaxValue;
            for (var walls = 0; walls <= 4; walls++)
            {
                var gain = 1000;
                var cutoff = config.OpenCutoffHz;
                for (var i = 0; i < walls; i++)
                {
                    gain = gain * config.OcclusionGainPermille / 1000;
                    cutoff = cutoff * config.OcclusionCutoffPermille / 1000;
                }

                Assert.That(gain, Is.LessThanOrEqualTo(previousGain));
                Assert.That(cutoff, Is.LessThanOrEqualTo(previousCutoff));
                previousGain = gain;
                previousCutoff = cutoff;
            }
        }

        [Test]
        public void BellNeverFallsSilentInsideTheMazeAndKeepsItsPitch()
        {
            // 全ての問の全ての床のセルの中心から鐘を聞く。遮蔽を何枚重ねても下限より小さくならず、
            // カットオフは鐘の基音（660Hz）より上に残る。分布を記録する（以前は第 5 問の 7 割のセルで音量 0）。
            var config = new EchoConfig();
            for (var stage = 0; stage < config.StageCount; stage++)
            {
                var maze = Maze.Generate(2026, stage);
                var goalX = Maze.CenterOf(maze.GoalX);
                var goalZ = Maze.CenterOf(maze.GoalZ);
                var cells = 0;
                var atFloor = 0;
                var minGain = int.MaxValue;
                var maxOcclusions = 0;
                for (var x = 0; x < maze.Size; x++)
                {
                    for (var z = 0; z < maze.Size; z++)
                    {
                        if (maze.IsWall(x, z))
                        {
                            continue;
                        }

                        var cue = Acoustics.Cue(config, maze, Maze.CenterOf(x), Maze.CenterOf(z), 0, goalX, goalZ);
                        Assert.That(cue.GainPermille, Is.GreaterThanOrEqualTo(config.MinGainPermille));
                        Assert.That(cue.CutoffHz, Is.GreaterThanOrEqualTo(config.MinCutoffHz));
                        Assert.That(cue.CutoffHz, Is.GreaterThan(660));
                        cells++;
                        atFloor += cue.GainPermille == config.MinGainPermille ? 1 : 0;
                        minGain = Math.Min(minGain, cue.GainPermille);
                        maxOcclusions = Math.Max(maxOcclusions, cue.Occlusions);
                    }
                }

                TestContext.Progress.WriteLine(
                    $"stage {stage + 1}: cells {cells}, at floor {atFloor} ({atFloor * 100 / cells}%), min gain {minGain}, max walls {maxOcclusions}");
            }
        }

        [Test]
        public void MazesAreSolvableAndGrow()
        {
            for (var stage = 0; stage < 5; stage++)
            {
                Assert.That(Maze.SizeForStage(stage), Is.EqualTo(9 + (stage * 2)));
                for (var seed = 1; seed <= 10; seed++)
                {
                    var maze = Maze.Generate(seed * 100 + stage, stage);
                    Assert.That(maze.IsSolvable(), Is.True, $"stage {stage} seed {seed}");
                    Assert.That(maze.ShortestPathLength(), Is.GreaterThan(0));
                }
            }
        }

        [Test]
        public void SameSeedSameMazeAndHash()
        {
            var a = new EchoRun(new EchoConfig(), 42);
            var b = new EchoRun(new EchoConfig(), 42);
            for (var i = 0; i < 120; i++)
            {
                var intent = new MoveIntent(1, 0, 128, false, i == 10);
                a.Step(intent);
                b.Step(intent);
            }

            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            Assert.That(a.PlayerX, Is.EqualTo(b.PlayerX));
        }

        [Test]
        public void WallCollisionStopsPlayer()
        {
            var run = new EchoRun(new EchoConfig(), 2026);
            // スタートの南と西は壁。後ろ（-Z）へ歩き続けても壁を抜けない。
            for (var i = 0; i < 600; i++)
            {
                run.Step(new MoveIntent(-1, 0, 0, false, false));
            }

            Assert.That(Maze.CellOf(run.PlayerZ), Is.EqualTo(1));
            Assert.That(run.Collisions, Is.GreaterThan(0));
        }

        [Test]
        public void EchoPingMeasuresWallDistance()
        {
            var run = new EchoRun(new EchoConfig(), 2026);
            // 後ろ（-Z）はすぐ壁、前（+Z）はそれより遠いか同じ。
            var back = run.Echo(Trig.FullTurn / 2);
            Assert.That(back, Is.LessThanOrEqualTo(Maze.CellUnits));
            run.Step(new MoveIntent(0, 0, 0, false, true));
            Assert.That(run.LastPingDistance, Is.GreaterThan(0));
            Assert.That(run.PingCooldown, Is.GreaterThan(0));
        }

        [Test]
        public void CloneContinuesIdentically()
        {
            var run = new EchoRun(new EchoConfig(), 7);
            for (var i = 0; i < 60; i++)
            {
                run.Step(new MoveIntent(1, 0, 64, false, false));
            }

            var clone = run.Clone();
            for (var i = 0; i < 120; i++)
            {
                var intent = new MoveIntent(1, 1, -32, true, i == 5);
                run.Step(intent);
                clone.Step(intent);
            }

            Assert.That(clone.Hash(), Is.EqualTo(run.Hash()));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new EchoRun(new EchoConfig { StageCount = 0 }, 1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new EchoRun(new EchoConfig { OcclusionGainPermille = 0 }, 1));
        }

        [Test]
        public void RelativeYawKeepsFrontAndBackApart()
        {
            // パンは正面と真後ろで同じ 0 になるが、相対方位は 0 と半周で分かれる（補助矢印はこちらを使う）。
            var config = new EchoConfig();
            var maze = OpenMaze();
            var x = Maze.CenterOf(maze.StartX);
            var z = Maze.CenterOf(maze.StartZ);
            var front = Acoustics.Cue(config, maze, x, z, 0, x, z + 8192);
            var back = Acoustics.Cue(config, maze, x, z, 0, x, z - 8192);
            var right = Acoustics.Cue(config, maze, x, z, 0, x + 8192, z);
            var left = Acoustics.Cue(config, maze, x, z, 0, x - 8192, z);
            Assert.That(front.PanPermille, Is.EqualTo(back.PanPermille).Within(1), "パンだけでは前後が分からない");
            Assert.That(front.RelativeYaw, Is.EqualTo(0).Within(16));
            Assert.That(Math.Abs(back.RelativeYaw), Is.EqualTo(32768).Within(16));
            Assert.That(right.RelativeYaw, Is.EqualTo(16384).Within(16));
            Assert.That(left.RelativeYaw, Is.EqualTo(-16384).Within(16));

            // 聞き手が向きを変えると、同じ音源の相対方位もその分ずれる。
            var turned = Acoustics.Cue(config, maze, x, z, 16384, x, z - 8192);
            Assert.That(turned.RelativeYaw, Is.EqualTo(16384).Within(16), "右を向くと真後ろの音源は右手");
        }
    }
}
