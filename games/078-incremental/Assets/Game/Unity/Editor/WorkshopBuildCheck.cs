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
    /// ビルド直前に設定アセットを Core の検証および Playability（操縦役での目標到達）で検査し、
    /// 不正・遊べない設定なら BuildFailedException でビルドを停止する。
    /// </summary>
    public sealed class WorkshopBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/IncrementalSettings.asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[WorkshopBuildCheck] 設定の検証を通りました。");
        }

        public static string? Check(IncrementalSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<IncrementalSettings>(SettingsPath);
            if (settings == null) { return $"設定アセットが見つかりません: {SettingsPath}"; }

            try
            {
                var config = settings.ToConfig();
                var report = Playability.Verify(config);
                if (!report.Ok)
                {
                    return $"設定では遊べません（{SettingsPath}）：{report.Reason}";
                }

                return null;
            }
            catch (InvalidOperationException ex)
            {
                return $"設定の検証に失敗しました（{SettingsPath}）：{ex.Message}";
            }
        }
    }
}
