#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="TomoshibiBuildCheck"/>）が、範囲の外・地図の変更・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class TomoshibiBuildCheckTests
    {
        private TomoshibiSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<TomoshibiSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(TomoshibiBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(TomoshibiBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TomoshibiSettings>(TomoshibiBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.Survival, true), Is.EqualTo(JsonUtility.ToJson(new SurvivalConfig(), true)));
            Assert.That(asset.NoticeTicks, Is.EqualTo(_settings.NoticeTicks));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(TomoshibiBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.Survival.DayTicks = 0;
            Assert.That(TomoshibiBuildCheck.Check(_settings), Does.Contain("DayTicks"));
        }

        [Test]
        public void ChangedMapStops()
        {
            _settings.Survival.MapRows[8] = _settings.Survival.MapRows[8].Replace("..b...@", "..g...@");
            Assert.That(TomoshibiBuildCheck.Check(_settings), Does.Contain("既定の地図"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            // 焚火に丸太 19：素直な操縦役は 6 本しか集めず、夜を越せない
            _settings.Survival.Recipes[4].InputCounts[0] = 19;
            var error = TomoshibiBuildCheck.Check(_settings);
            Assert.That(error, Does.Contain("遊べません"));
            Assert.That(error, Does.Contain("素直な操縦役が負けた"));
        }
    }
}
