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
    /// Stage Prefab の 4 層が保存済みの初期表示の Mesh を指し、その中身がタイトルの家を同じ描画の関数で描いたものと一致する。
    /// </summary>
    public sealed class MadoriStagePreviewTests
    {
        [Test]
        public void PrefabShowsTheTitleHouseBeforePlay()
        {
            var settings = AssetDatabase.LoadAssetAtPath<MadoriSettings>(MadoriBuildCheck.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            var house = MadoriGame.TitleHouse(HouseRules.Create(settings!.ToConfig()));
            var root = PrefabUtility.LoadPrefabContents(MadoriSceneBuilder.PrefabPath);
            var expected = new Mesh();
            try
            {
                var stage = root.GetComponent<MadoriStage>();
                Assert.That(stage.Mismatch(), Is.Null);
                var layers = new[] { stage.Floors, stage.Furniture, stage.Edges, stage.Marks };
                var saved = new Mesh[layers.Length];
                for (var i = 0; i < layers.Length; i++)
                {
                    saved[i] = layers[i].GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(saved[i], Is.Not.Null, layers[i].name);
                    Assert.That(AssetDatabase.GetAssetPath(saved[i]), Is.EqualTo(MadoriSceneBuilder.PreviewPath), layers[i].name);
                }

                // 床の全てのマス・全ての家具・壁が見える
                var floors = 0;
                for (var i = 0; i < Lot.CellCount; i++)
                {
                    if (house.House.FloorAt(Lot.CellAt(i)) != FloorKind.None) { floors++; }
                }

                Assert.That(floors, Is.GreaterThan(0));
                Assert.That(saved[0].vertexCount, Is.EqualTo(floors * 4));
                Assert.That(saved[1].vertexCount, Is.GreaterThanOrEqualTo(house.House.Pieces.Count * 2 * 4));
                Assert.That(saved[2].vertexCount, Is.GreaterThan(0));

                stage.Show(house, null);
                for (var i = 0; i < layers.Length; i++)
                {
                    layers[i].BakeInto(expected);
                    Assert.That(saved[i].vertices, Is.EqualTo(expected.vertices), layers[i].name);
                    Assert.That(saved[i].uv, Is.EqualTo(expected.uv), layers[i].name);
                    Assert.That(saved[i].colors32, Is.EqualTo(expected.colors32), layers[i].name);
                    Assert.That(saved[i].triangles, Is.EqualTo(expected.triangles), layers[i].name);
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
