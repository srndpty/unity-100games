using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>素材の生成：発光する素材は保存して読み直しても <c>_EMISSION</c> が有効（暗い館で敵と品が見える）。</summary>
    public sealed class MaterialTests
    {
        private const string Path = "Assets/Game/Unity/Art/__EmissionTest.mat";

        [TearDown]
        public void TearDown() => AssetDatabase.DeleteAsset(Path);

        [Test]
        public void EmissiveMaterialKeepsTheKeywordAfterSaving()
        {
            var material = YoiyamiSceneBuilder.NewMaterial(Color.gray, new Color(0.3f, 0.1f, 0.1f), false, 1f);
            Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True, "作った直後");
            YoiyamiSceneBuilder.SaveMaterial(material, Path);
            AssetDatabase.SaveAssets();
            Resources.UnloadUnusedAssets();
            var loaded = AssetDatabase.LoadAssetAtPath<Material>(Path);
            Assert.That(loaded.IsKeywordEnabled("_EMISSION"), Is.True);
        }

        [Test]
        public void ShippedEmissiveMaterialsHaveTheKeyword()
        {
            foreach (var name in new[] { "Wanderer", "Stalker", "Player", "EyeStalker", "Ammo", "Herb", "KeyCopper", "KeySilver", "Exit" })
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Game/Unity/Art/" + name + ".mat");
                Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True, name);
            }
        }
    }
}
