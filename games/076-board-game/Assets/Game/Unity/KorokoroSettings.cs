#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則・画面の進み方と CPU・音量）。規則は Core の <see cref="PartyConfig"/>、進み方は <see cref="PlayConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Korokoro/Settings", fileName = "KorokoroSettings")]
    public sealed class KorokoroSettings : ScriptableObject
    {
        [Header("規則（Core の PartyConfig）")]
        public PartyConfig Party = new();

        [Header("画面の進み方と CPU（App の Flow）")]
        public PlayConfig Play = new();

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public PartyConfig ToPartyConfig() => Party.Copy();

        public PlayConfig ToPlayConfig() => Play.Copy();

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Party == null) { errors.Add("Party がありません"); }
            else
            {
                try
                {
                    Party.Validate(StandardBoard.Create());
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (Play == null) { errors.Add("Play がありません"); }
            else
            {
                try
                {
                    Play.Validate();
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
