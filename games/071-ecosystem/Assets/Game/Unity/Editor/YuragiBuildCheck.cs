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
    /// 範囲の外・遊べない設定（介入なしで増減の波が見えない・介入なしでも絶滅しない・操縦役が共存させられない・介入が受理されない）ならビルドを止める。
    /// </summary>
    public sealed class YuragiBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/YuragiSettings.asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[YuragiBuildCheck] 設定の検証を通りました。");
        }

        /// <summary>設定を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string? Check(YuragiSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<YuragiSettings>(SettingsPath);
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
