using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と、ビルド前の遊べるかの検証。</summary>
    public sealed class SurvivorTests
    {
        [Test]
        public void EvaderEscapesWithoutFiring([Values(201, 202, 203)] int seed)
        {
            var result = Playability.Play(new HorrorConfig(), null, SurvivorStyle.Evade, seed);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.Escaped), result.ToString());
            Assert.That(result.Ledger.ShotsFired, Is.EqualTo(0));
            Assert.That(result.Ledger.KeysUsed, Is.EqualTo(2));
            Assert.That(result.Refusals, Is.EqualTo(0), result.ToString());
        }

        [Test]
        public void EvaderEscapesWithEmptyGun()
        {
            // 題材固有「弾切れでも進行可能な経路あり」の動的な確かめ：弾 0 で始めても、敵のいる本番の洋館から脱出できる。
            var config = new HorrorConfig { StartMagazine = 0 };
            var result = Playability.Play(config, null, SurvivorStyle.Evade, 204);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.Escaped), result.ToString());
        }

        [Test]
        public void FighterShootsAndSpendsAmmo()
        {
            var config = new HorrorConfig();
            var wins = 0;
            var shots = 0;
            var hits = 0;
            foreach (var seed in new[] { 201, 202, 203 })
            {
                var result = Playability.Play(config, null, SurvivorStyle.Fight, seed);
                if (result.Status == MatchStatus.Escaped) { wins++; }
                shots += result.Ledger.ShotsFired;
                hits += result.Ledger.Hits;
                Assert.That(result.Refusals, Is.EqualTo(0), result.ToString());
            }

            Assert.That(wins, Is.GreaterThanOrEqualTo(2));
            Assert.That(shots, Is.GreaterThan(0));
            Assert.That(hits, Is.GreaterThan(0));
        }

        [Test]
        public void PilotReadsOnlyTheView()
        {
            // 操縦役は窓口だけを読む：同じ窓口の答えなら同じ入力（見えない敵の違いで入力が変わらない）。
            var config = new HorrorConfig();
            var a = new MansionRun(config, Mansion.Manor(), 1);
            var b = new MansionRun(config, Mansion.Manor(), 2);
            Assert.That(b.View.Digest(), Is.EqualTo(a.View.Digest()));
            var pa = new Survivor(SurvivorStyle.Fight, config, 7);
            var pb = new Survivor(SurvivorStyle.Fight, config, 7);
            for (var i = 0; i < 60 && a.View.Digest() == b.View.Digest(); i++)
            {
                var ia = pa.InputFor(a.View);
                var ib = pb.InputFor(b.View);
                Assert.That(ib.X, Is.EqualTo(ia.X));
                Assert.That(ib.Y, Is.EqualTo(ia.Y));
                Assert.That(ib.Run, Is.EqualTo(ia.Run));
                a.Tick(ia);
                b.Tick(ib);
            }
        }

        [Test]
        public void DefaultSettingsArePlayable()
        {
            var problems = Playability.Problems(new HorrorConfig());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void TooMuchAmmoIsReported()
        {
            var config = new HorrorConfig { StartReserve = 1 };
            var problems = Playability.Problems(config);
            Assert.That(problems.Count, Is.GreaterThan(0));
            Assert.That(problems[0].Contains("全部は倒せない量", System.StringComparison.Ordinal), Is.True, problems[0]);
        }

        [Test]
        public void BrokenConfigIsReportedNotThrown()
        {
            var config = new HorrorConfig();
            config.Stalker.Health = 5;
            var problems = Playability.Problems(config);
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0].StartsWith("設定：", System.StringComparison.Ordinal), Is.True);
        }
    }
}
