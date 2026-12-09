#nullable enable
using System;
using Game.App;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルド直前に設定アセット・Playability（全 10 問完走）・Stage Prefab を検査し、
    /// 問題があれば BuildFailedException でビルドを停止する。
    /// </summary>
    public sealed class CircuitBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/CircuitSettings.asset";
        public const string PrefabPath = "Assets/Game/Unity/Prefabs/CircuitStage.prefab";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null)
            {
                throw new BuildFailedException(error);
            }

            Debug.Log("[CircuitBuildCheck] 設定・全 10 問の完走・Stage Prefab の検証を通りました。");
        }

        public static string? Check(CircuitSettings? settings = null, bool checkStagePrefab = true)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<CircuitSettings>(SettingsPath);
            if (settings == null)
            {
                return $"設定アセットが見つかりません: {SettingsPath}";
            }

            var config = settings.ToConfig();
            var playErr = Playability.Verify(config);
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

                var stage = prefab.GetComponent<CircuitStage>();
                if (stage == null)
                {
                    return $"Stage Prefab に CircuitStage が付いていません: {PrefabPath}";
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
