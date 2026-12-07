#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証：設定アセットと Stage Prefab で通り、遊べない設定・範囲の外の設定・道路網と違う Prefab ならビルドを止める。</summary>
    public sealed class HakobiBuildCheckTests
    {
        private HakobiSettings? _settings;

        [TearDown]
        public void TearDown()
        {
            HakobiBuildCheck.SettingsOverride = null;
            if (_settings != null) { Object.DestroyImmediate(_settings); }
        }

        private HakobiSettings Settings(RoutingConfig routing)
        {
            _settings = ScriptableObject.CreateInstance<HakobiSettings>();
            _settings.Routing = routing;
            return _settings;
        }

        [Test]
        public void ShippedSettingsAndPrefabPass()
        {
            Assert.That(HakobiBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new HakobiBuildCheck().OnPreprocessBuild(null));
        }

        [Test]
        public void RangesTooShortForEveryBoardStopTheBuild()
        {
            // 範囲の中の値でも、走行距離の上限が短すぎると盤が作れず遊べない
            var settings = Settings(new RoutingConfig { VehicleRanges = new[] { 60, 60, 60 } });
            Assert.DoesNotThrow(settings.Validate);
            HakobiBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new HakobiBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("設定では遊べません"));
            Assert.That(e.Message, Does.Contain("シード 7001"));
        }

        [Test]
        public void InvalidSettingsStopTheBuildWithTheReason()
        {
            var settings = Settings(new RoutingConfig { OrderCountMax = RoutingConfig.MaxOrders + 1 });
            HakobiBuildCheck.SettingsOverride = () => settings;
            var e = Assert.Throws<BuildFailedException>(() => new HakobiBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("設定の検証に失敗しました"));
            Assert.That(e.Message, Does.Contain(nameof(RoutingConfig.OrderCountMax)));
        }

        [Test]
        public void SettingsCheckDoesNotLookAtTheStagePrefabSoTheBuilderCanRebuildIt()
        {
            // シーン生成は設定だけを先に検証し、食い違う Prefab を作り直してから全体を検証する
            var path = HakobiSceneBuilder.PrefabPath;
            var original = System.IO.File.ReadAllBytes(path);
            try
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var road = root.GetComponent<HakobiStage>().Roads[0];
                    road.SetPosition(1, road.GetPosition(1) + new Vector3(0.1f, 0f, 0f));
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }

                Assert.That(HakobiBuildCheck.CheckSettings(), Is.Null);
                Assert.That(HakobiBuildCheck.CheckStage(), Does.Contain("道路網と一致しません"));
                Assert.That(HakobiBuildCheck.Check(), Does.Contain("道路網と一致しません"));
            }
            finally
            {
                System.IO.File.WriteAllBytes(path, original);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            Assert.That(HakobiBuildCheck.Check(), Is.Null);
        }

        [Test]
        public void PrefabThatDiffersFromTheRoadMapIsFound()
        {
            var root = PrefabUtility.LoadPrefabContents(HakobiSceneBuilder.PrefabPath);
            try
            {
                var stage = root.GetComponent<HakobiStage>();
                Assert.That(stage.Mismatch(), Is.Null, "出荷の Prefab は一致する");

                // 道路の端を少しずらす
                var road = stage.Roads[0];
                var end = road.GetPosition(1);
                road.SetPosition(1, end + new Vector3(0.1f, 0f, 0f));
                Assert.That(stage.Mismatch(), Does.Contain("道路 0 の端"));
                road.SetPosition(1, end);
                Assert.That(stage.Mismatch(), Is.Null);

                // 拠点を別のノードの位置へ動かす
                var site = stage.Sites[0];
                var at = site.transform.position;
                site.transform.position = stage.Sites[1].transform.position;
                Assert.That(stage.Mismatch(), Does.Contain("拠点 0"));
                site.transform.position = at;
                Assert.That(stage.Mismatch(), Is.Null);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
