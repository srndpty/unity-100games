using Game.Unity;
using NUnit.Framework;

namespace Game.Unity.Editor.Tests
{
    public sealed class DspEstimatorTests
    {
        private const double Buffer = 1024.0 / 48000;

        [Test]
        public void バッファごとに飛ぶDSP時刻を実時間で補い_戻らない()
        {
            var clock = new DspEstimator();
            Assert.That(clock.Next(10.0, 100.0, Buffer), Is.EqualTo(10.0));
            Assert.That(clock.Next(10.0, 100.01, Buffer), Is.EqualTo(10.01).Within(1e-9));
            Assert.That(clock.Next(10.0, 101.0, Buffer), Is.EqualTo(10.0 + Buffer).Within(1e-9), "バッファ 1 つぶんより先へは補わない");
            Assert.That(clock.Next(10.0 + (Buffer / 2), 101.0, Buffer), Is.EqualTo(10.0 + Buffer).Within(1e-9), "小さく戻った値は前の値に留める");
            Assert.That(clock.TakeRestarted(), Is.False);
        }

        [Test]
        public void DSP時計が大きく戻ったら基準を作り直して知らせる()
        {
            var clock = new DspEstimator();
            clock.Next(120.0, 500.0, Buffer);
            Assert.That(clock.Next(0.0, 500.1, Buffer), Is.EqualTo(0.0), "古い値に留まらない");
            Assert.That(clock.TakeRestarted(), Is.True);
            Assert.That(clock.TakeRestarted(), Is.False, "知らせは 1 回");
            Assert.That(clock.Next(0.1, 500.2, Buffer), Is.EqualTo(0.1));
            Assert.That(clock.Next(1.0, 501.1, Buffer), Is.EqualTo(1.0));
            Assert.That(clock.Next(30.0, 530.1, Buffer), Is.EqualTo(30.0));
            Assert.That(clock.TakeRestarted(), Is.False);
        }

        [Test]
        public void 作り直した後は前の値より小さい時刻も返す()
        {
            var clock = new DspEstimator();
            clock.Next(50.0, 10.0, Buffer);
            clock.Reset();
            Assert.That(clock.Next(2.0, 11.0, Buffer), Is.EqualTo(2.0));
            Assert.That(clock.TakeRestarted(), Is.False, "Reset は呼んだ側が知っているので知らせない");
        }
    }
}
