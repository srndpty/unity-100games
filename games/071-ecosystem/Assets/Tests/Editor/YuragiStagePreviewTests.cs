#nullable enable
using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>
    /// プレイ前の Scene ビューで配置が見える（AGENTS「描画物はプレイ前から Scene ビューで見える構成にする」、068）：
    /// Stage Prefab の 3 層が保存済みの初期表示の Mesh を指し、その中身が試合の始めの状態を同じ描画の関数で描いたものと一致する。
    /// </summary>
    public sealed class YuragiStagePreviewTests
    {
        [Test]
        public void PrefabShowsTheStartOfAMatchBeforePlay()
        {
            var settings = AssetDatabase.LoadAssetAtPath<YuragiSettings>(YuragiBuildCheck.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            var config = settings!.ToConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, YuragiSceneBuilder.PreviewSeed));
            var root = PrefabUtility.LoadPrefabContents(YuragiSceneBuilder.PrefabPath);
            var expected = new Mesh();
            try
            {
                var stage = root.GetComponent<YuragiStage>();
                var layers = new[] { stage.Grass, stage.Animals, stage.Marks };
                var saved = new Mesh[layers.Length];
                for (var i = 0; i < layers.Length; i++)
                {
                    saved[i] = layers[i].GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(saved[i], Is.Not.Null, layers[i].name);
                    Assert.That(AssetDatabase.GetAssetPath(saved[i]), Is.EqualTo(YuragiSceneBuilder.PreviewPath), layers[i].name);
                }

                // 草食と肉食が始めの数だけ、草が草のあるマスだけ見える。印は始めにはない
                Assert.That(saved[1].vertexCount, Is.EqualTo((eco.HerbivoreCount + eco.CarnivoreCount) * 4));
                Assert.That(saved[0].vertexCount, Is.EqualTo(eco.GrassCells * 4));
                Assert.That(saved[2].vertexCount, Is.Zero);

                stage.ShowStart(eco);
                for (var i = 0; i < layers.Length; i++)
                {
                    layers[i].BakeInto(expected);
                    Assert.That(saved[i].vertices, Is.EqualTo(expected.vertices), layers[i].name);
                    Assert.That(saved[i].uv, Is.EqualTo(expected.uv), layers[i].name);
                    Assert.That(saved[i].colors32, Is.EqualTo(expected.colors32), layers[i].name);
                    Assert.That(saved[i].triangles, Is.EqualTo(expected.triangles), layers[i].name);
                }

                // 動物が始めの位置に描かれている
                var vertices = saved[1].vertices;
                foreach (var cr in eco.Creatures)
                {
                    var cell = eco.Map.IndexOf(cr.Position);
                    var at = cr.Animal == Animal.Herbivore ? YuragiStage.HerbivoreAt(eco.Map, cell) : YuragiStage.CarnivoreAt(eco.Map, cell);
                    var found = false;
                    for (var q = 0; q < vertices.Length / 4 && !found; q++)
                    {
                        var center = (vertices[q * 4] + vertices[(q * 4) + 2]) / 2f;
                        found = Vector2.Distance(center, at) < 1e-4f;
                    }

                    Assert.That(found, Is.True, $"{cr.Animal} #{cr.Id}");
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
