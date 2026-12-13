using System;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>語データ・問題データの読み込みと、データの追加で新しい規則を入れられること。</summary>
    public sealed class DataTests
    {
        private static readonly string[] _nouns = { "BOT", "WALL", "CRATE", "STAR", "POOL", "EMBER" };
        private static readonly int[] _ids = { 1, 2, 3, 4 };

        [Test]
        public void ProductionWords_HaveSixNounsAndEightSingleTraitProperties()
        {
            var words = Lab.Words;
            Assert.That(words.Nouns, Is.EqualTo(_nouns));
            Assert.That(words.PropertyCount, Is.EqualTo(8), "ルール語彙 8 種");
            var traits = words.Properties.Select(p => p.Traits).ToArray();
            Assert.That(traits, Is.EquivalentTo(WordBook.AllTraits), "8 語がそれぞれ別の基本の特性を 1 つずつ指す");
        }

        [TestCase("noun BOT\nnoun BOT\nprop ME = Controlled", 2, "重複")]
        [TestCase("noun BOT\nprop BOT = Controlled", 2, "重複")]
        [TestCase("noun IS\nprop ME = Controlled", 1, "予約語")]
        [TestCase("noun bot\nprop ME = Controlled", 1, "英大文字")]
        [TestCase("noun ABCDEFGHI\nprop ME = Controlled", 1, "長さ")]
        [TestCase("noun BOT\nprop ME = Fly", 2, "未知の特性")]
        [TestCase("noun BOT\nprop ME = Push + Push", 2, "重複")]
        [TestCase("noun BOT\nprop ME Controlled", 2, "prop 名前 =")]
        [TestCase("noun BOT\nverb ME = Push", 2, "未知の行")]
        [TestCase("noun BOT\n", 2, "性質の語が 1 つもありません")]
        public void WordDataErrors_HaveLineAndReason(string text, int line, string reason)
        {
            var result = WordBook.Parse(text);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Errors.Any(e => e.Line == line && e.Message.Contains(reason, StringComparison.Ordinal)), Is.True,
                string.Join(" / ", result.Errors));
        }

        [Test]
        public void TooManyNouns_AreRejected()
        {
            string text = string.Concat(Enumerable.Range(0, WordBook.MaxNouns + 1).Select(i => $"noun N{(char)('A' + i)}\n")) + "prop ME = Controlled\n";
            var result = WordBook.Parse(text);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Errors.Any(e => e.Message.Contains("名詞は", StringComparison.Ordinal)), Is.True);

            string atLimit = string.Concat(Enumerable.Range(0, WordBook.MaxNouns).Select(i => $"noun N{(char)('A' + i)}\n")) + "prop ME = Controlled\n";
            Assert.That(WordBook.Parse(atLimit).Ok, Is.True, "上限ちょうどは受け付ける");
        }

        /// <summary>完了判定：新しい規則をデータの追加だけで導入できる（コードは変えない）。</summary>
        [Test]
        public void NewRuleWordsCanBeAddedByDataOnly()
        {
            var words = WordBook.Parse(Lab.DataText("Words.txt") + "\nnoun LAMP\nprop WARD = Stop + Defeat\n").Require();
            string legend = Lab.Legend.Replace("\nend\n", "\nL thing LAMP\nx text LAMP\ny text WARD\nend\n", StringComparison.Ordinal);
            var level = LevelBook.Parse(legend + "level 追加\nmap\nb=m..\nx=y..\n.BL..\nend\n", words).Require().Levels[0];
            var puzzle = new Puzzle(level, words);

            Assert.That(words.TryFind("LAMP", out var lamp) && lamp.Kind == WordKind.Noun, Is.True);
            Assert.That(puzzle.Resolution.TraitsOfNoun(lamp.Index), Is.EqualTo(Trait.Stop | Trait.Defeat));
            Assert.That(puzzle.Move(Direction.Right), Is.EqualTo(MoveResult.Blocked), "WARD の Stop で通れない");

            var harmful = LevelBook.Parse(legend + "level 追加2\nmap\nb=m..\nx=y..\nx=u..\n.BL..\nend\n", words).Require().Levels[0];
            var pushing = new Puzzle(harmful, words);
            Assert.That(pushing.Move(Direction.Right), Is.EqualTo(MoveResult.Moved), "PUSH を足すと押せる（Push が Stop より優先）");

            var transform = LevelBook.Parse(legend + "level 追加3\nmap\nb=m..\nc=x..\n.BC..\nend\n", words).Require().Levels[0];
            Assert.That(new Puzzle(transform, words).Board.Pieces.Count(p => !p.Glyph.IsText && p.Glyph.Noun == lamp.Index), Is.EqualTo(1),
                "新しい名詞にも変身できる");
        }

        [Test]
        public void LevelIdsFollowReadingOrder()
        {
            var level = Lab.Level("b=m", ".B.", "...");
            Assert.That(level.Start.Pieces.Select(p => p.Id), Is.EqualTo(_ids));
            Assert.That(level.Start.Pieces.Select(p => (p.X, p.Y)), Is.EqualTo(new[] { (0, 0), (1, 0), (2, 0), (1, 1) }));
        }

        [TestCase(new[] { "b=m", ".B?", "..." }, "凡例にない文字")]
        [TestCase(new[] { "b=m", ".B", "..." }, "行の長さ")]
        [TestCase(new[] { "b=m", "...", "..." }, "操作できる物がありません")]
        [TestCase(new[] { "b=mS", "s=g.", ".B.." }, "")]
        [TestCase(new[] { "b=m", "b=g", "..B" }, "既に勝っています")]
        [TestCase(new[] { "b=m", ".B.", "..." }, "")]
        public void LevelErrors(string[] rows, string reason)
        {
            var result = LevelBook.Parse(Lab.LevelText(rows), Lab.Words);
            if (reason.Length == 0)
            {
                Assert.That(result.Ok, Is.True, string.Join(" / ", result.Errors));
                return;
            }

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Errors.Any(e => e.Message.Contains(reason, StringComparison.Ordinal)), Is.True, string.Join(" / ", result.Errors));
        }

        [Test]
        public void LevelSizeLimits()
        {
            string wide = "b=m" + new string('.', LevelBook.MaxWidth - 3);
            string row = ".B" + new string('.', LevelBook.MaxWidth - 2);
            Assert.That(LevelBook.Parse(Lab.LevelText(wide, row, row), Lab.Words).Ok, Is.True, "幅の上限ちょうど");
            Assert.That(LevelBook.Parse(Lab.LevelText(wide + ".", row + ".", row + "."), Lab.Words).Ok, Is.False, "幅の上限 + 1");

            var rows = Enumerable.Repeat("...", LevelBook.MaxHeight - 2).Prepend(".B.").Prepend("b=m").ToArray();
            Assert.That(LevelBook.Parse(Lab.LevelText(rows), Lab.Words).Ok, Is.True, "高さの上限ちょうど");
            Assert.That(LevelBook.Parse(Lab.LevelText(rows.Append("...").ToArray()), Lab.Words).Ok, Is.False, "高さの上限 + 1");
            Assert.That(LevelBook.Parse(Lab.LevelText("b=m", ".B."), Lab.Words).Ok, Is.False, "高さが最小より小さい");
        }

        [Test]
        public void LegendAndStructureErrors()
        {
            Assert.That(LevelBook.Parse("level x\nmap\nb=m\n.B.\n...\nend\n", Lab.Words).Errors.Any(e => e.Message.Contains("凡例が必要", StringComparison.Ordinal)), Is.True);
            Assert.That(LevelBook.Parse("legend\nB thing ME\nend\n", Lab.Words).Errors.Any(e => e.Message.Contains("名詞だけ", StringComparison.Ordinal)), Is.True);
            Assert.That(LevelBook.Parse("legend\n. thing BOT\nend\n", Lab.Words).Errors.Any(e => e.Message.Contains("使えない文字", StringComparison.Ordinal)), Is.True);
            Assert.That(LevelBook.Parse("legend\nB thing BOT\nB text BOT\nend\n", Lab.Words).Errors.Any(e => e.Line == 3), Is.True);
            Assert.That(LevelBook.Parse(Lab.Legend + "level x\nmap\nb=m\n", Lab.Words).Errors.Any(e => e.Message.Contains("閉じていません", StringComparison.Ordinal)), Is.True);
        }
    }

    /// <summary>1 手の段の列：順序は段の宣言から検証する（パーサ・解決器・各段は順序を知らない）。</summary>
    public sealed class PipelineTests
    {
        private static readonly string[] _production = { "Move", "Parse", "Resolve", "Transform", "Interact", "Judge" };
        private static readonly string[] _unknown = { "Move", "Fly" };

        [Test]
        public void ProductionOrderIsValid()
        {
            Assert.That(TurnPipeline.Turn.StageNames, Is.EqualTo(_production));
            Assert.That(TurnPipeline.Validate(TurnPipeline.Turn.StageNames), Is.Empty);
            Assert.That(TurnPipeline.Validate(TurnPipeline.Settle.StageNames), Is.Empty);
        }

        [TestCase(new[] { "Parse", "Move", "Resolve", "Transform", "Interact", "Judge" }, "Parse")]
        [TestCase(new[] { "Move", "Resolve", "Parse", "Transform", "Interact", "Judge" }, "Resolve")]
        [TestCase(new[] { "Move", "Parse", "Resolve", "Interact", "Transform", "Judge" }, "Interact")]
        [TestCase(new[] { "Move", "Parse", "Resolve", "Transform", "Judge", "Interact" }, "Judge")]
        [TestCase(new[] { "Move", "Parse", "Transform", "Resolve", "Interact", "Judge" }, "Transform")]
        [TestCase(new[] { "Parse", "Resolve", "Transform", "Interact", "Judge", "Move" }, "Move")]
        [TestCase(new[] { "Move", "Parse", "Parse", "Resolve", "Transform", "Interact", "Judge" }, "重複")]
        public void WrongOrdersAreRejectedWithReason(string[] order, string blamed)
        {
            var errors = TurnPipeline.Validate(order);
            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors.Any(e => e.Contains(blamed, StringComparison.Ordinal)), Is.True, string.Join(" / ", errors));
        }

        [Test]
        public void UnknownStageIsAnError()
        {
            Assert.Throws<ArgumentException>(() => TurnPipeline.FromNames(_unknown));
        }
    }
}
