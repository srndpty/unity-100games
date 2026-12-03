#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>
    /// プレイ前の Scene ビューで配置が見える（AGENTS「描画物はプレイ前から Scene ビューで見える構成にする」）：
    /// Stage Prefab の 4 層が保存済みの初期表示の Mesh を指し、その中身が試合の始めの状態を同じ描画の関数で描いたものと一致する。
    /// </summary>
    public sealed class HidamariStagePreviewTests
    {
        [Test]
        public void PrefabShowsTheStartOfAMatchBeforePlay()
        {
            var settings = AssetDatabase.LoadAssetAtPath<HidamariSettings>(HidamariBuildCheck.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            var run = new ColonyRun(ColonyRules.Create(settings!.ToConfig()), 0);
            var root = PrefabUtility.LoadPrefabContents(HidamariSceneBuilder.PrefabPath);
            var expected = new Mesh();
            try
            {
                var stage = root.GetComponent<HidamariStage>();
                var layers = new[] { stage.Structures, stage.Things, stage.Night, stage.Marks };
                var saved = new Mesh[layers.Length];
                for (var i = 0; i < layers.Length; i++)
                {
                    saved[i] = layers[i].GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(saved[i], Is.Not.Null, layers[i].name);
                    Assert.That(AssetDatabase.GetAssetPath(saved[i]), Is.EqualTo(HidamariSceneBuilder.PreviewPath), layers[i].name);
                }

                // 木・初期の山・住民 3 人が物の層に見える
                var map = run.Rules.Map;
                var things = 0;
                for (var cell = 0; cell < map.CellCount; cell++)
                {
                    if (run.TreeAt(cell)) { things++; }
                    if (run.PileAt(cell).Count > 0) { things++; }
                }

                Assert.That(things, Is.GreaterThan(0));
                Assert.That(saved[1].vertexCount, Is.EqualTo((things + run.ColonistCount) * 4));

                stage.ShowStart(run);
                for (var i = 0; i < layers.Length; i++)
                {
                    layers[i].BakeInto(expected);
                    Assert.That(saved[i].vertices, Is.EqualTo(expected.vertices), layers[i].name);
                    Assert.That(saved[i].uv, Is.EqualTo(expected.uv), layers[i].name);
                    Assert.That(saved[i].colors32, Is.EqualTo(expected.colors32), layers[i].name);
                    Assert.That(saved[i].triangles, Is.EqualTo(expected.triangles), layers[i].name);
                }

                // 住民の体が、始めの位置に描かれている
                var vertices = saved[1].vertices;
                for (var c = 0; c < run.ColonistCount; c++)
                {
                    var at = HidamariLayout.ColonistPosition(map, run.ColonistAt(c));
                    var found = false;
                    for (var q = 0; q < vertices.Length / 4 && !found; q++)
                    {
                        var center = (vertices[q * 4] + vertices[(q * 4) + 2]) / 2f;
                        found = Vector2.Distance(center, at) < 1e-4f;
                    }

                    Assert.That(found, Is.True, $"住民 {c}");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
                Object.DestroyImmediate(expected);
            }
        }
    }
}
