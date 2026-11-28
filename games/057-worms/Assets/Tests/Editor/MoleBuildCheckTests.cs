#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルドの前の検証：設定アセットは通り、範囲の外の設定はビルドを止める。</summary>
    public sealed class MoleBuildCheckTests
    {
        [Test]
        public void SettingsAsset_PassesTheBuildCheck()
        {
            Assert.That(MoleBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new MoleBuildCheck().OnPreprocessBuild(null!));
            var settings = AssetDatabase.LoadAssetAtPath<MoleSettings>(MoleBuildCheck.SettingsPath);
            Assert.That(settings.ToConfig().Validate(), Is.Empty);
            Assert.That(settings.ToCpu().Validate(), Is.Empty);
            Assert.That(settings.ToFlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void OutOfRangeSettings_AreReportedWithTheField()
        {
            var bad = ScriptableObject.CreateInstance<MoleSettings>();
            try
            {
                bad.MaxShotSpeed = 100000;
                bad.CpuCandidates = 0;
                var error = MoleBuildCheck.Check(bad);
                Assert.That(error, Does.Contain("MaxShotSpeed"));
                Assert.That(error, Does.Contain("Candidates"));
                bad.MaxShotSpeed = 2300;
                bad.CpuCandidates = 120;
                bad.TurnSeconds = 0;
                Assert.That(MoleBuildCheck.Check(bad), Does.Contain("TurnSeconds"));
                bad.TurnSeconds = 30;
                bad.Volume = float.NaN;
                Assert.That(MoleBuildCheck.Check(bad), Does.Contain("Volume"));
                bad.Volume = 0.05f;
                Assert.That(MoleBuildCheck.Check(bad), Is.Null, "戻せば通る");
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }
    }
}
