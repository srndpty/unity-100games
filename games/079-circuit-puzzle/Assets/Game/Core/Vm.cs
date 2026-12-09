using System;
using System.Collections.Generic;

namespace Game.Core
{
    public readonly struct StepResult
    {
        public StepResult(
            bool accepted,
            int executedPc,
            int sourceLine,
            OpCode executedOp,
            bool readIn0,
            bool readIn1,
            bool wroteOut,
            int outputValue,
            MachineState stateAfter)
        {
            Accepted = accepted;
            ExecutedPc = executedPc;
            SourceLine = sourceLine;
            ExecutedOp = executedOp;
            ReadIn0 = readIn0;
            ReadIn1 = readIn1;
            WroteOut = wroteOut;
            OutputValue = outputValue;
            StateAfter = stateAfter;
        }

        public bool Accepted { get; }
        public int ExecutedPc { get; }
        public int SourceLine { get; }
        public OpCode ExecutedOp { get; }
        public bool ReadIn0 { get; }
        public bool ReadIn1 { get; }
        public bool WroteOut { get; }
        public int OutputValue { get; }
        public MachineState StateAfter { get; }
    }

    /// <summary>
    /// 単一チップ VM 実行器。原文テキスト・UI・履歴を知らない。
    /// 毎ステップ命令の妥当性を検証し、無効命令では効果を起こさずに安全停止する。
    /// </summary>
    public sealed class Vm
    {
        private readonly ChipProgram _program;
        private readonly TestCase _testCase;
        private readonly int _stepLimit;
        private readonly List<int> _outputs = new();

        private int _pc;
        private int _acc;
        private int _dat;
        private int _in0Index;
        private int _in1Index;
        private int _lastOutput;
        private bool _hasLastOutput;
        private int _cycles;
        private HaltReason _halt;
        private int _faultLine;
        private int _expectedValue;
        private int _actualValue;

        public Vm(ChipProgram program, TestCase testCase, int stepLimit)
        {
            _program = program ?? throw new ArgumentNullException(nameof(program));
            _testCase = testCase ?? throw new ArgumentNullException(nameof(testCase));
            if (stepLimit <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stepLimit), "ステップ上限は 1 以上でなければなりません。");
            }

