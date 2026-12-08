#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証：設定アセットと Stage Prefab で通り、遊べない設定・範囲の外の設定・盤と違う Prefab ならビルドを止める。</summary>
    public sealed class KorokoroBuildCheckTests
    {
        private KorokoroSettings? _settings;

        [TearDown]
        public void TearDown()
        {
            KorokoroBuildCheck.SettingsOverride = null;
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        private KorokoroSettings Settings(PartyConfig party)
        {
            _settings = ScriptableObject.CreateInstance<KorokoroSettings>();
            _settings.Party = party;
            return _settings;
        }

        [Test]
        public void ShippedSettingsAndPrefabPass()
        {
            Assert.That(KorokoroBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new KorokoroBuildCheck().OnPreprocessBuild(null));
        }

        [Test]
        public void SquaresNobodyCanReachStopTheBuild()
        {
            // 範囲の中の値でも、1 ラウンドだけだとスタートから 1〜6 マスにしか止まれず、入れ替え・戻る・寄付のマスが遊ばれない
            var settings = Settings(new PartyConfig { Rounds = 1 });
            Assert.DoesNotThrow(settings.Validate);
            KorokoroBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new KorokoroBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message.Contains("設定では遊べません", System.StringComparison.Ordinal), Is.True, e.Message);
            Assert.That(e.Message.Contains("入れ替えのマスに誰も止まりません", System.StringComparison.Ordinal), Is.True, e.Message);
        }

        [Test]
        public void InvalidSettingsStopTheBuildWithTheReason()
        {
            var settings = Settings(new PartyConfig { Rounds = 0 });
            KorokoroBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new KorokoroBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message.Contains("設定の検証に失敗しました", System.StringComparison.Ordinal), Is.True, e.Message);
            Assert.That(e.Message.Contains(nameof(PartyConfig.Rounds), System.StringComparison.Ordinal), Is.True, e.Message);
        }

        [Test]
        public void PrefabThatDiffersFromTheBoardIsFound()
        {
            var root = PrefabUtility.LoadPrefabContents(KorokoroSceneBuilder.PrefabPath);
            try
            {
                var stage = root.GetComponent<KorokoroStage>();
                Assert.That(stage.Mismatch(), Is.Null, "出荷の Prefab は一致する");

                // マスの板を隣のマスの位置へ動かす
                var tile = stage.Tiles[3];
                var at = tile.transform.position;
                tile.transform.position = stage.Tiles[4].transform.position;
                Assert.That(stage.Mismatch(), Does.Contain("位置が盤と違います"));
                tile.transform.position = at;
                Assert.That(stage.Mismatch(), Is.Null);

                // 青のマスを赤の色に塗る
                var color = stage.Tiles[1].color;
                stage.Tiles[1].color = KorokoroStage.TileColor(SquareKind.Red);
                Assert.That(stage.Mismatch(), Does.Contain("色が種類"));
                stage.Tiles[1].color = color;
                Assert.That(stage.Mismatch(), Is.Null);

                // 試合の途中の表示（サイコロを出したまま）で保存した Prefab も拒否する
                stage.Die.enabled = true;
                Assert.That(stage.Mismatch(), Does.Contain("試合の始めの表示ではありません"));
                stage.Die.enabled = false;
                Assert.That(stage.Mismatch(), Is.Null);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
