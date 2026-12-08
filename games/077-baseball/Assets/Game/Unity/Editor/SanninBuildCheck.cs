#nullable enable
using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルドの直前に設定アセットを試合と同じ規則（Core の Validate）と製品の成り立ち（<see cref="Game.App.Playability"/>）で検証し、
    /// 範囲の外・遊べない設定（検証のシードで操縦役が結果まで事故なく進めない、三振・ゴロ・フライ・安打・得点のどれかが起きない）ならビルドを止める。
    /// Stage Prefab が Core の球場と一致するかも確かめる。
    /// </summary>
    public sealed class SanninBuildCheck : IPreprocessBuildWithReport
    {
        public const string SettingsPath = "Assets/Game/Unity/SanninSettings.asset";

        public int callbackOrder => 0;

        /// <summary>テスト用：設定アセットの代わりに検証する設定（null なら設定アセット）。</summary>
        public static Func<SanninSettings>? SettingsOverride { get; set; }

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check(SettingsOverride?.Invoke());
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[SanninBuildCheck] 設定の検証を通りました。");
        }

        /// <summary>設定と生成物（Stage Prefab）を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string? Check(SanninSettings? settings = null) => CheckSettings(settings) ?? CheckStage();

        /// <summary>設定だけを検証する（Stage Prefab は見ない）。シーン生成は Prefab を作り直す前にこちらを呼ぶ。</summary>
        public static string? CheckSettings(SanninSettings? settings = null)
        {
            settings ??= AssetDatabase.LoadAssetAtPath<SanninSettings>(SettingsPath);
            if (settings == null) { return $"設定がありません: {SettingsPath}"; }
            try
            {
                settings.Validate();
            }
            catch (InvalidOperationException e)
            {
                return $"設定の検証に失敗しました（{SettingsPath}）\n{e.Message}";
            }

            var errors = Game.App.Playability.Problems(settings.ToBallConfig(), settings.ToFlowConfig());
            return errors.Count > 0 ? $"設定では遊べません（{SettingsPath}）\n" + string.Join("\n", errors) : null;
        }

        /// <summary>Stage Prefab があり、Core の球場と一致するかを検証する。</summary>
        public static string? CheckStage()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SanninSceneBuilder.PrefabPath);
            if (prefab == null) { return $"Stage Prefab がありません: {SanninSceneBuilder.PrefabPath}"; }
            var stage = prefab.GetComponent<SanninStage>();
            if (stage == null) { return $"Stage Prefab に SanninStage がありません: {SanninSceneBuilder.PrefabPath}"; }
            var mismatch = stage.Mismatch();
            return mismatch == null ? null : $"Stage Prefab が球場と一致しません：{mismatch}";
        }
    }
}
