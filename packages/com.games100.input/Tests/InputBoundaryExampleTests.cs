using NUnit.Framework;

namespace Games100.Input.Tests
{
    public sealed class InputBoundaryExampleTests
    {
        [Test]
        public void FinalLetterAndEnterInOneBatch()
        {
            var boundary = new InputBoundary();
            var drawn = boundary.Version;
            Assert.That(boundary.Accept(drawn, 1), Is.True);
            boundary.Change(1); // 032 の最終文字で結果へ
            Assert.That(boundary.Accept(drawn, 1), Is.False);
            Assert.That(boundary.Accept(boundary.Version, 1), Is.True);
        }

        [Test]
        public void RoundPhasesKeepHeldDirection()
        {
            var boundary = new InputBoundary();
            boundary.Change(0); // 039 の対戦開始
            var intro = boundary.Version;
            ActionBindings direction = default;
            direction.Press(0, boundary.Accept(intro, 0));
            // Fighting と RoundEnd は同じ対戦。版も保持も切らない。
            Assert.That(boundary.Accept(intro, 1), Is.True);
            Assert.That(direction.Release(0), Is.True);
            boundary.Change(2);
            Assert.That(boundary.Accept(intro, 2), Is.False);
        }

        [Test]
        public void OnlyRepeatThatEndsRunSetsResultTime()
        {
            var boundary = new InputBoundary();
            var playing = boundary.Version;
            Assert.That(boundary.Accept(playing, 3), Is.True);
            Assert.That(boundary.Accept(playing, 3), Is.True);
            // 043 で反復が決着したときだけ、その Advance の時刻で切り替える。
            boundary.Change(4);
            Assert.That(boundary.Accept(playing, 4), Is.False);
            Assert.That(boundary.Accept(boundary.Version, 3.9), Is.False);
            Assert.That(boundary.Accept(boundary.Version, 4), Is.True);
        }

        [TestCase(0)]
        [TestCase(300)]
        public void ResumeWithOmittedOrExplicitTimestamp(double clock)
        {
            var boundary = new InputBoundary();
            boundary.Change(clock + 0.01);
            var paused = boundary.Version;
            boundary.Restore(clock + 0.05);
            var time = boundary.Untimed(clock);
            Assert.That(time, Is.EqualTo(clock + 0.05));
            Assert.That(boundary.Accept(paused, time), Is.True);
            Assert.That(boundary.Accept(paused, clock + 0.04), Is.False);
            Assert.That(boundary.Accept(paused, clock + 0.05), Is.True);
            Assert.That(boundary.Accept(paused, clock + 0.06), Is.True);
        }

        [Test]
        public void OldReleaseClearsPhysicalKey()
        {
            var boundary = new InputBoundary();
            var drawn = boundary.Version;
            ActionBindings key = default;
            key.Press(0, true);
            boundary.Change(1);
            key.Invalidate();
            // 037・038 のように解放を版の判定から分ける。
            Assert.That(boundary.Accept(drawn, 0.9), Is.False);
            key.Release(0);
            Assert.That(key.Press(0, boundary.Accept(boundary.Version, 1)), Is.True);
        }
    }
}
