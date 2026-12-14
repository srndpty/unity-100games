using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor.Tests
{
    /// <summary>ビルド前の検証が、製品の設定を通し、壊した譜面・値・Prefab を理由付きで拒否する。</summary>
    public sealed class BuildCheckTests
    {
        private RhythmSettings _settings;

        [SetUp]
        public void SetUp()
        {
            var production = AssetDatabase.LoadAssetAtPath<RhythmSettings>(RhythmSceneBuilder.SettingsPath);
            Assert.That(production, Is.Not.Null);
            _settings = Object.Instantiate(production);
            _settings.Rules = production.Rules.Clone();
        }

        [TearDown]
        public void TearDown()
        {
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        [Test]
        public void ProductionSettingsPass() =>
            Assert.That(RhythmBuildCheck.Check(_settings), Is.Empty);

        [Test]
        public void MissingSettingsAreRejected() =>
            Assert.That(RhythmBuildCheck.Check(null), Is.Not.Empty);

        [Test]
        public void UnknownChartLineIsRejectedWithLine()
        {
            Replace("\nbars 24\n", "\nbars 24\nbogus 1\n");
            var problems = RhythmBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.Contains("Charts.txt", StringComparison.Ordinal) && p.Contains("行", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void TempoWithoutWholeSamplesPerStepIsRejected()
        {
            // 151 BPM は 1 ステップが 720000 / 151 サンプルで整数にならない。
            Replace("tempo 13 150", "tempo 13 151");
            var problems = RhythmBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.Contains("Charts.txt", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void MissingChartsAreRejected()
        {
            _settings.Charts = null;
            Assert.That(RhythmBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void SpamPassingRulesAreRejected()
        {
            // 空打ちの減点をなくすと、連打で合格できてしまう（ギミックを無視した攻略）。
            _settings.Rules.StrayPenalty = 0;
            var problems = RhythmBuildCheck.Check(_settings);
            Assert.That(problems, Is.Not.Empty);
        }

        [TestCase(-0.1f, 0.25f, 1.2f)]
        [TestCase(float.NaN, 0.25f, 1.2f)]
        [TestCase(0.35f, 1.5f, 1.2f)]
        [TestCase(0.35f, 0.25f, float.PositiveInfinity)]
        [TestCase(0.35f, 0.25f, -1f)]
        public void OutOfRangeValuesAreRejected(float music, float effect, float leadIn)
        {
            _settings.MusicVolume = music;
            _settings.EffectVolume = effect;
            _settings.LeadInSeconds = leadIn;
            Assert.That(RhythmBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [TestCase(12)]
        [TestCase(18)]
        [TestCase(36)]
        public void MeasureClicksOutsideSixteenToThirtyTwoAreRejected(int clicks)
        {
            _settings.MeasureClicks = clicks;
            Assert.That(RhythmBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void OutOfRangeRulesAreRejected()
        {
            _settings.Rules.GoodMs = 100;
            _settings.Rules.FairMs = 90;
            Assert.That(RhythmBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void StageWithMissingPartIsRejectedWithItsName()
        {
            var root = PrefabUtility.LoadPrefabContents(RhythmSceneBuilder.StagePrefabPath);
            try
            {
                var hold = root.GetComponentsInChildren<HoldView>(true).Single();
                Object.DestroyImmediate(hold.transform.Find("GaugeFill").gameObject);
                var problems = RhythmBuildCheck.Check(_settings, root.GetComponent<RhythmStageView>());
                Assert.That(problems.Any(p => p.Contains("GaugeFill", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        [Test]
        public void ProductionStageHasEveryView()
        {
            var stage = AssetDatabase.LoadAssetAtPath<RhythmStageView>(RhythmSceneBuilder.StagePrefabPath);
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.StructureProblems(), Is.Empty);
        }

        private void Replace(string from, string to)
        {
            var text = _settings.Charts.text;
            Assert.That(text.Contains(from, StringComparison.Ordinal), Is.True, from);
            _settings.Charts = new TextAsset(text.Replace(from, to, StringComparison.Ordinal));
        }
    }
}
