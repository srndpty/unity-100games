#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルドの前の検証：設定アセットは通り、範囲の外の設定はビルドを止める。Prefab は地図と合う。</summary>
    public sealed class RtsBuildCheckTests
    {
        [Test]
        public void SettingsAssetPassesTheBuildCheck()
        {
            Assert.That(RtsBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new RtsBuildCheck().OnPreprocessBuild(null!));
            var settings = AssetDatabase.LoadAssetAtPath<RtsSettings>(RtsBuildCheck.SettingsPath);
            Assert.That(settings.Rules.Validate(), Is.Empty);
            Assert.That(settings.ToCpu().Validate(), Is.Empty);
            Assert.That(settings.ToFlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void OutOfRangeSettingsAreReportedWithTheField()
        {
            var bad = ScriptableObject.CreateInstance<RtsSettings>();
            try
            {
                bad.Rules.Infantry.Speed = 10000;
                bad.CpuFirstWave = 0;
                var error = RtsBuildCheck.Check(bad);
                Assert.That(error, Does.Contain("Infantry.Speed"));
                Assert.That(error, Does.Contain("FirstWave"));
                bad.Rules.Infantry.Speed = 128;
                bad.CpuFirstWave = 6;
                bad.Volume = float.NaN;
                Assert.That(RtsBuildCheck.Check(bad), Does.Contain("Volume"));
                bad.Volume = 0.05f;
                bad.CpuDefendCells = 0;
                Assert.That(RtsBuildCheck.Check(bad), Does.Contain("CpuDefendCells"));
                bad.CpuDefendCells = 12;
                bad.Rules.QueueLimit = 6;
                Assert.That(RtsBuildCheck.Check(bad), Does.Contain("QueueLimit"), "HUD の生産キューの行より長いキューは拒否");
                bad.Rules.QueueLimit = 5;
                bad.Rules.MaxBuildings = 21;
                Assert.That(RtsBuildCheck.Check(bad), Does.Contain("MaxBuildings"), "描画の置き場より多い建物は拒否");
                bad.Rules.MaxBuildings = 20;
                Assert.That(RtsBuildCheck.Check(bad), Is.Null, "戻せば通る");
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }

        [Test]
        public void StagePrefabMatchesTheMap()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RtsSceneBuilder.PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.GetComponent<RtsStage>().Mismatch(), Is.Null);

            // 資源の置き場を 1 マスずらすと合わない（023）。
            var copy = Object.Instantiate(prefab);
            try
            {
                var stage = copy.GetComponent<RtsStage>();
                var node = stage.NodeRenderers[3].transform;
                node.localPosition += new Vector3(RtsLayout.CellPixels, 0f, 0f);
                Assert.That(stage.Mismatch()?.Contains("資源 3", System.StringComparison.Ordinal), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }
    }
}
