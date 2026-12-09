#nullable enable
using Game.App;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルド直前に設定アセット・Playability（全 5 問完走・セーブ復元・競合検出）・Stage Prefab を検査し、
    /// 問題があれば BuildFailedException でビルドを停止する。
    /// </summary>
    public sealed class AutomationBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/AutomationSettings.asset";
        public const string PrefabPath = "Assets/Game/Unity/Prefabs/AutomationStage.prefab";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null)
            {
                throw new BuildFailedException(error);
            }

            Debug.Log("[AutomationBuildCheck] 設定・全 5 問の完走・競合検証・Stage Prefab の検証を通りました。");
        }

        public static string? Check(AutomationSettings? settings = null, bool checkStagePrefab = true)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<AutomationSettings>(SettingsPath);
            if (settings == null)
            {
                return $"設定アセットが見つかりません: {SettingsPath}";
            }

            if (!float.IsFinite(settings.BaseStepsPerSecond) || settings.BaseStepsPerSecond <= 0f)
            {
                return $"BaseStepsPerSecond が不正です: {settings.BaseStepsPerSecond}";
            }

            if (!float.IsFinite(settings.SoundVolume) || settings.SoundVolume < 0f || settings.SoundVolume > 1f)
            {
                return $"SoundVolume が不正です: {settings.SoundVolume}";
            }

            var playErr = Playability.Verify(settings.ToConfig());
            if (playErr != null)
            {
                return $"設定では遊べません（{SettingsPath}）：{playErr}";
            }

            if (checkStagePrefab)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null)
                {
                    return $"Stage Prefab が見つかりません: {PrefabPath}";
                }

                var stage = prefab.GetComponent<AutomationStage>();
                if (stage == null)
                {
                    return $"Stage Prefab に AutomationStage が付いていません: {PrefabPath}";
                }

                var mismatch = stage.Mismatch();
                if (mismatch != null)
                {
                    return $"Stage Prefab の整合エラー: {mismatch}";
                }
            }

            return null;
        }
    }
}
