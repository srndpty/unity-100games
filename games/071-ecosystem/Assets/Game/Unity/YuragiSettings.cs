#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・案内の長さ・音量）。規則は Core の <see cref="EcoConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Yuragi/Settings", fileName = "YuragiSettings")]
    public sealed class YuragiSettings : ScriptableObject
    {
        [Header("規則（Core の EcoConfig）")]
        public EcoConfig Eco = new();

        [Header("画面（24 刻み/秒）")]
        [Tooltip("拒否の理由・介入の結果・出来事の案内を出しておく刻み")]
        public int NoticeSteps = new FlowSettings().NoticeSteps;

        [Tooltip("1 フレームで進める刻みの上限（処理落ちしたときに進めるロジックの量）")]
        public int MaxStepsPerFrame = new FlowSettings().MaxStepsPerFrame;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public EcoConfig ToConfig() => Eco.Copy();

        public FlowSettings ToFlowSettings() => new() { NoticeSteps = NoticeSteps, MaxStepsPerFrame = MaxStepsPerFrame };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Eco == null)
            {
                errors.Add("Eco がありません");
            }
            else
            {
                errors.AddRange(Eco.Validate());
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }

            // 地面の絵は既定の地図から作って Prefab に置いている（010）。地図は既定から変えられない
            if (Eco != null && !SameMap(Eco)) { errors.Add("地図は既定の地図から変えられません（地面の絵が既定の地図の前提）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }

        /// <summary>地図が既定の地図と同じか。</summary>
        public static bool SameMap(EcoConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var d = new EcoConfig().MapRows;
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
