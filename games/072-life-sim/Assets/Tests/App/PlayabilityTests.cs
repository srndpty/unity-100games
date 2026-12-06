using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>製品の設定が遊べるか（ビルド前の検証と同じ）。介入なしでも止まらず、操縦役は勝ち、介入なしでは負けるシードがある。</summary>
    public sealed class PlayabilityTests
    {
        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new LifeConfig()), Is.Empty);
        }

        [Test]
        public void InterventionMattersOnTheCheckSeeds()
        {
            var rules = LifeRules.Default;
            var plainWins = 0;
            var careStars = 0;
            var plainStars = 0;
            foreach (var seed in Playability.CheckSeeds)
            {
                var plain = Playability.Simulate(rules, seed, careful: false, out var stalled);
                Assert.That(stalled, Is.False, plain.ToString());
                Assert.That(plain.Commands, Is.Zero);
                var care = new Caretaker();
                var run = Playability.PlayWithCaretaker(new LifeConfig(), seed, care).Run!;
                Assert.That(care.Accepted, Is.GreaterThan(0), "操縦役が何もしていない");
                Assert.That(care.Clean, Is.True, string.Join(" / ", care.Failures));
                Assert.That(run.Outcome, Is.EqualTo(DayOutcome.Won), $"シード {seed}");
                Assert.That(Playability.Churning(run), Is.False);
                if (plain.Outcome == DayOutcome.Won) { plainWins++; }
                plainStars += plain.Stars;
                careStars += run.Stars;
            }

            Assert.That(plainWins, Is.LessThan(Playability.CheckSeeds.Length));
            Assert.That(careStars, Is.GreaterThan(plainStars));
        }

        [Test]
        public void AConfigThatNeedsNoCareIsRejected()
        {
            // 欲求がほとんど減らなければ、介入しなくても勝つ
            var c = new LifeConfig { Decay = new[] { 1, 1, 1, 1, 1, 1, 1, 1 } };
            Assert.That(c.Validate(), Is.Empty);
            Assert.That(Playability.Check(c), Has.Some.Contains("介入しなくても"));
        }

        [Test]
        public void AConfigTheCaretakerCannotWinIsRejected()
        {
            var c = new LifeConfig { ZeroLimit = 0, Decay = new[] { 40, 8, 8, 10, 12, 12, 10, 16 } };
            Assert.That(c.Validate(), Is.Empty);
            Assert.That(Playability.Check(c), Has.Some.Contains("操縦役が勝てない"));
        }

        [Test]
        public void SimulationIsDeterministic()
        {
            var a = Playability.Simulate(LifeRules.Default, 3, careful: true, out _);
            var b = Playability.Simulate(LifeRules.Default, 3, careful: true, out _);
            Assert.That(b.Hash, Is.EqualTo(a.Hash));
            Assert.That(Playability.Simulate(LifeRules.Default, 3, careful: false, out _).Hash, Is.Not.EqualTo(a.Hash));
        }
    }
}
