#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルドの前の検証：設定アセットは通り、範囲の外の設定（スキルのデータを含む）はビルドを止める。Prefab は地図と合う。</summary>
    public sealed class MobaBuildCheckTests
    {
        [Test]
        public void SettingsAssetPassesTheBuildCheck()
        {
            Assert.That(MobaBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new MobaBuildCheck().OnPreprocessBuild(null!));
            var settings = AssetDatabase.LoadAssetAtPath<MobaSettings>(MobaBuildCheck.SettingsPath);
            Assert.That(settings.Rules.Validate(), Is.Empty);
            Assert.That(settings.ToCpu().Validate(), Is.Empty);
            Assert.That(settings.ToFlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void OutOfRangeSettingsAreReportedWithTheField()
        {
            var bad = ScriptableObject.CreateInstance<MobaSettings>();
            try
            {
                bad.Rules.Melee.Speed = 10000;
                bad.CpuThinkTicks = 0;
                var error = MobaBuildCheck.Check(bad);
                Assert.That(error, Does.Contain("Melee.Speed"));
                Assert.That(error, Does.Contain("ThinkInterval"));
                bad.Rules.Melee.Speed = 128;
                bad.CpuThinkTicks = 10;
                bad.Volume = float.NaN;
                Assert.That(MobaBuildCheck.Check(bad), Does.Contain("Volume"));
                bad.Volume = 0.05f;

                // スキルのデータの誤り（自分を対象にした移動）もビルドを止める。
                bad.Rules.Blade.Skills[1].Effects = new[] { new Game.Core.Effect { Kind = Game.Core.EffectKind.Dash, Distance = 100 } };
                Assert.That(MobaBuildCheck.Check(bad), Does.Contain("Blade.Skills[1]"));
                bad.Rules.Blade = Game.Core.SkillBook.DefaultBlade();
                Assert.That(MobaBuildCheck.Check(bad), Is.Null, "戻せば通る");
            }
            finally
            {
                Object.DestroyImmediate(bad);
            }
        }

        [Test]
        public void StagePrefabMatchesTheMap()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MobaSceneBuilder.PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.GetComponent<MobaStage>().Mismatch(), Is.Null);

            // 建物を 1 マスずらすと合わない（023）。
            var copy = Object.Instantiate(prefab);
            try
            {
                var stage = copy.GetComponent<MobaStage>();
                stage.StructureRenderers[3].transform.localPosition += new Vector3(MobaLayout.CellPixels, 0f, 0f);
                Assert.That(stage.Mismatch()?.Contains("建物 3", System.StringComparison.Ordinal), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }
    }
}
