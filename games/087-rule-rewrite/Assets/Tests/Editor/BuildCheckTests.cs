using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor.Tests
{
    /// <summary>ビルド前の検証が、製品の設定を通し、壊したデータ・値を理由付きで拒否する。</summary>
    public sealed class BuildCheckTests
    {
        private RuleSettings _settings;

        [SetUp]
        public void SetUp()
        {
            var production = AssetDatabase.LoadAssetAtPath<RuleSettings>(RuleSceneBuilder.SettingsPath);
            Assert.That(production, Is.Not.Null);
            _settings = Object.Instantiate(production);
        }

        [TearDown]
        public void TearDown()
        {
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        [Test]
        public void ProductionSettingsPass() => Assert.That(RuleBuildCheck.Check(_settings), Is.Empty);

        [Test]
        public void MissingSettingsAreRejected() => Assert.That(RuleBuildCheck.Check(null), Is.Not.Empty);

        [Test]
        public void WrongSolutionIsRejectedWithItsLevel()
        {
            string text = _settings.Solutions.text.Replace("\n1 UURRRRRRRDRUUDDDLL", "\n1 DURRRRRRRDRUUDDDLL", StringComparison.Ordinal);
            Assert.That(text, Is.Not.EqualTo(_settings.Solutions.text));
            _settings.Solutions = new TextAsset(text);
            var problems = RuleBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.StartsWith("問題 1:", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void BrokenWordDataIsRejectedWithLine()
        {
            _settings.Words = new TextAsset(_settings.Words.text + "\nprop BAD = Glow\n");
            var problems = RuleBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.Contains("Words.txt", StringComparison.Ordinal) && p.Contains("行目", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void BrokenLevelMapIsRejected()
        {
            _settings.Levels = new TextAsset(_settings.Levels.text.Replace("map\n", "map\nb=g.\n", StringComparison.Ordinal));
            Assert.That(RuleBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [TestCase(0, 7, 6, 40, 0.3f)]
        [TestCase(14, 7, 6, -1, 0.3f)]
        [TestCase(14, 7, 6, 40, float.NaN)]
        [TestCase(14, 7, 6, 40, 1.5f)]
        public void OutOfRangeValuesAreRejected(int delay, int interval, int slide, int win, float volume)
        {
            _settings.RepeatDelayTicks = delay;
            _settings.RepeatIntervalTicks = interval;
            _settings.SlideTicks = slide;
            _settings.WinDelayTicks = win;
            _settings.Volume = volume;
            Assert.That(RuleBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void WordWithoutSpriteIsRejected()
        {
            _settings.Words = new TextAsset(_settings.Words.text + "\nnoun LAMP\n");
            var problems = RuleBuildCheck.Check(_settings);
            Assert.That(problems, Has.Member("絵がありません: thing:LAMP"));
            Assert.That(problems, Has.Member("絵がありません: text:LAMP"));
        }
    }
}
