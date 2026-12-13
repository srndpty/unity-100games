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
    /// ビルド前の検証。遊ぶときと同じ設定アセットのデータ・値で、語・問題・解答手順を読み、
    /// タイトルから全問を操縦役で解いて結果の画面まで進められること、Stage Prefab に全ての語の絵があることを確かめる。
    /// </summary>
    public sealed class RuleBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RuleSettings>(RuleSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new BuildFailedException("[RuleBuildCheck] " + string.Join(" / ", problems)); }
        }

        public static IReadOnlyList<string> Check(RuleSettings? settings) =>
            Check(settings, AssetDatabase.LoadAssetAtPath<RuleStageView>(RuleSceneBuilder.StagePrefabPath));

        /// <summary>Stage を差し替えて確かめる（壊した Prefab の複製を拒否するテスト用）。</summary>
        public static IReadOnlyList<string> Check(RuleSettings? settings, RuleStageView? stage)
        {
            if (settings == null) { return new[] { "設定アセットがありません: " + RuleSceneBuilder.SettingsPath }; }
            string? invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }

            var (words, levels, solutions) = settings.Load();
            var problems = new List<string>(Playability.Check(levels, words, solutions, settings.Flow));
            if (stage == null)
            {
                problems.Add("Stage Prefab がありません: " + RuleSceneBuilder.StagePrefabPath);
            }
            else
            {
                foreach (string broken in stage.StructureProblems()) { problems.Add("Stage Prefab: " + broken); }
                foreach (string missing in stage.MissingSprites(words)) { problems.Add("絵がありません: " + missing); }
            }

            return problems;
        }

        /// <summary>CLI から確かめる：<c>-executeMethod Game.Unity.Editor.RuleBuildCheck.Run</c></summary>
        public static void Run()
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RuleSettings>(RuleSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new InvalidOperationException(string.Join(" / ", problems)); }
            UnityEngine.Debug.Log("[RuleBuildCheck] OK");
        }
    }
}
