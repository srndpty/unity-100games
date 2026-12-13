using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：規則を壊したら即座に無効化する。</summary>
    public sealed class ImmediateInvalidationTests
    {
        private static readonly string[] _wallMap =
        {
            ".....",
            "w=oW.",
            "..B..",
            "b=m..",
        };

        [Test]
        public void BrokenSolidRule_LetsBotThroughOnNextMove()
        {
            var puzzle = Lab.Puzzle(_wallMap);
            Assert.That(puzzle.Rules.Has(Lab.Noun("WALL"), Lab.Glyph('o').Word), Is.True);

            Assert.That(puzzle.Move(Direction.Up), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.Rules.Has(Lab.Noun("WALL"), Lab.Glyph('o').Word), Is.False, "o を押し上げた手で文が崩れる");
            Assert.That(puzzle.Resolution.TraitsOfNoun(Lab.Noun("WALL")), Is.EqualTo(Trait.None));

            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            var bot = Lab.One(puzzle.Board, 'B');
            Assert.That((bot.X, bot.Y), Is.EqualTo((3, 1)));
        }

        [Test]
        public void IntactSolidRule_BlocksBot()
        {
            var puzzle = Lab.Puzzle(_wallMap);
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.Move(Direction.Up), Is.EqualTo(MoveResult.Blocked));
        }

        private static readonly string[] _hotMap =
        {
            "..e....",
            "..=....",
            ".Ct....",
            ".BE....",
            "b=m....",
            "b=l....",
            "c=m....",
        };

        [Test]
        public void HotRuleBrokenInSameMove_DoesNotMeltBot()
        {
            var puzzle = Lab.Puzzle(_hotMap);
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));

            Assert.That(puzzle.LastReport.Destroyed, Is.Empty, "再解析は相互作用より前の段にある");
            Assert.That(puzzle.Rules.Has(Lab.Noun("EMBER"), Lab.Glyph('t').Word), Is.False);
            var bot = Lab.One(puzzle.Board, 'B');
            Assert.That((bot.X, bot.Y), Is.EqualTo((2, 3)));
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Playing));
        }

        [Test]
        public void HotRuleIntact_MeltsBot()
        {
            var map = (string[])_hotMap.Clone();
            map[6] = ".......";
            var puzzle = Lab.Puzzle(map);
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));

            Assert.That(puzzle.LastReport.Destroyed.Count, Is.EqualTo(1));
            Assert.That(puzzle.LastReport.Destroyed[0].Cause, Is.EqualTo(DestroyCause.Melt));
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Stuck));
        }

        [Test]
        public void BrokenMeRule_LeavesNothingToControl()
        {
            var puzzle = Lab.Puzzle(
                ".....",
                ".b=m.",
                "...B.");
            Assert.That(puzzle.Move(Direction.Up), Is.EqualTo(MoveResult.Moved));

            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Stuck));
            Assert.That(puzzle.Move(Direction.Down), Is.EqualTo(MoveResult.Refused));
            Assert.That(puzzle.Moves, Is.EqualTo(1));
        }

        [Test]
        public void OverlappingSentences_BreakingOneKeepsTheOther()
        {
            var rules = RuleParser.Parse(Lab.Board(
                "b=c=m",
                ".....",
                "....."));
            Assert.That(rules.Count, Is.EqualTo(2));
            Assert.That(rules.Has(Lab.Noun("BOT"), Word.Noun(Lab.Noun("CRATE"))), Is.True);
            Assert.That(rules.Has(Lab.Noun("CRATE"), Lab.Glyph('m').Word), Is.True);

            var broken = RuleParser.Parse(Lab.Board(
                "b.c=m",
                ".=...",
                "....."));
            Assert.That(broken.Count, Is.EqualTo(1));
            Assert.That(broken.Has(Lab.Noun("CRATE"), Lab.Glyph('m').Word), Is.True);
        }
    }

    /// <summary>規則のパーサ：盤の文字の並びだけから文を読む。</summary>
    public sealed class RuleParserTests
    {
        [Test]
        public void ReadsAcrossAndDown()
        {
            var rules = RuleParser.Parse(Lab.Board(
                "b=m",
                "=..",
                "g.."));
            Assert.That(rules.Count, Is.EqualTo(2), "横の b = m と縦の b = g");
            Assert.That(rules.Has(Lab.Noun("BOT"), Lab.Glyph('m').Word), Is.True);
            Assert.That(rules.Has(Lab.Noun("BOT"), Lab.Glyph('g').Word), Is.True);

            var down = RuleParser.Parse(Lab.Board(
                "s..",
                "=..",
                "g.."));
            Assert.That(down.Rules[0].Orientation, Is.EqualTo(Orientation.Down));
        }

        [TestCase("m=b")]
        [TestCase("==m")]
        [TestCase("b=b=")]
        [TestCase("bm=")]
        [TestCase("b.=m")]
        public void IgnoresMalformedSequences(string row)
        {
            var rules = RuleParser.Parse(Lab.Board(row, new string('.', row.Length)));
            if (row == "b=b=")
            {
                Assert.That(rules.Count, Is.EqualTo(1), "BOT IS BOT は成り立つ");
                return;
            }

            Assert.That(rules.Count, Is.EqualTo(0));
        }

        [Test]
        public void ActiveTextMarksOnlyPiecesInSentences()
        {
            var board = Lab.Board(
                "b=m.g",
                ".....");
            var rules = RuleParser.Parse(board);
            foreach (var p in board.Pieces)
            {
                bool expected = p.X <= 2;
                Assert.That(rules.IsActive(p.Id), Is.EqualTo(expected), $"駒 {p.Id}");
            }
        }
    }

    /// <summary>題材固有：相反する規則の優先度を固定する（README のルール表の各行）。</summary>
    public sealed class ConflictPriorityTests
    {
        [Test]
        public void SelfRuleBlocksTransform()
        {
            var locked = Lab.Puzzle("b=m..", "c=c..", "c=s..", ".C.B.");
            Assert.That(Lab.All(locked.Board, 'C').Count, Is.EqualTo(1), "CRATE IS CRATE があれば変身しない");

            var free = Lab.Puzzle("b=m..", ".....", "c=s..", ".C.B.");
            Assert.That(Lab.All(free.Board, 'C'), Is.Empty);
            Assert.That(Lab.All(free.Board, 'S').Count, Is.EqualTo(1));
        }

        [Test]
        public void TwoTransformTargets_EarlierNounInWordDataWins_RegardlessOfLayout()
        {
            var first = Lab.Puzzle("b=m..", "c=s..", "c=w..", ".C.B.");
            var second = Lab.Puzzle("b=m..", "c=w..", "c=s..", ".C.B.");
            Assert.That(Lab.Noun("WALL"), Is.LessThan(Lab.Noun("STAR")));
            Assert.That(Lab.All(first.Board, 'W').Count, Is.EqualTo(1));
            Assert.That(Lab.All(second.Board, 'W').Count, Is.EqualTo(1));
            Assert.That(first.Resolution, Is.EqualTo(second.Resolution));
        }

        [Test]
        public void TransformHappensOncePerMove()
        {
            var puzzle = Lab.Puzzle("b=m..", "c=s..", "s=w..", ".C.B.");
            Assert.That(Lab.All(puzzle.Board, 'S').Count, Is.EqualTo(1), "CRATE → STAR で止まり、同じ手に WALL へは続かない");
            Assert.That(puzzle.Move(Direction.Left), Is.EqualTo(MoveResult.Moved));
            Assert.That(Lab.All(puzzle.Board, 'W').Count, Is.EqualTo(1), "次の手で STAR → WALL");
        }

        [Test]
        public void SolidAndPush_IsPushable()
        {
            var both = Lab.Puzzle("b=m...", "c=o...", "c=u...", ".BC...");
            Assert.That(both.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(Lab.One(both.Board, 'C').X, Is.EqualTo(3));

            var solidOnly = Lab.Puzzle("b=m...", "c=o...", "......", ".BC...");
            Assert.That(solidOnly.Move(Direction.Right), Is.EqualTo(MoveResult.Blocked));
        }

        [Test]
        public void ControlledAndSolid_MovesItselfButBlocksOtherControlled()
        {
            var puzzle = Lab.Puzzle("b=m.", "b=o.", "c=m.", "..CB");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Blocked), "BOT は端で止まり、後ろの CRATE は SOLID の BOT に入れない");
            Assert.That(puzzle.Move(Direction.Left), Is.EqualTo(MoveResult.Moved));
            Assert.That(Lab.One(puzzle.Board, 'C').X, Is.EqualTo(1));
            Assert.That(Lab.One(puzzle.Board, 'B').X, Is.EqualTo(2));

            var soft = Lab.Puzzle("b=m.", "....", "c=m.", "..CB");
            Assert.That(soft.Move(Direction.Right), Is.EqualTo(MoveResult.Moved), "SOLID でなければ重なれる");
            Assert.That(Lab.One(soft.Board, 'C').X, Is.EqualTo(3));
        }

        [Test]
        public void HarmBeforeGoal_InSameCell()
        {
            var harm = Lab.Puzzle("b=m..", "s=g..", "s=h..", ".BS..");
            Assert.That(harm.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(harm.Status, Is.EqualTo(PuzzleStatus.Stuck));
            Assert.That(harm.LastReport.Destroyed[0].Cause, Is.EqualTo(DestroyCause.Defeat));

            var goal = Lab.Puzzle("b=m..", "s=g..", ".....", ".BS..");
            Assert.That(goal.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(goal.Status, Is.EqualTo(PuzzleStatus.Won));
        }

        [Test]
        public void ControlledAndHarm_DestroysItself()
        {
            var result = RuleEngine.Settle(Lab.Board("b=m.", "b=h.", "..B."), Lab.Words);
            Assert.That(result.Outcome, Is.EqualTo(TurnOutcome.Stuck));
            Assert.That(result.Report.Destroyed.Count, Is.EqualTo(1));
            Assert.That(result.Report.Destroyed[0].Cause, Is.EqualTo(DestroyCause.Defeat));
        }

        [Test]
        public void ControlledAndGoal_WinsImmediately()
        {
            Assert.That(RuleEngine.Settle(Lab.Board("b=m.", "b=g.", "..B."), Lab.Words).Outcome, Is.EqualTo(TurnOutcome.Won));

            var puzzle = Lab.Puzzle("b=..", "..g.", "..B.", "b=m.");
            Assert.That(puzzle.Move(Direction.Up), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.Status, Is.EqualTo(PuzzleStatus.Won));
        }

        [Test]
        public void SinkRemovesEverythingInCellOnce()
        {
            var puzzle = Lab.Puzzle("b=m...", "c=u...", "p=k...", ".BCP..");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.LastReport.Destroyed.Count, Is.EqualTo(2));
            Assert.That(Lab.All(puzzle.Board, 'C'), Is.Empty);
            Assert.That(Lab.All(puzzle.Board, 'P'), Is.Empty);

            var twoSinks = Lab.Puzzle("b=m....", "c=u.c=k", "p=k....", ".BCP...");
            Assert.That(twoSinks.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(twoSinks.LastReport.Destroyed.Count, Is.EqualTo(2), "SINK どうしでも 1 回で両方消える");
        }

        [Test]
        public void TextDoesNotSink()
        {
            var puzzle = Lab.Puzzle("b=m...", "p=k...", "......", ".BhP..");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(puzzle.LastReport.Destroyed, Is.Empty);
            Assert.That(Lab.One(puzzle.Board, 'h').X, Is.EqualTo(3));
            Assert.That(Lab.All(puzzle.Board, 'P').Count, Is.EqualTo(1));
        }
    }

    /// <summary>移動の段：押し出しの連鎖・端・通れない物・複数の操作できる物。</summary>
    public sealed class MovementTests
    {
        [Test]
        public void ChainBlockedByEdge_ChangesNothing()
        {
            var puzzle = Lab.Puzzle("b=m.", "c=u.", "....", ".BCC");
            var before = puzzle.Board;
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Blocked));
            Assert.That(puzzle.Board, Is.SameAs(before));
            Assert.That(puzzle.Moves, Is.EqualTo(0));
            Assert.That(puzzle.HistoryCount, Is.EqualTo(0));
            Assert.That(puzzle.Version, Is.EqualTo(0));
        }

        [Test]
        public void ChainBlockedBySolid()
        {
            var puzzle = Lab.Puzzle("b=m...", "c=u...", "w=o...", ".BCCW.");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Blocked));
        }

        [Test]
        public void ChainOfTextAndThingsMovesTogether()
        {
            var puzzle = Lab.Puzzle("b=m....", "c=u....", ".......", ".BCgs..");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(Lab.One(puzzle.Board, 'C').X, Is.EqualTo(3));
            Assert.That(Lab.One(puzzle.Board, 'g').X, Is.EqualTo(4));
            Assert.That(Lab.One(puzzle.Board, 's').X, Is.EqualTo(5));
        }

        [Test]
        public void SeveralControlledMoveFrontFirst()
        {
            var puzzle = Lab.Puzzle("b=m..", ".....", "BB...");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            var bots = Lab.All(puzzle.Board, 'B');
            Assert.That(bots[0].X + bots[1].X, Is.EqualTo(3), "両方とも 1 マス動く");
        }

        [Test]
        public void ControlledPushesSameCrateFromBehind()
        {
            var puzzle = Lab.Puzzle("b=m...", "c=u...", "......", "BBC...");
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Moved));
            Assert.That(Lab.One(puzzle.Board, 'C').X, Is.EqualTo(3), "前の BOT が 1 回押し、後ろの BOT は空いたマスに入る");
        }
    }
}
