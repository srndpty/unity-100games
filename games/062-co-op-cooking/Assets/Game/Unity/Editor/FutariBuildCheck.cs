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
    /// 範囲の外・遊べない設定（操縦役 2 体が目標に届かない・出せないレシピがある）ならビルドを止める。
    /// </summary>
    public sealed class FutariBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/FutariSettings.asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[FutariBuildCheck] 設定の検証を通りました。");
        }

        /// <summary>設定を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string? Check(FutariSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<FutariSettings>(SettingsPath);
            if (settings == null) { return $"設定がありません: {SettingsPath}"; }
            try
            {
                settings.Validate();
            }
            catch (InvalidOperationException e)
            {
                return $"設定の検証に失敗しました（{SettingsPath}）\n{e.Message}";
            }

            var bots = Game.App.Playability.CheckByBots(settings.ToConfig());
            return bots.Count == 0 ? null : $"設定では遊べません（{SettingsPath}）\n" + string.Join("\n", bots);
        }
    }
}
