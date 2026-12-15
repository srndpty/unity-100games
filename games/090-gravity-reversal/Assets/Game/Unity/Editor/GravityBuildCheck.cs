#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルド前の検証。遊ぶときと同じ設定アセットのデータ・値で部屋と解答を読み、タイトルから全ての部屋を操縦役で解いて
    /// 結果の画面まで進められること、Stage Prefab の組み立てと絵がそろっていることを確かめる。
    /// </summary>
    public sealed class GravityBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<GravitySettings>(GravitySceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new BuildFailedException("[GravityBuildCheck] " + string.Join(" / ", problems)); }
        }

        public static IReadOnlyList<string> Check(GravitySettings? settings) =>
            Check(settings, AssetDatabase.LoadAssetAtPath<GravityStageView>(GravitySceneBuilder.StagePrefabPath));

        /// <summary>Stage を差し替えて確かめる（壊した Prefab の複製を拒否するテスト用）。</summary>
        public static IReadOnlyList<string> Check(GravitySettings? settings, GravityStageView? stage)
        {
            if (settings == null) { return new[] { "設定アセットがありません: " + GravitySceneBuilder.SettingsPath }; }
            var invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }

            var (rooms, solutions) = settings.Load();
            var problems = new List<string>(Playability.Check(rooms, solutions, settings.Rules, settings.Flow));
            if (stage == null)
            {
                problems.Add("Stage Prefab がありません: " + GravitySceneBuilder.StagePrefabPath);
            }
            else
            {
                foreach (var broken in stage.StructureProblems()) { problems.Add("Stage Prefab: " + broken); }
            }

            return problems;
        }

        /// <summary>CLI から確かめる：<c>-executeMethod Game.Unity.Editor.GravityBuildCheck.Run</c></summary>
        public static void Run()
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<GravitySettings>(GravitySceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new InvalidOperationException(string.Join(" / ", problems)); }
            UnityEngine.Debug.Log("[GravityBuildCheck] OK");
        }
    }
}
