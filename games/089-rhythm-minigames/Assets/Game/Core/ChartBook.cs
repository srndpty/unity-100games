using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Game.Core
{
    /// <summary>
    /// 譜面集（Data/Charts.txt）。<c>game</c> から <c>end</c> までが 1 ゲーム。
    /// 誤りは止めずに全て集め、行番号付きで返す。
    /// </summary>
    public sealed class ChartBook
    {
        public const int MinBars = 4;
        public const int MaxBars = 64;

        private ChartBook(Chart[] charts) => Charts = Array.AsReadOnly(charts);

        public ReadOnlyCollection<Chart> Charts { get; }

        public Chart? Find(GameKind kind)
        {
            foreach (var chart in Charts)
            {
                if (chart.Kind == kind) { return chart; }
            }

            return null;
        }

        public static ParseResult<ChartBook> Parse(string text)
        {
            var errors = new List<DataError>();
            var charts = new List<Chart>();
            var seen = new HashSet<GameKind>();
            Block? block = null;
            var lines = DataText.Lines(text);
            for (var i = 0; i < lines.Length; i++)
            {
                var number = i + 1;
                var line = StripComment(lines[i]).Trim();
                if (line.Length == 0) { continue; }

                var words = DataText.SplitWords(line);
                if (block == null)
                {
                    if (words[0] != "game") { errors.Add(new DataError(number, $"game の外に「{words[0]}」があります。")); continue; }
                    if (words.Length != 2 || !TryKind(words[1], out var kind))
                    {
                        errors.Add(new DataError(number, "game には種類（mimic・hold・side・pose・offbeat）を 1 つ書きます。"));
                        block = new Block(number, GameKind.Mimic, valid: false);
                        continue;
                    }

                    if (!seen.Add(kind)) { errors.Add(new DataError(number, $"種類 {words[1]} が 2 回あります。")); }
                    block = new Block(number, kind, valid: true);
                    continue;
                }

                if (words[0] == "end")
                {
                    if (words.Length != 1) { errors.Add(new DataError(number, "end の後に何も書きません。")); }
                    var chart = block.Finish(errors);
                    if (chart != null) { charts.Add(chart); }
                    block = null;
                    continue;
                }

                block.Read(number, words, errors);
            }

            if (block != null) { errors.Add(new DataError(block.Line, "end がありません。")); }
            if (errors.Count == 0 && charts.Count == 0) { errors.Add(new DataError(1, "譜面がありません。")); }
            return errors.Count == 0 ? ParseResult<ChartBook>.Success(new ChartBook(charts.ToArray())) : ParseResult<ChartBook>.Failure(errors);
        }

        internal static string KindName(GameKind kind) => kind switch
        {
            GameKind.Mimic => "mimic",
            GameKind.Hold => "hold",
            GameKind.Side => "side",
            GameKind.Pose => "pose",
            _ => "offbeat",
        };

        internal static char MarkOf(TargetKind kind) => kind switch
        {
            TargetKind.Tap => 'x',
            TargetKind.Release => 'r',
            TargetKind.Left => 'L',
            TargetKind.Right => 'R',
            TargetKind.Up => '^',
            TargetKind.Down => 'v',
            TargetKind.PoseLeft => '<',
            _ => '>',
        };

        private static string StripComment(string line)
        {
            var at = line.IndexOf("//", StringComparison.Ordinal);
            return at < 0 ? line : line.Substring(0, at);
        }

        private static bool TryKind(string word, out GameKind kind)
        {
            foreach (GameKind candidate in Enum.GetValues(typeof(GameKind)))
            {
                if (KindName(candidate) == word)
                {
                    kind = candidate;
                    return true;
                }
            }

            kind = GameKind.Mimic;
            return false;
        }

        private static bool TryMark(char c, out TargetKind kind)
        {
            foreach (TargetKind candidate in Enum.GetValues(typeof(TargetKind)))
            {
                if (MarkOf(candidate) == c)
                {
                    kind = candidate;
                    return true;
                }
            }

            kind = TargetKind.Tap;
            return false;
        }

        /// <summary>種類ごとに、対象に使える文字・合図に使える文字・合図が対象の何ステップ前にあるか。</summary>
        private static (TargetKind[] Hits, TargetKind[] Cues, int[] Lead) RuleOf(GameKind kind) => kind switch
        {
            GameKind.Mimic => (new[] { TargetKind.Tap }, new[] { TargetKind.Tap }, new[] { 16, 32 }),
            GameKind.Hold => (new[] { TargetKind.Tap, TargetKind.Release }, new[] { TargetKind.Tap }, new[] { 4 }),
            GameKind.Side => (new[] { TargetKind.Left, TargetKind.Right }, new[] { TargetKind.Left, TargetKind.Right }, new[] { 4 }),
            GameKind.Pose => (
                new[] { TargetKind.Up, TargetKind.Down, TargetKind.PoseLeft, TargetKind.PoseRight },
                new[] { TargetKind.Up, TargetKind.Down, TargetKind.PoseLeft, TargetKind.PoseRight },
                new[] { 16 }),
            _ => (new[] { TargetKind.Tap }, Array.Empty<TargetKind>(), Array.Empty<int>()),
        };

        private sealed class Block
        {
            private readonly List<(int Line, int Bar, int Bpm)> _tempo = new();
            private readonly List<(int Line, int Bar, int Count)> _rests = new();
            private readonly List<(int Line, int Bar, string Row, bool Cue)> _rows = new();
            private readonly bool _valid;
            private string? _title;
            private int _bars;

            public Block(int line, GameKind kind, bool valid)
            {
                Line = line;
                Kind = kind;
                _valid = valid;
            }

            public int Line { get; }
            public GameKind Kind { get; }

            public void Read(int line, string[] words, List<DataError> errors)
            {
                switch (words[0])
                {
                    case "title":
                        if (words.Length < 2) { errors.Add(new DataError(line, "title に名前を書きます。")); return; }
                        if (_title != null) { errors.Add(new DataError(line, "title が 2 回あります。")); return; }
                        _title = string.Join(" ", words, 1, words.Length - 1);
                        return;
                    case "bars":
                        if (words.Length != 2 || !DataText.TryInt(words[1], out var bars) || bars < MinBars || bars > MaxBars)
                        {
                            errors.Add(new DataError(line, $"bars は {MinBars}〜{MaxBars} の整数を 1 つ書きます。"));
                            return;
                        }

                        if (_bars != 0) { errors.Add(new DataError(line, "bars が 2 回あります。")); return; }
                        _bars = bars;
                        return;
                    case "tempo":
                        if (words.Length != 3 || !DataText.TryInt(words[1], out var bar) || !DataText.TryInt(words[2], out var bpm))
                        {
                            errors.Add(new DataError(line, "tempo には小節と BPM を書きます。"));
                            return;
                        }

                        if (Clock.StepSamples(bpm) == 0)
                        {
                            errors.Add(new DataError(line, $"BPM {bpm} は使えません（{Clock.MinBpm}〜{Clock.MaxBpm} で、{Clock.StepNumerator} を割り切る値）。"));
                            return;
                        }

                        _tempo.Add((line, bar, bpm));
                        return;
                    case "rest":
                        if (words.Length != 3 || !DataText.TryInt(words[1], out var from) || !DataText.TryInt(words[2], out var count) || count < 1)
                        {
                            errors.Add(new DataError(line, "rest には小節と 1 以上の小節の数を書きます。"));
                            return;
                        }

                        _rests.Add((line, from, count));
                        return;
                    case "cue":
                    case "hit":
                        if (words.Length != 3 || !DataText.TryInt(words[1], out var at))
                        {
                            errors.Add(new DataError(line, $"{words[0]} には小節と {Clock.StepsPerBar} 文字を書きます。"));
                            return;
                        }

                        if (words[2].Length != Clock.StepsPerBar)
                        {
                            errors.Add(new DataError(line, $"{words[0]} の文字は {Clock.StepsPerBar} 文字です（{words[2].Length} 文字）。"));
                            return;
                        }

                        _rows.Add((line, at, words[2], words[0] == "cue"));
                        return;
                    default:
                        errors.Add(new DataError(line, $"「{words[0]}」は使えません。"));
                        return;
                }
            }

            public Chart? Finish(List<DataError> errors)
            {
                var before = errors.Count;
                if (_title == null) { errors.Add(new DataError(Line, "title がありません。")); }
                if (_bars == 0) { errors.Add(new DataError(Line, "bars がありません。")); return null; }

                var rule = RuleOf(Kind);
                var changes = ReadTempo(errors);
                var rest = ReadRests(errors);
                var cues = new SortedDictionary<long, (int Line, TargetKind Kind)>();
                var hits = new SortedDictionary<long, (int Line, TargetKind Kind)>();
                var seenRows = new HashSet<(int, bool)>();
                foreach (var (line, bar, row, isCue) in _rows)
                {
                    var name = isCue ? "cue" : "hit";
                    if (bar < 0 || bar >= _bars) { errors.Add(new DataError(line, $"{name} の小節 {bar} は範囲外です（0〜{_bars - 1}）。")); continue; }
                    if (!seenRows.Add((bar, isCue))) { errors.Add(new DataError(line, $"{bar} 小節目の {name} が 2 回あります。")); continue; }
                    if (isCue && rule.Cues.Length == 0) { errors.Add(new DataError(line, $"{KindName(Kind)} には合図の行を書けません。")); continue; }
                    if (isCue && rest[bar]) { errors.Add(new DataError(line, $"{bar} 小節目は休止なので合図を置けません。")); continue; }
                    if (!isCue && (bar == 0 || bar == _bars - 1) && row.Trim('.').Length > 0)
                    {
                        errors.Add(new DataError(line, "対象は最初と最後の小節に置けません（判定窓と補正の余白）。"));
                        continue;
                    }

                    for (var i = 0; i < row.Length; i++)
                    {
                        if (row[i] == '.') { continue; }

                        var allowed = isCue ? rule.Cues : rule.Hits;
                        if (!TryMark(row[i], out var mark) || Array.IndexOf(allowed, mark) < 0)
                        {
                            errors.Add(new DataError(line, $"{KindName(Kind)} の {name} に「{row[i]}」は使えません。"));
                            continue;
                        }

                        (isCue ? cues : hits)[((long)bar * Clock.StepsPerBar) + i] = (line, mark);
                    }
                }

                if (errors.Count == before && hits.Count == 0) { errors.Add(new DataError(Line, "対象がありません。")); }
                if (errors.Count == before) { CheckRule(rule.Lead, cues, hits, errors); }
                if (errors.Count != before || !_valid || changes == null) { return null; }

                var cueList = new List<(long, TargetKind)>();
                foreach (var pair in cues) { cueList.Add((pair.Key, pair.Value.Kind)); }
                var hitList = new List<(long, TargetKind)>();
                foreach (var pair in hits) { hitList.Add((pair.Key, pair.Value.Kind)); }
                return new Chart(Kind, _title!, _bars, new TempoMap(changes), rest, cueList, hitList);
            }

            private List<TempoChange>? ReadTempo(List<DataError> errors)
            {
                var ok = true;
                if (_tempo.Count == 0 || _tempo[0].Bar != 0)
                {
                    errors.Add(new DataError(_tempo.Count == 0 ? Line : _tempo[0].Line, "最初の tempo は 0 小節目に書きます。"));
                    ok = false;
                }

                var changes = new List<TempoChange>();
                for (var i = 0; i < _tempo.Count; i++)
                {
                    var (line, bar, bpm) = _tempo[i];
                    if (bar >= _bars) { errors.Add(new DataError(line, $"tempo の小節 {bar} は範囲外です。")); ok = false; continue; }
                    if (i > 0 && bar <= _tempo[i - 1].Bar) { errors.Add(new DataError(line, "tempo の小節は昇順に書きます。")); ok = false; continue; }
                    changes.Add(new TempoChange(bar, bpm));
                }

                return ok ? changes : null;
            }

            private bool[] ReadRests(List<DataError> errors)
            {
                var rest = new bool[_bars];
                foreach (var (line, from, count) in _rests)
                {
                    if ((long)from + count > _bars) { errors.Add(new DataError(line, $"rest {from} {count} は曲の外にはみ出します。")); continue; }
                    for (var bar = from; bar < from + count; bar++)
                    {
                        if (rest[bar]) { errors.Add(new DataError(line, $"{bar} 小節目の休止が重なっています。")); break; }
                        rest[bar] = true;
                    }
                }

                return rest;
            }

            private void CheckRule(
                int[] lead, SortedDictionary<long, (int Line, TargetKind Kind)> cues,
                SortedDictionary<long, (int Line, TargetKind Kind)> hits, List<DataError> errors)
            {
                if (Kind == GameKind.Offbeat)
                {
                    foreach (var pair in hits)
                    {
                        if (pair.Key % Clock.StepsPerBeat != 2) { errors.Add(new DataError(pair.Value.Line, $"offbeat の対象は拍の裏（各拍の 3 文字目）だけです（{Where(pair.Key)}）。")); }
                    }

                    return;
                }

                if (Kind == GameKind.Hold) { CheckHolds(hits, errors); }

                // 対象には決まった前の位置に同じ種類の合図が要り、合図には決まった後の位置に対象が要る。
                foreach (var pair in hits)
                {
                    var kind = pair.Value.Kind;
                    if (kind == TargetKind.Release) { continue; }

                    var found = false;
                    foreach (var l in lead) { found |= cues.TryGetValue(pair.Key - l, out var c) && c.Kind == kind; }
                    if (!found) { errors.Add(new DataError(pair.Value.Line, $"{Where(pair.Key)} の対象の前に合図がありません。")); }
                }

                foreach (var pair in cues)
                {
                    var found = false;
                    foreach (var l in lead) { found |= hits.TryGetValue(pair.Key + l, out var h) && h.Kind == pair.Value.Kind; }
                    if (!found) { errors.Add(new DataError(pair.Value.Line, $"{Where(pair.Key)} の合図に対応する対象がありません。")); }
                }
            }

            private static void CheckHolds(SortedDictionary<long, (int Line, TargetKind Kind)> hits, List<DataError> errors)
            {
                long? press = null;
                var pressLine = 0;
                foreach (var pair in hits)
                {
                    if (pair.Value.Kind == TargetKind.Tap)
                    {
                        if (press != null) { errors.Add(new DataError(pressLine, $"{Where(press.Value)} の押すに離すがありません。")); }
                        press = pair.Key;
                        pressLine = pair.Value.Line;
                        continue;
                    }

                    if (press == null) { errors.Add(new DataError(pair.Value.Line, $"{Where(pair.Key)} の離すの前に押すがありません。")); continue; }

                    var length = pair.Key - press.Value;
                    if (length < 4 || length > 12) { errors.Add(new DataError(pair.Value.Line, $"{Where(pair.Key)} の離すは押すの 1〜3 拍後（4〜12 ステップ）に置きます（{length}）。")); }
                    press = null;
                }

                if (press != null) { errors.Add(new DataError(pressLine, $"{Where(press.Value)} の押すに離すがありません。")); }
            }

            private static string Where(long step) =>
                string.Format(CultureInfo.InvariantCulture, "{0} 小節目の {1} 文字目", step / Clock.StepsPerBar, (step % Clock.StepsPerBar) + 1);
        }
    }
}
