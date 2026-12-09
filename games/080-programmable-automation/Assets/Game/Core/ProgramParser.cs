using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>パース済みの 1 命令。</summary>
    public readonly struct Instruction
    {
        public Instruction(OpCode op, int lineNumber)
        {
            Op = op;
            LineNumber = lineNumber;
        }

        public OpCode Op { get; }
        public int LineNumber { get; }
    }

    /// <summary>DSL パース時の構文エラー。</summary>
    public sealed class ParseDiagnostic
    {
        public ParseDiagnostic(int botIndex, int lineNumber, string message)
        {
            BotIndex = botIndex;
            LineNumber = lineNumber;
            Message = message ?? throw new ArgumentNullException(nameof(message));
        }

        public int BotIndex { get; }
        public int LineNumber { get; }
        public string Message { get; }
    }

    /// <summary>1 台分のパース結果。</summary>
    public sealed class ParsedProgram
    {
        private readonly ReadOnlyCollection<Instruction> _instructions;
        private readonly ReadOnlyCollection<ParseDiagnostic> _diagnostics;

        public ParsedProgram(int botIndex, Instruction[] instructions, ParseDiagnostic[] diagnostics)
        {
            BotIndex = botIndex;
            _instructions = Array.AsReadOnly((Instruction[])(instructions ?? throw new ArgumentNullException(nameof(instructions))).Clone());
            _diagnostics = Array.AsReadOnly((ParseDiagnostic[])(diagnostics ?? throw new ArgumentNullException(nameof(diagnostics))).Clone());
        }

        public int BotIndex { get; }
        public IReadOnlyList<Instruction> Instructions => _instructions;
        public IReadOnlyList<ParseDiagnostic> Diagnostics => _diagnostics;
        public bool IsValid => _diagnostics.Count == 0;
    }

    /// <summary>行指向命令列 DSL パーサ。実行ロジックには依存しない。</summary>
    public static class ProgramParser
    {
        private static readonly char[] _separators = { ' ', '\t' };

        public static ParsedProgram Parse(int botIndex, string? source, AutomationRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }

            var instructions = new List<Instruction>();
            var diagnostics = new List<ParseDiagnostic>();

            var normalized = (source ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
            if (normalized.Length > rules.MaxSourceLength)
            {
                diagnostics.Add(new ParseDiagnostic(botIndex, 1, $"文字数が上限（{rules.MaxSourceLength}）を超えています。"));
                return new ParsedProgram(botIndex, Array.Empty<Instruction>(), diagnostics.ToArray());
            }

            var lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNumber = i + 1;
                var line = lines[i];
                int commentIndex = line.IndexOf('#');
                if (commentIndex >= 0)
                {
                    line = line.Substring(0, commentIndex);
                }

                line = line.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var tokens = line.Split(_separators, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length != 1)
                {
                    diagnostics.Add(new ParseDiagnostic(botIndex, lineNumber, $"1 行に 1 命令のみ記述してください（余剰トークン: {tokens[1]}）。"));
                    continue;
                }

                if (!TryParseOpCode(tokens[0], out var op))
                {
                    diagnostics.Add(new ParseDiagnostic(botIndex, lineNumber, $"不明な命令です: {tokens[0]}"));
                    continue;
                }

                instructions.Add(new Instruction(op, lineNumber));
                if (instructions.Count > rules.MaxInstructionsPerBot)
                {
                    diagnostics.Add(new ParseDiagnostic(botIndex, lineNumber, $"命令数が上限（{rules.MaxInstructionsPerBot}）を超えています。"));
                    break;
                }
            }

            return new ParsedProgram(botIndex, instructions.ToArray(), diagnostics.ToArray());
        }

        public static bool TryParseOpCode(string token, out OpCode op)
        {
            if (string.IsNullOrEmpty(token))
            {
                op = default;
                return false;
            }

            switch (token.ToUpperInvariant())
            {
                case "UP":
                case "U":
                    op = OpCode.Up;
                    return true;
                case "DOWN":
                case "D":
                    op = OpCode.Down;
                    return true;
                case "LEFT":
                case "L":
                    op = OpCode.Left;
                    return true;
                case "RIGHT":
                case "R":
                    op = OpCode.Right;
                    return true;
                case "GRAB":
                case "G":
                    op = OpCode.Grab;
                    return true;
                case "DROP":
                case "P":
                    op = OpCode.Drop;
                    return true;
                case "WAIT":
                case "W":
                    op = OpCode.Wait;
                    return true;
                case "SYNC":
                case "S":
                    op = OpCode.Sync;
                    return true;
                default:
                    op = default;
                    return false;
            }
        }
    }
}
