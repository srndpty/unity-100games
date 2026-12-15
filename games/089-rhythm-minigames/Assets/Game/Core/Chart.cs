using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>ミニゲームの規則の種類。譜面集の中で 1 回ずつ使う。</summary>
    public enum GameKind { Mimic, Hold, Side, Pose, Offbeat }

    /// <summary>対象（と合図）の種類。押下はこの種類が同じ対象だけを取る。</summary>
    public enum TargetKind { Tap, Release, Left, Right, Up, Down, PoseLeft, PoseRight }

    /// <summary>Beat Timeline のイベント。同じサンプルでは列挙の順に配る。</summary>
    public enum TimelineKind { Tempo, RestBegin, RestEnd, Bar, Beat, Cue, End }

    public readonly struct TimelineEvent
    {
        public TimelineEvent(TimelineKind kind, long step, long sample, int value)
        {
            Kind = kind;
            Step = step;
            Sample = sample;
            Value = value;
        }

        public TimelineKind Kind { get; }
        public long Step { get; }
        public long Sample { get; }

        /// <summary>Tempo は BPM、Bar は小節の番号、Beat は通しの拍の番号、Cue は合図の種類（<see cref="TargetKind"/>）。</summary>
        public int Value { get; }

        public TargetKind CueKind => (TargetKind)Value;

        public override string ToString() => $"{Kind}@{Sample}({Value})";
    }

    /// <summary>合図。</summary>
    public readonly struct Cue
    {
        public Cue(long step, long sample, TargetKind kind)
        {
            Step = step;
            Sample = sample;
            Kind = kind;
        }

        public long Step { get; }
        public long Sample { get; }
        public TargetKind Kind { get; }
    }

    /// <summary>押す（離す）対象。<see cref="Partner"/> は押す ↔ 離すの組（hold だけ。なければ -1）。</summary>
    public readonly struct Target
    {
        public Target(int index, long step, long sample, TargetKind kind, int partner)
        {
            Index = index;
            Step = step;
            Sample = sample;
            Kind = kind;
            Partner = partner;
        }

        public int Index { get; }
        public long Step { get; }
        public long Sample { get; }
        public TargetKind Kind { get; }
        public int Partner { get; }
    }

    /// <summary>切り替わりの前に出す案内。<see cref="Bar"/> 小節目の間（その小節の頭から次の小節の頭まで）表示する。</summary>
    public readonly struct ChartNote
    {
        public ChartNote(int bar, string text)
        {
            Bar = bar;
            Text = text;
        }

        public int Bar { get; }
        public string Text { get; }
    }

    /// <summary>
    /// まねっこの手本の組：<see cref="CueBar"/> 小節目から <see cref="Bars"/> 小節の手本を聞き、
    /// 続く <see cref="Bars"/> 小節で同じ位置を押す。
    /// </summary>
    public readonly struct Phrase
    {
        public Phrase(int cueBar, int bars)
        {
            CueBar = cueBar;
            Bars = bars;
        }

        public int CueBar { get; }
        public int Bars { get; }

        /// <summary>押す側の最初の小節。</summary>
        public int HitBar => CueBar + Bars;
    }

    /// <summary>1 ゲームの譜面。検証済みの値だけを持ち、変更できない。</summary>
    public sealed class Chart
    {
        private readonly bool[] _rest;
        private readonly bool[] _barHasCue;
        private readonly bool[] _barHasTarget;
        private readonly long[] _barStart;
        private readonly string?[] _noteAt;

        internal Chart(
            GameKind kind, string title, int bars, TempoMap tempo, bool[] rest,
            IReadOnlyList<(long Step, TargetKind Kind)> cues, IReadOnlyList<(long Step, TargetKind Kind)> targets,
            IReadOnlyList<ChartNote>? notes = null)
        {
            Kind = kind;
            Title = title;
            Bars = bars;
            Tempo = tempo;
            _rest = (bool[])rest.Clone();
            _barHasCue = new bool[bars];
            _barHasTarget = new bool[bars];
            Length = tempo.SampleAt((long)bars * Clock.StepsPerBar);
            _barStart = new long[bars];
            for (var bar = 0; bar < bars; bar++) { _barStart[bar] = tempo.SampleAt((long)bar * Clock.StepsPerBar); }
            _noteAt = new string?[bars];
            var noteList = new List<ChartNote>();
            foreach (var note in notes ?? Array.Empty<ChartNote>())
            {
                if (note.Bar < 0 || note.Bar >= bars || _noteAt[note.Bar] != null || string.IsNullOrWhiteSpace(note.Text))
                {
                    throw new ArgumentException($"案内は小節ごとに 1 つ、範囲内で空でない文にします（{note.Bar} 小節目）。", nameof(notes));
                }

                _noteAt[note.Bar] = note.Text;
                noteList.Add(note);
            }

            noteList.Sort((a, b) => a.Bar.CompareTo(b.Bar));
            Notes = Array.AsReadOnly(noteList.ToArray());

            var cueList = new Cue[cues.Count];
            for (var i = 0; i < cues.Count; i++)
            {
                cueList[i] = new Cue(cues[i].Step, tempo.SampleAt(cues[i].Step), cues[i].Kind);
                _barHasCue[cues[i].Step / Clock.StepsPerBar] = true;
            }

            var targetList = new Target[targets.Count];
            var openPress = -1;
            for (var i = 0; i < targets.Count; i++)
            {
                var partner = -1;
                if (targets[i].Kind == TargetKind.Release)
                {
                    partner = openPress;
                    targetList[openPress] = new Target(
                        openPress, targetList[openPress].Step, targetList[openPress].Sample, TargetKind.Tap, i);
                    openPress = -1;
                }
                else if (kind == GameKind.Hold)
                {
                    openPress = i;
                }

                targetList[i] = new Target(i, targets[i].Step, tempo.SampleAt(targets[i].Step), targets[i].Kind, partner);
                _barHasTarget[targets[i].Step / Clock.StepsPerBar] = true;
            }

            Cues = Array.AsReadOnly(cueList);
            Targets = Array.AsReadOnly(targetList);
            Phrases = Array.AsReadOnly(kind == GameKind.Mimic ? CueRuns(_barHasCue) : Array.Empty<Phrase>());
            Events = Array.AsReadOnly(BuildEvents());
            Fingerprint = ComputeFingerprint();
        }

        /// <summary>
        /// 判定と配るイベントを決める内容（種類・長さ・タイムライン・対象）の指紋。題名・案内の文のような表示だけの値は含めない。
        /// </summary>
        public uint Fingerprint { get; }

        public GameKind Kind { get; }
        public string Title { get; }
        public int Bars { get; }
        public TempoMap Tempo { get; }

        /// <summary>曲の長さ（最後の小節の終わりのサンプル）。</summary>
        public long Length { get; }

        public ReadOnlyCollection<Cue> Cues { get; }
        public ReadOnlyCollection<Target> Targets { get; }

        /// <summary>切り替わりの前の案内（小節の順）。</summary>
        public ReadOnlyCollection<ChartNote> Notes { get; }

        /// <summary>まねっこの手本の組（続けて合図のある小節を 1 組とする）。他のゲームでは空。</summary>
        public ReadOnlyCollection<Phrase> Phrases { get; }

        /// <summary>サンプル順のイベント。最後は <see cref="TimelineKind.End"/>。</summary>
        public ReadOnlyCollection<TimelineEvent> Events { get; }

        public bool IsRest(int bar) => bar >= 0 && bar < Bars && _rest[bar];

        public bool BarHasCue(int bar) => bar >= 0 && bar < Bars && _barHasCue[bar];

        public bool BarHasTarget(int bar) => bar >= 0 && bar < Bars && _barHasTarget[bar];

        public long SampleAt(long step) => Tempo.SampleAt(step);

        /// <summary>サンプル <paramref name="sample"/> を含む小節の番号。始まる前は -1、終わりの後は最後の小節。</summary>
        public int BarAt(long sample)
        {
            if (sample < 0) { return -1; }

            var lo = 0;
            var hi = Bars - 1;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (_barStart[mid] <= sample) { lo = mid; }
                else { hi = mid - 1; }
            }

            return lo;
        }

        /// <summary><paramref name="bar"/> 小節目に出す案内（なければ null）。</summary>
        public string? NoteAt(int bar) => bar >= 0 && bar < Bars ? _noteAt[bar] : null;

        /// <summary><paramref name="bar"/> 小節目までに始まった最後の手本の組の番号（なければ -1）。</summary>
        public int PhraseAt(int bar)
        {
            for (var i = Phrases.Count - 1; i >= 0; i--)
            {
                if (Phrases[i].CueBar <= bar) { return i; }
            }

            return -1;
        }

        internal static Phrase[] CueRuns(bool[] barHasCue)
        {
            var runs = new List<Phrase>();
            for (var bar = 0; bar < barHasCue.Length; bar++)
            {
                if (!barHasCue[bar]) { continue; }
                var start = bar;
                while (bar + 1 < barHasCue.Length && barHasCue[bar + 1]) { bar++; }
                runs.Add(new Phrase(start, bar - start + 1));
            }

            return runs.ToArray();
        }

        private uint ComputeFingerprint()
        {
            var hash = TileMotion.StateHash.Start();
            hash.Mix((int)Kind);
            hash.Mix(Bars);
            hash.Mix(Length);
            hash.Mix(Events.Count);
            foreach (var e in Events)
            {
                hash.Mix((int)e.Kind);
                hash.Mix(e.Step);
                hash.Mix(e.Sample);
                hash.Mix(e.Value);
            }

            hash.Mix(Targets.Count);
            foreach (var target in Targets)
            {
                hash.Mix(target.Step);
                hash.Mix(target.Sample);
                hash.Mix((int)target.Kind);
                hash.Mix(target.Partner);
            }

            return hash.Value;
        }

        private TimelineEvent[] BuildEvents()
        {
            var events = new List<TimelineEvent>();
            var cue = 0;
            var tempo = 0;
            var end = (long)Bars * Clock.StepsPerBar;
            for (long step = 0; step < end; step++)
            {
                var sample = Tempo.SampleAt(step);
                if (step % Clock.StepsPerBar == 0)
                {
                    var bar = (int)(step / Clock.StepsPerBar);
                    if (tempo < Tempo.Changes.Count && Tempo.Changes[tempo].Bar == bar)
                    {
                        events.Add(new TimelineEvent(TimelineKind.Tempo, step, sample, Tempo.Changes[tempo].Bpm));
                        tempo++;
                    }

                    if (bar > 0 && _rest[bar - 1] && !_rest[bar]) { events.Add(new TimelineEvent(TimelineKind.RestEnd, step, sample, bar)); }
                    if (_rest[bar] && (bar == 0 || !_rest[bar - 1])) { events.Add(new TimelineEvent(TimelineKind.RestBegin, step, sample, bar)); }
                    events.Add(new TimelineEvent(TimelineKind.Bar, step, sample, bar));
                }

                if (step % Clock.StepsPerBeat == 0)
                {
                    events.Add(new TimelineEvent(TimelineKind.Beat, step, sample, (int)(step / Clock.StepsPerBeat)));
                }

                while (cue < Cues.Count && Cues[cue].Step == step)
                {
                    events.Add(new TimelineEvent(TimelineKind.Cue, step, sample, (int)Cues[cue].Kind));
                    cue++;
                }
            }

            if (_rest[Bars - 1]) { events.Add(new TimelineEvent(TimelineKind.RestEnd, end, Length, Bars)); }
            events.Add(new TimelineEvent(TimelineKind.End, end, Length, 0));
            return events.ToArray();
        }
    }
}
