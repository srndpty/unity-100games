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
    /// Stage Prefab の物と印の層が保存済みの初期表示の Mesh を指し、その中身が試合の始めの状態を同じ描画の関数で描いたものと一致する。
    /// </summary>
    public sealed class TomoshibiStagePreviewTests
    {
        [Test]
        public void PrefabShowsTheStartOfAMatchBeforePlay()
        {
            var settings = AssetDatabase.LoadAssetAtPath<TomoshibiSettings>(TomoshibiBuildCheck.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            var run = new SurvivalRun(SurvivalRules.Create(settings!.ToConfig()), 0);
            var root = PrefabUtility.LoadPrefabContents(TomoshibiSceneBuilder.PrefabPath);
            var expected = new Mesh();
            try
            {
                var stage = root.GetComponent<TomoshibiStage>();
                Assert.That(stage.Mismatch(), Is.Null);
                var layers = new[] { stage.Things, stage.Marks };
                var saved = new Mesh[layers.Length];
                for (var i = 0; i < layers.Length; i++)
                {
                    saved[i] = layers[i].GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(saved[i], Is.Not.Null, layers[i].name);
                    Assert.That(AssetDatabase.GetAssetPath(saved[i]), Is.EqualTo(TomoshibiSceneBuilder.PreviewPath), layers[i].name);
                }

                // 採集物が全て物の層に、プレイヤーが印の層に見える
                var map = run.Rules.Map;
                var nodes = 0;
                for (var cell = 0; cell < map.CellCount; cell++)
                {
                    if (run.NodeAt(cell) != NodeKind.None) { nodes++; }
                }

                Assert.That(nodes, Is.GreaterThan(0));
                Assert.That(saved[0].vertexCount, Is.EqualTo(nodes * 4));
                Assert.That(saved[1].vertexCount, Is.EqualTo(4));

                stage.ShowStart(run);
                for (var i = 0; i < layers.Length; i++)
                {
                    layers[i].BakeInto(expected);
                    Assert.That(saved[i].vertices, Is.EqualTo(expected.vertices), layers[i].name);
                    Assert.That(saved[i].uv, Is.EqualTo(expected.uv), layers[i].name);
                    Assert.That(saved[i].colors32, Is.EqualTo(expected.colors32), layers[i].name);
                    Assert.That(saved[i].triangles, Is.EqualTo(expected.triangles), layers[i].name);
                }

                // プレイヤーの体が、始めの位置に描かれている
                var v = saved[1].vertices;
                Vector2 center = (v[0] + v[2]) / 2f;
                Assert.That(Vector2.Distance(center, TomoshibiLayout.PlayerCenter(run)), Is.LessThan(1e-4f));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
                Object.DestroyImmediate(expected);
            }
        }
    }
}
