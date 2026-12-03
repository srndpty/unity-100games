#nullable enable
using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルドの直前に設定アセットを試合と同じ規則（Core・App の Validate）と製品の成り立ち（<see cref="Game.App.Playability"/>）で検証し、
    /// 範囲の外・遊べない設定（操縦役が設計図で予算内に合格できない・保存して読み込めない）ならビルドを止める。
    /// </summary>
    public sealed class MadoriBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/MadoriSettings.asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[MadoriBuildCheck] 設定の検証を通りました。");
        }

        /// <summary>設定を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string? Check(MadoriSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<MadoriSettings>(SettingsPath);
            if (settings == null) { return $"設定がありません: {SettingsPath}"; }
            try
            {
                settings.Validate();
            }
            catch (InvalidOperationException e)
            {
                return $"設定の検証に失敗しました（{SettingsPath}）\n{e.Message}";
            }

            var errors = Game.App.Playability.Check(settings.ToConfig());
            return errors.Count == 0 ? null : $"設定では遊べません（{SettingsPath}）\n" + string.Join("\n", errors);
        }
    }
}
