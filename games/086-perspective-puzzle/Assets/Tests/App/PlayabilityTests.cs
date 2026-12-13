using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PlayabilityTests
    {
        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new()), Is.Empty);
        }

        [Test]
        public void LowJumpIsRejectedWithTheRoom()
        {
            // 踏み台に届かない跳躍では、最初の区画の段を登れない。
            var problems = Playability.Check(new() { JumpSpeed = 300 });
            Assert.That(problems, Is.Not.Empty);
            Assert.That(problems[0].StartsWith("区画 1", System.StringComparison.Ordinal), Is.True, problems[0]);
        }

        [Test]
        public void InvalidConfigReportsTheValidationErrors()
        {
            Assert.That(Playability.Check(new() { GrabReach = 0 }), Is.Not.Empty);
        }
    }
}
