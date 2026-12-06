#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・案内の長さ・音量）。規則は Core の <see cref="LifeConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Hinata/Settings", fileName = "HinataSettings")]
    public sealed class HinataSettings : ScriptableObject
    {
        [Header("規則（Core の LifeConfig）")]
        public LifeConfig Life = new();

        [Header("画面（60 刻み/秒）")]
        [Tooltip("拒否の理由・指示の結果・出来事の案内を出しておく刻み")]
        public int NoticeSteps = new FlowSettings().NoticeSteps;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public LifeConfig ToConfig() => Life.Clone();

        public FlowSettings ToFlowSettings() => new() { NoticeSteps = NoticeSteps };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。画面が支えられる範囲（間取り・指示と目標の数）もここで限る（010）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Life == null)
            {
                errors.Add("Life がありません");
            }
            else
            {
                errors.AddRange(Life.Validate());
                if (!SameMap(Life)) { errors.Add("間取りは既定の間取りから変えられません（床の絵と家具の絵が既定の間取りの前提）"); }
                if (Life.QueueCapacity > HinataHud.QueueChips) { errors.Add($"QueueCapacity は札に並べられる {HinataHud.QueueChips} 件まで（{Life.QueueCapacity}）"); }
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }

        /// <summary>間取りが既定の間取りと同じか。</summary>
        public static bool SameMap(LifeConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var d = new LifeConfig().MapRows;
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
