#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルドの前の検証：設定アセットは通り、範囲の外の設定はビルドを止める。</summary>
    public sealed class HanabiBuildCheckTests
    {
        [Test]
        public void SettingsAsset_PassesTheBuildCheck()
        {
            Assert.That(HanabiBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new HanabiBuildCheck().OnPreprocessBuild(null!));
            var settings = AssetDatabase.LoadAssetAtPath<HanabiSettings>(HanabiBuildCheck.SettingsPath);
            Assert.That(settings.ToConfig().Validate(), Is.Empty);
            Assert.That(settings.ToCpu().Validate(), Is.Empty);
            Assert.That(settings.ToFlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void OutOfRangeSettings_AreReportedWithTheField()
        {
            var bad = ScriptableObject.CreateInstance<HanabiSettings>();
            try
            {
                bad.Speed = 0;
                bad.StrongThinkInterval = 0;
                var error = HanabiBuildCheck.Check(bad);
                Assert.That(error, Does.Contain("Speed"));
                Assert.That(error, Does.Contain("Strong.ThinkInterval"));
                bad.Speed = 15;
                bad.StrongThinkInterval = 2;
                bad.FireItems = 60;
                Assert.That(HanabiBuildCheck.Check(bad), Does.Contain("FireItems"));
                bad.FireItems = 8;
                bad.TimeLimitSeconds = 0;
                Assert.That(HanabiBuildCheck.Check(bad), Does.Contain("TimeLimitSeconds"));
                bad.TimeLimitSeconds = 180;
                bad.Volume = float.NaN;
                Assert.That(HanabiBuildCheck.Check(bad), Does.Contain("Volume"));
                bad.Volume = 0.05f;
                Assert.That(HanabiBuildCheck.Check(bad), Is.Null, "戻せば通る");
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }
    }
}
