using System;
using System.Collections.Generic;
using Game.Core;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>テストから操作を当てる窓口。</summary>
    internal static class FlowInput
    {
        /// <summary>今の画面で受け取った操作を、そのまま当てる。</summary>
        public static void ApplyNow(this RunnerFlow flow, Intent intent) => flow.Apply(intent, flow.ScreenVersion);
    }

    /// <summary>
    /// Unity 層（CinderLanesGame）と同じ順で操作を届ける：フレームの始めに、前のフレームの後に起きた操作をまとめて受け取って
    /// その時の画面の版を付け、起きた順に当ててから時計を進める。まだ起きていない操作は渡さない。
    /// </summary>
    internal sealed class InputDesk
    {
        private readonly RunnerFlow _flow;
        private readonly Queue<(double Time, IntentKind Kind)> _events = new();

        public InputDesk(RunnerFlow flow) => _flow = flow;

        public double Now { get; private set; }

        /// <summary>操作ごとの、受け取った時の画面。</summary>
        public List<AppScreen> ReceivedOn { get; } = new();

        /// <summary>試合が始まった時刻を含むフレームの、試合のシード。</summary>
        public List<int> Seeds { get; } = new();

        /// <summary>結果を描いたフレームの数。</summary>
        public int ResultFrames { get; private set; }

        /// <summary>押下を予定する。時刻の順に呼ぶ。SharedSubmit は Space で、Unity と同じくジャンプも一緒に起きる。</summary>
        public InputDesk At(double time, IntentKind kind)
        {
            _events.Enqueue((time, kind));
            return this;
        }

        public void Frame(double now)
        {
            Now = now;
            var received = new List<(Intent Intent, int Version)>();
            while (_events.Count > 0 && _events.Peek().Time <= now)
            {
                var (time, kind) = _events.Dequeue();
                ReceivedOn.Add(_flow.Screen);
                if (kind == IntentKind.Press) { received.Add((Intent.Press(RunMove.Jump, time), _flow.ScreenVersion)); }
                else { received.Add((Intent.Of(kind, time), _flow.ScreenVersion)); }
                if (kind == IntentKind.SharedSubmit) { received.Add((Intent.Press(RunMove.Jump, time), _flow.ScreenVersion)); }
            }

            foreach (var (intent, version) in received) { _flow.Apply(intent, version); }
            _flow.Advance(now);
            if (_flow.Screen == AppScreen.Result) { ResultFrames++; }
            if (_flow.Run != null && (Seeds.Count == 0 || Seeds[^1] != _flow.Run.Seed)) { Seeds.Add(_flow.Run.Seed); }
        }

        /// <summary>フレームの長さ（秒）を順に繰り返して <paramref name="until"/> まで進める。</summary>
        public void Run(double until, params double[] frames)
        {
            for (var i = 0; Now < until; i++) { Frame(Math.Min(until, Now + frames[i % frames.Length])); }
        }

        /// <summary>
        /// <paramref name="startedAt"/> に始めた試合を、ぶつかるまで 1 Tick ずつ進め、ぶつかった Tick の終わりの時刻を返す。
        /// 時刻は足し込まずに Tick 数から求める（足し込むと誤差で 1 Tick 遅れる）。
        /// </summary>
        public double RunUntilCrash(double startedAt = 0)
        {
            for (var tick = _flow.Run!.Ticks + 1; _flow.Screen != AppScreen.Result && tick < 10_000; tick++)
            {
                Frame(startedAt + (tick * (1.0 / Units.TickRate)) + 1e-7);
            }

            return startedAt + ((double)_flow.Run!.Ticks / Units.TickRate);
        }
    }
}
