using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PhotoFlowTests
    {
        [Test]
        public void EmptyCourseCanFinishAndReplay()
        {
            var flow = new PhotoFlow(2);
            var scores = new PhotoScore?[PhotoAlbum.SpeciesCount];
            Assert.That(flow.PrepareExposure(scores), Is.Null);
            Assert.That(flow.StartOrResume(), Is.True);
            flow.Advance(0.025, () => { });
            Assert.That(flow.Tick, Is.EqualTo(1));
            flow.Pause();
            flow.Advance(4, () => Assert.Fail());
            Assert.That(flow.Tick, Is.EqualTo(1));
            Assert.That(flow.StartOrResume(), Is.True);
            flow.Advance(0.02, () => { });
            Assert.That(flow.Screen, Is.EqualTo(PhotoScreen.Selection));
            flow.Submit();
            flow.Submit();
            Assert.That(flow.Screen, Is.EqualTo(PhotoScreen.Result));
            Assert.That(flow.PrepareExposure(scores), Is.Null);
            Assert.That(flow.Album.Total, Is.Zero);
            Assert.That(flow.StartOrResume(), Is.True);
            Assert.That(flow.Tick, Is.Zero);
        }

        [Test]
        public void ReturningToTitleDiscardsTheRound()
        {
            var flow = new PhotoFlow(5);
            flow.StartOrResume();
            flow.Step(() =>
            {
                var prepared = flow.PrepareExposure(new PhotoScore?[PhotoAlbum.SpeciesCount]);
                Assert.That(prepared.HasValue, Is.True);
                Assert.That(flow.CommitExposure(prepared.GetValueOrDefault()), Is.True);
            });
            flow.Pause();
            flow.ReturnToTitle();
            Assert.That(flow.Screen, Is.EqualTo(PhotoScreen.Title));
            Assert.That(flow.Album.Exposures, Is.Zero);
            Assert.That(flow.Tick, Is.Zero);
        }
    }
}
