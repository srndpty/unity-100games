#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証：設定アセットと Stage Prefab で通り、遊べない設定・範囲の外の設定・路線と違う Prefab ならビルドを止める。</summary>
    public sealed class TansenBuildCheckTests
    {
        private TansenSettings? _settings;

        [TearDown]
        public void TearDown()
        {
            TansenBuildCheck.SettingsOverride = null;
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        private TansenSettings Settings(RailConfig rail)
        {
            _settings = ScriptableObject.CreateInstance<TansenSettings>();
            _settings.Rail = rail;
            return _settings;
        }

        [Test]
        public void ShippedSettingsAndPrefabPass()
        {
            Assert.That(TansenBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new TansenBuildCheck().OnPreprocessBuild(null));
        }

        [Test]
        public void StarThresholdsTheDispatcherCannotMeetStopTheBuild()
        {
            // 範囲の中の値でも、星 2 の閾値が 0 秒だと操縦役が星 2 を取れないシードがあり、遊べない
            var settings = Settings(new RailConfig { StarThreeDelay = 0, StarTwoDelay = 0 });
            Assert.DoesNotThrow(settings.Validate);
            TansenBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new TansenBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("設定では遊べません"));
            Assert.That(e.Message, Does.Contain("星が 2 未満"));
        }

        [Test]
        public void InvalidSettingsStopTheBuildWithTheReason()
        {
            var settings = Settings(new RailConfig { TrainSpeed = 0 });
            TansenBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new TansenBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("設定の検証に失敗しました"));
            Assert.That(e.Message, Does.Contain(nameof(RailConfig.TrainSpeed)));
        }

        [Test]
        public void PrefabThatDiffersFromTheTrackLayoutIsFound()
        {
            var root = PrefabUtility.LoadPrefabContents(TansenSceneBuilder.PrefabPath);
            try
            {
                var stage = root.GetComponent<TansenStage>();
                Assert.That(stage.Mismatch(), Is.Null, "出荷の Prefab は一致する");

                // セクションの線の端を少しずらす
                var line = stage.Sections[0];
                var end = line.GetPosition(1);
                line.SetPosition(1, end + new Vector3(0.1f, 0f, 0f));
                Assert.That(stage.Mismatch(), Does.Contain("模式図と違います"));
                line.SetPosition(1, end);
                Assert.That(stage.Mismatch(), Is.Null);

                // 信号の灯を別の信号の位置へ動かす
                var lamp = stage.Lamps[0];
                var at = lamp.transform.position;
                lamp.transform.position = stage.Lamps[1].transform.position;
                Assert.That(stage.Mismatch(), Does.Contain("位置が違います"));
                lamp.transform.position = at;
                Assert.That(stage.Mismatch(), Is.Null);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
