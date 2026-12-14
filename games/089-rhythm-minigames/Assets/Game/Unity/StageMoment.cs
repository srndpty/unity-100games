#nullable enable
using System.Collections.Generic;
using Game.App;
using Game.Core;

namespace Game.Unity
{
    /// <summary>
    /// ステージを描く 1 回分の材料。描くのは全て「譜面と表示の位置（サンプル）」と、その位置までの判定・入力の記録から決める
    /// （補間しない・同じ位置なら同じ絵）。演奏していない画面では <see cref="Position"/> が -1。
    /// </summary>
    public readonly struct StageMoment
    {
        public StageMoment(Chart chart, Performance? performance, long position, InputRecord? lastPress, InputRecord? lastRelease)
        {
            Chart = chart;
            Performance = performance;
            Position = position;
            LastPress = lastPress;
            LastRelease = lastRelease;
        }

        public Chart Chart { get; }
        public Performance? Performance { get; }
        public long Position { get; }

        /// <summary>今の位置までの最後の押下（演奏に当てたもの）。</summary>
        public InputRecord? LastPress { get; }

        /// <summary>今の位置までの最後の解放。</summary>
        public InputRecord? LastRelease { get; }

        public bool Playing => Position >= 0;

        /// <summary>出来事から今までの秒数（まだなら負）。</summary>
        public float Age(long sample) => (Position - sample) / (float)Clock.SampleRate;

        public Grade GradeOf(int target) => Performance?.Score.GradeOf(target) ?? Grade.None;

        /// <summary>位置 <paramref name="position"/> 以下の最後の合図の番号（なければ -1）。</summary>
        public int LastCue(long position) => Last(Chart.Cues, position, c => c.Sample);

        /// <summary>位置 <paramref name="position"/> 以下の最後の対象の番号（なければ -1）。</summary>
        public int LastTarget(long position) => Last(Chart.Targets, position, t => t.Sample);

        /// <summary>今の拍（曲の始まりからの拍の番号・その拍の始まりのサンプル・次の拍のサンプル）。始まる前は拍 -1。</summary>
        public (int Beat, long From, long To) BeatAt()
        {
            var events = Chart.Events;
            var lo = 0;
            var hi = events.Count - 1;
            var found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (events[mid].Sample <= Position) { found = mid; lo = mid + 1; }
                else { hi = mid - 1; }
            }

            var beat = -1;
            var from = 0L;
            for (var i = found; i >= 0; i--)
            {
                if (events[i].Kind != TimelineKind.Beat) { continue; }
                beat = (int)(events[i].Step / Clock.StepsPerBeat);
                from = events[i].Sample;
                break;
            }

            var to = Chart.Length;
            for (var i = found + 1; i < events.Count; i++)
            {
                if (events[i].Kind != TimelineKind.Beat) { continue; }
                to = events[i].Sample;
                break;
            }

            return (beat, from, to);
        }

        private static int Last<T>(IReadOnlyList<T> list, long position, System.Func<T, long> sample)
        {
            var lo = 0;
            var hi = list.Count - 1;
            var found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (sample(list[mid]) <= position) { found = mid; lo = mid + 1; }
                else { hi = mid - 1; }
            }

            return found;
        }
    }
}
