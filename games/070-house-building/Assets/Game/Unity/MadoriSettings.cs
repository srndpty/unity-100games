#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則の全て・フォーカスの猶予・音量）。規則は Core の <see cref="HouseConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Madori/Settings", fileName = "MadoriSettings")]
    public sealed class MadoriSettings : ScriptableObject
    {
        [Header("規則（Core の HouseConfig）")]
        public HouseConfig House = new();

        [Header("入力")]
        [Tooltip("フォーカスが戻った前後に起きたクリックを捨てる秒数")]
        public double FocusGuardSeconds = new FlowSettings().FocusGuardSeconds;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public HouseConfig ToConfig() => House.Clone();

        public FlowSettings ToFlowSettings() => new() { FocusGuardSeconds = FocusGuardSeconds };

        /// <summary>遊ぶときと同じ規則で検証し、範囲の外なら理由付きで例外にする。画面が支える範囲（カタログの札・要件の行）にも限る（010・047）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (House == null)
            {
                errors.Add("House がありません");
            }
            else
            {
                errors.AddRange(House.Validate());
                if (House.Furniture != null && House.Furniture.Length != MadoriHud.CatalogSize)
                {
                    errors.Add($"家具は {MadoriHud.CatalogSize} 種（カタログの札とタイル帳の絵の数、{House.Furniture.Length}）");
                }

                if (House.Briefs != null)
                {
                    foreach (var b in House.Briefs)
                    {
                        if (b?.Requirements != null && b.Requirements.Length > MadoriHud.RequirementRows)
                        {
                            errors.Add($"依頼「{b.Name}」の要件は {MadoriHud.RequirementRows} 件まで（要件の一覧の行数、{b.Requirements.Length}）");
                        }
                    }
                }
            }

            errors.AddRange(ToFlowSettings().Validate());
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }
}
