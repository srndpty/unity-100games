#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルドの前の検証：設定アセットは通り、範囲の外の設定はビルドを止める。</summary>
    public sealed class HexBuildCheckTests
    {
        [Test]
        public void SettingsAsset_PassesTheBuildCheck()
        {
            Assert.That(HexBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new HexBuildCheck().OnPreprocessBuild(null!));
            var settings = AssetDatabase.LoadAssetAtPath<HexSettings>(HexBuildCheck.SettingsPath);
            Assert.That(settings.ToConfig().Validate(), Is.Empty);
            Assert.That(settings.ToAi().Validate(), Is.Empty);
            Assert.That(settings.ToFlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void OutOfRangeSettings_AreReportedWithTheField()
        {
            var bad = ScriptableObject.CreateInstance<HexSettings>();
            try
            {
                bad.Turns = 0;
                bad.AiCityTarget = 0;
                var error = HexBuildCheck.Check(bad);
                Assert.That(error, Does.Contain("Turns"));
                Assert.That(error, Does.Contain("CityTarget"));
                bad.Turns = 30;
                bad.AiCityTarget = 4;
                bad.GrowthBase = 0;
                Assert.That(HexBuildCheck.Check(bad), Does.Contain("GrowthBase"));
                bad.GrowthBase = 8;
                bad.Volume = float.NaN;
                Assert.That(HexBuildCheck.Check(bad), Does.Contain("Volume"));
                bad.Volume = 0.05f;
                Assert.That(HexBuildCheck.Check(bad), Is.Null, "戻せば通る");
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }
    }
}
