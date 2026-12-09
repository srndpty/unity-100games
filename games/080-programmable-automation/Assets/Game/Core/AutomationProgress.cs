using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using SaveText;

namespace Game.Core
{
    /// <summary>1 問ごとの進捗（編集中ソースと検証済み最良解）。</summary>
    public sealed class PuzzleProgressEntry
    {
        private readonly string[] _draftSources;
        private readonly string[] _bestSources;
        private readonly ReadOnlyCollection<string> _draftSourcesView;
        private readonly ReadOnlyCollection<string> _bestSourcesView;

        public PuzzleProgressEntry(int botCount)
        {
            _draftSources = new string[botCount];
            _bestSources = new string[botCount];
            for (int i = 0; i < botCount; i++)
            {
                _draftSources[i] = "";
                _bestSources[i] = "";
            }

            _draftSourcesView = Array.AsReadOnly(_draftSources);
            _bestSourcesView = Array.AsReadOnly(_bestSources);
        }

        public bool Cleared { get; private set; }
        public int BestCycles { get; private set; }
        public int BestOps { get; private set; }
        public int BestStars { get; private set; }
        public IReadOnlyList<string> DraftSources => _draftSourcesView;
        public IReadOnlyList<string> BestSources => _bestSourcesView;

        public void SetDraft(int botIndex, string source)
        {
            _draftSources[botIndex] = NormalizeLineEndings(source ?? "");
        }

        public void RecordClear(IReadOnlyList<string> sources, int cycles, int ops, int stars)
        {
            if (sources.Count != _bestSources.Length)
            {
                throw new ArgumentException("ソース数がアクチュエータ数と一致しません。", nameof(sources));
            }

            bool isBetter = !Cleared ||
                stars > BestStars ||
                (stars == BestStars && cycles < BestCycles) ||
                (stars == BestStars && cycles == BestCycles && ops < BestOps);

            if (isBetter)
            {
                Cleared = true;
                BestCycles = cycles;
                BestOps = ops;
                BestStars = stars;
                for (int i = 0; i < _bestSources.Length; i++)
                {
                    _bestSources[i] = NormalizeLineEndings(sources[i] ?? "");
                }
            }
        }

        public void RestoreClear(string[] bestSources, int cycles, int ops, int stars)
        {
            Cleared = true;
            BestCycles = cycles;
            BestOps = ops;
            BestStars = stars;
            for (int i = 0; i < _bestSources.Length; i++)
            {
                _bestSources[i] = bestSources[i];
            }
        }

        private static string NormalizeLineEndings(string s) =>
            s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
    }

    /// <summary>全 5 問の進捗と SaveText による永続化・再検証。</summary>
    public sealed class AutomationProgress
    {
        private readonly PuzzleProgressEntry[] _entries;
        private readonly ReadOnlyCollection<PuzzleProgressEntry> _entriesView;

        public AutomationProgress()
        {
            _entries = new PuzzleProgressEntry[PuzzleCatalog.Count];
            for (int i = 0; i < _entries.Length; i++)
            {
                _entries[i] = new PuzzleProgressEntry(PuzzleCatalog.Get(i).Actuators.Count);
            }

            _entriesView = Array.AsReadOnly(_entries);
        }

        public IReadOnlyList<PuzzleProgressEntry> Entries => _entriesView;

        public int ClearedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _entries.Length; i++)
                {
                    if (_entries[i].Cleared) { count++; }
                }

