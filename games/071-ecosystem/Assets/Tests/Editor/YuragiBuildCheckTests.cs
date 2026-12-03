#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="YuragiBuildCheck"/>）が、範囲の外・地図の変更・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class YuragiBuildCheckTests
    {
        private YuragiSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<YuragiSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(YuragiBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(YuragiBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<YuragiSettings>(YuragiBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.Eco, true), Is.EqualTo(JsonUtility.ToJson(new EcoConfig(), true)));
            Assert.That(asset.NoticeSteps, Is.EqualTo(_settings.NoticeSteps));
            Assert.That(asset.MaxStepsPerFrame, Is.EqualTo(_settings.MaxStepsPerFrame));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(YuragiBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.Eco.DayTicks = 0;
            Assert.That(YuragiBuildCheck.Check(_settings), Does.Contain("DayTicks"));
        }

        [Test]
        public void ChangedMapStops()
        {
            var rows = _settings.Eco.MapRows;
            rows[1] = rows[1].Substring(0, 1) + "#" + rows[1].Substring(2);
            Assert.That(YuragiBuildCheck.Check(_settings), Does.Contain("既定の地図"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            // 肉食がほとんど狩れなければ、操縦役が放っても肉食が飢えて絶え、共存させられない
            _settings.Eco.HuntPermille = 1;
            var error = YuragiBuildCheck.Check(_settings);
            Assert.That(error, Does.Contain("遊べません"));
            Assert.That(error, Does.Contain("操縦役の勝ちが少ない"));
        }
    }
}
