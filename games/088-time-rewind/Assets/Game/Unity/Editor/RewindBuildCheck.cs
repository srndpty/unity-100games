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
    /// ビルド前の検証。遊ぶときと同じ設定アセットのデータ・値で問題と解答を読み、タイトルから全問を操縦役で解いて
    /// ログの検算が通り結果の画面まで進められること、Stage Prefab の組み立てと絵がそろっていることを確かめる。
    /// </summary>
    public sealed class RewindBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RewindSettings>(RewindSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new BuildFailedException("[RewindBuildCheck] " + string.Join(" / ", problems)); }
        }

        public static IReadOnlyList<string> Check(RewindSettings? settings) =>
            Check(settings, AssetDatabase.LoadAssetAtPath<RewindStageView>(RewindSceneBuilder.StagePrefabPath));

        /// <summary>Stage を差し替えて確かめる（壊した Prefab の複製を拒否するテスト用）。</summary>
        public static IReadOnlyList<string> Check(RewindSettings? settings, RewindStageView? stage)
        {
            if (settings == null) { return new[] { "設定アセットがありません: " + RewindSceneBuilder.SettingsPath }; }
            var invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }

            var (levels, solutions) = settings.Load();
            var problems = new List<string>(Playability.Check(levels, solutions, settings.Rules, settings.Flow));
            if (stage == null)
            {
                problems.Add("Stage Prefab がありません: " + RewindSceneBuilder.StagePrefabPath);
            }
            else
            {
                foreach (var broken in stage.StructureProblems()) { problems.Add("Stage Prefab: " + broken); }
            }

            return problems;
        }

        /// <summary>CLI から確かめる：<c>-executeMethod Game.Unity.Editor.RewindBuildCheck.Run</c></summary>
        public static void Run()
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RewindSettings>(RewindSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new InvalidOperationException(string.Join(" / ", problems)); }
            UnityEngine.Debug.Log("[RewindBuildCheck] OK");
        }
    }
}
