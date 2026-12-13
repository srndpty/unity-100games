using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>本番の 10 問（Data/Levels.txt）と解答手順（Data/Solutions.txt）。</summary>
    public sealed class ProductionTests
    {
        /// <summary>文字を動かせない盤を調べ尽くす局面の上限。</summary>
        public const int FixedTextLimit = 200_000;

        private static LevelBook? _levels;
        private static SolutionBook? _solutions;

        internal static LevelBook Levels => _levels ??= LevelBook.Parse(Lab.DataText("Levels.txt"), Lab.Words).Require();

        internal static SolutionBook Solutions => _solutions ??= SolutionBook.Parse(Lab.DataText("Solutions.txt"), Levels.Count).Require();

        [Test]
        public void TenLevels()
        {
            Assert.That(Levels.Count, Is.EqualTo(10));
            Assert.That(Levels.Levels.Select(l => l.Hint.Length > 0), Is.All.True, "全ての問に案内がある");
        }

        [Test]
        public void EverySolutionWinsExactlyAtItsLastMove([Range(0, 9)] int index)
        {
            var puzzle = new Puzzle(Levels.Levels[index], Lab.Words);
            string moves = Solutions.Moves[index];
            for (int i = 0; i < moves.Length; i++)
            {
                Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Playing), $"{i} 手目の前");
                Assert.That(Solver.TryParseLetter(moves[i], out var d), Is.True);
                Assert.That(puzzle.Move(d), Is.EqualTo(MoveResult.Moved), $"{i + 1} 手目（{moves[i]}）が動かない");
            }

            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Won));
        }

        /// <summary>主要なギミック（規則の書き換え）を使わずには解けない：文字を動かせない盤を調べ尽くして勝てない。</summary>
        [Test]
        public void CannotBeSolvedWithoutMovingText([Range(0, 9)] int index)
        {
            var result = Solver.Solve(Levels.Levels[index], Lab.Words, FixedTextLimit, EngineOptions.FixedText);
            Assert.That(result.Status, Is.EqualTo(SolveStatus.Unsolvable), $"局面 {result.Explored}・手順 {result.Moves}");
        }

        /// <summary>各問の要の規則（狙いの仕掛け）が、勝った時点で成り立っている・崩れている。</summary>
        [TestCase(0, "STAR IS GOAL", true)]
        [TestCase(1, "WALL IS SOLID", false)]
        [TestCase(2, "CRATE IS PUSH", true)]
        [TestCase(3, "EMBER IS HOT", false)]
        [TestCase(4, "CRATE IS ME", true)]
        [TestCase(5, "CRATE IS GOAL", true)]
        [TestCase(6, "BOT IS GOAL", true)]
        [TestCase(7, "WALL IS STAR", true)]
        [TestCase(8, "STAR IS STAR", true)]
        [TestCase(8, "CRATE IS STAR", true)]
        [TestCase(9, "CRATE IS PUSH", true)]
        [TestCase(9, "WALL IS SOLID", false)]
        public void KeyRuleAtWin(int index, string sentence, bool holds)
        {
            var puzzle = new Puzzle(Levels.Levels[index], Lab.Words);
            bool before = Holds(puzzle, sentence);
            Lab.Play(puzzle, Solutions.Moves[index]);
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Won));
            Assert.That(Holds(puzzle, sentence), Is.EqualTo(holds), "勝った時点");
            Assert.That(before, Is.EqualTo(!holds), "始めは逆（文字を動かして作った・崩した）");
        }

        private static bool Holds(Puzzle puzzle, string sentence)
        {
            string[] w = sentence.Split(' ');
            Assert.That(Lab.Words.TryFind(w[0], out var subject), Is.True);
            Assert.That(Lab.Words.TryFind(w[2], out var complement), Is.True);
            return puzzle.Rules.Has(subject.Index, complement);
        }

        /// <summary>整数だけの規則なので、解答手順の最終ハッシュは .NET と Mono で一致する。</summary>
        [Test]
        public void SolutionHashesAreFixed()
        {
            var h = new TileMotion.StateHash(TileMotion.StateHash.Seed);
            for (int i = 0; i < Levels.Count; i++)
            {
                var puzzle = new Puzzle(Levels.Levels[i], Lab.Words);
                Lab.Play(puzzle, Solutions.Moves[i]);
                h.Mix(puzzle.Hash());
            }

            Assert.That(h.Value, Is.EqualTo(ExpectedHash), $"0x{h.Value:X8}");
        }

        private const uint ExpectedHash = 0x3A194D59u;

        [Test]
        [Explicit("最短手数を求める（重い）。問題を変えたら流して Solutions.txt と README を見直す")]
        public void ShortestSolutions()
        {
            for (int i = 0; i < Levels.Count; i++)
            {
                var sw = Stopwatch.StartNew();
                var r = Solver.Solve(Levels.Levels[i], Lab.Words, 3_000_000);
                TestContext.Progress.WriteLine($"{i + 1} {r.Status} len={r.Moves.Length} states={r.Explored} {sw.ElapsedMilliseconds}ms {r.Moves}");
                var p = new Puzzle(Levels.Levels[i], Lab.Words);
                Lab.Play(p, r.Moves);

                TestContext.Progress.WriteLine("   " + string.Join(", ", p.Rules.Rules.Select(x => $"{Lab.Words.NounName(x.Subject)} IS {Lab.Words.NameOf(x.Complement)}")));
            }
        }
    }
}
