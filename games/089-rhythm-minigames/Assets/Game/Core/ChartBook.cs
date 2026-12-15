using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Game.Core
{
    /// <summary>
    /// 譜面集（Data/Charts.txt）。<c>game</c> から <c>end</c> までが 1 ゲーム。
    /// 誤りは止めずに全て集め、行番号付きで返す。
    /// テンポの変わる小節と、まねっこの手本の長さが変わる組には、直前の小節に案内（<c>note</c>）を要る。
    /// </summary>
    public sealed class ChartBook
    {
        public const int MinBars = 4;
        public const int MaxBars = 64;

        /// <summary>案内の文の最大の長さ（HUD の 1 行に収まる長さ）。</summary>
        public const int MaxNoteLength = 40;

        /// <summary>まねっこの手本の組の最大の小節数。</summary>
        public const int MaxPhraseBars = 2;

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
            GameKind.Mimic => (new[] { TargetKind.Tap }, new[] { TargetKind.Tap }, Array.Empty<int>()), // 前の位置は手本の組で決まる（CheckPhrases）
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
            private readonly List<(int Line, int Bar, string Text)> _notes = new();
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
                    case "note":
                        if (words.Length < 3 || !DataText.TryInt(words[1], out var noteBar))
                        {
                            errors.Add(new DataError(line, "note には小節と案内の文を書きます。"));
                            return;
                        }

                        var text = string.Join(" ", words, 2, words.Length - 2);
                        if (text.Length > MaxNoteLength) { errors.Add(new DataError(line, $"note の文は {MaxNoteLength} 文字までです（{text.Length} 文字）。")); return; }
                        _notes.Add((line, noteBar, text));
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
                if (errors.Count == before)
                {
                    if (Kind == GameKind.Mimic) { CheckPhrases(cues, hits, errors); }
                    else { CheckRule(rule.Lead, cues, hits, errors); }
                }

                var notes = ReadNotes(errors);
                if (errors.Count == before) { CheckAnnounced(changes, cues, notes, errors); }
                if (errors.Count != before || !_valid || changes == null) { return null; }

                var cueList = new List<(long, TargetKind)>();
                foreach (var pair in cues) { cueList.Add((pair.Key, pair.Value.Kind)); }
                var hitList = new List<(long, TargetKind)>();
                foreach (var pair in hits) { hitList.Add((pair.Key, pair.Value.Kind)); }
                var noteList = new List<ChartNote>();
                foreach (var pair in notes) { noteList.Add(new ChartNote(pair.Key, pair.Value)); }
                return new Chart(Kind, _title!, _bars, new TempoMap(changes), rest, cueList, hitList, noteList);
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

            private SortedDictionary<int, string> ReadNotes(List<DataError> errors)
            {
                var notes = new SortedDictionary<int, string>();
                foreach (var (line, bar, text) in _notes)
                {
                    if (bar < 0 || bar >= _bars) { errors.Add(new DataError(line, $"note の小節 {bar} は範囲外です（0〜{_bars - 1}）。")); continue; }
                    if (notes.ContainsKey(bar)) { errors.Add(new DataError(line, $"{bar} 小節目の note が 2 回あります。")); continue; }
                    notes[bar] = text;
                }

                return notes;
            }

            /// <summary>テンポの変わる小節・休止の始まる小節と、手本の長さが変わる組の最初の小節には、直前の小節に案内が要る。</summary>
            private void CheckAnnounced(
                List<TempoChange>? changes, SortedDictionary<long, (int Line, TargetKind Kind)> cues,
                SortedDictionary<int, string> notes, List<DataError> errors)
            {
                foreach (var change in changes ?? new List<TempoChange>())
                {
                    if (change.Bar > 0 && !notes.ContainsKey(change.Bar - 1))
                    {
                        errors.Add(new DataError(LineOfTempo(change.Bar), $"{change.Bar} 小節目でテンポが変わるので、{change.Bar - 1} 小節目に note（案内）を書きます。"));
                    }
                }

                foreach (var (line, from, _) in _rests)
                {
                    if (from > 0 && !notes.ContainsKey(from - 1))
                    {
                        errors.Add(new DataError(line, $"{from} 小節目から休止になるので、{from - 1} 小節目に note（案内）を書きます。"));
                    }
                }

                if (Kind != GameKind.Mimic) { return; }

                var previous = 1;
                foreach (var phrase in Chart.CueRuns(CueBars(cues)))
                {
                    if (phrase.Bars != previous && !notes.ContainsKey(phrase.CueBar - 1))
                    {
                        errors.Add(new DataError(LineOfCue(phrase.CueBar), $"{phrase.CueBar} 小節目から手本が {phrase.Bars} 小節になるので、{phrase.CueBar - 1} 小節目に note（案内）を書きます。"));
                    }

                    previous = phrase.Bars;
                }
            }

            /// <summary>
            /// まねっこ：続けて合図のある小節を 1 組の手本（1〜2 小節）とし、続く同じ小節数で同じ位置を押す。
            /// 押す小節は手本の小節をそのまま写したものだけ。
            /// </summary>
            private void CheckPhrases(
                SortedDictionary<long, (int Line, TargetKind Kind)> cues, SortedDictionary<long, (int Line, TargetKind Kind)> hits, List<DataError> errors)
            {
                var covered = new HashSet<long>();
                var cueBars = CueBars(cues);
                foreach (var phrase in Chart.CueRuns(cueBars))
                {
                    if (phrase.Bars > MaxPhraseBars)
                    {
                        errors.Add(new DataError(LineOfCue(phrase.CueBar), $"手本は {MaxPhraseBars} 小節までです（{phrase.CueBar} 小節目から {phrase.Bars} 小節）。"));
                        continue;
                    }

                    var shift = (long)phrase.Bars * Clock.StepsPerBar;
                    for (var bar = phrase.HitBar; bar < phrase.HitBar + phrase.Bars; bar++)
                    {
                        if (bar < cueBars.Length && cueBars[bar]) { errors.Add(new DataError(LineOfCue(bar), $"{bar} 小節目は {phrase.CueBar} 小節目からの手本を真似る小節なので合図を置けません。")); }
                    }

                    var from = (long)phrase.CueBar * Clock.StepsPerBar;
                    for (var step = from; step < from + shift; step++)
                    {
                        var hasCue = cues.ContainsKey(step);
                        var hasHit = hits.TryGetValue(step + shift, out var hit);
                        if (hasHit) { covered.Add(step + shift); }
                        if (hasCue && !hasHit) { errors.Add(new DataError(cues[step].Line, $"{Where(step)} の合図に対応する対象がありません（{phrase.Bars} 小節後）。")); }
                        if (!hasCue && hasHit) { errors.Add(new DataError(hit.Line, $"{Where(step + shift)} の対象の前に合図がありません（{phrase.Bars} 小節前）。")); }
                    }
                }

                foreach (var pair in hits)
                {
                    if (!covered.Contains(pair.Key) && !IsReported(pair.Key, cueBars))
                    {
                        errors.Add(new DataError(pair.Value.Line, $"{Where(pair.Key)} の対象の前に合図がありません。"));
                    }
                }
            }

            /// <summary>手本の組の写し先にあって既に報告した対象か。</summary>
            private static bool IsReported(long step, bool[] cueBars)
            {
                var bar = (int)(step / Clock.StepsPerBar);
                foreach (var phrase in Chart.CueRuns(cueBars))
                {
                    if (phrase.Bars <= MaxPhraseBars && bar >= phrase.HitBar && bar < phrase.HitBar + phrase.Bars) { return true; }
                }

                return false;
            }

            private bool[] CueBars(SortedDictionary<long, (int Line, TargetKind Kind)> cues)
            {
                var bars = new bool[_bars];
                foreach (var pair in cues) { bars[pair.Key / Clock.StepsPerBar] = true; }
                return bars;
            }

            private int LineOfTempo(int bar)
            {
                foreach (var t in _tempo)
                {
                    if (t.Bar == bar) { return t.Line; }
                }

                return Line;
            }

            private int LineOfCue(int bar)
            {
                foreach (var row in _rows)
                {
                    if (row.Cue && row.Bar == bar) { return row.Line; }
                }

                return Line;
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
