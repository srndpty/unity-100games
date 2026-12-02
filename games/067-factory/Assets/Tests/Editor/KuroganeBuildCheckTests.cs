#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="KuroganeBuildCheck"/>）が、範囲の外・地図の変更・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class KuroganeBuildCheckTests
    {
        private KuroganeSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<KuroganeSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(KuroganeBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(KuroganeBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<KuroganeSettings>(KuroganeBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.Factory, true), Is.EqualTo(JsonUtility.ToJson(new FactoryConfig(), true)));
            Assert.That(asset.NoticeSteps, Is.EqualTo(_settings.NoticeSteps));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(KuroganeBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.Factory.BeltSpeed = 0;
            Assert.That(KuroganeBuildCheck.Check(_settings), Does.Contain("BeltSpeed"));
        }

        [Test]
        public void ChangedMapStops()
        {
            _settings.Factory.MapRows[0] = "#" + _settings.Factory.MapRows[0].Substring(1);
            Assert.That(KuroganeBuildCheck.Check(_settings), Does.Contain("既定の地図"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            _settings.Factory.MaxAssemblers = 1;
            Assert.That(KuroganeBuildCheck.Check(_settings), Does.Contain("遊べません"));
            _settings.Factory.MaxAssemblers = 2;
            _settings.Factory.ThreeStarTicks = 600;
            Assert.That(KuroganeBuildCheck.Check(_settings), Does.Contain("遊べません"));
        }
    }
}
