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

    /// <summary>1 ゲームの譜面。検証済みの値だけを持ち、変更できない。</summary>
    public sealed class Chart
    {
        private readonly bool[] _rest;
        private readonly bool[] _barHasCue;
        private readonly bool[] _barHasTarget;

        internal Chart(
            GameKind kind, string title, int bars, TempoMap tempo, bool[] rest,
            IReadOnlyList<(long Step, TargetKind Kind)> cues, IReadOnlyList<(long Step, TargetKind Kind)> targets)
        {
            Kind = kind;
            Title = title;
            Bars = bars;
            Tempo = tempo;
            _rest = (bool[])rest.Clone();
            _barHasCue = new bool[bars];
            _barHasTarget = new bool[bars];
            Length = tempo.SampleAt((long)bars * Clock.StepsPerBar);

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
            Events = Array.AsReadOnly(BuildEvents());
        }

        public GameKind Kind { get; }
        public string Title { get; }
        public int Bars { get; }
        public TempoMap Tempo { get; }

        /// <summary>曲の長さ（最後の小節の終わりのサンプル）。</summary>
        public long Length { get; }

        public ReadOnlyCollection<Cue> Cues { get; }
        public ReadOnlyCollection<Target> Targets { get; }

        /// <summary>サンプル順のイベント。最後は <see cref="TimelineKind.End"/>。</summary>
        public ReadOnlyCollection<TimelineEvent> Events { get; }

        public bool IsRest(int bar) => bar >= 0 && bar < Bars && _rest[bar];

        public bool BarHasCue(int bar) => bar >= 0 && bar < Bars && _barHasCue[bar];

        public bool BarHasTarget(int bar) => bar >= 0 && bar < Bars && _barHasTarget[bar];

        public long SampleAt(long step) => Tempo.SampleAt(step);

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
