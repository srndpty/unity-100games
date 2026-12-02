#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="HidamariBuildCheck"/>）が、範囲の外・地図の変更・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class HidamariBuildCheckTests
    {
        private HidamariSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<HidamariSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(HidamariBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(HidamariBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<HidamariSettings>(HidamariBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.Colony, true), Is.EqualTo(JsonUtility.ToJson(new ColonyConfig(), true)));
            Assert.That(asset.NoticeSteps, Is.EqualTo(_settings.NoticeSteps));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(HidamariBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.Colony.DayTicks = 0;
            Assert.That(HidamariBuildCheck.Check(_settings), Does.Contain("DayTicks"));
        }

        [Test]
        public void ChangedMapStops()
        {
            _settings.Colony.MapRows[0] = "#" + _settings.Colony.MapRows[0].Substring(1);
            Assert.That(HidamariBuildCheck.Check(_settings), Does.Contain("既定の地図"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            // 作物が実らなければ、素直な計画でも誰かが倒れる
            _settings.Colony.CropYield = 1;
            _settings.Colony.GrowTicks = 20_000;
            Assert.That(HidamariBuildCheck.Check(_settings), Does.Contain("遊べません"));
            Assert.That(HidamariBuildCheck.Check(_settings), Does.Contain("全員が生き延びない"));
        }
    }
}