            _stepLimit = stepLimit;
        }

        public bool IsHalted => _halt != HaltReason.None;
        public int OutputCount => _outputs.Count;

        public int GetOutput(int index) => _outputs[index];

        public MachineState Snapshot() => new(
            _pc,
            _acc,
            _dat,
            _in0Index,
            _in1Index,
            _outputs.Count,
            _lastOutput,
            _hasLastOutput,
            _cycles,
            _halt,
            _faultLine,
            _expectedValue,
            _actualValue);

        public StepResult Step()
        {
            if (IsHalted)
            {
                return new StepResult(false, _pc, 0, OpCode.Nop, false, false, false, 0, Snapshot());
            }

            if (_program.Count == 0 || _pc < 0 || _pc >= _program.Count)
            {
                _halt = HaltReason.InvalidInstruction;
                _faultLine = 0;
                return new StepResult(true, _pc, 0, OpCode.Nop, false, false, false, 0, Snapshot());
            }

            var executedPc = _pc;
            var inst = _program[executedPc];

            if (!IsValidInstruction(inst, _program.Count))
            {
                _halt = HaltReason.InvalidInstruction;
                _faultLine = inst.SourceLine;
                return new StepResult(true, executedPc, inst.SourceLine, inst.Op, false, false, false, 0, Snapshot());
            }

            var readIn0 = false;
            var readIn1 = false;
            var wroteOut = false;
            var outputValue = 0;
            var nextPc = (executedPc + 1) % _program.Count;

            switch (inst.Op)
            {
                case OpCode.Nop:
                    break;

                case OpCode.Mov:
                    if (!TryRead(inst.Src, out var movVal, out readIn0, out readIn1))
                    {
                        _halt = HaltReason.InputExhausted;
                        _faultLine = inst.SourceLine;
                        return new StepResult(true, executedPc, inst.SourceLine, inst.Op, false, false, false, 0, Snapshot());
                    }

                    Write(inst.Dst, movVal, out wroteOut, out outputValue);
                    break;

                case OpCode.Add:
                    if (!TryRead(inst.Src, out var addVal, out readIn0, out readIn1))
                    {
                        _halt = HaltReason.InputExhausted;
                        _faultLine = inst.SourceLine;
                        return new StepResult(true, executedPc, inst.SourceLine, inst.Op, false, false, false, 0, Snapshot());
                    }

                    _acc = MachineSpec.Clamp(_acc + addVal);
                    break;

                case OpCode.Sub:
                    if (!TryRead(inst.Src, out var subVal, out readIn0, out readIn1))
                    {
                        _halt = HaltReason.InputExhausted;
                        _faultLine = inst.SourceLine;
                        return new StepResult(true, executedPc, inst.SourceLine, inst.Op, false, false, false, 0, Snapshot());
                    }

                    _acc = MachineSpec.Clamp(_acc - subVal);
                    break;

                case OpCode.Mul:
                    if (!TryRead(inst.Src, out var mulVal, out readIn0, out readIn1))
                    {
                        _halt = HaltReason.InputExhausted;
                        _faultLine = inst.SourceLine;
                        return new StepResult(true, executedPc, inst.SourceLine, inst.Op, false, false, false, 0, Snapshot());
                    }

                    _acc = MachineSpec.Clamp(_acc * mulVal);
                    break;

                case OpCode.Neg:
                    _acc = MachineSpec.Clamp(-_acc);
                    break;

                case OpCode.Swp:
                    var tmp = _acc;
                    _acc = _dat;
                    _dat = tmp;
                    break;

                case OpCode.Jmp:
                    nextPc = inst.JumpTarget;
                    break;

                case OpCode.Jez:
                    if (_acc == 0)
                    {
                        nextPc = inst.JumpTarget;
                    }

                    break;

                case OpCode.Jnz:
                    if (_acc != 0)
                    {
                        nextPc = inst.JumpTarget;
                    }

                    break;

                case OpCode.Jgz:
                    if (_acc > 0)
                    {
                        nextPc = inst.JumpTarget;
                    }

                    break;

                case OpCode.Jlz:
                    if (_acc < 0)
                    {
                        nextPc = inst.JumpTarget;
                    }

                    break;
            }

            _cycles++;
            _pc = nextPc;

            if (wroteOut)
            {
                var outIdx = _outputs.Count - 1;
                if (outIdx >= _testCase.ExpectedCount)
                {
                    _halt = HaltReason.OutputMismatch;
                    _faultLine = inst.SourceLine;
                    _expectedValue = 0;
                    _actualValue = outputValue;
                }
                else
                {
                    var expected = _testCase.GetExpected(outIdx);
                    if (outputValue != expected)
                    {
                        _halt = HaltReason.OutputMismatch;
                        _faultLine = inst.SourceLine;
                        _expectedValue = expected;
                        _actualValue = outputValue;
                    }
                    else if (_outputs.Count == _testCase.ExpectedCount)
                    {
                        _halt = HaltReason.Passed;
                    }
                }
            }

            if (_halt == HaltReason.None && _cycles >= _stepLimit)
            {
                _halt = HaltReason.StepLimit;
                _faultLine = inst.SourceLine;
            }

            return new StepResult(
                true,
                executedPc,
                inst.SourceLine,
                inst.Op,
                readIn0,
                readIn1,
                wroteOut,
                outputValue,
                Snapshot());
        }

        private static bool IsValidInstruction(Instruction inst, int programLength)
        {
            switch (inst.Op)
            {
                case OpCode.Nop:
                case OpCode.Neg:
                case OpCode.Swp:
                    return inst.Src.Kind == OperandKind.None && inst.Dst.Kind == OperandKind.None;

                case OpCode.Mov:
                    return inst.Src.IsReadable && inst.Dst.IsWritable;

                case OpCode.Add:
                case OpCode.Sub:
                case OpCode.Mul:
                    return inst.Src.IsReadable && inst.Dst.Kind == OperandKind.None;

                case OpCode.Jmp:
                case OpCode.Jez:
                case OpCode.Jnz:
                case OpCode.Jgz:
                case OpCode.Jlz:
                    return inst.Src.Kind == OperandKind.None &&
                           inst.Dst.Kind == OperandKind.None &&
                           inst.JumpTarget >= 0 &&
                           inst.JumpTarget < programLength;

                default:
                    return false;
            }
        }

        private bool TryRead(Operand operand, out int value, out bool readIn0, out bool readIn1)
        {
            readIn0 = false;
            readIn1 = false;

            switch (operand.Kind)
            {
                case OperandKind.Literal:
                    value = operand.Literal;
                    return true;
                case OperandKind.Acc:
                    value = _acc;
                    return true;
                case OperandKind.Dat:
                    value = _dat;
                    return true;
                case OperandKind.In0:
                    if (_in0Index >= _testCase.In0Count)
                    {
                        value = 0;
                        return false;
                    }

                    value = _testCase.GetIn0(_in0Index);
                    _in0Index++;
                    readIn0 = true;
                    return true;
                case OperandKind.In1:
                    if (_in1Index >= _testCase.In1Count)
                    {
                        value = 0;
                        return false;
                    }

                    value = _testCase.GetIn1(_in1Index);
                    _in1Index++;
                    readIn1 = true;
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        private void Write(Operand dst, int value, out bool wroteOut, out int outputValue)
        {
            wroteOut = false;
            outputValue = 0;
            var clamped = MachineSpec.Clamp(value);

            switch (dst.Kind)
            {
                case OperandKind.Acc:
                    _acc = clamped;
                    break;
                case OperandKind.Dat:
                    _dat = clamped;
                    break;
                case OperandKind.Out:
                    _outputs.Add(clamped);
                    _lastOutput = clamped;
                    _hasLastOutput = true;
                    wroteOut = true;
                    outputValue = clamped;
                    break;
            }
        }
    }
}
