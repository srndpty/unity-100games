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
    }
}
