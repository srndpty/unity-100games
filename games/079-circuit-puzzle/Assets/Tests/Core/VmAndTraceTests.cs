using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class VmAndTraceTests
    {
        private static readonly int[] _pair1020 = { 10, 20 };
        private static readonly int[] _pair12 = { 1, 2 };
        private static readonly int[] _satExpected = { 999, -999, 999, 999 };
        private static readonly int[] _single5 = { 5 };
        private static readonly int[] _pair56 = { 5, 6 };
        private static readonly int[] _pair59 = { 5, 9 };

        [Test]
        public void InvalidInstructionsHaltSafelyWithoutSideEffects()
        {
            var tc = new TestCase(_pair1020, Array.Empty<int>(), _pair1020);

            var invalidCases = new[]
            {
                new Instruction((OpCode)99, Operand.None, Operand.None, 0, 2),
                new Instruction(OpCode.Mov, Operand.FromLiteral(5), Operand.FromLiteral(1), 0, 2),
                new Instruction(OpCode.Mov, Operand.FromLiteral(5), Operand.In0, 0, 2),
                new Instruction(OpCode.Mov, Operand.Out, Operand.Acc, 0, 2),
                new Instruction(OpCode.Add, Operand.FromLiteral(1000), Operand.None, 0, 2),
                new Instruction(OpCode.Jmp, Operand.None, Operand.None, 99, 2),
                new Instruction(OpCode.Jmp, Operand.None, Operand.None, -1, 2),
                new Instruction(OpCode.Nop, Operand.Acc, Operand.None, 0, 2),
            };

            for (int i = 0; i < invalidCases.Length; i++)
            {
                // 1 命令目で acc = 7 にしてから、2 命令目に無効命令を置く
                var program = new ChipProgram(new[]
                {
                    new Instruction(OpCode.Mov, Operand.FromLiteral(7), Operand.Acc, 0, 1),
                    invalidCases[i],
                });

                var vm = new Vm(program, tc, 100);
                var first = vm.Step();
                Assert.IsTrue(first.Accepted);
                var before = vm.Snapshot();
                Assert.AreEqual(7, before.Acc);
                Assert.AreEqual(1, before.Cycles);

                var fault = vm.Step();
                Assert.IsTrue(fault.Accepted);
                Assert.AreEqual(HaltReason.InvalidInstruction, fault.StateAfter.Halt);
                Assert.AreEqual(2, fault.StateAfter.FaultLine);
                // 無効命令の直前とレジスタ・ポート・出力・サイクル数・PC が完全に同じ
                Assert.AreEqual(before.Pc, fault.StateAfter.Pc);
                Assert.AreEqual(before.Acc, fault.StateAfter.Acc);
                Assert.AreEqual(before.Dat, fault.StateAfter.Dat);
                Assert.AreEqual(before.In0Index, fault.StateAfter.In0Index);
                Assert.AreEqual(before.In1Index, fault.StateAfter.In1Index);
                Assert.AreEqual(before.OutputCount, fault.StateAfter.OutputCount);
                Assert.AreEqual(before.Cycles, fault.StateAfter.Cycles);

                // 停止後の再 Step は拒否されて状態・ハッシュが変わらない
                var hashAfterHalt = vm.Snapshot().ComputeHash();
                var ignored = vm.Step();
                Assert.IsFalse(ignored.Accepted);
                Assert.AreEqual(hashAfterHalt, vm.Snapshot().ComputeHash());
            }

            // 空プログラムも安全停止
            var emptyVm = new Vm(new ChipProgram(Array.Empty<Instruction>()), tc, 100);
            var emptyStep = emptyVm.Step();
            Assert.IsTrue(emptyStep.Accepted);
            Assert.AreEqual(HaltReason.InvalidInstruction, emptyStep.StateAfter.Halt);
            Assert.IsFalse(emptyVm.Step().Accepted);
        }

        [Test]
        public void StepLimitDetectsInfiniteLoopAndExactBoundaryPasses()
        {
            var tc = new TestCase(_pair12, Array.Empty<int>(), _pair12);

            // 無限ループ
            var loopProg = Assembler.Assemble("loop:\njmp loop").Program!;
            var loopTrace = TraceRecorder.Run(loopProg, tc, 50);
            Assert.AreEqual(HaltReason.StepLimit, loopTrace.FinalState.Halt);
            Assert.AreEqual(50, loopTrace.FinalState.Cycles);
            Assert.AreEqual(50, loopTrace.StepCount);

            // ちょうど 2 サイクルで合格するプログラム：上限 2 なら合格、上限 1 なら StepLimit
            var relayProg = Assembler.Assemble("mov in0 out").Program!;
            var passExact = TraceRecorder.Run(relayProg, tc, 2);
            Assert.AreEqual(HaltReason.Passed, passExact.FinalState.Halt);
            Assert.AreEqual(2, passExact.FinalState.Cycles);

            var failByOne = TraceRecorder.Run(relayProg, tc, 1);
            Assert.AreEqual(HaltReason.StepLimit, failByOne.FinalState.Halt);
            Assert.AreEqual(1, failByOne.FinalState.Cycles);
        }

        [Test]
        public void SaturationAndBranchSemanticsAreExact()
        {
            var tc = new TestCase(Array.Empty<int>(), Array.Empty<int>(), _satExpected);
            var src =
                "mov 999 acc\n" +
                "add 1\n" +
                "mov acc out\n" +
                "mov -999 acc\n" +
                "sub 1\n" +
                "mov acc out\n" +
                "mov 999 acc\n" +
                "mul 999\n" +
                "mov acc out\n" +
                "mov -999 acc\n" +
                "neg\n" +
                "mov acc out\n";

            var prog = Assembler.Assemble(src).Program!;
            var trace = TraceRecorder.Run(prog, tc, 100);
            Assert.AreEqual(HaltReason.Passed, trace.FinalState.Halt);
        }

        [Test]
        public void InputExhaustedAndOutputMismatchHaltImmediately()
        {
            var tc = new TestCase(_single5, Array.Empty<int>(), _pair56);
            var prog = Assembler.Assemble("mov in0 out").Program!;

            var exhausted = TraceRecorder.Run(prog, tc, 50);
            Assert.AreEqual(HaltReason.InputExhausted, exhausted.FinalState.Halt);
            Assert.AreEqual(1, exhausted.FinalState.Cycles);
            Assert.AreEqual(1, exhausted.OutputCount);

            var badTc = new TestCase(_pair59, Array.Empty<int>(), _pair56);
            var mismatch = TraceRecorder.Run(prog, badTc, 50);
            Assert.AreEqual(HaltReason.OutputMismatch, mismatch.FinalState.Halt);
            Assert.AreEqual(6, mismatch.FinalState.ExpectedValue);
            Assert.AreEqual(9, mismatch.FinalState.ActualValue);
            Assert.AreEqual(2, mismatch.FinalState.Cycles);
        }

        [Test]
        public void TraceReplayMatchesEveryRecordedStepInAnyOrder()
        {
            var catalog = PuzzleCatalog.CreateDefault();
            var puzzle = catalog.GetPuzzle(9); // P10: 4 で割る（ループあり）
            var prog = Assembler.Assemble(puzzle.ReferenceSource).Program!;
            var tc = puzzle.GetCase(0);

            var trace = TraceRecorder.Run(prog, tc, 2000);
            Assert.IsTrue(trace.Passed);
            Assert.Greater(trace.StepCount, 20);

            // 全ステップを順方向で照合
            for (int k = 0; k <= trace.StepCount; k++)
            {
                var recorded = trace.GetStateAt(k);
                var replayed = TraceReplay.ReconstructStateAt(prog, tc, 2000, k);
                Assert.AreEqual(recorded, replayed, $"step {k}");
                Assert.AreEqual(recorded.ComputeHash(), replayed.ComputeHash(), $"hash step {k}");
            }

            // ランダムシークでも一致
            var rng = new RandomSeries(12345);
            for (int i = 0; i < 30; i++)
            {
                var k = rng.Range(0, trace.StepCount);
                Assert.AreEqual(
                    trace.GetStateAt(k).ComputeHash(),
                    TraceReplay.ReconstructStateAt(prog, tc, 2000, k).ComputeHash());
            }

            // 異常停止（無限ループ・不一致・入力切れ）でも再生一致
            var loopProg = Assembler.Assemble("loop:\njmp loop").Program!;
            var loopTrace = TraceRecorder.Run(loopProg, tc, 15);
            for (int k = 0; k <= loopTrace.StepCount; k++)
            {
                Assert.AreEqual(
                    loopTrace.GetStateAt(k),
                    TraceReplay.ReconstructStateAt(loopProg, tc, 15, k));
            }
        }

        [Test]
        public void ConfigValidationRejectsOutOfRangeValues()
        {
            var valid = new CircuitConfig();
            Assert.IsNull(valid.Validate());

            var badStep = new CircuitConfig { StepLimit = 0 };
            Assert.IsNotNull(badStep.Validate());

            var badInst = new CircuitConfig { MaxInstructions = 0 };
            Assert.IsNotNull(badInst.Validate());

            var badLen = new CircuitConfig { MaxSourceLength = 10 };
            Assert.IsNotNull(badLen.Validate());

            var badSpeed = new CircuitConfig { PlaybackStepsPerSecond = 0 };
            Assert.IsNotNull(badSpeed.Validate());
        }
    }
}
