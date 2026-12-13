using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：Undo で規則の状態も戻る。</summary>
    public sealed class UndoTests
    {
        private sealed class Snapshot
        {
            public Snapshot(Puzzle p)
            {
                Board = p.Board;
                Rules = p.Rules;
                Resolution = p.Resolution;
                Status = p.Status;
            }

            public Board Board { get; }
            public RuleSet Rules { get; }
            public Resolution Resolution { get; }
            public PuzzleStatus Status { get; }

            public void AssertSame(Puzzle p, string label)
            {
                Assert.That(p.Board, Is.EqualTo(Board), $"{label}: 盤");
                Assert.That(p.Rules, Is.EqualTo(Rules), $"{label}: 規則");
                Assert.That(p.Resolution, Is.EqualTo(Resolution), $"{label}: 性質");
                Assert.That(p.Status, Is.EqualTo(Status), $"{label}: 状態");
                Assert.That(RuleParser.Parse(p.Board), Is.EqualTo(p.Rules), $"{label}: 戻した盤から読み直した規則と一致");
                Assert.That(PropertyResolver.Resolve(p.Rules, p.Words), Is.EqualTo(p.Resolution), $"{label}: 規則から求め直した性質と一致");
            }
        }

        [Test]
        public void UndoAfterBreakingRule_RestoresRule()
        {
            var puzzle = Lab.Puzzle(".....", "w=oW.", "..B..", "b=m..");
            var before = new Snapshot(puzzle);
            puzzle.Move(Direction.Up);
            Assert.That(puzzle.Rules, Is.Not.EqualTo(before.Rules));

            Assert.That(puzzle.Undo(), Is.True);
            before.AssertSame(puzzle, "崩した手の Undo");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.Move(Direction.Up), Is.EqualTo(MoveResult.Blocked), "戻した規則で壁が通れなくなる");
        }

        [Test]
        public void UndoAfterTransform_RestoresKindWithSameId()
        {
            var puzzle = Lab.Puzzle("c=..", "..s.", "..B.", "b=m.", ".C..");
            int crateId = Lab.One(puzzle.Board, 'C').Id;
            var before = new Snapshot(puzzle);
            puzzle.Move(Direction.Up);
            Assert.That(puzzle.LastReport.Transformed.Count, Is.EqualTo(1));
            Assert.That(Lab.All(puzzle.Board, 'C'), Is.Empty);

            puzzle.Undo();
            before.AssertSame(puzzle, "変身の Undo");
            Assert.That(Lab.One(puzzle.Board, 'C').Id, Is.EqualTo(crateId));
        }

        [Test]
        public void UndoAfterSink_RestoresPieces()
        {
            var puzzle = Lab.Puzzle("b=m...", "c=u...", "p=k...", ".BCP..");
            var before = new Snapshot(puzzle);
            puzzle.Move(Direction.Right);
            Assert.That(puzzle.Board.Pieces.Count, Is.EqualTo(before.Board.Pieces.Count - 2));
            puzzle.Undo();
            before.AssertSame(puzzle, "沈んだ手の Undo");
        }

        [Test]
        public void UndoFromStuck_ResumesPlay()
        {
            var puzzle = Lab.Puzzle(".....", ".b=m.", "...B.");
            var before = new Snapshot(puzzle);
            puzzle.Move(Direction.Up);
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Stuck));
            Assert.That(puzzle.Undo(), Is.True);
            before.AssertSame(puzzle, "行き詰まりの Undo");
            Assert.That(puzzle.Move(Direction.Left), Is.EqualTo(MoveResult.Moved));
        }

        [Test]
        public void RandomMovesThenUndoAll_ReturnsThroughEveryState()
        {
            var puzzle = Lab.Puzzle(
                "........",
                ".b=m..C.",
                "........",
                "..c=u...",
                ".B..C...",
                "...p=k.P",
                "w=o..W..",
                "........");
            var states = new List<Snapshot> { new(puzzle) };
            uint rng = 12345;
            int stuck = 0;
            for (int i = 0; i < 400; i++)
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                if (puzzle.Move((Direction)(rng % 4)) != MoveResult.Moved) { continue; }
                if (puzzle.Status == PuzzleStatus.Playing)
                {
                    states.Add(new Snapshot(puzzle));
                    continue;
                }

                // 行き詰まった・勝った手はすぐ戻し、途中の Undo も同じく前の状態に戻ることを確かめる。
                stuck++;
                if (puzzle.Status == PuzzleStatus.Won) { break; }
                Assert.That(puzzle.Undo(), Is.True);
                states[states.Count - 1].AssertSame(puzzle, $"行き詰まり {stuck} 回目の Undo");
            }

            Assert.That(states.Count, Is.GreaterThan(30), "十分に動いた");
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Playing), "この盤に GOAL はない");
            Assert.That(puzzle.HistoryCount, Is.EqualTo(states.Count - 1));
            for (int i = states.Count - 2; i >= 0; i--)
            {
                Assert.That(puzzle.Undo(), Is.True);
                states[i].AssertSame(puzzle, $"{i} 手目");
            }

            Assert.That(puzzle.Undo(), Is.False, "始めより前には戻れない");
        }

        [Test]
        public void RestartCanBeUndone()
        {
            var puzzle = Lab.Puzzle("b=m..", ".....", ".B...");
            Assert.That(puzzle.Restart(), Is.False, "始めのままならやり直さない");
            puzzle.Move(Direction.Right);
            var moved = new Snapshot(puzzle);
            Assert.That(puzzle.Restart(), Is.True);
            Assert.That(puzzle.Board, Is.EqualTo(RuleEngine.Settle(puzzle.Level.Start, Lab.Words).Board));
            Assert.That(puzzle.Undo(), Is.True);
            moved.AssertSame(puzzle, "やり直しの Undo");
        }

        [Test]
        public void AfterWin_EverythingIsRefused()
        {
            var puzzle = Lab.Puzzle("b=m..", "s=g..", ".BS..");
            puzzle.Move(Direction.Right);
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Won));
            int version = puzzle.Version;
            uint hash = puzzle.Hash();

            Assert.That(puzzle.Move(Direction.Left), Is.EqualTo(MoveResult.Refused));
            Assert.That(puzzle.Undo(), Is.False);
            Assert.That(puzzle.Restart(), Is.False);
            Assert.That(puzzle.Version, Is.EqualTo(version));
            Assert.That(puzzle.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void HashDistinguishesStatesThatLookSameButDifferInHistory()
        {
            // 今の盤・手数・Undo の回数・履歴の深さが同じで、履歴の中身だけが違う 2 つ。
            var a = Lab.Puzzle("b=m..", ".....", "..B..", ".....");
            var b = Lab.Puzzle("b=m..", ".....", "..B..", ".....");
            a.Move(Direction.Right);
            a.Move(Direction.Left);
            b.Move(Direction.Down);
            b.Move(Direction.Up);
            Assert.That(a.Board, Is.EqualTo(b.Board));
            Assert.That((a.Moves, a.Undos, a.HistoryCount), Is.EqualTo((b.Moves, b.Undos, b.HistoryCount)));
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()), "履歴の中身が違えば以後（Undo の結果）が違う");

            a.Undo();
            b.Undo();
            Assert.That(a.Board, Is.Not.EqualTo(b.Board), "Undo の行き先が実際に違う");

            var c = Lab.Puzzle("b=m..", ".....", "..B..", ".....");
            c.Move(Direction.Right);
            c.Move(Direction.Left);
            c.Undo();
            Assert.That(c.Hash(), Is.EqualTo(a.Hash()), "同じ履歴なら同じハッシュ");
        }
    }
}
