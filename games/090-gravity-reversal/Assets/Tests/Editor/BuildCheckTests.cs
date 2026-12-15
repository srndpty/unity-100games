using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor.Tests
{
    /// <summary>ビルド前の検証が、製品の設定を通し、壊したデータ・値・Prefab を理由付きで拒否する。</summary>
    public sealed class BuildCheckTests
    {
        private GravitySettings _settings;

        [SetUp]
        public void SetUp()
        {
            var production = AssetDatabase.LoadAssetAtPath<GravitySettings>(GravitySceneBuilder.SettingsPath);
            Assert.That(production, Is.Not.Null);
            _settings = Object.Instantiate(production);
            _settings.Rules = production.Rules.Copy();
        }

        [TearDown]
        public void TearDown()
        {
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        [Test]
        public void ProductionSettingsPass() => Assert.That(GravityBuildCheck.Check(_settings), Is.Empty);

        [Test]
        public void MissingSettingsAreRejected() => Assert.That(GravityBuildCheck.Check(null), Is.Not.Empty);

        [Test]
        public void SolutionWithoutTurnsIsRejectedWithItsRoom()
        {
            // 2 部屋目の解答から切り替えを抜くと、床を歩くだけでゴールに届かない。
            var text = _settings.Solutions.text.Replace("2 N1 TR N47 TR N44", "2 N1 R47 N44", StringComparison.Ordinal);
            Assert.That(text, Is.Not.EqualTo(_settings.Solutions.text));
            _settings.Solutions = new TextAsset(text);
            var problems = GravityBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.StartsWith("部屋 2:", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void BrokenRoomDataIsRejectedWithLine()
        {
            _settings.Rooms = new TextAsset(_settings.Rooms.text.Replace("\nmap", "\nmap\n#?#", StringComparison.Ordinal));
            var problems = GravityBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.Contains("Rooms.txt", StringComparison.Ordinal) && p.Contains("行目", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void MissingSolutionLineIsRejected()
        {
            var lines = _settings.Solutions.text.Split('\n').Where(l => !l.StartsWith("5 ", StringComparison.Ordinal));
            _settings.Solutions = new TextAsset(string.Join("\n", lines));
            Assert.That(GravityBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [TestCase(0, 7, 45, 0.3f)]
        [TestCase(14, 7, -1, 0.3f)]
        [TestCase(14, 7, 45, float.NaN)]
        [TestCase(14, 7, 45, 1.5f)]
        public void OutOfRangeFlowValuesAreRejected(int delay, int interval, int win, float volume)
        {
            _settings.RepeatDelayTicks = delay;
            _settings.RepeatIntervalTicks = interval;
            _settings.WinDelayTicks = win;
            _settings.Volume = volume;
            Assert.That(GravityBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void OutOfRangeRulesAreRejected()
        {
            _settings.Rules.TurnTicks = 0;
            Assert.That(GravityBuildCheck.Check(_settings), Is.Not.Empty);
            _settings.Rules.TurnTicks = 15;
            _settings.Rules.PostureNudge = -1;
            Assert.That(GravityBuildCheck.Check(_settings), Is.Not.Empty);
        }

        [Test]
        public void LowJumpMakesARoomUnsolvable()
        {
            // ジャンプが低いと、3 部屋目で天井のトゲを越えられない。
            _settings.Rules.JumpSpeed = 40;
            _settings.Rules.JumpCutSpeed = 20;
            var problems = GravityBuildCheck.Check(_settings);
            Assert.That(problems.Any(p => p.StartsWith("部屋 3:", StringComparison.Ordinal)), Is.True, string.Join("\n", problems));
        }

        [Test]
        public void UnbrokenStageCopyPasses() => Assert.That(CheckWith(_ => { }), Is.Empty);

        [Test]
        public void StageWithoutRootsIsRejected()
        {
            var problems = CheckWith(s =>
            {
                s.FindProperty("_boardRoot").objectReferenceValue = null;
                s.FindProperty("_backdrop").objectReferenceValue = null;
                s.FindProperty("_player").objectReferenceValue = null;
            });
            Assert.That(problems, Has.Member("Stage Prefab: 盤の置き場（_boardRoot）がありません"));
            Assert.That(problems, Has.Member("Stage Prefab: 背景（_backdrop）がありません"));
            Assert.That(problems, Has.Member("Stage Prefab: 自機（_player）がありません"));
        }

        [Test]
        public void EmptyShortOrSharedSlotsAreRejected()
        {
            var problems = CheckWith(s =>
            {
                var tiles = s.FindProperty("_tiles");
                tiles.GetArrayElementAtIndex(0).objectReferenceValue = null;
                tiles.GetArrayElementAtIndex(2).objectReferenceValue = tiles.GetArrayElementAtIndex(1).objectReferenceValue;
            });
            Assert.That(problems, Has.Member("Stage Prefab: マスの置き場 0 が空です"));
            Assert.That(problems.Any(p => p.EndsWith("が 2 つの置き場にあります", StringComparison.Ordinal)), Is.True, string.Join(" / ", problems));

            problems = CheckWith(s => s.FindProperty("_tiles").arraySize = GravityStageView.TilePool - 1);
            Assert.That(problems, Has.Member($"Stage Prefab: マスの置き場が {GravityStageView.TilePool - 1} 個（{GravityStageView.TilePool} 個必要）"));
        }

        [Test]
        public void MissingSpriteIsRejected()
        {
            var problems = CheckWith(s => s.FindProperty("_sprites").GetArrayElementAtIndex((int)Art.Lock).objectReferenceValue = null);
            Assert.That(problems, Has.Member("Stage Prefab: 絵 Lock がありません"));
            problems = CheckWith(s => s.FindProperty("_sprites").arraySize = GravityStageView.ArtCount - 1);
            Assert.That(problems.Any(p => p.StartsWith("Stage Prefab: 絵が ", StringComparison.Ordinal)), Is.True, string.Join(" / ", problems));
        }

        private IReadOnlyList<string> CheckWith(Action<SerializedObject> breakIt)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GravityStageView>(GravitySceneBuilder.StagePrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var copy = Object.Instantiate(prefab);
            try
            {
                var serialized = new SerializedObject(copy);
                breakIt(serialized);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                return GravityBuildCheck.Check(_settings, copy);
            }
            finally
            {
                Object.DestroyImmediate(copy.gameObject);
            }
        }
    }
}
