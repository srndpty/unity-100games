using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.Core
{
    public enum DiagnosticKind
    {
        SourceTooLong = 1,
        NonAsciiCharacter = 2,
        InvalidLabel = 3,
        DuplicateLabel = 4,
        UnknownOpcode = 5,
        WrongOperandCount = 6,
        InvalidOperand = 7,
        LiteralOutOfRange = 8,
        UndefinedLabel = 9,
        TooManyInstructions = 10,
        EmptyProgram = 11,
    }

    public readonly struct Diagnostic : IEquatable<Diagnostic>
    {
        public Diagnostic(int line, int column, DiagnosticKind kind, string message)
        {
            Line = line;
            Column = column;
            Kind = kind;
            Message = message ?? string.Empty;
        }

        public int Line { get; }
        public int Column { get; }
        public DiagnosticKind Kind { get; }
        public string Message { get; }

        public bool Equals(Diagnostic other) =>
            Line == other.Line &&
            Column == other.Column &&
            Kind == other.Kind &&
            string.Equals(Message, other.Message, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is Diagnostic other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Line, Column, (int)Kind, Message);

        public static bool operator ==(Diagnostic left, Diagnostic right) => left.Equals(right);

        public static bool operator !=(Diagnostic left, Diagnostic right) => !left.Equals(right);
    }

    public sealed class AssembleResult
    {
        private readonly Diagnostic[] _diagnostics;

        public AssembleResult(ChipProgram? program, Diagnostic[] diagnostics)
        {
            Program = program;
            _diagnostics = new Diagnostic[diagnostics.Length];
            Array.Copy(diagnostics, _diagnostics, diagnostics.Length);
        }

        public bool IsSuccess => Program != null && _diagnostics.Length == 0;
        public ChipProgram? Program { get; }
        public int DiagnosticCount => _diagnostics.Length;

        public Diagnostic GetDiagnostic(int index) => _diagnostics[index];
    }

    /// <summary>アセンブリ原文を <see cref="ChipProgram"/> に変換する。実行器を知らない。</summary>
    public static class Assembler
    {
        private static readonly HashSet<string> _reservedWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "nop", "mov", "add", "sub", "mul", "neg", "swp",
            "jmp", "jez", "jnz", "jgz", "jlz",
            "acc", "dat", "in0", "in1", "out",
        };

        private sealed class PendingInstruction
        {
            public OpCode Op;
            public Operand Src;
            public Operand Dst;
            public string? JumpLabel;
            public int JumpLabelColumn;
            public int SourceLine;
        }

        private readonly struct Token
        {
            public Token(string text, int column)
            {
                Text = text;
                Column = column;
            }

            public string Text { get; }
            public int Column { get; }
        }

        public static AssembleResult Assemble(
            string source,
            int maxInstructions = MachineSpec.DefaultMaxInstructions,
            int maxSourceLength = MachineSpec.DefaultMaxSourceLength)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            var diagnostics = new List<Diagnostic>();

            if (source.Length > maxSourceLength)
            {
                diagnostics.Add(new Diagnostic(
                    1,
                    1,
                    DiagnosticKind.SourceTooLong,
                    $"原文は {maxSourceLength} 文字以内にしてください（現在 {source.Length} 文字）。"));
                return new AssembleResult(null, diagnostics.ToArray());
            }

            // ASCII チェック（改行・タブ以外の制御文字および 128 以上を拒否）
            CheckAscii(source, diagnostics);
            if (diagnostics.Count > 0)
            {
                return new AssembleResult(null, diagnostics.ToArray());
            }

            var lines = SplitLines(source);
            var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var pending = new List<PendingInstruction>();

            for (int i = 0; i < lines.Count; i++)
            {
                var lineNo = i + 1;
                var rawLine = lines[i];

                // コメント除去
                var commentIdx = rawLine.IndexOf('#');
                var codePart = commentIdx >= 0 ? rawLine.Substring(0, commentIdx) : rawLine;

                // ラベル解析
                var colonIdx = codePart.IndexOf(':');
                var restStart = 0;
                if (colonIdx >= 0)
                {
                    var labelRaw = codePart.Substring(0, colonIdx);
                    var labelTrimmed = labelRaw.Trim();
                    var labelCol = FindFirstNonWhitespace(labelRaw) + 1;

                    if (!IsValidLabelName(labelTrimmed))
                    {
                        diagnostics.Add(new Diagnostic(
                            lineNo,
                            labelCol,
                            DiagnosticKind.InvalidLabel,
                            $"ラベル名 '{labelTrimmed}' は無効です（英字または _ で始まる識別子で予約語以外）。"));
                    }
                    else if (labels.ContainsKey(labelTrimmed))
                    {
                        diagnostics.Add(new Diagnostic(
                            lineNo,
                            labelCol,
                            DiagnosticKind.DuplicateLabel,
                            $"ラベル '{labelTrimmed}' が重複しています。"));
                    }
                    else
                    {
                        labels[labelTrimmed] = pending.Count;
                    }

                    restStart = colonIdx + 1;
                }

                var rest = codePart.Substring(restStart);
                var extraColon = rest.IndexOf(':');
                if (extraColon >= 0)
                {
                    var extraCol = restStart + extraColon + 1;
                    diagnostics.Add(new Diagnostic(
                        lineNo,
                        extraCol,
                        DiagnosticKind.InvalidLabel,
                        "1 行に複数のラベルは書けません。"));
                    continue;
                }

                var tokens = Tokenize(rest, restStart);
                if (tokens.Count == 0)
                {
                    continue;
                }

                ParseInstruction(lineNo, tokens, pending, diagnostics);
            }

            if (pending.Count == 0)
            {
                if (diagnostics.Count == 0)
                {
                    diagnostics.Add(new Diagnostic(
                        1,
                        1,
                        DiagnosticKind.EmptyProgram,
                        "命令が 1 つもありません。"));
                }

                return new AssembleResult(null, diagnostics.ToArray());
            }

            if (pending.Count > maxInstructions)
            {
                var overLine = pending[maxInstructions].SourceLine;
                diagnostics.Add(new Diagnostic(
                    overLine,
                    1,
                    DiagnosticKind.TooManyInstructions,
                    $"命令数が上限（{maxInstructions} 命令）を超えています（現在 {pending.Count} 命令）。"));
            }

            var instructions = new Instruction[pending.Count];
            for (int i = 0; i < pending.Count; i++)
            {
                var p = pending[i];
                var target = 0;
                if (p.JumpLabel != null)
                {
                    if (!labels.TryGetValue(p.JumpLabel, out var rawTarget))
                    {
                        diagnostics.Add(new Diagnostic(
                            p.SourceLine,
                            p.JumpLabelColumn,
                            DiagnosticKind.UndefinedLabel,
                            $"ラベル '{p.JumpLabel}' が定義されていません。"));
                    }
                    else
                    {
                        // 末尾の単独ラベルは先頭（PC = 0）を指す
                        target = rawTarget >= pending.Count ? 0 : rawTarget;
                    }
                }

                instructions[i] = new Instruction(p.Op, p.Src, p.Dst, target, p.SourceLine);
            }

            if (diagnostics.Count > 0)
            {
                return new AssembleResult(null, diagnostics.ToArray());
            }

            return new AssembleResult(new ChipProgram(instructions), Array.Empty<Diagnostic>());
        }

        private static void CheckAscii(string source, List<Diagnostic> diagnostics)
        {
            var line = 1;
            var col = 1;
            for (int i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\r')
                {
                    if (i + 1 < source.Length && source[i + 1] == '\n')
                    {
                        i++;
                    }

                    line++;
                    col = 1;
                    continue;
                }

                if (c == '\n')
                {
                    line++;
                    col = 1;
                    continue;
                }

                if (c != '\t' && (c < 0x20 || c > 0x7E))
                {
                    diagnostics.Add(new Diagnostic(
                        line,
                        col,
                        DiagnosticKind.NonAsciiCharacter,
                        "ASCII 以外の文字または制御文字は使用できません。"));
                }

                col++;
            }
        }

        private static List<string> SplitLines(string source)
        {
            var result = new List<string>();
            var start = 0;
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i] == '\r')
                {
                    result.Add(source.Substring(start, i - start));
                    if (i + 1 < source.Length && source[i + 1] == '\n')
                    {
                        i++;
                    }

                    start = i + 1;
                }
                else if (source[i] == '\n')
                {
                    result.Add(source.Substring(start, i - start));
                    start = i + 1;
                }
            }

            result.Add(source.Substring(start));
            return result;
        }

        private static int FindFirstNonWhitespace(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != ' ' && text[i] != '\t')
                {
                    return i;
                }
            }

            return 0;
        }

        private static bool IsValidLabelName(string name)
        {
            if (name.Length == 0 || _reservedWords.Contains(name))
            {
                return false;
            }

            var first = name[0];
            if (!IsAsciiLetter(first) && first != '_')
            {
                return false;
            }

            for (int i = 1; i < name.Length; i++)
            {
                var c = name[i];
                if (!IsAsciiLetter(c) && !IsAsciiDigit(c) && c != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

        private static List<Token> Tokenize(string text, int baseOffset)
        {
            var tokens = new List<Token>();
            var i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == ','))
                {
                    i++;
                }

                if (i >= text.Length)
                {
                    break;
                }

                var start = i;
                while (i < text.Length && text[i] != ' ' && text[i] != '\t' && text[i] != ',')
                {
                    i++;
                }

                tokens.Add(new Token(text.Substring(start, i - start), baseOffset + start + 1));
            }

            return tokens;
        }

        private static void ParseInstruction(
            int lineNo,
            List<Token> tokens,
            List<PendingInstruction> pending,
            List<Diagnostic> diagnostics)
        {
            var opToken = tokens[0];
            if (!TryParseOpCode(opToken.Text, out var op))
            {
                diagnostics.Add(new Diagnostic(
                    lineNo,
                    opToken.Column,
                    DiagnosticKind.UnknownOpcode,
                    $"未知の命令 '{opToken.Text}' です。"));
                return;
            }

            var expectedArgs = GetExpectedArgCount(op);
            var actualArgs = tokens.Count - 1;
            if (actualArgs != expectedArgs)
            {
                diagnostics.Add(new Diagnostic(
                    lineNo,
                    opToken.Column,
                    DiagnosticKind.WrongOperandCount,
                    $"命令 '{opToken.Text}' は引数が {expectedArgs} 個必要です（実際: {actualArgs} 個）。"));
                return;
            }

            switch (op)
            {
                case OpCode.Nop:
                case OpCode.Neg:
                case OpCode.Swp:
                    pending.Add(new PendingInstruction
                    {
                        Op = op,
                        Src = Operand.None,
                        Dst = Operand.None,
                        SourceLine = lineNo,
                    });
                    return;

                case OpCode.Mov:
                    var srcOk = TryParseReadableOperand(lineNo, tokens[1], diagnostics, out var movSrc);
                    var dstOk = TryParseWritableOperand(lineNo, tokens[2], diagnostics, out var movDst);
                    if (srcOk && dstOk)
                    {
                        pending.Add(new PendingInstruction
                        {
                            Op = OpCode.Mov,
                            Src = movSrc,
                            Dst = movDst,
                            SourceLine = lineNo,
                        });
                    }

                    return;

                case OpCode.Add:
                case OpCode.Sub:
                case OpCode.Mul:
                    if (TryParseReadableOperand(lineNo, tokens[1], diagnostics, out var aluSrc))
                    {
                        pending.Add(new PendingInstruction
                        {
                            Op = op,
                            Src = aluSrc,
                            Dst = Operand.None,
                            SourceLine = lineNo,
                        });
                    }

                    return;

                case OpCode.Jmp:
                case OpCode.Jez:
                case OpCode.Jnz:
                case OpCode.Jgz:
                case OpCode.Jlz:
                    var labelToken = tokens[1];
                    if (!IsValidLabelName(labelToken.Text))
                    {
                        diagnostics.Add(new Diagnostic(
                            lineNo,
                            labelToken.Column,
                            DiagnosticKind.InvalidOperand,
                            $"飛び先ラベル '{labelToken.Text}' の名前が無効です。"));
                        return;
                    }

                    pending.Add(new PendingInstruction
                    {
                        Op = op,
                        Src = Operand.None,
                        Dst = Operand.None,
                        JumpLabel = labelToken.Text,
                        JumpLabelColumn = labelToken.Column,
                        SourceLine = lineNo,
                    });
                    return;
            }
        }

        private static bool TryParseOpCode(string text, out OpCode op)
        {
            if (string.Equals(text, "nop", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Nop; return true; }
            if (string.Equals(text, "mov", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Mov; return true; }
            if (string.Equals(text, "add", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Add; return true; }
            if (string.Equals(text, "sub", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Sub; return true; }
            if (string.Equals(text, "mul", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Mul; return true; }
            if (string.Equals(text, "neg", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Neg; return true; }
            if (string.Equals(text, "swp", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Swp; return true; }
            if (string.Equals(text, "jmp", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Jmp; return true; }
            if (string.Equals(text, "jez", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Jez; return true; }
            if (string.Equals(text, "jnz", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Jnz; return true; }
            if (string.Equals(text, "jgz", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Jgz; return true; }
            if (string.Equals(text, "jlz", StringComparison.OrdinalIgnoreCase)) { op = OpCode.Jlz; return true; }
            op = OpCode.Nop;
            return false;
        }

        private static int GetExpectedArgCount(OpCode op)
        {
            switch (op)
            {
                case OpCode.Nop:
                case OpCode.Neg:
                case OpCode.Swp:
                    return 0;
                case OpCode.Mov:
                    return 2;
                default:
                    return 1;
            }
        }

        private static bool TryParseReadableOperand(
            int lineNo,
            Token token,
            List<Diagnostic> diagnostics,
            out Operand operand)
        {
            if (string.Equals(token.Text, "acc", StringComparison.OrdinalIgnoreCase)) { operand = Operand.Acc; return true; }
            if (string.Equals(token.Text, "dat", StringComparison.OrdinalIgnoreCase)) { operand = Operand.Dat; return true; }
            if (string.Equals(token.Text, "in0", StringComparison.OrdinalIgnoreCase)) { operand = Operand.In0; return true; }
            if (string.Equals(token.Text, "in1", StringComparison.OrdinalIgnoreCase)) { operand = Operand.In1; return true; }

            if (string.Equals(token.Text, "out", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new Diagnostic(
                    lineNo,
                    token.Column,
                    DiagnosticKind.InvalidOperand,
                    "出力ポート 'out' から読むことはできません。"));
                operand = Operand.None;
                return false;
            }

            if (LooksLikeInteger(token.Text))
            {
                if (!int.TryParse(token.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var val) ||
                    !MachineSpec.IsInRange(val))
                {
                    diagnostics.Add(new Diagnostic(
                        lineNo,
                        token.Column,
                        DiagnosticKind.LiteralOutOfRange,
                        $"リテラル '{token.Text}' は {MachineSpec.MinValue}〜{MachineSpec.MaxValue} の範囲外です。"));
                    operand = Operand.None;
                    return false;
                }

                operand = Operand.FromLiteral(val);
                return true;
            }

            diagnostics.Add(new Diagnostic(
                lineNo,
                token.Column,
                DiagnosticKind.InvalidOperand,
                $"読み取りオペランド '{token.Text}' は無効です（acc/dat/in0/in1 または整数）。"));
            operand = Operand.None;
            return false;
        }

        private static bool TryParseWritableOperand(
            int lineNo,
            Token token,
            List<Diagnostic> diagnostics,
            out Operand operand)
        {
            if (string.Equals(token.Text, "acc", StringComparison.OrdinalIgnoreCase)) { operand = Operand.Acc; return true; }
            if (string.Equals(token.Text, "dat", StringComparison.OrdinalIgnoreCase)) { operand = Operand.Dat; return true; }
            if (string.Equals(token.Text, "out", StringComparison.OrdinalIgnoreCase)) { operand = Operand.Out; return true; }

            diagnostics.Add(new Diagnostic(
                lineNo,
                token.Column,
                DiagnosticKind.InvalidOperand,
                $"書き込み先 '{token.Text}' は無効です（acc/dat/out のみ指定できます）。"));
            operand = Operand.None;
            return false;
        }

        private static bool LooksLikeInteger(string text)
        {
            if (text.Length == 0)
            {
                return false;
            }

            var start = 0;
            if (text[0] == '-' || text[0] == '+')
            {
                if (text.Length == 1)
                {
                    return false;
                }

                start = 1;
            }

            for (int i = start; i < text.Length; i++)
            {
                if (!IsAsciiDigit(text[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
