using System;
using Game.App;
using Game.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ビルドの直前に、設定アセットのルールで遊べるか（<see cref="Playability.Problems"/>：設定の検証・弾が全員分ない・
    /// 撃たない操縦役が全ての検証シードで脱出・戦う操縦役が半分以上で脱出）と、Stage Prefab が洋館と一致するかを確かめる。
    /// 誤りがあれば理由を付けてビルドを止める（046）。
    /// </summary>
    public sealed class MansionBuildCheck : IPreprocessBuildWithReport
    {
        /// <summary>テスト用：設定を差し替える（null なら設定アセット）。</summary>
        public static Func<HorrorConfig> RulesOverride { get; set; }

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var error = Check();
            if (error != null) { throw new BuildFailedException(error); }
            Debug.Log("[MansionBuildCheck] 設定と洋館の検証を通りました。");
        }

        /// <summary>設定と Stage Prefab を検証し、誤りがあれば報告の文を返す（なければ null）。</summary>
        public static string Check()
        {
            HorrorConfig rules;
            if (RulesOverride != null)
            {
                rules = RulesOverride();
            }
            else
            {
                var settings = AssetDatabase.LoadAssetAtPath<YoiyamiSettings>(YoiyamiSceneBuilder.SettingsPath);
                if (settings == null) { return $"設定アセットがありません: {YoiyamiSceneBuilder.SettingsPath}"; }
                try
                {
                    settings.Validate();
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
                {
                    return "設定アセットが不正です：" + e.Message;
                }

                rules = settings.Rules;
            }

            var error = CheckRules(rules);
            if (error != null) { return error; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(YoiyamiSceneBuilder.PrefabPath);
            if (prefab == null) { return $"Stage Prefab がありません: {YoiyamiSceneBuilder.PrefabPath}"; }
            var stage = prefab.GetComponent<YoiyamiStage>();
            if (stage == null) { return $"Stage Prefab に YoiyamiStage がありません: {YoiyamiSceneBuilder.PrefabPath}"; }
            var mismatch = stage.Mismatch(Mansion.Manor());
            return mismatch == null ? null : $"Stage Prefab が洋館と一致しません：{mismatch}";
        }

        /// <summary>ルールで遊べるかを操縦役の通しで確かめる（誤りがなければ null）。</summary>
        public static string CheckRules(HorrorConfig rules)
        {
            if (rules == null) { return "ルールの設定がありません。"; }
            var problems = Playability.Problems(rules);
            return problems.Count == 0 ? null : "遊べるかの検証で誤りが見つかりました\n" + string.Join("\n", problems);
        }
    }
}
