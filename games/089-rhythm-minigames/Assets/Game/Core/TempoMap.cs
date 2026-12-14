using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>曲の時刻の単位。全てサンプル（48 kHz の整数）とステップ（16 分音符）で数える。</summary>
    public static class Clock
    {
        public const int SampleRate = 48000;
        public const int SamplesPerMs = SampleRate / 1000;
        public const int StepsPerBeat = 4;
        public const int StepsPerBar = 16;

        /// <summary>1 ステップのサンプル数は 720000 ÷ BPM。これが整数になる BPM だけを使う。</summary>
        public const int StepNumerator = SampleRate * 60 / StepsPerBeat;

        public const int MinBpm = 60;
        public const int MaxBpm = 200;

        public static long Ms(int milliseconds) => (long)milliseconds * SamplesPerMs;

        /// <summary>BPM の 1 ステップのサンプル数。範囲外か割り切れない BPM なら 0。</summary>
        public static int StepSamples(int bpm) =>
            bpm is >= MinBpm and <= MaxBpm && StepNumerator % bpm == 0 ? StepNumerator / bpm : 0;
    }

    /// <summary>テンポの区間。小節の頭からの BPM。</summary>
    public readonly struct TempoChange
    {
        public TempoChange(int bar, int bpm)
        {
            Bar = bar;
            Bpm = bpm;
        }

        public int Bar { get; }
        public int Bpm { get; }
    }

    /// <summary>
    /// ステップ → サンプルの写像。区間の始まりのサンプルは前の区間のステップ数 × 1 ステップのサンプル数の和
    /// （全て整数）なので、テンポを何回変えても丸めの誤差が溜まらない。
    /// </summary>
    public sealed class TempoMap
    {
        private readonly long[] _startStep;
        private readonly long[] _startSample;
        private readonly int[] _stepSamples;

        public TempoMap(IReadOnlyList<TempoChange> changes)
        {
            if (changes.Count == 0 || changes[0].Bar != 0)
            {
                throw new ArgumentException("0 小節目のテンポが必要です。", nameof(changes));
            }

            _startStep = new long[changes.Count];
            _startSample = new long[changes.Count];
            _stepSamples = new int[changes.Count];
            var copy = new TempoChange[changes.Count];
            for (var i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                var samples = Clock.StepSamples(change.Bpm);
                if (samples == 0) { throw new ArgumentException($"BPM {change.Bpm} は使えません。", nameof(changes)); }
                if (i > 0 && change.Bar <= changes[i - 1].Bar)
                {
                    throw new ArgumentException("テンポの小節は昇順に並べます。", nameof(changes));
                }

                _startStep[i] = (long)change.Bar * Clock.StepsPerBar;
                _stepSamples[i] = samples;
                _startSample[i] = i == 0 ? 0 : _startSample[i - 1] + ((_startStep[i] - _startStep[i - 1]) * _stepSamples[i - 1]);
                copy[i] = change;
            }

            Changes = Array.AsReadOnly(copy);
        }

        public ReadOnlyCollection<TempoChange> Changes { get; }

        public long SampleAt(long step)
        {
            if (step < 0) { throw new ArgumentOutOfRangeException(nameof(step)); }

            var i = SegmentOf(step);
            return _startSample[i] + ((step - _startStep[i]) * _stepSamples[i]);
        }

        public int BpmAt(long step) => Changes[SegmentOf(step)].Bpm;

        public int StepSamplesAt(long step) => _stepSamples[SegmentOf(step)];

        private int SegmentOf(long step)
        {
            var i = _startStep.Length - 1;
            while (i > 0 && _startStep[i] > step) { i--; }
            return i;
        }
    }
}
