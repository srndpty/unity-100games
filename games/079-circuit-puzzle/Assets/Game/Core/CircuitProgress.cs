using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SaveText;
using TileMotion;

namespace Game.Core
{
    public sealed class PuzzleProgress
    {
        public PuzzleProgress(string source, bool solved, string bestSource, int bestCycles, int bestSize)
        {
            Source = source ?? string.Empty;
            Solved = solved;
            BestSource = bestSource ?? string.Empty;
            BestCycles = bestCycles;
            BestSize = bestSize;
        }

        public string Source { get; }
        public bool Solved { get; }
        public string BestSource { get; }
        public int BestCycles { get; }
        public int BestSize { get; }

        public PuzzleProgress WithSource(string source) =>
            new(source, Solved, BestSource, BestCycles, BestSize);

        public PuzzleProgress WithPass(string source, int totalCycles, int instructionCount)
        {
            if (!Solved ||
                totalCycles < BestCycles ||
                (totalCycles == BestCycles && instructionCount < BestSize))
            {
                return new PuzzleProgress(source, true, source, totalCycles, instructionCount);
            }

            return new PuzzleProgress(source, true, BestSource, BestCycles, BestSize);
        }
    }

    /// <summary>10 問の進捗（編集原文・クリア・最良解とスコア・順番解放）。</summary>
    public sealed class CircuitProgress
    {
        private readonly PuzzleProgress[] _entries;

        public CircuitProgress(int puzzleCount)
        {
            if (puzzleCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(puzzleCount));
            }

            _entries = new PuzzleProgress[puzzleCount];
            for (int i = 0; i < puzzleCount; i++)
            {
                _entries[i] = new PuzzleProgress(string.Empty, false, string.Empty, 0, 0);
            }
        }

        private CircuitProgress(PuzzleProgress[] entries)
        {
            _entries = entries;
        }

        public int Count => _entries.Length;

        public PuzzleProgress Get(int puzzleIndex) => _entries[puzzleIndex];

        public bool IsUnlocked(int puzzleIndex)
        {
            if (puzzleIndex < 0 || puzzleIndex >= _entries.Length)
            {
                return false;
            }

            return puzzleIndex == 0 || _entries[puzzleIndex - 1].Solved;
        }

