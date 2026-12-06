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
    /// Stage Prefab の 4 層が保存済みの初期表示の Mesh を指し、その中身が 1 日の始めの状態を同じ描画の関数で描いたものと一致する。
    /// </summary>
    public sealed class HinataStagePreviewTests
    {
        [Test]
        public void PrefabShowsTheStartOfADayBeforePlay()
        {
            var settings = AssetDatabase.LoadAssetAtPath<HinataSettings>(HinataBuildCheck.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            var run = new LifeRun(LifeRules.Create(settings!.ToConfig()), 0);
            var root = PrefabUtility.LoadPrefabContents(HinataSceneBuilder.PrefabPath);
            var expected = new Mesh();
            try
            {
                var stage = root.GetComponent<HinataStage>();
                var layers = new[] { stage.FurnitureLayer, stage.Shade, stage.Residents, stage.Marks };
                var saved = new Mesh[layers.Length];
                for (var i = 0; i < layers.Length; i++)
                {
                    saved[i] = layers[i].GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(saved[i], Is.Not.Null, layers[i].name);
                    Assert.That(AssetDatabase.GetAssetPath(saved[i]), Is.EqualTo(HinataSceneBuilder.PreviewPath), layers[i].name);
                }

                // 家具 6 つと席の印が家具の層に、住人 2 人（体・吹き出し・アイコン）が住人の層に見える
                var map = run.Rules.Map;
                Assert.That(saved[0].vertexCount, Is.EqualTo((map.FurnitureCount + map.SeatCount) * 4));
                Assert.That(saved[2].vertexCount, Is.GreaterThanOrEqualTo(run.ResidentCount * 3 * 4));

                stage.ShowStart(run);
                for (var i = 0; i < layers.Length; i++)
                {
                    layers[i].BakeInto(expected);
                    Assert.That(saved[i].vertices, Is.EqualTo(expected.vertices), layers[i].name);
                    Assert.That(saved[i].uv, Is.EqualTo(expected.uv), layers[i].name);
                    Assert.That(saved[i].colors32, Is.EqualTo(expected.colors32), layers[i].name);
                    Assert.That(saved[i].triangles, Is.EqualTo(expected.triangles), layers[i].name);
                }

                // 住人の体が、始めの位置に描かれている
                var vertices = saved[2].vertices;
                for (var c = 0; c < run.ResidentCount; c++)
                {
                    var at = HinataLayout.ResidentPosition(run, c);
                    var found = false;
                    for (var q = 0; q < vertices.Length / 4 && !found; q++)
                    {
                        var center = (vertices[q * 4] + vertices[(q * 4) + 2]) / 2f;
                        found = Vector2.Distance(center, at) < 1e-4f;
                    }

                    Assert.That(found, Is.True, $"住人 {c}");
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
