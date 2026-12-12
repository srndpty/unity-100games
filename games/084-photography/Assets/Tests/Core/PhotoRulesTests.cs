using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class PhotoRulesTests
    {
        [Test]
        public void FullFrameScoresOneHundred()
        {
            var observation = new PhotoObservation(0, 5, 0.5f, 0.5f, 12, 1, true);
            var score = PhotoScoring.Evaluate(observation, 4, 12, 40);
            Assert.That(score?.Total, Is.EqualTo(100));
            Assert.That(PhotoScoring.Evaluate(observation, 4, 12, 40)?.Total, Is.EqualTo(score?.Total));
        }

        [TestCase(0, 0.5f)]
        [TestCase(5, 1.01f)]
        [TestCase(6, 0.5f)]
        public void InvalidObservationsHaveNoScore(int visible, float x)
        {
            Assert.That(PhotoScoring.Evaluate(new PhotoObservation(0, visible, x, 0.5f, 12, 1, true), 4, 12, 40), Is.Null);
        }

        [TestCase(4)]
        [TestCase(40)]
        public void PartialVisibilityAndDistanceBoundaries(int distance)
        {
            var score = PhotoScoring.Evaluate(new PhotoObservation(0, 2, 0.5f, 0.5f, distance, -1, false), 4, 12, 40);
            Assert.That(score?.Composition, Is.EqualTo(10));
            Assert.That(score?.Distance, Is.Zero);
            Assert.That(score?.Facing, Is.Zero);
            Assert.That(score?.Pose, Is.EqualTo(10));
        }

        [Test]
        public void AlbumKeepsFirstTieAndCountsMisses()
        {
            var album = new PhotoAlbum();
            var scores = new PhotoScore?[PhotoAlbum.SpeciesCount];
            var miss = album.Prepare(scores).GetValueOrDefault();
            Assert.That(miss.Photo, Is.Null);
            Assert.That(album.Exposures, Is.Zero);
            Assert.That(album.Commit(miss), Is.True);
            Assert.That(album.Commit(miss), Is.False);
            scores[1] = PhotoScoring.Evaluate(new PhotoObservation(1, 5, 0.5f, 0.5f, 12, 1, true), 4, 12, 40);
            scores[2] = scores[1];
            var prepared = album.Prepare(scores).GetValueOrDefault();
            Assert.That(album.Commit(prepared), Is.True);
            var first = prepared.Photo;
            Assert.That(first?.Id, Is.EqualTo(1));
            Assert.That(first?.Species, Is.EqualTo(1));
            for (var shot = 2; shot < PhotoAlbum.Capacity; shot++)
            {
                Assert.That(album.Commit(album.Prepare(scores).GetValueOrDefault()), Is.True);
            }

            Assert.That(album.Prepare(scores), Is.Null);
            album.BeginSelection();
            Assert.That(album.Selected(1), Is.SameAs(first));
            Assert.That(album.Select(2, first?.Id), Is.False);
            Assert.That(album.Select(1, first?.Id), Is.False);
            Assert.That(album.Select(1, null), Is.True);
            Assert.That(album.Select(1, first?.Id), Is.True);
            album.Submit();
            Assert.That(album.Select(1, null), Is.False);
            Assert.That(album.Total, Is.EqualTo(100));
        }
    }
}
