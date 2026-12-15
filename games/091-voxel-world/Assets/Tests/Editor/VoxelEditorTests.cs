using System;
using Game.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEditor.Build;

namespace Game.Unity.Editor.Tests
{
    /// <summary>設定アセットとビルド前検証：壊れた設定は理由付きで拒否する。</summary>
    public sealed class VoxelEditorTests
    {
        [Test]
        public void DefaultSettingsPassBuildCheck()
        {
            var settings = ScriptableObject.CreateInstance<VoxelSettings>();
            try
            {
                Assert.DoesNotThrow(() => VoxelBuildCheck.Check(settings));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void BrokenRulesAreRejected()
        {
            var settings = ScriptableObject.CreateInstance<VoxelSettings>();
            try
            {
                settings.SetRules(new VoxelConfig { WalkSpeed = 0 });
                Assert.Throws<BuildFailedException>(() => VoxelBuildCheck.Check(settings));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void SettingsAssetExistsAndValidates()
        {
            var settings = AssetDatabase.LoadAssetAtPath<VoxelSettings>(VoxelSceneBuilder.SettingsPath);
            Assert.That(settings, Is.Not.Null, "VoxelSceneBuilder で生成した設定アセット");
            Assert.DoesNotThrow(() => settings.Validate());
        }

        /// <summary>焼いたアトラスは生成関数と画素まで一致し、ブロックのマテリアルに付いている（生成関数を変えたら焼き直す）。</summary>
        [Test]
        public void BakedAtlasMatchesGeneratorAndIsOnTheMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(VoxelSceneBuilder.MaterialPath);
            var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(VoxelSceneBuilder.AtlasPath);
            Assert.That(baked, Is.Not.Null, "VoxelSceneBuilder で焼いたアトラス");
            Assert.That(material.mainTexture, Is.SameAs(baked));
            var importer = (TextureImporter)AssetImporter.GetAtPath(VoxelSceneBuilder.AtlasPath);
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(importer.textureCompression, Is.EqualTo(TextureImporterCompression.Uncompressed));

            var file = new Texture2D(2, 2);
            var expected = AtlasTexture.Create();
            try
            {
                Assert.That(file.LoadImage(System.IO.File.ReadAllBytes(VoxelSceneBuilder.AtlasPath)), Is.True);
                Assert.That(file.GetPixels32(), Is.EqualTo(expected.GetPixels32()));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(file);
                UnityEngine.Object.DestroyImmediate(expected);
            }
        }
    }
}
