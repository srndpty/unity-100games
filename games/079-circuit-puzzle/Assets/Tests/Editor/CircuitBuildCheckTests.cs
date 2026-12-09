#nullable enable
using Game.Unity;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Game.Unity.Editor.Tests
{
    public sealed class CircuitBuildCheckTests
    {
        [Test]
        public void DefaultSettingsAndStagePrefabPassBuildCheck()
        {
            Assert.IsNull(CircuitBuildCheck.Check());
        }

        [Test]
        public void BrokenStepLimitFailsBuildCheck()
        {
            var bad = ScriptableObject.CreateInstance<CircuitSettings>();
            try
            {
                bad.ResetToDefault();
                bad.StepLimit = 20;
                var error = CircuitBuildCheck.Check(bad);
                Assert.IsNotNull(error);
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }

        [Test]
        public void BrokenInstructionLimitFailsBuildCheck()
        {
            var bad = ScriptableObject.CreateInstance<CircuitSettings>();
            try
            {
                bad.ResetToDefault();
                bad.MaxInstructions = 4;
                var error = CircuitBuildCheck.Check(bad);
                Assert.IsNotNull(error);
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }
    }
}
