using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SimulatorTests
    {
        private static AutomationRules DefaultRules => AutomationConfig.CreateDefault().ToRules();

        private static ExecutionTrace Run1(PuzzleSpec puzzle, string sourceA, AutomationRules? rules = null) =>
            RunList(puzzle, new[] { sourceA }, rules);

        private static ExecutionTrace Run2(PuzzleSpec puzzle, string sourceA, string sourceB, AutomationRules? rules = null) =>
            RunList(puzzle, new[] { sourceA, sourceB }, rules);

        private static ExecutionTrace RunList(PuzzleSpec puzzle, string[] sources, AutomationRules? rules = null)
        {
            var r = rules ?? DefaultRules;
            var parsed = new ParsedProgram[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                parsed[i] = ProgramParser.Parse(i, sources[i], r);
                Assert.That(parsed[i].IsValid, Is.True, $"Bot {i} のパースに失敗");
            }

            return Simulator.Run(puzzle, parsed, r);
        }

        [Test]
        public void AllFivePuzzlesClearWithThreeStarsUsingReferenceSources()
        {
            var rules = DefaultRules;
            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                var spec = PuzzleCatalog.Get(i);
                var sources = new string[spec.ReferenceSources.Count];
                for (int b = 0; b < sources.Length; b++)
                {
                    sources[b] = spec.ReferenceSources[b];
                }

                var trace = RunList(spec, sources, rules);
                Assert.That(trace.Succeeded, Is.True, $"{spec.Code} ({spec.Title}) が失敗: {trace.Failure?.Kind}");
                Assert.That(trace.Failure, Is.Null);
                Assert.That(trace.Stars, Is.EqualTo(3), $"{spec.Code} が星 3 未満: Cycles={trace.Cycles}/{spec.ParCycles}, Ops={trace.TotalOps}/{spec.ParOps}");
                Assert.That(trace.Cycles, Is.LessThanOrEqualTo(spec.ParCycles));
                Assert.That(trace.TotalOps, Is.LessThanOrEqualTo(spec.ParOps));
            }
        }

        [Test]
        public void DetectsCellConflictWhenTwoActuatorsEnterSameTile()
        {
            var p03 = PuzzleCatalog.Get(2);
            var trace = Run2(
                p03,
                "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP",
                "GRAB\nDOWN\nDOWN\nDOWN\nDOWN\nDROP");

            Assert.That(trace.Succeeded, Is.False);
            Assert.That(trace.Failure, Is.Not.Null);
            Assert.That(trace.Failure!.Kind, Is.EqualTo(FailureKind.CellConflict));
            Assert.That(trace.Failure.Cycle, Is.EqualTo(3));
            Assert.That(trace.Failure.PrimaryBot, Is.EqualTo(0));
            Assert.That(trace.Failure.SecondaryBot, Is.EqualTo(1));
            Assert.That(trace.Failure.PrimaryPos, Is.EqualTo(new Vec2i(2, 2)));
            Assert.That(trace.Failure.PrimaryLine, Is.EqualTo(3));
            Assert.That(trace.Failure.SecondaryLine, Is.EqualTo(3));
        }

        [Test]
        public void DetectsSwapConflictWhenTwoActuatorsCrossEachOther()
        {
            var p04 = PuzzleCatalog.Get(3);
            var trace = Run2(
                p04,
                "RIGHT\nRIGHT\nRIGHT\nRIGHT",
                "LEFT\nLEFT\nWAIT\nLEFT");

            Assert.That(trace.Succeeded, Is.False);
            Assert.That(trace.Failure, Is.Not.Null);
            Assert.That(trace.Failure!.Kind, Is.EqualTo(FailureKind.SwapConflict));
            Assert.That(trace.Failure.Cycle, Is.EqualTo(4));
            Assert.That(trace.Failure.PrimaryBot, Is.EqualTo(0));
            Assert.That(trace.Failure.SecondaryBot, Is.EqualTo(1));
        }

        [Test]
        public void StopsAtStepLimitForInfiniteLoopAndUnsyncedDeadlock()
        {
            var rules = new AutomationRules(25, 64, 2048);
            var p01 = PuzzleCatalog.Get(0);
            var loopTrace = Run1(p01, "WAIT", rules);

            Assert.That(loopTrace.Succeeded, Is.False);
            Assert.That(loopTrace.Failure!.Kind, Is.EqualTo(FailureKind.StepLimitExceeded));
            Assert.That(loopTrace.Cycles, Is.EqualTo(25));
            Assert.That(loopTrace.Frames.Count, Is.EqualTo(26));

            var p03 = PuzzleCatalog.Get(2);
            var deadlockTrace = Run2(p03, "SYNC", "WAIT", rules);
            Assert.That(deadlockTrace.Succeeded, Is.False);
            Assert.That(deadlockTrace.Failure!.Kind, Is.EqualTo(FailureKind.StepLimitExceeded));
            Assert.That(deadlockTrace.Cycles, Is.EqualTo(25));
        }

        [Test]
        public void DeterministicTransitionProducesIdenticalHashesAcrossRuns()
        {
            var p05 = PuzzleCatalog.Get(4);
            var run1 = Run2(p05, p05.ReferenceSources[0], p05.ReferenceSources[1]);
            var run2 = Run2(p05, p05.ReferenceSources[0], p05.ReferenceSources[1]);

            Assert.That(run1.Frames.Count, Is.EqualTo(run2.Frames.Count));
            Assert.That(run1.FinalHash, Is.EqualTo(run2.FinalHash));
            for (int i = 0; i < run1.Frames.Count; i++)
            {
                Assert.That(run1.Frames[i].Hash, Is.EqualTo(run2.Frames[i].Hash), $"Frame {i} のハッシュが不一致");
            }
        }

        [Test]
        public void DetectsOutOfBoundsAndWallCollision()
        {
            var p01 = PuzzleCatalog.Get(0);
            var oob = Run1(p01, "LEFT");
            Assert.That(oob.Failure!.Kind, Is.EqualTo(FailureKind.OutOfBounds));

            var p02 = PuzzleCatalog.Get(1);
            var wall = Run1(p02, "RIGHT\nRIGHT");
            Assert.That(wall.Failure!.Kind, Is.EqualTo(FailureKind.WallCollision));
            Assert.That(wall.Failure.PrimaryPos, Is.EqualTo(new Vec2i(2, 1)));
        }

        [Test]
        public void DetectsGrabDropAndOutputErrors()
        {
            var p02 = PuzzleCatalog.Get(1);

            var doubleGrab = Run1(p02, "GRAB\nGRAB");
            Assert.That(doubleGrab.Failure!.Kind, Is.EqualTo(FailureKind.AlreadyHolding));

            var emptyGrab = Run1(p02, "RIGHT\nGRAB");
            Assert.That(emptyGrab.Failure!.Kind, Is.EqualTo(FailureKind.NothingToGrab));

            var emptyDrop = Run1(p02, "DROP");
            Assert.That(emptyDrop.Failure!.Kind, Is.EqualTo(FailureKind.NotHolding));

            var wrongOutput = Run1(p02, "GRAB\nUP\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDOWN\nDROP");
            Assert.That(wrongOutput.Failure!.Kind, Is.EqualTo(FailureKind.WrongOutput));
            Assert.That(wrongOutput.Failure.ExpectedItem, Is.EqualTo(ItemKind.Refined));
            Assert.That(wrongOutput.Failure.ActualItem, Is.EqualTo(ItemKind.Raw));
        }

        [Test]
        public void CombinerRejectsSameItemTwiceWithCellOccupied()
        {
            var p05 = PuzzleCatalog.Get(4);
            var trace = Run2(
                p05,
                "GRAB\nRIGHT\nRIGHT\nDROP\nGRAB\nRIGHT\nDOWN\nDROP\nUP\nLEFT\nLEFT\nLEFT",
                "WAIT");

            Assert.That(trace.Succeeded, Is.False);
            Assert.That(trace.Failure!.Kind, Is.EqualTo(FailureKind.CellOccupied));
            Assert.That(trace.Failure.PrimaryPos, Is.EqualTo(new Vec2i(3, 2)));
        }

        [Test]
        public void EmptyProgramActsAsWaitUntilStepLimit()
        {
            var rules = new AutomationRules(12, 64, 2048);
            var p01 = PuzzleCatalog.Get(0);
            var trace = Run1(p01, "", rules);

            Assert.That(trace.Succeeded, Is.False);
            Assert.That(trace.Failure!.Kind, Is.EqualTo(FailureKind.StepLimitExceeded));
            Assert.That(trace.Cycles, Is.EqualTo(12));
        }

        [Test]
        public void FailureCycleIsAtomicAndIndependentOfBotOrdering()
        {
            // 正常 GRAB + 不正 DROP の同時サイクルで部分更新が残らない
            var p03 = PuzzleCatalog.Get(2);
            var traceAB = Run2(p03, "GRAB", "DROP");
            Assert.That(traceAB.Succeeded, Is.False);
            Assert.That(traceAB.Failure!.Kind, Is.EqualTo(FailureKind.NotHolding));

            var initFrame = traceAB.Frames[0];
            var failFrame = traceAB.LastFrame;
            Assert.That(failFrame.Actuators[0].Holding, Is.EqualTo(ItemKind.None));
            Assert.That(failFrame.Actuators[1].Holding, Is.EqualTo(ItemKind.None));
            for (int i = 0; i < initFrame.BoardItems.Count; i++)
            {
                Assert.That(failFrame.BoardItems[i], Is.EqualTo(initFrame.BoardItems[i]));
            }

            // 正常移動 + 取得失敗の同時サイクルで移動が反映されない
            var moveAndFail = Run2(p03, "RIGHT", "DOWN\nGRAB");
            var moveAndFailSingle = Run2(p03, "RIGHT", "WAIT");
            Assert.That(moveAndFailSingle.Frames[1].Actuators[0].Pos, Is.EqualTo(new Vec2i(1, 2)));
            var failStep = Run2(p03, "WAIT\nRIGHT", "DOWN\nGRAB");
            Assert.That(failStep.Failure!.Kind, Is.EqualTo(FailureKind.NothingToGrab));
            Assert.That(failStep.LastFrame.Actuators[0].Pos, Is.EqualTo(failStep.Frames[1].Actuators[0].Pos));

            // ボット列挙順を [B, A] に反転しても対応する物理状態が一致する
            var tiles = new TileCell[p03.Tiles.Count];
            for (int i = 0; i < tiles.Length; i++) { tiles[i] = p03.Tiles[i]; }
            var reversedSpec = new PuzzleSpec(
                p03.Index,
                p03.Code,
                p03.Title,
                p03.Description,
                p03.Width,
                p03.Height,
                tiles,
                new[]
                {
                    new ActuatorStart(1, "Bot B", p03.Actuators[1].Pos),
                    new ActuatorStart(0, "Bot A", p03.Actuators[0].Pos),
                },
                p03.ParCycles,
                p03.ParOps,
                new[] { p03.ReferenceSources[1], p03.ReferenceSources[0] },
                new[] { p03.Hints[0] });

            var traceBA = Run2(reversedSpec, "DROP", "GRAB");
            Assert.That(traceBA.Succeeded, Is.False);
            Assert.That(traceBA.Failure!.Kind, Is.EqualTo(FailureKind.NotHolding));
            Assert.That(traceBA.LastFrame.Actuators[1].Holding, Is.EqualTo(traceAB.LastFrame.Actuators[0].Holding));
            Assert.That(traceBA.LastFrame.Actuators[0].Holding, Is.EqualTo(traceAB.LastFrame.Actuators[1].Holding));
            for (int i = 0; i < traceAB.LastFrame.BoardItems.Count; i++)
            {
                Assert.That(traceBA.LastFrame.BoardItems[i], Is.EqualTo(traceAB.LastFrame.BoardItems[i]));
            }
        }

        [Test]
        public void TraceAndCatalogExposeReadOnlyCollections()
        {
            var p01 = PuzzleCatalog.Get(0);
            var trace = Run1(p01, p01.ReferenceSources[0]);

            Assert.That(PuzzleCatalog.All is PuzzleSpec[], Is.False);
            Assert.That(p01.Tiles is TileCell[], Is.False);
            Assert.That(p01.Actuators is ActuatorStart[], Is.False);
            Assert.That(trace.Frames is CycleFrame[], Is.False);
            Assert.That(trace.Frames[0].BoardItems is ItemKind[], Is.False);
            Assert.That(trace.Frames[0].Actuators is ActuatorFrame[], Is.False);
        }

        [Test]
        public void SimulatorRejectsInvalidDirectParsedPrograms()
        {
            var rules = new AutomationRules(20, 4, 256);
            var p01 = PuzzleCatalog.Get(0);

            var badOp = new ParsedProgram(0, new[] { new Instruction((OpCode)999, 1) }, Array.Empty<ParseDiagnostic>());
            Assert.Throws<ArgumentException>(() => Simulator.Run(p01, new[] { badOp }, rules));

            var wrongBot = new ParsedProgram(1, new[] { new Instruction(OpCode.Wait, 1) }, Array.Empty<ParseDiagnostic>());
            Assert.Throws<ArgumentException>(() => Simulator.Run(p01, new[] { wrongBot }, rules));

            var tooMany = new ParsedProgram(
                0,
                new[]
                {
                    new Instruction(OpCode.Wait, 1),
                    new Instruction(OpCode.Wait, 2),
                    new Instruction(OpCode.Wait, 3),
                    new Instruction(OpCode.Wait, 4),
                    new Instruction(OpCode.Wait, 5),
                },
                Array.Empty<ParseDiagnostic>());
            Assert.Throws<ArgumentException>(() => Simulator.Run(p01, new[] { tooMany }, rules));
        }

        [Test]
        public void RandomProgramsPreserveCoreInvariantsAcrossAllFrames()
        {
            var rules = new AutomationRules(40, 64, 2048);
            var rng = new SeededRandom(80080);
            var ops = new[] { "UP", "DOWN", "LEFT", "RIGHT", "GRAB", "DROP", "WAIT", "SYNC" };

            for (int trial = 0; trial < 30; trial++)
            {
                var spec = trial % 2 == 0 ? PuzzleCatalog.Get(2) : PuzzleCatalog.Get(4);
                var sources = new string[spec.Actuators.Count];
                for (int b = 0; b < sources.Length; b++)
                {
                    int len = rng.Range(1, 9);
                    var lines = new string[len];
                    for (int k = 0; k < len; k++)
                    {
                        lines[k] = ops[rng.Next(ops.Length)];
                    }

                    sources[b] = string.Join("\n", lines);
                }

                var trace = RunList(spec, sources, rules);
                for (int f = 0; f < trace.Frames.Count; f++)
                {
                    var frame = trace.Frames[f];
                    for (int i = 0; i < frame.Actuators.Count; i++)
                    {
                        var pos = frame.Actuators[i].Pos;
                        Assert.That(spec.InBounds(pos), Is.True);
                        Assert.That(spec.TileAt(pos).Kind, Is.Not.EqualTo(TileKind.Wall));
                        for (int j = i + 1; j < frame.Actuators.Count; j++)
                        {
                            Assert.That(frame.Actuators[j].Pos, Is.Not.EqualTo(pos));
                        }
                    }
                }

                if (!trace.Succeeded && trace.Failure!.Kind != FailureKind.StepLimitExceeded)
                {
                    var prev = trace.Frames[trace.Frames.Count - 2];
                    var last = trace.LastFrame;
                    for (int i = 0; i < prev.Actuators.Count; i++)
                    {
                        Assert.That(last.Actuators[i].Pos, Is.EqualTo(prev.Actuators[i].Pos));
                        Assert.That(last.Actuators[i].Holding, Is.EqualTo(prev.Actuators[i].Holding));
                    }
                }
            }
        }

        private static readonly uint[] _expectedReferenceHashes =
        {
            1082673438u,
            2144763639u,
            1843280677u,
            354716915u,
            3565319986u,
        };

        [Test]
        public void ReferenceSolutionsMatchFullTraceAndFixedHashes()
        {
            var rules = DefaultRules;
            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                var spec = PuzzleCatalog.Get(i);
                var sources = new string[spec.ReferenceSources.Count];
                for (int b = 0; b < sources.Length; b++) { sources[b] = spec.ReferenceSources[b]; }

                var run1 = RunList(spec, sources, rules);
                var run2 = RunList(spec, sources, rules);
                Assert.That(run1.FinalHash, Is.EqualTo(_expectedReferenceHashes[i]), $"{spec.Code} の固定ハッシュが一致しません。");

                Assert.That(run1.Frames.Count, Is.EqualTo(run2.Frames.Count));
                for (int f = 0; f < run1.Frames.Count; f++)
                {
                    Assert.That(run1.Frames[f].Hash, Is.EqualTo(run2.Frames[f].Hash));
                    Assert.That(run1.Frames[f].Events.Count, Is.EqualTo(run2.Frames[f].Events.Count));
                    for (int e = 0; e < run1.Frames[f].Events.Count; e++)
                    {
                        Assert.That(run1.Frames[f].Events[e].Kind, Is.EqualTo(run2.Frames[f].Events[e].Kind));
                    }

                    for (int b = 0; b < run1.Frames[f].Actuators.Count; b++)
                    {
                        Assert.That(run1.Frames[f].Actuators[b].ExecutedLine, Is.EqualTo(run2.Frames[f].Actuators[b].ExecutedLine));
                        Assert.That(run1.Frames[f].Actuators[b].ExecutedOp, Is.EqualTo(run2.Frames[f].Actuators[b].ExecutedOp));
                    }
                }
            }
        }
    }
}
