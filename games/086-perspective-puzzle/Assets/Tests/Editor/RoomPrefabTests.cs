using Game.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Unity.Editor.Tests
{
    public sealed class RoomPrefabTests
    {
        [Test]
        public void EveryRoomPrefabMatchesTheCatalog()
        {
            for (var i = 0; i < RoomCatalog.Count; i++)
            {
                var view = Load(i);
                Assert.That(view.Mismatch(RoomCatalog.Rooms[i]), Is.Null, $"区画 {i + 1}");
            }
        }

        [Test]
        public void MovingOrResizingAPartIsReported()
        {
            var copy = Object.Instantiate(Load(0));
            try
            {
                var box = copy.Box(0);
                box.localPosition += new Vector3(0.5f, 0, 0);
                Assert.That(copy.Mismatch(RoomCatalog.Rooms[0]), Does.StartWith("箱 0"));
                RoomLayout.Place(box, RoomCatalog.Rooms[0].Boxes[0].Box);
                Assert.That(copy.Mismatch(RoomCatalog.Rooms[0]), Is.Null);
                box.localScale *= 1.1f;
                Assert.That(copy.Mismatch(RoomCatalog.Rooms[0]), Does.StartWith("箱 0"));
                Assert.That(copy.Mismatch(RoomCatalog.Rooms[1]), Does.StartWith("区画の ID"), "別の区画の定義とは一致しない");
            }
            finally
            {
                Object.DestroyImmediate(copy.gameObject);
            }
        }

        [Test]
        public void ShippedSettingsAreValidAndPlayable()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PerspectiveSettings>(PerspectiveSceneBuilder.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            Assert.DoesNotThrow(() => PerspectiveBuildCheck.Check(settings));
        }

        [Test]
        public void UnplayableRulesFailTheBuildCheck()
        {
            var settings = ScriptableObject.CreateInstance<PerspectiveSettings>();
            try
            {
                Assert.DoesNotThrow(() => PerspectiveBuildCheck.Check(settings), "既定値は遊べる");
                settings.SetRules(new PerspectiveConfig { JumpSpeed = 300 });
                var error = Assert.Throws<BuildFailedException>(() => PerspectiveBuildCheck.Check(settings));
                Assert.That(error.Message, Does.Contain("区画 1"));
                settings.SetRules(new PerspectiveConfig { GrabReach = 0 });
                Assert.Throws<System.InvalidOperationException>(() => PerspectiveBuildCheck.Check(settings));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        private static RoomView Load(int index)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PerspectiveSceneBuilder.RoomPath(index));
            Assert.That(asset, Is.Not.Null, PerspectiveSceneBuilder.RoomPath(index));
            return asset.GetComponent<RoomView>();
        }
    }
}
