using System;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証（駅のデータ・速さと間隔・発生・星の順）。</summary>
    public sealed class ConfigTests
    {
        private static readonly int[] _one = { 1000 };
        private static readonly int[] _zero = { 0 };
        private static readonly int[] _noSquare = { 0, 1, 0, 1, 1, 0 };

        [Test]
        public void DefaultIsValid()
        {
            Assert.That(new MetroConfig().Validate(), Is.Empty);
        }

        private static void Rejects(Action<MetroConfig> tweak, string because)
        {
            var c = new MetroConfig();
            tweak(c);
            Assert.That(c.Validate(), Is.Not.Empty, because);
            Assert.Throws<ArgumentException>(() => MetroRules.Create(c));
        }

        private static void Accepts(Action<MetroConfig> tweak, string because)
        {
            var c = new MetroConfig();
            tweak(c);
            Assert.That(c.Validate(), Is.Empty, because);
        }

        [Test]
        public void StationDataIsChecked()
        {
            Rejects(c => c.StationX = (int[])_one.Clone(), "数が合わない");
            Rejects(c => c.StationShapes = _noSquare, "□ の駅がない");
            Rejects(c => c.StationShapes[2] = 3, "未知の形");
            Rejects(c => c.StationShapes[2] = -1, "負の形");
            Rejects(c => c.StationX[1] = c.StationX[0] + 1000, "近すぎる（x）");
            Rejects(c => c.StationX[0] = 100, "画面の端");
            Rejects(c => c.StationY[0] = MetroConfig.FieldHeight, "画面の外");
            Rejects(c =>
            {
                c.StationX = _one;
                c.StationY = _one;
                c.StationShapes = _zero;
            }, "駅が 1 つ");
            Rejects(c => c.StationX = null!, "データがない");
        }

        [Test]
        public void ExtremeCoordinatesAreRejectedWithoutOverflow()
        {
            // 範囲外の極端な座標どうしの差の 2 乗は long を超える。間隔の比較から外し、範囲外として拒否する
            var c = new MetroConfig();
            c.StationX[0] = int.MinValue;
            c.StationX[1] = int.MaxValue;
            c.StationY[0] = int.MinValue;
            c.StationY[1] = int.MaxValue;
            var errors = c.Validate();
            Assert.That(errors, Has.Count.EqualTo(2), string.Join(" / ", errors));
            Assert.That(errors, Has.All.Contains("画面の内側"));
        }

        [Test]
        public void ThreeStationsAreTheMinimum()
        {
            var c = new MetroConfig();
            c.StationX = new[] { 2000, 8000 };
            c.StationY = new[] { 2000, 2000 };
            c.StationShapes = new[] { 0, 1 };
            Assert.That(c.Validate(), Has.Some.Contains("駅は 3〜"));
        }

        [Test]
        public void SpacingBoundaryIsExact()
        {
            // 駅 0 (2500, 6000) と駅 5 (3000, 2200)：間隔を 2 駅の距離ちょうどにすると通り、1 超えで拒否
            var c = new MetroConfig();
            c.StationX = new[] { 2000, 4000, 8000 };
            c.StationY = new[] { 2000, 2000, 2000 };
            c.StationShapes = new[] { 0, 1, 2 };
            c.MinSpacing = 2000;
            Assert.That(c.Validate(), Is.Empty);
            c.MinSpacing = 2001;
            Assert.That(c.Validate(), Is.Not.Empty);
        }

        [Test]
        public void SpeedMustBeBelowSpacing()
        {
            Accepts(c => c.TrainSpeed = c.MinSpacing - 1, "間隔より 1 小さい");
            Rejects(c => c.TrainSpeed = c.MinSpacing, "1 Tick で駅を飛ばしうる");
            Rejects(c => c.TrainSpeed = 0, "動かない");
        }

        [Test]
        public void ValuesOutOfRangeAreRejected()
        {
            Rejects(c => c.TrainCapacity = 0, "定員 0");
            Rejects(c => c.CrowdThreshold = 0, "閾値 0");
            Rejects(c => c.CrowdLimit = 0, "上限 0");
            Rejects(c => c.BoardTicks = 0, "乗り降り 0");
            Rejects(c => c.SpawnIntervalMin = c.SpawnInterval + 1, "下限が中心より大きい");
            Rejects(c => c.SpawnIntervalMin = 1, "下限が 1（揺らぎの半分が 0）");
            Rejects(c => c.SpawnDecayPercent = 0, "加速しないと需要が増え続けない");
            Rejects(c => c.TwoStarDelivered = c.ThreeStarDelivered + 1, "星の順");
            Rejects(c => c.TicksPerDay = int.MinValue, "負の日");
            Accepts(c =>
            {
                c.BoardTicks = 600;
                c.SpawnIntervalMin = c.SpawnInterval;
            }, "下限 ＝ 中心");
        }

        [Test]
        public void SpawnMustOutpaceTrainsToGuaranteeEnd()
        {
            // 下限の間隔 × 3 本 ＜ 2 × 乗り降り：境界ちょうどは拒否、1 小さければ通す
            Rejects(c =>
            {
                c.BoardTicks = 6;
                c.SpawnIntervalMin = 4;
            }, "4 × 3 = 12 は 2 × 6 と等しい");
            Accepts(c =>
            {
                c.BoardTicks = 7;
                c.SpawnIntervalMin = 4;
            }, "12 < 14");
        }

        [Test]
        public void FingerprintFollowsValues()
        {
            var a = MetroRules.Create(new MetroConfig());
            var b = MetroRules.Create(new MetroConfig());
            var c = new MetroConfig();
            c.StationY[3] += 1;
            Assert.That(a.Fingerprint, Is.EqualTo(b.Fingerprint));
            Assert.That(MetroRules.Create(c).Fingerprint, Is.Not.EqualTo(a.Fingerprint));
        }

        [Test]
        public void CopyIsDeep()
        {
            var c = new MetroConfig();
            var d = c.Copy();
            d.StationX[0] = 1;
            d.StationShapes[0] = 2;
            Assert.That(c.StationX[0], Is.EqualTo(2500));
            Assert.That(c.StationShapes[0], Is.Zero);
        }
    }
}
