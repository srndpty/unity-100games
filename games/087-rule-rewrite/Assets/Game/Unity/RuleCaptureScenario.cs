#nullable enable
using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 撮影台本。乱数は使わず、解答手順と決めた手を Flow に送って Tick で進める。
    /// 各場面の条件（規則が成り立った・崩れた・変身した・行き詰まった）を確かめてから撮り、成り立たなければ失敗にする。
    /// </summary>
    public sealed class RuleCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        // 4 問目で右へ進み続けると、BOT IS MELT のまま EMBER IS HOT の床に入って溶ける。
        private const string MeltMoves = "RRRRRR";

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<RuleGame>();
            if (game == null || game.Flow == null) { throw new InvalidOperationException("RuleGame がシーンにありません。"); }
            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriver = true;
            var flow = game.Flow;
            var solutions = SolutionsOf(game);
            capture.Record("levels", flow.Levels.Count.ToString(CultureInfo.InvariantCulture));

            game.Draw();
            await capture.ShootAsync("01-title", "タイトル（後ろは 1 問目の始めの盤）");

            Press(game, FlowKey.Down);
            Press(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.HowTo, "遊び方の画面");
            await capture.ShootAsync("02-howto", "遊び方");
            Press(game, FlowKey.Back);
            Press(game, FlowKey.Up);
            Press(game, FlowKey.Confirm);
            Press(game, FlowKey.Right);
            Press(game, FlowKey.Right);
            Expect(flow.Screen == FlowScreen.Select && flow.Cursor == 2, "一覧で 3 問目を選ぶ");
            await capture.ShootAsync("03-select", "問題の一覧（3 問目の始めの盤を左に描く）");

            // 1 問目：STAR IS GOAL を作って勝つ。
            Begin(game, 0);
            await capture.ShootAsync("04-level1-start", "1 問目の始め（STAR IS GOAL が欠けている）");
            Play(game, solutions.Moves[0], () => Has(flow, "STAR", "GOAL"));
            await capture.ShootAsync("05-rule-made", "GOAL を押して STAR IS GOAL ができた（文字が明るくなり、一覧に出る）");
            Finish(game, solutions.Moves[0]);
            Expect(flow.Screen == FlowScreen.Result, "結果の画面");
            capture.Record("level1Hash", flow.Puzzle!.Hash().ToString(CultureInfo.InvariantCulture));
            await capture.ShootAsync("06-result", "1 問目のクリア");

            // 2 問目：WALL IS SOLID を崩すと、壁を通れる。
            Begin(game, 1);
            Play(game, solutions.Moves[1], () => !Has(flow, "WALL", "SOLID"));
            await capture.ShootAsync("07-rule-broken", "WALL IS SOLID を崩した（文字が暗くなり、一覧から消える）");

            // 8 問目：WALL IS STAR で壁が星に変わる。
            Begin(game, 7);
            Play(game, solutions.Moves[7], () => Has(flow, "WALL", "STAR"));
            await capture.ShootAsync("08-transform", "WALL IS STAR で壁が星に変わった");

            // 4 問目：熱い床で溶けて、操作できる物がなくなる。
            Begin(game, 3);
            Play(game, MeltMoves, () => flow.Puzzle!.Status == PuzzleStatus.Stuck);
            Expect(flow.Puzzle!.Status == PuzzleStatus.Stuck, "溶けて行き詰まる");
            await capture.ShootAsync("09-stuck", "BOT が溶けて行き詰まった（戻すかやり直す）");

            Press(game, FlowKey.Undo);
            Expect(flow.Puzzle.Status == PuzzleStatus.Playing, "戻すと遊べる");
            Press(game, FlowKey.Back);
            Expect(flow.Screen == FlowScreen.Paused, "一時停止");
            await capture.ShootAsync("10-paused", "一時停止（戻した後の盤）");
        }

        private static SolutionBook SolutionsOf(RuleGame game)
        {
            var settings = game.Settings ?? throw new InvalidOperationException("RuleSettings がありません。");
            return settings.Load().Solutions;
        }

        private static void Press(RuleGame game, FlowKey key)
        {
            Playability.Press(game.Flow!, key);
            Settle(game);
        }

        /// <summary>一覧へ移ってから問題を選んで始める。</summary>
        private static void Begin(RuleGame game, int level)
        {
            var flow = game.Flow!;
            for (int guard = 0; flow.Screen != FlowScreen.Select; guard++)
            {
                Expect(guard < 8, "一覧へ戻る");
                switch (flow.Screen)
                {
                    case FlowScreen.Title: Press(game, FlowKey.Confirm); break;
                    case FlowScreen.Paused:
                        // 一時停止の Esc は遊ぶ画面へ戻るので、「問題の一覧へ」を選ぶ。
                        Press(game, FlowKey.Down);
                        Press(game, FlowKey.Down);
                        Press(game, FlowKey.Confirm);
                        break;
                    default: Press(game, FlowKey.Back); break;
                }
            }

            while (flow.Cursor < level) { Press(game, FlowKey.Right); }
            while (flow.Cursor > level) { Press(game, FlowKey.Left); }
            Press(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.Play && flow.LevelIndex == level, $"{level + 1} 問目を始める");
        }

        /// <summary>手を 1 つずつ送り、<paramref name="until"/> が成り立った手で止まる。成り立たなければ失敗。</summary>
        private static void Play(RuleGame game, string moves, Func<bool> until)
        {
            var flow = game.Flow!;
            for (int i = flow.Puzzle!.Moves; i < moves.Length; i++)
            {
                Press(game, Key(moves[i]));
                if (until()) { return; }
            }

            throw new InvalidOperationException("撮る場面に届かなかった");
        }

        /// <summary>解答手順の残りを送って勝ち、結果の画面まで進める。</summary>
        private static void Finish(RuleGame game, string moves)
        {
            var flow = game.Flow!;
            for (int i = flow.Puzzle!.Moves; i < moves.Length; i++) { Press(game, Key(moves[i])); }
            Expect(flow.Puzzle.Status == PuzzleStatus.Won, "解答手順で勝つ");
            for (int t = 0; t <= flow.Settings.WinDelayTicks; t++) { game.StepTick(); }
        }

        // 滑る演出が終わるまで進めてから撮る。
        private static void Settle(RuleGame game)
        {
            for (int t = 0; t < game.Flow!.Settings.SlideTicks; t++) { game.StepTick(); }
            game.Draw();
        }

        private static bool Has(RuleFlow flow, string subject, string complement)
        {
            var words = flow.Words;
            return words.TryFind(subject, out var s) && words.TryFind(complement, out var c) && flow.Puzzle!.Rules.Has(s.Index, c);
        }

        private static FlowKey Key(char c) => Solver.FromLetter(c) switch
        {
            Direction.Up => FlowKey.Up,
            Direction.Down => FlowKey.Down,
            Direction.Left => FlowKey.Left,
            _ => FlowKey.Right,
        };

        private static void Expect(bool condition, string what)
        {
            if (!condition) { throw new InvalidOperationException("撮影の場面になっていない: " + what); }
        }
    }
}
