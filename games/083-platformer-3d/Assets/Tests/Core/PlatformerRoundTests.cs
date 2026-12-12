using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class PlatformerRoundTests
    {
        [Test]
        public void FallPreservesProgressAndTenthBeaconFreezesResult()
        {
            var round = new PlatformerRound();
            Assert.That(round.Collect(-1), Is.False);
            Assert.That(round.Collect(10), Is.False);
            Assert.That(round.Collect(0), Is.True);
            Assert.That(round.Collect(0), Is.False);
            round.Tick();
            round.Fall();
            Assert.That(round.HasCollected(0), Is.True);
            Assert.That(round.Falls, Is.EqualTo(1));
            Assert.That(round.Ticks, Is.EqualTo(1));
            for (var id = 1; id < PlatformerRound.CollectibleCount; id++)
            {
                Assert.That(round.Cleared, Is.False);
                Assert.That(round.Collect(id), Is.True);
            }

            round.Tick();
            round.Fall();
            Assert.That(round.Cleared, Is.True);
            Assert.That(round.Collected, Is.EqualTo(10));
            Assert.That(round.Ticks, Is.EqualTo(1));
            Assert.That(round.Falls, Is.EqualTo(1));
        }
    }
}
