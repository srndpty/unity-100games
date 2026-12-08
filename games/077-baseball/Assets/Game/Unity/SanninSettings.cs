#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則・画面の進み方と CPU・音量）。規則は Core の <see cref="BallConfig"/>、進み方は <see cref="FlowConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Sannin/Settings", fileName = "SanninSettings")]
    public sealed class SanninSettings : ScriptableObject
    {
        [Header("規則（Core の BallConfig）")]
        public BallConfig Rules = new();

        [Header("画面の進み方と CPU（App の Flow）")]
        public FlowConfig Flow = new();

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public BallConfig ToBallConfig() => Rules.Copy();

        public FlowConfig ToFlowConfig() => Flow.Copy();

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Rules == null) { errors.Add("Rules がありません"); }
            else
            {
                try
                {
                    Rules.Validate();
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (Flow == null) { errors.Add("Flow がありません"); }
            else
            {
                try
                {
                    Flow.Validate();
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }
}
