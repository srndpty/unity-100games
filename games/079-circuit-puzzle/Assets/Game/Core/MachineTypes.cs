using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>単一チップの固定仕様。</summary>
    public static class MachineSpec
    {
        public const int MinValue = -999;
        public const int MaxValue = 999;
        public const int DefaultMaxInstructions = 16;
        public const int DefaultStepLimit = 2000;
        public const int DefaultMaxSourceLength = 1000;

        public static int Clamp(int value)
        {
            if (value < MinValue)
            {
                return MinValue;
            }

            if (value > MaxValue)
            {
                return MaxValue;
            }

            return value;
        }

        public static bool IsInRange(int value) => value >= MinValue && value <= MaxValue;
    }

    public enum OpCode
    {
        Nop = 0,
        Mov = 1,
        Add = 2,
        Sub = 3,
        Mul = 4,
        Neg = 5,
        Swp = 6,
        Jmp = 7,
        Jez = 8,
        Jnz = 9,
        Jgz = 10,
        Jlz = 11,
    }

    public enum OperandKind
    {
        None = 0,
        Literal = 1,
        Acc = 2,
        Dat = 3,
        In0 = 4,
        In1 = 5,
        Out = 6,
    }

    public readonly struct Operand : IEquatable<Operand>
    {
        public Operand(OperandKind kind, int literal = 0)
        {
            Kind = kind;
            Literal = literal;
        }

        public OperandKind Kind { get; }
        public int Literal { get; }

        public static Operand None => new(OperandKind.None);
        public static Operand Acc => new(OperandKind.Acc);
        public static Operand Dat => new(OperandKind.Dat);
        public static Operand In0 => new(OperandKind.In0);
        public static Operand In1 => new(OperandKind.In1);
        public static Operand Out => new(OperandKind.Out);
        public static Operand FromLiteral(int value) => new(OperandKind.Literal, value);

        public bool IsReadable =>
            Kind == OperandKind.Acc ||
            Kind == OperandKind.Dat ||
            Kind == OperandKind.In0 ||
            Kind == OperandKind.In1 ||
            (Kind == OperandKind.Literal && MachineSpec.IsInRange(Literal));

        public bool IsWritable =>
            Kind == OperandKind.Acc ||
            Kind == OperandKind.Dat ||
            Kind == OperandKind.Out;

        public bool Equals(Operand other) => Kind == other.Kind && Literal == other.Literal;

        public override bool Equals(object? obj) => obj is Operand other && Equals(other);

        public override int GetHashCode() => HashCode.Combine((int)Kind, Literal);

        public static bool operator ==(Operand left, Operand right) => left.Equals(right);

        public static bool operator !=(Operand left, Operand right) => !left.Equals(right);
    }

    public readonly struct Instruction : IEquatable<Instruction>
    {
        public Instruction(OpCode op, Operand src, Operand dst, int jumpTarget, int sourceLine)
        {
            Op = op;
            Src = src;
            Dst = dst;
            JumpTarget = jumpTarget;
            SourceLine = sourceLine;
        }

        public OpCode Op { get; }
        public Operand Src { get; }
        public Operand Dst { get; }
        public int JumpTarget { get; }
        public int SourceLine { get; }

        public bool Equals(Instruction other) =>
            Op == other.Op &&
            Src == other.Src &&
            Dst == other.Dst &&
            JumpTarget == other.JumpTarget &&
            SourceLine == other.SourceLine;

        public override bool Equals(object? obj) => obj is Instruction other && Equals(other);

        public override int GetHashCode() => HashCode.Combine((int)Op, Src, Dst, JumpTarget, SourceLine);

        public static bool operator ==(Instruction left, Instruction right) => left.Equals(right);

        public static bool operator !=(Instruction left, Instruction right) => !left.Equals(right);
    }

    /// <summary>アセンブル済みの命令列。原文テキストを知らない。</summary>
    public sealed class ChipProgram
    {
        private readonly Instruction[] _instructions;

        public ChipProgram(Instruction[] instructions)
        {
            if (instructions == null)
            {
                throw new ArgumentNullException(nameof(instructions));
            }

            _instructions = new Instruction[instructions.Length];
            Array.Copy(instructions, _instructions, instructions.Length);
        }

        public int Count => _instructions.Length;

        public Instruction this[int index] => _instructions[index];

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(_instructions.Length);
            for (int i = 0; i < _instructions.Length; i++)
            {
                var inst = _instructions[i];
                hash.Mix((int)inst.Op);
                hash.Mix((int)inst.Src.Kind);
                hash.Mix(inst.Src.Literal);
                hash.Mix((int)inst.Dst.Kind);
                hash.Mix(inst.Dst.Literal);
                hash.Mix(inst.JumpTarget);
                hash.Mix(inst.SourceLine);
            }

            return hash.Value;
        }
    }

    public enum HaltReason
    {
        None = 0,
        Passed = 1,
        OutputMismatch = 2,
        InputExhausted = 3,
        StepLimit = 4,
        InvalidInstruction = 5,
    }

    public readonly struct MachineState : IEquatable<MachineState>
    {
        public MachineState(
            int pc,
            int acc,
            int dat,
            int in0Index,
            int in1Index,
            int outputCount,
            int lastOutput,
            bool hasLastOutput,
            int cycles,
            HaltReason halt,
            int faultLine,
            int expectedValue,
            int actualValue)
        {
            Pc = pc;
            Acc = acc;
            Dat = dat;
            In0Index = in0Index;
            In1Index = in1Index;
            OutputCount = outputCount;
            LastOutput = lastOutput;
            HasLastOutput = hasLastOutput;
            Cycles = cycles;
            Halt = halt;
            FaultLine = faultLine;
            ExpectedValue = expectedValue;
            ActualValue = actualValue;
        }

        public int Pc { get; }
        public int Acc { get; }
        public int Dat { get; }
        public int In0Index { get; }
        public int In1Index { get; }
        public int OutputCount { get; }
        public int LastOutput { get; }
        public bool HasLastOutput { get; }
        public int Cycles { get; }
        public HaltReason Halt { get; }
        public int FaultLine { get; }
        public int ExpectedValue { get; }
        public int ActualValue { get; }

        public bool IsHalted => Halt != HaltReason.None;

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(Pc);
            hash.Mix(Acc);
            hash.Mix(Dat);
            hash.Mix(In0Index);
            hash.Mix(In1Index);
            hash.Mix(OutputCount);
            hash.Mix(LastOutput);
            hash.Mix(HasLastOutput);
            hash.Mix(Cycles);
            hash.Mix((int)Halt);
            hash.Mix(FaultLine);
            hash.Mix(ExpectedValue);
            hash.Mix(ActualValue);
            return hash.Value;
        }

        public bool Equals(MachineState other) =>
            Pc == other.Pc &&
            Acc == other.Acc &&
            Dat == other.Dat &&
            In0Index == other.In0Index &&
            In1Index == other.In1Index &&
            OutputCount == other.OutputCount &&
            LastOutput == other.LastOutput &&
            HasLastOutput == other.HasLastOutput &&
            Cycles == other.Cycles &&
            Halt == other.Halt &&
            FaultLine == other.FaultLine &&
            ExpectedValue == other.ExpectedValue &&
            ActualValue == other.ActualValue;

        public override bool Equals(object? obj) => obj is MachineState other && Equals(other);

        public override int GetHashCode() => unchecked((int)ComputeHash());

        public static bool operator ==(MachineState left, MachineState right) => left.Equals(right);

        public static bool operator !=(MachineState left, MachineState right) => !left.Equals(right);
    }
}
