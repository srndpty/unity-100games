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
    /// ビルド前の検証。遊ぶときと同じ設定アセットの譜面・値で、5 種を操縦役で遊んで遊べるか（<see cref="Playability"/>）と、
    /// Stage Prefab の組み立て（5 種の描画と部品）を確かめる。
    /// </summary>
    public sealed class RhythmBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RhythmSettings>(RhythmSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new BuildFailedException("[RhythmBuildCheck] " + string.Join(" / ", problems)); }
        }

        public static IReadOnlyList<string> Check(RhythmSettings? settings) =>
            Check(settings, AssetDatabase.LoadAssetAtPath<RhythmStageView>(RhythmSceneBuilder.StagePrefabPath));

        /// <summary>Stage を差し替えて確かめる（壊した Prefab の複製を拒否するテスト用）。</summary>
        public static IReadOnlyList<string> Check(RhythmSettings? settings, RhythmStageView? stage)
        {
            if (settings == null) { return new[] { "設定アセットがありません: " + RhythmSceneBuilder.SettingsPath }; }
            var invalid = settings.Validate();
            if (invalid != null) { return new[] { invalid }; }

            var problems = new List<string>(Playability.Check(settings.Load(), settings.Rules, settings.Flow));
            if (stage == null)
            {
                problems.Add("Stage Prefab がありません: " + RhythmSceneBuilder.StagePrefabPath);
            }
            else
            {
                foreach (var broken in stage.StructureProblems()) { problems.Add("Stage Prefab: " + broken); }
            }

            return problems;
        }

        /// <summary>CLI から確かめる：<c>-executeMethod Game.Unity.Editor.RhythmBuildCheck.Run</c></summary>
        public static void Run()
        {
            var problems = Check(AssetDatabase.LoadAssetAtPath<RhythmSettings>(RhythmSceneBuilder.SettingsPath));
            if (problems.Count > 0) { throw new InvalidOperationException(string.Join(" / ", problems)); }
            UnityEngine.Debug.Log("[RhythmBuildCheck] OK");
        }
    }
}
