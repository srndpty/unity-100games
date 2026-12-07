#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・再生の速さの扱い・音量）。規則は Core の <see cref="RoutingConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Hakobi/Settings", fileName = "HakobiSettings")]
    public sealed class HakobiSettings : ScriptableObject
    {
        [Header("規則（Core の RoutingConfig）")]
        public RoutingConfig Routing = new();

        [Header("画面")]
        [Tooltip("フォーカスが戻った前後に捨てるクリックの秒数")]
        public float FocusGuardSeconds = 0.25f;

        [Tooltip("1 フレームで進める再生の Tick の上限")]
        public int MaxTicksPerFrame = new FlowSettings().MaxTicksPerFrame;

        [Tooltip("早送りの倍率")]
        public int FastForward = new FlowSettings().FastForward;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public RoutingConfig ToConfig() => Routing.Copy();

        public FlowSettings ToFlowSettings() => new() { FocusGuardSeconds = FocusGuardSeconds, MaxTicksPerFrame = MaxTicksPerFrame, FastForward = FastForward };

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Routing == null)
            {
                errors.Add("Routing がありません");
            }
            else
            {
                try
                {
                    Routing.Validate(StandardMap.Create());
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (!float.IsFinite(FocusGuardSeconds)) { errors.Add($"FocusGuardSeconds が有限ではありません（{FocusGuardSeconds}）"); }
            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }
}
