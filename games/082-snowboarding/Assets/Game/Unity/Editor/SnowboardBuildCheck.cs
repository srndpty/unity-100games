#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Game.Unity.Editor
{
    /// <summary>
    /// Windows ビルド前検証。設定アセットの検証・Playability 通過（完走・全 4 種トリック・着地失敗得点消滅）・
    /// Stage Prefab と Core ルールの整合を検査し、問題があれば <see cref="BuildFailedException"/> でビルドを止める。
    /// </summary>
    public sealed class SnowboardBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problem = CheckAll();
            if (problem != null)
            {
                throw new BuildFailedException("[SnowboardBuildCheck] " + problem);
            }
        }

        public static string? CheckAll()
        {
            var settings = AssetDatabase.LoadAssetAtPath<SnowboardSettings>(SnowboardSceneBuilder.SettingsPath);
            if (settings == null)
            {
                return $"設定アセットが見つかりません: {SnowboardSceneBuilder.SettingsPath}";
            }

            SnowboardRules rules;
            try
            {
                settings.Validate();
                rules = settings.Config.BuildRules();
                var report = SnowboardPlayability.Verify(settings.Config);
                if (!report.Completed)
                {
                    return "Playability 検証でコースを完走できませんでした。";
                }

                if (report.CrashCount != 0)
                {
                    return $"Playability クリーンランで転倒が発生しました（CrashCount={report.CrashCount}）。";
                }

                if (report.StarRating < 2)
                {
                    return $"Playability クリーンランの評価が星 2 未満です（Stars={report.StarRating}, Score={report.TotalScore}）。";
                }

                if (!report.AllFourTricksLanded)
                {
                    return "Playability 検証で全 4 種のトリックが着地成功しませんでした。";
                }

                if (!report.BadLandingLostScore)
                {
                    return "Playability 検証で着地失敗時の保留得点消滅を確認できませんでした。";
                }
            }
            catch (Exception ex)
            {
                return $"設定またはプレイアビリティ検証に失敗しました: {ex.Message}";
            }

            var stagePrefab = AssetDatabase.LoadAssetAtPath<SnowboardStageView>(SnowboardSceneBuilder.StagePrefabPath);
            if (stagePrefab == null)
            {
                return $"Stage Prefab が見つかりません: {SnowboardSceneBuilder.StagePrefabPath}";
            }

            var mismatch = stagePrefab.FindMismatch(rules);
            if (mismatch != null)
            {
                return $"Stage Prefab とルール定義が一致しません: {mismatch}";
            }

            return null;
        }
    }
}
