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
    /// Windows ビルド前検証。設定アセットの検証・Playability 通過・Stage Prefab と Core マップの一致を検査し、
    /// 問題があれば <see cref="BuildFailedException"/> でビルドを止める。
    /// </summary>
    public sealed class TacticalBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problem = CheckAll();
            if (problem != null)
            {
                throw new BuildFailedException("[TacticalBuildCheck] " + problem);
            }
        }

        public static string? CheckAll()
        {
            var settings = AssetDatabase.LoadAssetAtPath<TacticalSettings>(TacticalSceneBuilder.SettingsPath);
            if (settings == null)
            {
                return $"設定アセットが見つかりません: {TacticalSceneBuilder.SettingsPath}";
            }

            try
            {
                settings.Validate();
                Playability.VerifyDefaultConfig(settings.Config);
            }
            catch (Exception ex)
            {
                return $"設定またはプレイアビリティ検証に失敗しました: {ex.Message}";
            }

            var stagePrefab = AssetDatabase.LoadAssetAtPath<ArenaStageView>(TacticalSceneBuilder.StagePrefabPath);
            if (stagePrefab == null)
            {
                return $"Stage Prefab が見つかりません: {TacticalSceneBuilder.StagePrefabPath}";
            }

            var mismatch = stagePrefab.FindMismatch(ArenaMap.CreateDefault());
            if (mismatch != null)
            {
                return $"Stage Prefab と ArenaMap が一致しません: {mismatch}";
            }

            return null;
        }
    }
}
