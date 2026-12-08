#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証：設定アセットと Stage Prefab で通り、範囲の外の設定・遊べない設定・球場と違う Prefab ならビルドを止める。</summary>
    public sealed class SanninBuildCheckTests
    {
        private SanninSettings? _settings;

        [TearDown]
        public void TearDown()
        {
            SanninBuildCheck.SettingsOverride = null;
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        private SanninSettings Settings(BallConfig rules)
        {
            _settings = ScriptableObject.CreateInstance<SanninSettings>();
            _settings.Rules = rules;
            return _settings;
        }

        [Test]
        public void ShippedSettingsAndPrefabPass()
        {
            Assert.That(SanninBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new SanninBuildCheck().OnPreprocessBuild(null));
        }

        [Test]
        public void InvalidSettingsStopTheBuildWithTheReason()
        {
            var settings = Settings(new BallConfig { Innings = 0 });
            SanninBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new SanninBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message.Contains("設定の検証に失敗しました", System.StringComparison.Ordinal), Is.True, e.Message);
            Assert.That(e.Message.Contains(nameof(BallConfig.Innings), System.StringComparison.Ordinal), Is.True, e.Message);
        }

        [Test]
        public void SettingsThatNeverMakeContactStopTheBuild()
        {
            // 範囲の中の値でも、ミートカーソルが 1 mm では球に当たらず、ゴロ・フライ・安打が起きない
            var settings = Settings(new BallConfig { CursorRadiusBase = 1, CursorRadiusPerMeet = 0 });
            Assert.DoesNotThrow(settings.Validate);
            SanninBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new SanninBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message.Contains("設定では遊べません", System.StringComparison.Ordinal), Is.True, e.Message);
        }

        [Test]
        public void PrefabThatDiffersFromTheFieldIsFound()
        {
            var root = PrefabUtility.LoadPrefabContents(SanninSceneBuilder.PrefabPath);
            try
            {
                var stage = root.GetComponent<SanninStage>();
                Assert.That(stage.Mismatch(), Is.Null, "出荷の Prefab は一致する");

                // 遊撃手を守備位置から 1 m 動かす
                var shortstop = stage.FielderOf(Fielder.Shortstop).transform;
                var at = shortstop.localPosition;
                shortstop.localPosition = at + new Vector3(1f, 0f, 0f);
                Assert.That(stage.Mismatch(), Does.Contain("野手 Shortstop の位置"));
                shortstop.localPosition = at;
                Assert.That(stage.Mismatch(), Is.Null);

                // 捕手の後ろの視点の大きさで保存した Prefab（タイトルの見下ろしの表示と違う）も拒否する
                var scale = shortstop.localScale;
                shortstop.localScale = SanninStage.Body(1f);
                Assert.That(stage.Mismatch(), Does.Contain("大きさ"));
                shortstop.localScale = scale;
                Assert.That(stage.Mismatch(), Is.Null);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
