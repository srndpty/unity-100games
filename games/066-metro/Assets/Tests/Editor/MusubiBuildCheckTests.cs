#nullable enable
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証（<see cref="MusubiBuildCheck"/>）が、範囲の外・画面に描けない・遊べない設定でビルドを止めること（046）。</summary>
    public sealed class MusubiBuildCheckTests
    {
        private MusubiSettings _settings = null!;

        [SetUp]
        public void SetUp() => _settings = ScriptableObject.CreateInstance<MusubiSettings>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void DefaultSettingsPass()
        {
            Assert.That(MusubiBuildCheck.Check(_settings), Is.Null);
        }

        [Test]
        public void ProjectSettingsAssetPasses()
        {
            Assert.That(MusubiBuildCheck.Check(), Is.Null);
        }

        [Test]
        public void OutOfRangeStops()
        {
            _settings.Volume = float.NaN;
            Assert.That(MusubiBuildCheck.Check(_settings), Does.Contain("Volume"));
        }

        [Test]
        public void CapacityBeyondDrawableSlotsStops()
        {
            _settings.Metro.TrainCapacity = MusubiStage.TrainSlots + 1;
            Assert.That(MusubiBuildCheck.Check(_settings), Does.Contain("TrainCapacity"));
        }

        [Test]
        public void MovedStationStops()
        {
            _settings.Metro.StationX[0] += 100;
            Assert.That(MusubiBuildCheck.Check(_settings), Does.Contain("既定の地図"));
        }

        [Test]
        public void UnplayableSettingsStop()
        {
            _settings.Metro.TrainCapacity = 1;
            Assert.That(MusubiBuildCheck.Check(_settings), Does.Contain("遊べません"));
        }
    }
}
