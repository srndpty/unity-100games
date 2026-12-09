#nullable enable
using Game.Unity;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.Editor.Tests
{
    public sealed class AutomationBuildCheckTests
    {
        [Test]
        public void DefaultSettingsAndStagePrefabPassBuildCheck()
        {
            Assert.That(AutomationBuildCheck.Check(), Is.Null);
        }

        [Test]
        public void RejectsBrokenSettingsInBuildCheck()
        {
            var broken = ScriptableObject.CreateInstance<AutomationSettings>();
            try
            {
                broken.ResetToDefault();
                broken.Config.MaxCycles = 5;
                Assert.That(AutomationBuildCheck.Check(broken, checkStagePrefab: false), Is.Not.Null);

                broken.ResetToDefault();
                broken.BaseStepsPerSecond = float.NaN;
                Assert.That(AutomationBuildCheck.Check(broken, checkStagePrefab: false), Is.Not.Null);

                broken.ResetToDefault();
                broken.SoundVolume = -1f;
                Assert.That(AutomationBuildCheck.Check(broken, checkStagePrefab: false), Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(broken);
            }
        }

        [Test]
        public void AutomationSceneIsRegisteredInBuildSettings()
        {
            bool found = false;
            foreach (var s in EditorBuildSettings.scenes)
            {
                if (s.enabled && s.path == AutomationSceneBuilder.ScenePath)
                {
                    found = true;
                    break;
                }
            }

            Assert.That(found, Is.True, $"ビルド設定に {AutomationSceneBuilder.ScenePath} が登録されていません。");
        }
    }
}