        public int SolvedCount
        {
            get
            {
                var count = 0;
                for (int i = 0; i < _entries.Length; i++)
                {
                    if (_entries[i].Solved)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool AllSolved => SolvedCount == _entries.Length;

        public void SetSource(int puzzleIndex, string source)
        {
            _entries[puzzleIndex] = _entries[puzzleIndex].WithSource(source ?? string.Empty);
        }

        public void RecordPass(int puzzleIndex, string source, int totalCycles, int instructionCount)
        {
            _entries[puzzleIndex] = _entries[puzzleIndex].WithPass(source, totalCycles, instructionCount);
        }

        public CircuitProgress Clone()
        {
            var copy = new PuzzleProgress[_entries.Length];
            Array.Copy(_entries, copy, _entries.Length);
            return new CircuitProgress(copy);
        }

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(_entries.Length);
            for (int i = 0; i < _entries.Length; i++)
            {
                var e = _entries[i];
                hash.Mix(e.Solved);
                hash.Mix(e.BestCycles);
                hash.Mix(e.BestSize);
                MixString(ref hash, e.Source);
                MixString(ref hash, e.BestSource);
            }

            return hash.Value;
        }

        private static void MixString(ref StateHash hash, string text)
        {
            hash.Mix(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                hash.Mix(text[i]);
            }
        }
    }

    /// <summary>
    /// <see cref="SaveLines"/> で進捗を読み書きする。
    /// 読み込み時に最良解を再アセンブル・再検証してスコアと解放順序の整合性を保証する。
    /// </summary>
    public static class ProgressCodec
    {
        public const string SaveKind = "circuit-puzzle-save";
        public const int SaveVersion = 1;

        // 読み込める最も大きい書き方の文字数。1 行ごとに改行を CRLF の 2 文字、原文の 1 文字を最も長い \uXXXX の 6 文字と数える
        private const int HeaderChars = 59; // kind（26）・version（11）・fingerprint（22）
        private const int ChecksumChars = 19;
        private const int PuzzleChars = 65; // p0.src・solved（1 桁）・best_src・cycles（5 桁）・size（2 桁）。問題の番号は 1 桁
        private const int CharsPerSource = CircuitConfig.MaxSourceLengthLimit * 6;
        private const int MaxChars = HeaderChars + ChecksumChars + (PuzzleCatalog.PuzzleCount * (PuzzleChars + (2 * CharsPerSource)));

        /// <summary>
        /// セーブのファイルの上限（バイト）。設定の上限いっぱいの原文と最良の解を、読み込める最も大きい文字コード（UTF-32 と BOM）で書いても収まる。
        /// 設定を変える前のセーブも大きさではなく指紋で拒否できるよう、今の設定ではなく設定の上限から決める。定数なので、桁あふれはコンパイルで止まる。
        /// </summary>
        public const int MaxFileBytes = (MaxChars * 4) + 4;

        public static string Encode(CircuitProgress progress, CircuitRules rules, PuzzleCatalog catalog)
        {
            if (progress == null) { throw new ArgumentNullException(nameof(progress)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (catalog == null) { throw new ArgumentNullException(nameof(catalog)); }

            var fingerprint = rules.ComputeFingerprint(catalog);
            var sb = new StringBuilder();
            sb.Append(SaveLines.Header(SaveKind, SaveVersion, fingerprint));

            for (int i = 0; i < progress.Count; i++)
            {
                var e = progress.Get(i);
                var prefix = "p" + i.ToString(CultureInfo.InvariantCulture);
                sb.Append(SaveLines.Line(prefix + ".src", EscapeSource(e.Source)));
                sb.Append(SaveLines.Line(prefix + ".solved", SaveLines.Num(e.Solved ? 1 : 0)));
                sb.Append(SaveLines.Line(prefix + ".best_src", EscapeSource(e.BestSource)));
                sb.Append(SaveLines.Line(prefix + ".cycles", SaveLines.Num(e.BestCycles)));
                sb.Append(SaveLines.Line(prefix + ".size", SaveLines.Num(e.BestSize)));
            }

            return SaveLines.Sign(sb.ToString());
        }

        public static bool TryDecode(
            string? raw,
            CircuitRules rules,
            PuzzleCatalog catalog,
            out CircuitProgress? progress,
            out SaveError? error)
        {
            progress = null;
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (catalog == null) { throw new ArgumentNullException(nameof(catalog)); }

            var fingerprint = rules.ComputeFingerprint(catalog);
            if (!SaveLines.TryOpen(raw, SaveKind, SaveVersion, fingerprint, out var map, out error))
            {
                return false;
            }

            var expectedKeys = 3 + catalog.Count * 5;
            if (map.Count != expectedKeys)
            {
                return SaveLines.Fail(SaveErrorKind.Invalid, "セーブの項目数が一致しません。", out error);
            }

            var result = new CircuitProgress(catalog.Count);
            var prevSolved = true;

            for (int i = 0; i < catalog.Count; i++)
            {
                var prefix = "p" + i.ToString(CultureInfo.InvariantCulture);

                if (!SaveLines.TryString(map, prefix + ".src", out var srcEsc, out error) ||
                    !TryUnescapeSource(srcEsc, rules.MaxSourceLength, out var src, out error))
                {
                    return false;
                }

                if (!SaveLines.TryInt(map, prefix + ".solved", 0, 1, out var solvedInt, out error))
                {
                    return false;
                }

                if (!SaveLines.TryString(map, prefix + ".best_src", out var bestSrcEsc, out error) ||
                    !TryUnescapeSource(bestSrcEsc, rules.MaxSourceLength, out var bestSrc, out error))
                {
                    return false;
                }

                if (!SaveLines.TryInt(map, prefix + ".cycles", 0, rules.StepLimit * PuzzleCatalog.CasesPerPuzzle, out var bestCycles, out error))
                {
                    return false;
                }

                if (!SaveLines.TryInt(map, prefix + ".size", 0, rules.MaxInstructions, out var bestSize, out error))
                {
                    return false;
                }

                var solved = solvedInt == 1;
                if (solved && !prevSolved)
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {i + 1} が未解放のままクリア済みになっています。", out error);
                }

                result.SetSource(i, src);

                if (solved)
                {
                    var assembled = Assembler.Assemble(bestSrc, rules.MaxInstructions, rules.MaxSourceLength);
                    if (!assembled.IsSuccess || assembled.Program == null)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {i + 1} の最良解がアセンブルできません。", out error);
                    }

                    var verified = Verifier.VerifyAll(assembled.Program, catalog.GetPuzzle(i), rules.StepLimit);
                    if (!verified.AllPassed)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {i + 1} の最良解が検証に合格しません。", out error);
                    }

                    if (verified.TotalCycles != bestCycles || verified.InstructionCount != bestSize)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {i + 1} の保存スコアが最良解の再検証結果と一致しません。", out error);
                    }

                    result.RecordPass(i, bestSrc, bestCycles, bestSize);
                    result.SetSource(i, src);
                }
                else
                {
                    if (bestSrc.Length != 0 || bestCycles != 0 || bestSize != 0)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"未クリアの問題 {i + 1} にスコアが残っています。", out error);
                    }
                }

