#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Game.Unity.Editor.Tests
{
    public sealed class IncrementalEditorTests
    {
        [Test]
        public void DefaultSettingsAssetPassesBuildCheck()
        {
            var error = WorkshopBuildCheck.Check();
            Assert.That(error, Is.Null, error);
        }

        [Test]
        public void BrokenSettingsFailsBuildCheck()
        {
            var broken = ScriptableObject.CreateInstance<IncrementalSettings>();
            try
            {
                broken.ResetToDefault();
                broken.GoalAmount = "0";
                var error = WorkshopBuildCheck.Check(broken);
                Assert.That(error, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(broken);
            }
        }

        [Test]
        public void UnreachableGoalFailsPlayabilityInBuildCheck()
        {
            var unreachable = ScriptableObject.CreateInstance<IncrementalSettings>();
            try
            {
                unreachable.ResetToDefault();
                unreachable.GoalAmount = "999999999999999999";
                var error = WorkshopBuildCheck.Check(unreachable);
                Assert.That(error, Is.Not.Null);
                Assert.That(error, Does.Contain("遊べません"));
            }
            finally
            {
                Object.DestroyImmediate(unreachable);
            }
        }
    }
}
