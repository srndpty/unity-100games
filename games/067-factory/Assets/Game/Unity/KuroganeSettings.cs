#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・案内の長さ・音量）。規則は Core の <see cref="FactoryConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Kurogane/Settings", fileName = "KuroganeSettings")]
    public sealed class KuroganeSettings : ScriptableObject
    {
        [Header("規則（Core の FactoryConfig）")]
        public FactoryConfig Factory = new();

        [Header("画面（60 刻み/秒）")]
        [Tooltip("拒否の理由・建設の結果の案内を出しておく刻み")]
        public int NoticeSteps = new FlowSettings().NoticeSteps;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public FactoryConfig ToConfig() => Factory.Copy();

        public FlowSettings ToFlowSettings() => new() { NoticeSteps = NoticeSteps };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Factory == null)
            {
                errors.Add("Factory がありません");
            }
            else
            {
                errors.AddRange(Factory.Validate());
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }

            // 地面の絵は既定の地図から作って Prefab に置いている（010）。地図は既定から変えられない
            if (Factory != null && !SameMap(Factory)) { errors.Add("地図は既定の地図から変えられません（地面の絵と操縦役の配置が既定の地図の前提）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }

        /// <summary>地図が既定の地図と同じか。</summary>
        public static bool SameMap(FactoryConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var d = new FactoryConfig().MapRows;
            var rows = config.MapRows;
            if (rows == null || rows.Length != d.Length) { return false; }
            for (var i = 0; i < d.Length; i++)
            {
                if (!string.Equals(rows[i], d[i], StringComparison.Ordinal)) { return false; }
            }

            return true;
        }
    }
}
