#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・案内の長さ・音量）。規則は Core の <see cref="MetroConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Musubi/Settings", fileName = "MusubiSettings")]
    public sealed class MusubiSettings : ScriptableObject
    {
        [Header("規則（Core の MetroConfig）")]
        public MetroConfig Metro = new();

        [Header("画面（60 刻み/秒）")]
        [Tooltip("拒否の理由・編集の結果の案内を出しておく刻み")]
        public int NoticeSteps = new FlowSettings().NoticeSteps;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public MetroConfig ToConfig() => Metro.Copy();

        public FlowSettings ToFlowSettings() => new() { NoticeSteps = NoticeSteps };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Metro == null)
            {
                errors.Add("Metro がありません");
            }
            else
            {
                errors.AddRange(Metro.Validate());
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }

            // Stage は駅を既定の地図で Prefab に置いている（010）。駅の位置と形は既定の地図から変えられない
            if (Metro != null && !SameMap(Metro)) { errors.Add("駅の位置と形は既定の地図から変えられません（Stage の Prefab と操縦役が既定の地図の前提）"); }
            if (Metro != null && Metro.TrainCapacity > MusubiStage.TrainSlots) { errors.Add($"TrainCapacity は画面に描ける {MusubiStage.TrainSlots} まで（{Metro.TrainCapacity}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }

        /// <summary>駅の位置と形が既定の地図と同じか。</summary>
        public static bool SameMap(MetroConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var d = new MetroConfig();
            return Same(config.StationX, d.StationX) && Same(config.StationY, d.StationY) && Same(config.StationShapes, d.StationShapes);
        }

        private static bool Same(int[]? a, int[] b)
        {
            if (a == null || a.Length != b.Length) { return false; }
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) { return false; }
            }

            return true;
        }
    }
}
