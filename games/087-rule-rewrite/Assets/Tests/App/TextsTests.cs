using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class TextsTests
    {
        [Test]
        public void SentencesComeFromWordData_AndDuplicatesAreMerged()
        {
            // BOT IS ME を横と縦の 2 か所に作る（同じ意味は 1 行）。
            var levels = LevelBook.Parse(
                "legend\nB thing BOT\nb text BOT\n= text IS\nm text ME\nend\nlevel 二重\nmap\nb=m.\n=...\nm..B\nend\n",
                AppLab.Words).Require();
            var puzzle = new Puzzle(levels.Levels[0], AppLab.Words);
            Assert.That(puzzle.Rules.Count, Is.EqualTo(2));
            var lines = Texts.DistinctRules(puzzle.Rules).Select(r => Texts.Sentence(r, AppLab.Words)).ToArray();
            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Is.EqualTo("BOT IS ME"));
        }

        [Test]
        public void EveryProductionLevelStartsWithItsRulesListed()
        {
            foreach (var level in AppLab.Levels.Levels)
            {
                var puzzle = new Puzzle(level, AppLab.Words);
                var lines = Texts.DistinctRules(puzzle.Rules).Select(r => Texts.Sentence(r, AppLab.Words)).ToList();
                Assert.That(lines, Has.Member("BOT IS ME"), level.Name);
                Assert.That(lines.Distinct().Count(), Is.EqualTo(lines.Count), level.Name);
            }
        }
    }
}
