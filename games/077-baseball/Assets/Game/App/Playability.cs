using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役に 1 試合を遊ばせた結果。</summary>
    public sealed class PlayResult
    {
        internal PlayResult(int seed, FlowScreen screen, BallGame? game, int frames, Pilot pilot)
        {
            Seed = seed;
            Screen = screen;
            Finished = game != null && game.IsFinished;
            Winner = game?.Winner ?? GameWinner.None;
            Runs = game == null ? Array.AsReadOnly(new int[2]) : Array.AsReadOnly(new[] { game.Runs(0), game.Runs(1) });
            var results = Enum.GetValues(typeof(PlateResult)).Length;
            var tally = new int[results];
            for (var r = 0; r < results; r++) { tally[r] = game == null ? 0 : game.Tally(0, (PlateResult)r) + game.Tally(1, (PlateResult)r); }
            Tally = Array.AsReadOnly(tally);
            var human = new int[results];
            for (var r = 0; r < results; r++) { human[r] = game == null ? 0 : game.Tally(BallFlow.HumanTeam, (PlateResult)r); }
            HumanTally = Array.AsReadOnly(human);
            Releases = pilot.Releases;
            Frames = frames;
            Sent = pilot.Sent;
            Pitches = pilot.Pitches;
            Swings = pilot.Swings;
            Clean = pilot.Clean;
            Failures = pilot.Failures;
        }

        public int Seed { get; }

        /// <summary>止めたときの画面（結果であること）。</summary>
        public FlowScreen Screen { get; }

        public bool Finished { get; }

        public GameWinner Winner { get; }

        /// <summary>チームごとの得点。</summary>
        public IReadOnlyList<int> Runs { get; }

        /// <summary>打席の結果ごとの数（両チームの合計、<see cref="PlateResult"/> の番号）。</summary>
        public IReadOnlyList<int> Tally { get; }

        /// <summary>人のチーム（操縦役が打った打席）の打席の結果ごとの数。</summary>
        public IReadOnlyList<int> HumanTally { get; }

        /// <summary>人のチームの得点。</summary>
        public int HumanRuns => Runs[BallFlow.HumanTeam];

        /// <summary>受理されたリリースの数。</summary>
        public int Releases { get; }

        public int Frames { get; }

        public int Sent { get; }

        public int Pitches { get; }

        public int Swings { get; }

        public bool Clean { get; }

        public IReadOnlyList<string> Failures { get; }

        public override string ToString() =>
            $"シード {Seed}：{Screen} 終了 {Finished} {Winner} {Runs[0]}-{Runs[1]} フレーム {Frames} キー {Sent} 投球 {Pitches} リリース {Releases} スイング {Swings}{(Clean ? "" : " 照合：" + string.Join(" / ", Failures))}";
    }

    /// <summary>
    /// 製品の設定で遊べるかの検証（ビルド前と EditMode テスト）。Core の検証は負例のテストのために偏った設定も通すので、ここで確かめる（061）。
    /// 人の席の操縦役が実際の Flow の経路（タイトル → 遊び方 → 試合 → 結果、キーの意図、等速の時計）で、検証のシードの全てで
    /// 試合を終えて結果に着き、送ったキーを全て照合する（072・073）。検証のシードを通して三振・ゴロアウト・フライアウト・安打・得点が起きる（完了判定）。
    /// 人の側も、各シードでリリース（ゲージを止める）が受理され、シードを通して打球・安打・得点が起きる（CPU だけの安打・得点で通らない）。
    /// ゲージの頂点より先に自動で投げる設定（<see cref="BallConfig.WindupLimitTicks"/> ≦ <see cref="BallConfig.GaugeRiseTicks"/>）は拒否する。
    /// </summary>
    public static class Playability
    {
        /// <summary>1 秒のフレーム数（操縦役を回す時計）。</summary>
        public const int FramesPerSecond = 60;

        /// <summary>1 試合のフレームの上限（等速で 40 分）。ファウルで打席は終わりなく続きうるので上界ではなく打ち切り。</summary>
        public const int MaxFrames = FramesPerSecond * 60 * 40;

        /// <summary>検証のシード（測定に使ったシード 1〜1000 とは分ける、071）。</summary>
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 7701, 7702, 7703, 7704, 7705, 7706 });

        /// <summary>遊べない理由の一覧（遊べるなら空）。</summary>
        public static IReadOnlyList<string> Problems(BallConfig config, FlowConfig flow) => Problems(config, flow, Seeds);

        /// <summary>遊べない理由の一覧。<paramref name="skill"/> は人の席の操縦役の腕前（テストで人だけ打てない場合を作る。null なら標準）。</summary>
        public static IReadOnlyList<string> Problems(BallConfig config, FlowConfig flow, IReadOnlyList<int> seeds, PilotSkill? skill = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (seeds == null) { throw new ArgumentNullException(nameof(seeds)); }
            var problems = new List<string>();
            try
            {
                config.Validate();
                flow.Validate();
            }
            catch (ArgumentException e)
            {
                problems.Add("設定：" + e.Message);
                return problems;
            }

            if (config.WindupLimitTicks <= config.GaugeRiseTicks)
            {
                problems.Add($"ゲージが頂点に着く前に自動で投げます（WindupLimitTicks {config.WindupLimitTicks} ≦ GaugeRiseTicks {config.GaugeRiseTicks}）");
            }

            var tally = new int[Enum.GetValues(typeof(PlateResult)).Length];
            var human = new int[tally.Length];
            var runs = 0;
            var humanRuns = 0;
            foreach (var seed in seeds)
            {
                PlayResult result;
                try
                {
                    result = Play(config, flow, seed, skill);
                }
                catch (InvalidOperationException e)
                {
                    problems.Add($"シード {seed}：{e.Message}");
                    continue;
                }

                if (result.Screen != FlowScreen.Result || !result.Finished || result.Winner == GameWinner.None) { problems.Add($"結果に着きません：{result}"); }
                if (!result.Clean) { problems.Add($"操縦役の照合：{result}"); }
                if (result.Pitches == 0 || result.Swings == 0) { problems.Add($"人が投げる・打つ場面がありません：{result}"); }
                if (result.Releases == 0) { problems.Add($"人のリリースが一度も受け付けられません：{result}"); }
                for (var r = 0; r < tally.Length; r++)
                {
                    tally[r] += result.Tally[r];
                    human[r] += result.HumanTally[r];
                }

                runs += result.Runs[0] + result.Runs[1];
                humanRuns += result.HumanRuns;
            }

            Require(tally[(int)PlateResult.Strikeout] > 0, "三振が一度も起きません", problems);
            Require(tally[(int)PlateResult.GroundOut] > 0, "ゴロアウトが一度も起きません", problems);
            Require(tally[(int)PlateResult.FlyOut] > 0, "フライアウトが一度も起きません", problems);
            Require(Hits(tally) > 0, "安打が一度も起きません", problems);
            Require(runs > 0, "得点が一度も入りません", problems);
            Require(human[(int)PlateResult.GroundOut] + human[(int)PlateResult.FlyOut] + Hits(human) > 0, "人の打席で打球が一度も飛びません", problems);
            Require(Hits(human) > 0, "人の打席で安打が一度も出ません", problems);
            Require(humanRuns > 0, "人のチームに得点が一度も入りません", problems);
            return problems;
        }

        /// <summary>Flow を通して人の席の操縦役に 1 試合を遊ばせる（等速、1 秒 <see cref="FramesPerSecond"/> フレーム）。</summary>
        public static PlayResult Play(BallConfig config, FlowConfig flow, int seed, PilotSkill? skill = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var ballFlow = new BallFlow(config, flow, seed);
            Press(ballFlow, InputKey.Confirm);
            Press(ballFlow, InputKey.Confirm);
            var pilot = new Pilot(ballFlow, skill);
            var frame = 0;
            while (frame < MaxFrames && ballFlow.Screen != FlowScreen.Result)
            {
                frame++;
                pilot.Step();
                ballFlow.Advance((double)frame / FramesPerSecond);
            }

            pilot.Finish();
            return new PlayResult(seed, ballFlow.Screen, ballFlow.Game, frame, pilot);
        }

        /// <summary>安打（内野安打・単打〜三塁打・本塁打）の数。</summary>
        public static int Hits(IReadOnlyList<int> tally)
        {
            if (tally == null) { throw new ArgumentNullException(nameof(tally)); }
            return tally[(int)PlateResult.InfieldHit] + tally[(int)PlateResult.OneBaseHit] + tally[(int)PlateResult.TwoBaseHit] + tally[(int)PlateResult.ThreeBaseHit] + tally[(int)PlateResult.HomeRun];
        }

        private static void Require(bool ok, string problem, List<string> problems)
        {
            if (!ok) { problems.Add(problem); }
        }

        private static void Press(BallFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key, flow.InputVersion));
            flow.Advance(0);
        }
    }
}
