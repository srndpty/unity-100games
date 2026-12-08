using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役に 1 試合を遊ばせた結果。</summary>
    public readonly struct PlayResult
    {
        public PlayResult(int seed, FlowScreen screen, Grade grade, int frames, int sent, int dispatched, bool clean, IReadOnlyList<string> failures)
        {
            Seed = seed;
            Screen = screen;
            Grade = grade;
            Frames = frames;
            Sent = sent;
            Dispatched = dispatched;
            Clean = clean;
            Failures = failures;
        }

        public int Seed { get; }

        /// <summary>止めたときの画面（結果であること）。</summary>
        public FlowScreen Screen { get; }

        public Grade Grade { get; }

        public int Frames { get; }

        public int Sent { get; }

        public int Dispatched { get; }

        public bool Clean { get; }

        public IReadOnlyList<string> Failures { get; }

        public override string ToString() =>
            $"シード {Seed}：{Screen} {Grade.Status} 遅れ {Grade.TotalDelay} 星 {Grade.Stars} フレーム {Frames} クリック {Sent} 指示 {Dispatched}{(Clean ? "" : " 照合：" + string.Join(" / ", Failures))}";
    }

    /// <summary>
    /// 製品の設定で遊べるかの検証（ビルド前と EditMode テスト）。Core の検証は負例のテストのために遊べない設定も通すので、ここで確かめる（061）。
    /// 操縦役が実際の Flow の経路（タイトル → 遊び方 → 運行 → 結果、クリックの意図、等速の時計）で、検証のシードの全てで
    /// 立ち往生も時間切れもなく完走し、星 <see cref="MinStars"/> 以上を取り、送ったクリックを全て照合する（072・073）。
    /// </summary>
    public static class Playability
    {
        /// <summary>操縦役が取るべき星の数。</summary>
        public const int MinStars = 2;

        /// <summary>1 秒のフレーム数（操縦役を回す時計）。</summary>
        public const int FramesPerSecond = 60;

        /// <summary>検証のシード（測定に使ったシード 1〜200 とは分ける、071）。</summary>
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 7501, 7502, 7503, 7504, 7505, 7506, 7507, 7508 });

        /// <summary>遊べない理由の一覧（遊べるなら空）。</summary>
        public static IReadOnlyList<string> Problems(RailConfig config, ClockConfig settings) => Problems(config, settings, Seeds);

        public static IReadOnlyList<string> Problems(RailConfig config, ClockConfig settings, IReadOnlyList<int> seeds)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var problems = new List<string>();
            try
            {
                config.Validate(StandardLayout.Create());
                settings.Validate();
            }
            catch (ArgumentException e)
            {
                problems.Add("設定：" + e.Message);
                return problems;
            }

            foreach (var seed in seeds)
            {
                var result = Play(config, settings, seed);
                if (result.Screen != FlowScreen.Result) { problems.Add($"結果に着きません：{result}"); }
                else if (!result.Grade.Won) { problems.Add($"操縦役が完走できません：{result}"); }
                else if (result.Grade.Stars < MinStars) { problems.Add($"操縦役の星が {MinStars} 未満です：{result}"); }
                if (!result.Clean) { problems.Add($"操縦役の照合：{result}"); }
            }

            return problems;
        }

        /// <summary>Flow を通して操縦役に 1 試合を遊ばせる（等速、1 秒 <see cref="FramesPerSecond"/> フレーム）。</summary>
        public static PlayResult Play(RailConfig config, ClockConfig settings, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            var flow = new DispatchFlow(config, settings, seed);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            var pilot = new Dispatcher(flow);

            // 打ち切りの Tick までの時間に、決着の Tick と余裕を足したフレーム数。
            var maxFrames = (long)(config.Deadline + 10) * FramesPerSecond / settings.TicksPerSecond + FramesPerSecond;
            var frame = 0;
            flow.Advance(0);
            while (frame < maxFrames && flow.Screen != FlowScreen.Result)
            {
                frame++;
                pilot.Step();
                flow.Advance((double)frame / FramesPerSecond);
            }

            pilot.Finish();
            var grade = flow.Run != null ? Grade.Of(flow.Run) : default;
            return new PlayResult(seed, flow.Screen, grade, frame, pilot.Sent, pilot.Dispatched, pilot.Clean, pilot.Failures);
        }
    }
}
