#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="MadoriBuildCheck"/>）が、範囲の外・画面が支えない設定・遊べない設定でビルドを止めること（046・061）。</summary>
    public sealed class MadoriBuildCheckTests
    {
        private MadoriSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<MadoriSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(MadoriBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(MadoriBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<MadoriSettings>(MadoriBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.House, true), Is.EqualTo(JsonUtility.ToJson(new HouseConfig(), true)));
            Assert.That(asset.FocusGuardSeconds, Is.EqualTo(_settings.FocusGuardSeconds));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(MadoriBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.FocusGuardSeconds = -1;
            Assert.That(MadoriBuildCheck.Check(_settings), Is.Not.Null);
        }

        [Test]
        public void SettingsTheScreenCannotShowStop()
        {
            // カタログの札とタイル帳の絵は 20 種
            System.Array.Resize(ref _settings.House.Furniture, 19);
            Assert.That(MadoriBuildCheck.Check(_settings), Does.Contain("家具は 20 種"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            // ひとり暮らしの設計図は 3500 円かかる：予算 3000 では操縦役が建て切れない
            _settings.House.Briefs[0].Budget = 3000;
            Assert.That(MadoriBuildCheck.Check(_settings), Does.Contain("遊べません"));
        }
    }
}
