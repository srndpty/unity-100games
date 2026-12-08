using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役に 1 試合を遊ばせた結果。</summary>
    public readonly struct PlayResult
    {
        public PlayResult(int seed, FlowScreen screen, bool finished, int humanRank, int frames, int sent, int rolls, bool clean, IReadOnlyList<string> failures, int[] landings)
        {
            Seed = seed;
            Screen = screen;
            Finished = finished;
            HumanRank = humanRank;
            Frames = frames;
            Sent = sent;
            Rolls = rolls;
            Clean = clean;
            Failures = failures;
            Landings = Array.AsReadOnly(landings);
        }

        public int Seed { get; }

        /// <summary>止めたときの画面（結果であること）。</summary>
        public FlowScreen Screen { get; }

        /// <summary>試合が全てのラウンドを終えた。</summary>
        public bool Finished { get; }

        /// <summary>人の席の順位（終わっていなければ 0）。</summary>
        public int HumanRank { get; }

        public int Frames { get; }

        public int Sent { get; }

        public int Rolls { get; }

        public bool Clean { get; }

        public IReadOnlyList<string> Failures { get; }

        /// <summary>種類ごとの止まった回数（<see cref="SquareKind"/> の番号）。</summary>
        public IReadOnlyList<int> Landings { get; }

        public override string ToString() =>
            $"シード {Seed}：{Screen} 終了 {Finished} 順位 {HumanRank} フレーム {Frames} キー {Sent} 振る {Rolls}{(Clean ? "" : " 照合：" + string.Join(" / ", Failures))}";
    }

    /// <summary>
    /// 製品の設定で遊べるかの検証（ビルド前と EditMode テスト）。Core の検証は負例のテストのために偏った設定も通すので、ここで確かめる（061）。
    /// 人の席の操縦役が実際の Flow の経路（タイトル → 遊び方 → 試合 → 結果、キーの意図、等速の時計）で、検証のシードの全てで
    /// 全てのラウンドを終えて結果に着き、送ったキーを全て照合する（072・073）。盤は 8 種のイベントが揃い、検証のシードを通して全ての種類に誰かが止まる。
    /// </summary>
    public static class Playability
    {
        /// <summary>1 秒のフレーム数（操縦役を回す時計）。</summary>
        public const int FramesPerSecond = 60;

        /// <summary>検証のシード（測定に使ったシード 1〜1000 とは分ける、071）。</summary>
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 7601, 7602, 7603, 7604, 7605, 7606, 7607, 7608 });

        /// <summary>遊べない理由の一覧（遊べるなら空）。</summary>
        public static IReadOnlyList<string> Problems(PartyConfig config, PlayConfig play) => Problems(config, play, Seeds);

        public static IReadOnlyList<string> Problems(PartyConfig config, PlayConfig play, IReadOnlyList<int> seeds)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (play == null) { throw new ArgumentNullException(nameof(play)); }
            if (seeds == null) { throw new ArgumentNullException(nameof(seeds)); }
            var problems = new List<string>();
            var board = StandardBoard.Create();
            try
            {
                config.Validate(board);
                play.Validate();
            }
            catch (ArgumentException e)
            {
                problems.Add("設定：" + e.Message);
                return problems;
            }

            foreach (var kind in board.MissingEvents()) { problems.Add($"盤に{Texts.SquareName(kind)}のマスがありません"); }

            var landed = new int[Enum.GetValues(typeof(SquareKind)).Length];
            foreach (var seed in seeds)
            {
                PlayResult result;
                try
                {
                    result = Play(config, play, seed);
                }
                catch (InvalidOperationException e)
                {
                    problems.Add($"シード {seed}：{e.Message}");
                    continue;
                }

                if (result.Screen != FlowScreen.Result || !result.Finished) { problems.Add($"結果に着きません：{result}"); }
                if (!result.Clean) { problems.Add($"操縦役の照合：{result}"); }
                if (result.Rolls == 0) { problems.Add($"人の番が一度もありません：{result}"); }
                for (var k = 0; k < landed.Length; k++) { landed[k] += result.Landings[k]; }
            }

            foreach (SquareKind kind in Enum.GetValues(typeof(SquareKind)))
            {
                if (kind != SquareKind.Start && landed[(int)kind] == 0) { problems.Add($"検証のシードで{Texts.SquareName(kind)}のマスに誰も止まりません"); }
            }

            return problems;
        }

        /// <summary>Flow を通して人の席の操縦役に 1 試合を遊ばせる（等速、1 秒 <see cref="FramesPerSecond"/> フレーム）。</summary>
        public static PlayResult Play(PartyConfig config, PlayConfig play, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (play == null) { throw new ArgumentNullException(nameof(play)); }
            var flow = new PartyFlow(config, play, seed);
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            var pilot = new Pilot(flow);
            var maxFrames = MaxFrames(config, play);
            var frame = 0;
            while (frame < maxFrames && flow.Screen != FlowScreen.Result)
            {
                frame++;
                pilot.Step();
                flow.Advance((double)frame / FramesPerSecond);
            }

            pilot.Finish();
            var match = flow.Match;
            var finished = match != null && match.Status == MatchStatus.Finished;
            var landings = new int[Enum.GetValues(typeof(SquareKind)).Length];
            for (var k = 0; k < landings.Length; k++) { landings[k] = flow.LandingsOn((SquareKind)k); }
            return new PlayResult(seed, flow.Screen, finished, finished ? match!.Ranks()[PartyFlow.HumanSeat] : 0, frame, pilot.Sent, pilot.Rolls, pilot.Clean, pilot.Failures, landings);
        }

        /// <summary>
        /// 1 試合の演出の長さの上界から決めたフレーム数（手番ごとに最も長い演出を数える）。1 フレームに進む Tick は時計の分と
        /// <see cref="PlayConfig.MaxTicksPerFrame"/>（超えた分は捨てられる）の小さい方なので、時計で数えたフレーム数と上限で数えたフレーム数の大きい方を取る。
        /// さらに手番ごとに、操縦役が種類を選び・振り・照合する分のフレームを足す。
        /// </summary>
        public static long MaxFrames(PartyConfig config, PlayConfig play)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (play == null) { throw new ArgumentNullException(nameof(play)); }
            var turns = (long)config.Rounds * PartyConfig.Players;
            var turn = (long)play.CpuThinkTicks + play.RollTicks + ((long)Dice.MaxFace * play.StepTicks) + play.LandTicks + (8L * play.EffectTicks) + (2L * play.RoundTicks) + 4;
            var ticks = play.OrderRevealTicks + (turn * turns);
            var byClock = (ticks * FramesPerSecond / play.TicksPerSecond) + 1;
            var byBudget = (ticks + play.MaxTicksPerFrame - 1) / play.MaxTicksPerFrame;
            return Math.Max(byClock, byBudget) + (PilotFramesPerTurn * turns) + FramesPerSecond;
        }

        /// <summary>手番ごとに操縦役が使うフレーム（種類の選択・照合・振る・照合）。</summary>
        private const long PilotFramesPerTurn = 4;

        private static void Press(PartyFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key, flow.InputVersion));
            flow.Advance(0);
        }
    }
}
