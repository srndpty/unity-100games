using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>操縦役の押し方。</summary>
    public sealed class PilotStyle
    {
        private PilotStyle(string name, int lateMs, int jitterMs, int seed, int spamSteps)
        {
            Name = name;
            LateMs = lateMs;
            JitterMs = jitterMs;
            Seed = seed;
            SpamSteps = spamSteps;
        }

        public string Name { get; }

        /// <summary>聞こえた拍からいつも遅れて押す量（ms、負なら早い）。音ずれのある環境の人を表す。</summary>
        public int LateMs { get; }

        /// <summary>押す時刻のぶれの幅（±ms、シードで決まる）。</summary>
        public int JitterMs { get; }

        public int Seed { get; }

        /// <summary>0 なら対象どおりに押す。正なら対象を見ずに、このステップごとにゲームの全ての操作キーを押す（連打）。</summary>
        public int SpamSteps { get; }

        public static PilotStyle Exact(int lateMs = 0) => new("ちょうど", lateMs, 0, 0, 0);

        public static PilotStyle Human(int jitterMs, int seed, int lateMs = 0) => new("ぶれ", lateMs, jitterMs, seed, 0);

        public static PilotStyle Spam(int steps) => new("連打", 0, 0, 0, steps);

        public static PilotStyle Silent() => new("押さない", 0, 0, 0, -1);
    }

    /// <summary>操縦役の 1 回の演奏の報告。</summary>
    public sealed class PilotReport
    {
        internal PilotReport(Rank rank, int percent, uint hash, int sent, int mismatches, SyncStats stats)
        {
            Rank = rank;
            Percent = percent;
            Hash = hash;
            Sent = sent;
            Mismatches = mismatches;
            Stats = stats;
        }

        public Rank Rank { get; }
        public int Percent { get; }
        public uint Hash { get; }

        /// <summary>演奏に向けて送った押下・解放の数。</summary>
        public int Sent { get; }

        /// <summary>送った入力のうち、記録が見つからない・遅れて届いた・取るはずの対象を取らなかった数（ちょうどの押し方の検証用）。</summary>
        public int Mismatches { get; }

        public SyncStats Stats { get; }
    }

    /// <summary>
    /// 操縦役。メニューを操作してゲームを選び、実際のプレイと同じく時刻付きのキー入力を Flow に送って 1 曲を遊ぶ。
    /// フレームごとに「その時刻までの入力を送る → Advance」を繰り返す（入力層と同じ順）。撮影・テスト・ビルド前の検証で共有する。
    /// </summary>
    public static class Pilot
    {
        public const double Frame = 1.0 / 60;
        public const double TapLength = 0.03;

        /// <summary>
        /// <paramref name="now"/> から、Flow をタイトル・一覧・結果のどこからでもゲーム <paramref name="game"/> の結果の画面まで進める。
        /// 終わりの時刻を <paramref name="now"/> に返す。
        /// </summary>
        public static PilotReport Play(RhythmFlow flow, int game, PilotStyle style, ref double now)
        {
            var run = Begin(flow, game, style, now);
            run.Finish();
            now = run.Now;
            return run.Report();
        }

        /// <summary>ゲーム <paramref name="game"/> の演奏を始める。以後は返した <see cref="PilotRun"/> で時刻まで進める（撮影・PlayMode で曲の途中を見る）。</summary>
        public static PilotRun Begin(RhythmFlow flow, int game, PilotStyle style, double now)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (style == null) { throw new ArgumentNullException(nameof(style)); }
            if (game < 0 || game >= flow.GameCount) { throw new ArgumentOutOfRangeException(nameof(game)); }

            ToIntro(flow, game, ref now);
            Tap(flow, FlowKey.Confirm, ref now);
            if (flow.Screen != FlowScreen.Play) { throw new InvalidOperationException("演奏が始まりませんでした。"); }

            return new PilotRun(flow, style, Plan(flow, flow.Chart, style), now);
        }

        /// <summary>どの画面からでも、ずれ測定を始める。以後は返した <see cref="PilotRun"/> で進める（<see cref="PilotRun.Finish"/> で結果の画面まで）。</summary>
        public static PilotRun BeginMeasure(RhythmFlow flow, PilotStyle style, double now)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (style == null) { throw new ArgumentNullException(nameof(style)); }

            for (var guard = 0; flow.Screen != FlowScreen.Title || flow.Cursor != RhythmFlow.TitleMeasure; guard++)
            {
                if (guard > 50) { throw new InvalidOperationException($"タイトルの「ずれを測る」に着きません（{flow.Screen}）。"); }
                if (flow.Screen == FlowScreen.Title) { Tap(flow, flow.Cursor < RhythmFlow.TitleMeasure ? FlowKey.Down : FlowKey.Up, ref now); }
                else if (flow.Screen is FlowScreen.Paused or FlowScreen.Result) { Tap(flow, FlowKey.List, ref now); }
                else { Tap(flow, FlowKey.Back, ref now); }
            }

            Tap(flow, FlowKey.Confirm, ref now);
            if (flow.Screen != FlowScreen.Measure) { throw new InvalidOperationException("ずれ測定が始まりませんでした。"); }

            return new PilotRun(flow, style, Plan(flow, flow.MeasureChart, style), now);
        }

        /// <summary>どの画面からでも、ずれ測定を最後まで行い、結果を返す。終わりの時刻を <paramref name="now"/> に返す。</summary>
        public static Measurement Measure(RhythmFlow flow, PilotStyle style, ref double now)
        {
            var run = BeginMeasure(flow, style, now);
            run.Finish();
            now = run.Now;
            return flow.Measurement!.Value;
        }

        /// <summary>タイトル・一覧・結果からゲームの説明の画面まで進める。</summary>
        public static void ToIntro(RhythmFlow flow, int game, ref double now)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            for (var guard = 0; flow.Screen != FlowScreen.Intro || flow.GameIndex != game; guard++)
            {
                if (guard > 50) { throw new InvalidOperationException($"説明の画面に着きません（{flow.Screen}）。"); }

                switch (flow.Screen)
                {
                    case FlowScreen.Title:
                        Tap(flow, flow.Cursor == RhythmFlow.TitlePlay ? FlowKey.Confirm : FlowKey.Up, ref now);
                        break;
                    case FlowScreen.Select:
                        Tap(flow, flow.Cursor == game ? FlowKey.Confirm : FlowKey.Down, ref now);
                        break;
                    case FlowScreen.Paused:
                    case FlowScreen.Result:
                        Tap(flow, FlowKey.List, ref now);
                        Tap(flow, FlowKey.Back, ref now);
                        break;
                    default:
                        Tap(flow, FlowKey.Back, ref now);
                        break;
                }
            }
        }

        /// <summary>キーを 1 回押して離し、1 フレーム進める。</summary>
        public static void Tap(RhythmFlow flow, FlowKey key, ref double now)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            now += Frame;
            flow.Key(now, key, true);
            flow.Key(now + 0.001, key, false);
            flow.Advance(now + 0.002);
            now += 0.002;
        }

        private static List<Planned> Plan(RhythmFlow flow, Chart chart, PilotStyle style)
        {
            var inputs = new List<Planned>();
            var heard = flow.StartDsp + flow.Latency;
            if (style.SpamSteps < 0) { return inputs; }

            if (style.SpamSteps > 0)
            {
                var keys = KeysOf(chart.Kind);
                for (long step = Clock.StepsPerBar; step < (long)(chart.Bars - 1) * Clock.StepsPerBar; step += style.SpamSteps)
                {
                    var time = heard + (chart.SampleAt(step) / (double)Clock.SampleRate);
                    foreach (var key in keys)
                    {
                        inputs.Add(new Planned(time, key, true));
                        inputs.Add(new Planned(time + TapLength, key, false));
                    }
                }
            }
            else
            {
                var random = new SeededRandom(style.Seed);
                foreach (var target in chart.Targets)
                {
                    var jitter = style.JitterMs == 0 ? 0 : random.Range(-style.JitterMs, style.JitterMs);
                    var time = heard + ((target.Sample + Clock.Ms(style.LateMs + jitter)) / (double)Clock.SampleRate);
                    var key = KeyOf(target.Kind);
                    if (target.Kind == TargetKind.Release)
                    {
                        inputs.Add(new Planned(time, key, false));
                        continue;
                    }

                    inputs.Add(new Planned(time, key, true));
                    if (target.Partner < 0) { inputs.Add(new Planned(time + TapLength, key, false)); }
                }
            }

            inputs.Sort((a, b) => a.Time.CompareTo(b.Time));
            return inputs;
        }

        /// <summary>ちょうどの押し方で、全ての対象を良で取り、空打ち・遅れがないかを記録で確かめる。</summary>
        internal static int Mismatches(RhythmFlow flow, int round)
        {
            var performance = flow.Performance!;
            var mismatches = 0;
            foreach (var record in flow.Records)
            {
                if (record.Round != round || record.Late) { mismatches++; }
                if (record.Down && record.Result != InputResult.Judged) { mismatches++; }
                if (!record.Down && record.Result == InputResult.Stray) { mismatches++; }
            }

            for (var i = 0; i < performance.Chart.Targets.Count; i++)
            {
                if (performance.Score.GradeOf(i) != Grade.Good) { mismatches++; }
            }

            return mismatches;
        }

        private static FlowKey KeyOf(TargetKind kind) => kind switch
        {
            TargetKind.Tap or TargetKind.Release => FlowKey.Space,
            TargetKind.Left => FlowKey.F,
            TargetKind.Right => FlowKey.J,
            TargetKind.Up => FlowKey.Up,
            TargetKind.Down => FlowKey.Down,
            TargetKind.PoseLeft => FlowKey.Left,
            _ => FlowKey.Right,
        };

        private static FlowKey[] KeysOf(GameKind kind) => kind switch
        {
            GameKind.Side => new[] { FlowKey.F, FlowKey.J },
            GameKind.Pose => new[] { FlowKey.Up, FlowKey.Down, FlowKey.Left, FlowKey.Right },
            _ => new[] { FlowKey.Space },
        };

        internal readonly struct Planned
        {
            public Planned(double time, FlowKey key, bool down)
            {
                Time = time;
                Key = key;
                Down = down;
            }

            public double Time { get; }
            public FlowKey Key { get; }
            public bool Down { get; }
        }
    }

    /// <summary>操縦役の 1 回の演奏。<see cref="AdvanceTo"/> で 1 フレームずつ、その時刻までの入力を送って Flow を進める。</summary>
    public sealed class PilotRun
    {
        private readonly RhythmFlow _flow;
        private readonly PilotStyle _style;
        private readonly List<Pilot.Planned> _inputs;
        private readonly int _round;
        private readonly FlowScreen _screen;
        private int _next;

        internal PilotRun(RhythmFlow flow, PilotStyle style, List<Pilot.Planned> inputs, double now)
        {
            _flow = flow;
            _style = style;
            _inputs = inputs;
            _round = flow.Round;
            _screen = flow.Screen;
            Now = now;
        }

        public double Now { get; private set; }

        /// <summary>送った押下・解放の数。</summary>
        public int Sent { get; private set; }

        /// <summary>曲の始まりから <paramref name="seconds"/> 秒（聞こえる時刻）まで進める。演奏が終わったらそこで止まる。</summary>
        public void AdvanceToSong(double seconds) => AdvanceTo(_flow.StartDsp + _flow.Latency + seconds);

        /// <summary>DSP 時刻 <paramref name="time"/> まで、1 フレームずつ進める。演奏（ずれ測定）の画面でなくなったら止まる。</summary>
        public void AdvanceTo(double time)
        {
            while (Now < time && _flow.Screen == _screen && _flow.Round == _round)
            {
                Now = Math.Min(Now + Pilot.Frame, time);
                while (_next < _inputs.Count && _inputs[_next].Time <= Now)
                {
                    var input = _inputs[_next++];
                    _flow.Key(input.Time, input.Key, input.Down);
                    Sent++;
                }

                _flow.Advance(Now);
            }
        }

        /// <summary>結果の画面まで進める。</summary>
        public void Finish()
        {
            AdvanceTo(_flow.StartDsp + _flow.Latency + (_flow.SongChart.Length / (double)Clock.SampleRate) + 1);
            var end = _screen == FlowScreen.Measure ? FlowScreen.Measured : FlowScreen.Result;
            if (_flow.Screen != end || _flow.Round != _round) { throw new InvalidOperationException($"曲が終わりませんでした（{_flow.Screen}）。"); }
        }

        public PilotReport Report()
        {
            if (_flow.Screen != FlowScreen.Result || _flow.Round != _round) { throw new InvalidOperationException("結果の画面ではありません。"); }
            var performance = _flow.Performance!;
            return new PilotReport(
                performance.Score.Rank, performance.Score.Percent, performance.Hash(), Sent,
                _style.SpamSteps == 0 && _style.JitterMs == 0 ? Pilot.Mismatches(_flow, _round) : 0, _flow.Stats!);
        }
    }
}
