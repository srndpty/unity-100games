#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="HinataBuildCheck"/>）が、範囲の外・間取りの変更・画面の範囲の外・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class HinataBuildCheckTests
    {
        private HinataSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<HinataSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(HinataBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(HinataBuildCheck.Check(), Is.Null);
        }

        /// <summary>シーン生成は既存の設定アセットを上書きしないので、コードの既定値を変えたら .asset も直す（024）。食い違いをここで見つける。</summary>
        [Test]
        public void ProjectSettingsAssetMatchesCodeDefaults()
        {
            var asset = AssetDatabase.LoadAssetAtPath<HinataSettings>(HinataBuildCheck.SettingsPath);
            Assert.That(asset, Is.Not.Null);
            Assert.That(JsonUtility.ToJson(asset!.Life, true), Is.EqualTo(JsonUtility.ToJson(new LifeConfig(), true)));
            Assert.That(asset.NoticeSteps, Is.EqualTo(_settings.NoticeSteps));
            Assert.That(asset.Volume, Is.EqualTo(_settings.Volume));
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(HinataBuildCheck.Check(_settings), Does.Contain("Volume"));
            _settings.Volume = 0.05f;
            _settings.Life.DayTicks = 0;
            Assert.That(HinataBuildCheck.Check(_settings), Does.Contain("DayTicks"));
        }

        [Test]
        public void ChangedMapStops()
        {
            // 居間に壁を 1 つ足す（間取りとしては正しい）
            var row = _settings.Life.MapRows[6];
            _settings.Life.MapRows[6] = row.Substring(0, 6) + "#" + row.Substring(7);
            Assert.That(HinataBuildCheck.Check(_settings), Does.Contain("既定の間取り"));
        }

        /// <summary>札に並べられない数の指示は、Core の範囲の中でも止める（画面が支える範囲と揃える、010）。</summary>
        [Test]
        public void QueueBeyondTheCardStops()
        {
            _settings.Life.QueueCapacity = HinataHud.QueueChips;
            Assert.That(HinataBuildCheck.Check(_settings), Is.Null);
            _settings.Life.QueueCapacity = HinataHud.QueueChips + 1;
            Assert.That(HinataBuildCheck.Check(_settings), Does.Contain("QueueCapacity"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            // 2 人とも空腹が速く減ると、操縦役が指示しても欲求 0 の時間が上限を超える
            _settings.Life.Decay[0] = 60;
            _settings.Life.Decay[4] = 60;
            var error = HinataBuildCheck.Check(_settings);
            Assert.That(error, Does.Contain("遊べません"));
            Assert.That(error, Does.Contain("操縦役が勝てない"));
        }
    }
}
