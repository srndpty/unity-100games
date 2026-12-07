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
    /// 範囲の外・遊べない設定（盤が作れない・操縦役が最適化後の案を組んで出発し星 2 以上で結果に着けない）ならビルドを止める。
    /// Stage Prefab が Core の道路網と一致するかも確かめる。
    /// </summary>
    public sealed class HakobiBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/HakobiSettings.asset";

        public int callbackOrder => 0;

        /// <summary>テスト用：設定アセットの代わりに検証する設定（null なら設定アセット）。</summary>
        public static Func<HakobiSettings>? SettingsOverride { get; set; }

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check(SettingsOverride?.Invoke());
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[HakobiBuildCheck] 設定の検証を通りました。");
        }

        /// <summary>設定と生成物（Stage Prefab）を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string? Check(HakobiSettings? settings = null) => CheckSettings(settings) ?? CheckStage();

        /// <summary>
        /// 設定だけを検証する（Stage Prefab は見ない）。シーン生成は Prefab を作り直す前にこちらを呼び、
        /// 欠けた・道路網と食い違う Prefab を作り直してから <see cref="Check"/> で全体を確かめる。
        /// </summary>
        public static string? CheckSettings(HakobiSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<HakobiSettings>(SettingsPath);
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
            return errors.Count > 0 ? $"設定では遊べません（{SettingsPath}）\n" + string.Join("\n", errors) : null;
        }

        /// <summary>Stage Prefab があり、Core の道路網と一致するかを検証する。</summary>
        public static string? CheckStage()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HakobiSceneBuilder.PrefabPath);
            if (prefab == null) { return $"Stage Prefab がありません: {HakobiSceneBuilder.PrefabPath}"; }
            var stage = prefab.GetComponent<HakobiStage>();
            if (stage == null) { return $"Stage Prefab に HakobiStage がありません: {HakobiSceneBuilder.PrefabPath}"; }
            var mismatch = stage.Mismatch();
            return mismatch == null ? null : $"Stage Prefab が道路網と一致しません：{mismatch}";
        }
    }
}