                prevSolved = solved;
            }

            progress = result;
            error = null;
            return true;
        }

        private static string EscapeSource(string source)
        {
            var sb = new StringBuilder(source.Length);
            for (int i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\\')
                {
                    sb.Append("\\\\");
                }
                else if (c == '\n')
                {
                    sb.Append("\\n");
                }
                else if (c == '\r')
                {
                    sb.Append("\\r");
                }
                else if (c == '\t')
                {
                    sb.Append("\\t");
                }
                else if (c < 0x20 || c > 0x7E)
                {
                    sb.Append("\\u");
                    sb.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static bool TryUnescapeSource(string escaped, int maxLength, out string source, out SaveError? error)
        {
            var sb = new StringBuilder(escaped.Length);
            for (int i = 0; i < escaped.Length; i++)
            {
                var c = escaped[i];
                if (c == '\\')
                {
                    if (i + 1 >= escaped.Length)
                    {
                        source = string.Empty;
                        return SaveLines.Fail(SaveErrorKind.Syntax, "ソースのエスケープが途中で終わっています。", out error);
                    }

                    i++;
                    var next = escaped[i];
                    switch (next)
                    {
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 >= escaped.Length)
                            {
                                source = string.Empty;
                                return SaveLines.Fail(SaveErrorKind.Syntax, "Unicode エスケープが途中で終わっています。", out error);
                            }

                            var hex = escaped.Substring(i + 1, 4);
                            if (!int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var codeUnit) ||
                                codeUnit < 0 || codeUnit > 0xFFFF)
                            {
                                source = string.Empty;
                                return SaveLines.Fail(SaveErrorKind.Syntax, "不正な Unicode エスケープが含まれています。", out error);
                            }

                            sb.Append((char)codeUnit);
                            i += 4;
                            break;
                        default:
                            source = string.Empty;
                            return SaveLines.Fail(SaveErrorKind.Syntax, "不正なエスケープ文字が含まれています。", out error);
                    }
                }
                else if (c < 0x20 || c > 0x7E)
                {
                    source = string.Empty;
                    return SaveLines.Fail(SaveErrorKind.Invalid, "セーブ内のソースに不正な文字が含まれています。", out error);
                }
                else
                {
                    sb.Append(c);
                }

                if (sb.Length > maxLength)
                {
                    source = string.Empty;
                    return SaveLines.Fail(SaveErrorKind.Invalid, "セーブ内のソースが文字数上限を超えています。", out error);
                }
            }

            source = sb.ToString();
            error = null;
            return true;
        }
    }
}
