using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>5 問の解答（Data/Solutions.txt）を再生してクリアし、ログを検算する。</summary>
    public sealed class SolutionTests
    {
        // 解答を最後まで再生した進行のハッシュ（.NET と Mono の両方で一致することを確かめる）。
        private static readonly uint[] _finalHashes = { 0x91DEE176u, 0xF4478AD2u, 0xB16CF249u, 0xDDB9FE8Du, 0xDB7182E7u };

        private static LevelBook Book => LevelBook.Parse(Lab.DataText("Levels.txt")).Require();

        private static SolutionBook Solutions => SolutionBook.Parse(Lab.DataText("Solutions.txt"), Book.Levels.Count).Require();

        [Test]
        public void 問題は5問()
        {
            Assert.That(Book.Levels.Count, Is.EqualTo(5));
            Assert.That(Solutions.Routes.Count, Is.EqualTo(5));
        }

        [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void 解答でクリアでき_ログの検算が通る(int number)
        {
            var level = Book.Levels[number - 1];
            var route = Solutions.Routes[number - 1];
            var log = new TimeLog();
            var run = Lab.Run(level, null, log);
            Assert.That(route.Play(run), Is.True, "クリアできない");
            Assert.That(run.RewindTicks, Is.GreaterThan(0), "巻き戻しを使っていない");

            var audit = LogAudit.Check(level, new RewindConfig(), log);
            Assert.That(audit.Error, Is.Null);
            Assert.That(audit.Rewinds, Is.EqualTo(run.RewindTicks));
            TestContext.WriteLine($"問 {number}: {audit.Entries} 行、進む {audit.Forwards}、戻る {audit.Rewinds}、巻き戻しの一致 {audit.RewindMatches}、免疫の一致 {audit.ImmuneMatches}、ハッシュ 0x{run.Hash():X8}");
            if (_finalHashes[number - 1] != 0) { Assert.That(run.Hash(), Is.EqualTo(_finalHashes[number - 1]), "最後のハッシュ"); }
        }

        [Test]
        public void 最後のハッシュは固定値()
        {
            Assert.That(Array.IndexOf(_finalHashes, 0u), Is.EqualTo(-1), "固定値が埋まっていない");
        }
    }
}
