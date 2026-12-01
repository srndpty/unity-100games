#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・案内の長さ・音量）。規則は Core の <see cref="CityConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Akari/Settings", fileName = "AkariSettings")]
    public sealed class AkariSettings : ScriptableObject
    {
        [Header("規則（Core の CityConfig）")]
        public CityConfig City = new();

        [Header("画面（30 刻み/秒）")]
        [Tooltip("拒否の理由・建てた費用の案内を出しておく刻み")]
        public int NoticeSteps = new FlowSettings().NoticeSteps;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public CityConfig ToConfig() => City.Copy();

        public FlowSettings ToFlowSettings() => new() { NoticeSteps = NoticeSteps };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new System.Collections.Generic.List<string>();
            if (City == null)
            {
                errors.Add("City がありません");
            }
            else
            {
                errors.AddRange(City.Validate());
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }

            // 画面はマップの大きさと入口の位置を前提に配置している（010）。Layout は既定の固定マップだけを受け付ける
            if (City != null && City.Layout != null && !SameLayout(City.Layout)) { errors.Add("Layout は既定の固定マップから変えられません（画面の配置と操縦役が固定マップ前提）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }

        private static bool SameLayout(string[] layout)
        {
            if (layout.Length != CityConfig.DefaultLayout.Length) { return false; }
            for (var i = 0; i < layout.Length; i++)
            {
                if (!string.Equals(layout[i], CityConfig.DefaultLayout[i], StringComparison.Ordinal)) { return false; }
            }

            return true;
        }
    }
}