                return count;
            }
        }

        public int TotalStars
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _entries.Length; i++)
                {
                    sum += _entries[i].BestStars;
                }

                return sum;
            }
        }

        public bool AllCleared => ClearedCount == _entries.Length;

        public bool IsUnlocked(int puzzleIndex)
        {
            if (puzzleIndex < 0 || puzzleIndex >= _entries.Length) { return false; }
            return puzzleIndex == 0 || _entries[puzzleIndex - 1].Cleared;
        }

        public string Serialize(AutomationRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }

            var sb = new StringBuilder();
            sb.Append(SaveLines.Header(GameInfo.SaveKind, GameInfo.SaveVersion, rules.Fingerprint()));

            for (int p = 0; p < _entries.Length; p++)
            {
                var entry = _entries[p];
                string prefix = string.Format(CultureInfo.InvariantCulture, "p{0}_", p);
                sb.Append(SaveLines.Line(prefix + "cleared", SaveLines.Num(entry.Cleared ? 1 : 0)));
                sb.Append(SaveLines.Line(prefix + "cycles", SaveLines.Num(entry.BestCycles)));
                sb.Append(SaveLines.Line(prefix + "ops", SaveLines.Num(entry.BestOps)));
                sb.Append(SaveLines.Line(prefix + "stars", SaveLines.Num(entry.BestStars)));

                for (int b = 0; b < entry.DraftSources.Count; b++)
                {
                    sb.Append(SaveLines.Line(string.Format(CultureInfo.InvariantCulture, "{0}draft_{1}", prefix, b), Escape(entry.DraftSources[b])));
                    sb.Append(SaveLines.Line(string.Format(CultureInfo.InvariantCulture, "{0}best_{1}", prefix, b), Escape(entry.BestSources[b])));
                }
            }

            return SaveLines.Sign(sb.ToString());
        }

        public static bool TryDeserialize(string? raw, AutomationRules rules, out AutomationProgress progress, out SaveError? error)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            progress = new AutomationProgress();

            if (!SaveLines.TryOpen(raw, GameInfo.SaveKind, GameInfo.SaveVersion, rules.Fingerprint(), out var map, out error))
            {
                return false;
            }

            for (int p = 0; p < PuzzleCatalog.Count; p++)
            {
                var spec = PuzzleCatalog.Get(p);
                var entry = progress._entries[p];
                string prefix = string.Format(CultureInfo.InvariantCulture, "p{0}_", p);

                if (!SaveLines.TryInt(map, prefix + "cleared", 0, 1, out var clearedInt, out error)) { return false; }
                if (!SaveLines.TryInt(map, prefix + "cycles", 0, rules.MaxCycles, out var bestCycles, out error)) { return false; }
                if (!SaveLines.TryInt(map, prefix + "ops", 0, rules.MaxInstructionsPerBot * spec.Actuators.Count, out var bestOps, out error)) { return false; }
                if (!SaveLines.TryInt(map, prefix + "stars", 0, 3, out var bestStars, out error)) { return false; }

                int botCount = spec.Actuators.Count;
                var bestSources = new string[botCount];

                for (int b = 0; b < botCount; b++)
                {
                    if (!SaveLines.TryString(map, string.Format(CultureInfo.InvariantCulture, "{0}draft_{1}", prefix, b), out var rawDraft, out error)) { return false; }
                    if (!TryUnescape(rawDraft, out var draft)) { return SaveLines.Fail(SaveErrorKind.Syntax, $"問題 {p + 1} の編集中ソースのエスケープが不正です。", out error); }
                    if (draft.Length > rules.MaxSourceLength) { return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {p + 1} の編集中ソースが長すぎます。", out error); }
                    entry.SetDraft(b, draft);

                    if (!SaveLines.TryString(map, string.Format(CultureInfo.InvariantCulture, "{0}best_{1}", prefix, b), out var rawBest, out error)) { return false; }
                    if (!TryUnescape(rawBest, out var best)) { return SaveLines.Fail(SaveErrorKind.Syntax, $"問題 {p + 1} の最良解ソースのエスケープが不正です。", out error); }
                    bestSources[b] = best;
                }

                if (clearedInt == 0)
                {
                    if (bestCycles != 0 || bestOps != 0 || bestStars != 0)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"未クリアの問題 {p + 1} にスコアが記録されています。", out error);
                    }

                    continue;
                }

                // クリア済みエントリは最良解ソースを再パース・再実行してスコアと厳密照合する
                var parsed = new ParsedProgram[botCount];
                for (int b = 0; b < botCount; b++)
                {
                    parsed[b] = ProgramParser.Parse(b, bestSources[b], rules);
                    if (!parsed[b].IsValid)
                    {
                        return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {p + 1} の最良解に構文エラーがあります。", out error);
                    }
                }

                var trace = Simulator.Run(spec, parsed, rules);
                if (!trace.Succeeded || trace.Cycles != bestCycles || trace.TotalOps != bestOps || trace.Stars != bestStars)
                {
                    return SaveLines.Fail(SaveErrorKind.Invalid, $"問題 {p + 1} の最良解スコアが再検証結果と一致しません。", out error);
                }

                entry.RestoreClear(bestSources, bestCycles, bestOps, bestStars);
            }

            error = null;
            return true;
        }

        private static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\\')
                {
                    sb.Append("\\\\");
                }
                else if (ch == '\n')
                {
                    sb.Append("\\n");
                }
                else if (char.IsSurrogate(ch))
                {
                    sb.Append("\\u");
                    sb.Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                }
                else if (ch != '\r')
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static bool TryUnescape(string s, out string result)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch != '\\')
                {
                    sb.Append(ch);
                    continue;
                }

                if (i + 1 >= s.Length)
                {
                    result = "";
                    return false;
                }

                char next = s[++i];
                if (next == '\\')
                {
                    sb.Append('\\');
                }
                else if (next == 'n')
                {
                    sb.Append('\n');
                }
                else if (next == 'u')
                {
                    if (i + 4 >= s.Length)
                    {
                        result = "";
                        return false;
                    }

                    string hex = s.Substring(i + 1, 4);
                    if (!ushort.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    {
                        result = "";
                        return false;
                    }

                    sb.Append((char)code);
                    i += 4;
                }
                else
                {
                    result = "";
                    return false;
                }
            }

            result = sb.ToString();
            return true;
        }
    }
}
