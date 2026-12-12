using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Unity.Tests
{
    public sealed class PhotographySceneTests
    {
        private PhotographyGame game;

        [UnitySetUp]
        public IEnumerator LoadCourse()
        {
            yield return SceneManager.LoadSceneAsync("AlderReserve");
            game = Object.FindAnyObjectByType<PhotographyGame>();
            Assert.That(game, Is.Not.Null);
            var deadline = Time.realtimeSinceStartup + 5;
            while (!game.HudReady && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(game.HudReady, Is.True);
            game.OnApplicationFocus(true);
        }

        [UnityTest]
        public IEnumerator ViewportAndOcclusionUseTheActualScene()
        {
            game.StartOrResume();
            game.AdvanceScript(260, 0);
            Physics.SyncTransforms();
            var initial = game.Observe(0);
            Assert.That(initial.Visible, Is.EqualTo(PhotoScoring.SampleCount));

            game.Subject(0).gameObject.SetActive(false);
            Assert.That(game.Observe(0).Visible, Is.Zero);
            game.Subject(0).gameObject.SetActive(true);
            var cullingMask = game.View.cullingMask;
            game.View.cullingMask = cullingMask & ~(1 << PhotographyGame.OccluderLayer);
            Assert.That(game.Observe(0).Visible, Is.Zero);
            game.View.cullingMask = cullingMask;

            var crown = GameObject.Find("Alder crown");
            Assert.That(crown.GetComponent<MeshCollider>().sharedMesh, Is.SameAs(crown.GetComponent<MeshFilter>().sharedMesh));
            var obstruction = Object.Instantiate(crown);
            try
            {
                obstruction.layer = 8;
                obstruction.transform.position = Vector3.Lerp(game.View.transform.position, game.Subject(0).Center, 0.55f);
                obstruction.transform.localScale = Vector3.one * 3;
                Physics.SyncTransforms();
                Assert.That(game.Observe(0).Visible, Is.Zero);

                obstruction.SetActive(false);
                Physics.SyncTransforms();
                var view = game.View.transform;
                view.rotation *= Quaternion.Euler(0, 180, 0);
                Assert.That(game.Observe(0).Visible, Is.Zero);
            }
            finally
            {
                Object.Destroy(obstruction);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator FiveSpeciesCanBeSelectedAndScored()
        {
            game.StartOrResume();
            game.AdvanceScript(260, 0, true);
            game.AdvanceScript(310, 0, true);
            for (var extra = 1; extra <= 6; extra++)
            {
                game.AdvanceScript(310 + extra * 5, 0, true);
            }
            for (var id = 1; id < PhotoAlbum.SpeciesCount; id++)
            {
                game.AdvanceScript(260 + id * 650, id, true);
            }

            game.AdvanceScript(3600);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Selection));
            var album = game.Flow.Album;
            for (var id = 0; id < PhotoAlbum.SpeciesCount; id++)
            {
                Assert.That(album.Selected(id)?.Species, Is.EqualTo(id));
            }

            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement ui = null;
            panel.RegisterUIReloadCallback((_, root, _) => ui = root);
            yield return null;
            Assert.That(ui, Is.Not.Null);
            var first = ui.Q<Image>(null, "thumb");
            Assert.That(first?.image.width, Is.EqualTo(640));
            Assert.That(first?.image.height, Is.EqualTo(360));
            var contact = ui.Q<ScrollView>(null, "contact");
            var caption = contact.Q<Label>(null, "caption");
            Assert.That(contact.verticalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(contact.horizontalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(contact.horizontalScroller.worldBound.yMin, Is.GreaterThan(caption.worldBound.yMax));
            Assert.That(contact.horizontalScroller.highValue, Is.GreaterThan(0));
            yield return null;
            Click(ui.Q<Button>("species-1"));
            yield return null;
            Assert.That(ui.Q<Button>("species-1").ClassListContains("selected"), Is.True);
            Click(ui.Q<Button>("species-0"));
            yield return null;
            contact = ui.Q<ScrollView>(null, "contact");
            contact.horizontalScroller.value = contact.horizontalScroller.highValue;
            yield return null;
            var offset = contact.scrollOffset.x;
            var photo = album.Photos[7];
            var before = album.Total - album.Selected(0).Score.Total;
            Click(ui.Q<Button>("photo-7"));
            Assert.That(album.Selected(0), Is.SameAs(photo));
            Assert.That(contact.scrollOffset.x, Is.EqualTo(offset));
            Assert.That(ui.Q<Label>("selection-details").text, Does.Contain($"{photo.Score.Total:00} pts"));
            Assert.That(ui.Q<Button>("submit-album").text, Does.Contain($"{before + photo.Score.Total} pts"));
            Click(ui.Q<Button>("leave-blank"));
            Assert.That(album.Total, Is.EqualTo(before));
            Click(ui.Q<Button>("photo-7"));
            Click(ui.Q<Button>("submit-album"));
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Result));
            Assert.That(ui.Q("menu").Q<Label>(null, "copy").text, Does.Contain($"{album.Total} / 500"));
        }

        private static void Click(Button button)
        {
            Assert.That(button, Is.Not.Null);
            var point = button.worldBound.center;
            using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, mousePosition = point, button = 0 }))
            {
                down.target = button;
                button.SendEvent(down);
            }

            using (var up = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, mousePosition = point, button = 0 }))
            {
                up.target = button;
                button.SendEvent(up);
            }
        }

        [UnityTest]
        public IEnumerator FailedRenderDoesNotConsumeOrRegisterAnExposure()
        {
            game.StartOrResume();
            game.RenderPhoto = _ => throw new System.InvalidOperationException("injected render failure");
            LogAssert.Expect(LogType.Warning, "写真を保存できませんでした: injected render failure");
            game.AdvanceScript(260, 0, true);
            Assert.That(game.Flow.Album.Exposures, Is.Zero);
            Assert.That(game.Flow.Album.Photos, Is.Empty);
            Assert.That(game.ImageCount, Is.Zero);

            Texture2D photo = null;
            game.RenderPhoto = camera => photo = PhotoImages.Take(camera);
            game.AdvanceScript(261, 0, true);
            var pixels = photo.GetRawTextureData();
            Assert.That(game.Flow.Album.Exposures, Is.EqualTo(1));
            Assert.That(game.Flow.Album.Photos[0].Id, Is.Zero);
            Assert.That(game.ImageCount, Is.EqualTo(1));
            game.AdvanceScript(game.CourseTicks);
            Assert.That(photo.GetRawTextureData(), Is.EqualTo(pixels));
            game.Submit();
            game.StartOrResume();
            Assert.That(game.ImageCount, Is.Zero);
            yield return null;
            Assert.That(!photo, Is.True);
        }

        [UnityTest]
        public IEnumerator FullRollsReleaseTheirTexturesOnReplay()
        {
            var textures = new System.Collections.Generic.List<Texture2D>();
            game.RenderPhoto = _ =>
            {
                var texture = new Texture2D(1, 1);
                textures.Add(texture);
                return texture;
            };

            game.StartOrResume();
            for (var round = 0; round < 3; round++)
            {
                for (var id = 0; id < PhotoAlbum.Capacity; id++)
                {
                    game.AdvanceScript(260 + id, 0, true);
                }

                Assert.That(game.ImageCount, Is.EqualTo(PhotoAlbum.Capacity));
                game.AdvanceScript(game.CourseTicks);
                game.Submit();
                game.StartOrResume();
                Assert.That(game.ImageCount, Is.Zero);
                yield return null;
                foreach (var texture in textures)
                {
                    Assert.That(!texture, Is.True);
                }

                textures.Clear();
            }
        }

        [Test]
        public void SceneValidationRejectsRepeatedSampleAnchors()
        {
            var points = game.Subject(0).Samples;
            var original = points[0];
            try
            {
                points[0] = points[1];
                Assert.Throws<System.InvalidOperationException>(game.ValidateScene);
            }
            finally
            {
                points[0] = original;
            }
        }

        [UnityTest]
        public IEnumerator ShutterUsesThePresentedPoseBeforeApplyingInput()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                game.StartOrResume();
                yield return null;
                yield return null;
                game.AdvanceScript(260, 0);
                var view = game.View.transform;
                var expectedRotation = view.rotation;
                var expectedPosition = view.position;
                var expectedSubject = game.Subject(0).Center;
                var tick = game.Flow.Tick;
                var rendered = false;
                game.RenderPhoto = camera =>
                {
                    rendered = true;
                    Assert.That(camera.fieldOfView, Is.EqualTo(60));
                    Assert.That(view.rotation, Is.EqualTo(expectedRotation));
                    Assert.That(view.position, Is.EqualTo(expectedPosition));
                    Assert.That(game.Subject(0).Center, Is.EqualTo(expectedSubject));
                    Assert.That(game.Flow.Tick, Is.EqualTo(tick));
                    return PhotoImages.Take(camera);
                };
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(70, 20), scroll = new Vector2(0, 120) });
                keyboard.Hold(Key.Space);
                var deadline = Time.realtimeSinceStartup + 2;
                while (!rendered && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.That(rendered, Is.True);
                Assert.That(game.Flow.Album.Photos.Count, Is.EqualTo(1));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator FocusRestoringClicksCannotResumeOrSubmitInEitherOrder()
        {
            VisualElement ui = null;
            Object.FindAnyObjectByType<PanelRenderer>().RegisterUIReloadCallback((_, root, _) => ui = root);
            game.StartOrResume();
            game.OnApplicationFocus(false);

            var resume = ui.Query<Button>().ToList().Find(button => button.text == "Resume");
            Click(resume);
            game.OnApplicationFocus(true);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Paused));
            Click(resume);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Paused));
            yield return null;
            yield return null;
            Click(resume);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Course));

            game.AdvanceScript(game.CourseTicks);
            var submit = ui.Q<Button>("submit-album");
            game.OnApplicationFocus(false);
            Click(submit);
            game.OnApplicationFocus(true);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Selection));
            Click(ui.Q<Button>("species-1"));
            Assert.That(ui.Q<Button>("species-0").ClassListContains("selected"), Is.True);
            Click(submit);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Selection));
            yield return null;
            yield return null;
            Click(submit);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Result));
        }

        [UnityTest]
        public IEnumerator FocusLossPausesAndKeyboardCanResume()
        {
            using var input = new TestKeyboard();
            yield return input.Tap(Key.Enter);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Course));

            game.OnApplicationFocus(false);
            var pausedTick = game.Flow.Tick;
            yield return input.Tap(Key.Space);
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Paused));
            Assert.That(game.Flow.Tick, Is.EqualTo(pausedTick));
            Assert.That(game.Flow.Album.Exposures, Is.Zero);

            game.OnApplicationFocus(true);
            yield return input.Tap(Key.Enter);
            yield return null;
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(PhotoScreen.Course));
            input.Hold(Key.Space);
            var deadline = Time.realtimeSinceStartup + 2;
            while (game.Flow.Album.Exposures == 0 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(game.Flow.Album.Exposures, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ScrollChangesTheViewFieldOfView()
        {
            using var input = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return input.Tap(Key.Enter);
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0, 120) });
                var deadline = Time.realtimeSinceStartup + 2;
                while (Mathf.Approximately(game.View.fieldOfView, 60) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.That(game.View.fieldOfView, Is.EqualTo(40));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }
    }
}
