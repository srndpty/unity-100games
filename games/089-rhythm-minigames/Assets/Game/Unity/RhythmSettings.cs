#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（判定の窓・配点・減点・評価の閾値・音量）と譜面のデータ。ビルド前の検証も同じ値で行う。</summary>
    [CreateAssetMenu(fileName = "RhythmSettings", menuName = "Game/Rhythm Settings")]
    public sealed class RhythmSettings : ScriptableObject
    {
        [Tooltip("判定の窓（ms）・配点・空打ちの減点・合格と見事の閾値（%）。変えたらビルド前の検証で遊べるかを確かめる")]
        public RhythmRules Rules = new();

        [Tooltip("演奏を決めてから曲が始まるまでの秒数")]
        public float LeadInSeconds = 1.2f;

        [Tooltip("伴奏と合図の音量")]
        [Range(0f, 1f)]
        public float MusicVolume = 0.35f;

        [Tooltip("押した音・メニューの音の音量")]
        [Range(0f, 1f)]
        public float EffectVolume = 0.25f;

        [Tooltip("ずれ測定で鳴らすクリック（押す回数）の数。16〜32 の 4 の倍数")]
        public int MeasureClicks = 24;

        public TextAsset? Charts;

        public FlowSettings Flow => new() { LeadInSeconds = LeadInSeconds, MeasureClicks = MeasureClicks };

        /// <summary>範囲外の値・読めない譜面を理由付きで返す（null なら正しい）。</summary>
        public string? Validate()
        {
            if (Rules == null) { return "Rules がありません。"; }
            try
            {
                Rules.Validate();
                Flow.Validated();
            }
            catch (ArgumentOutOfRangeException e) { return e.Message; }

            if (!float.IsFinite(MusicVolume) || MusicVolume < 0f || MusicVolume > 1f) { return $"MusicVolume は 0〜1 です（{MusicVolume}）。"; }
            if (!float.IsFinite(EffectVolume) || EffectVolume < 0f || EffectVolume > 1f) { return $"EffectVolume は 0〜1 です（{EffectVolume}）。"; }
            try { Load(); }
            catch (FormatException e) { return e.Message; }
            return null;
        }

        /// <summary>譜面を読む。誤りがあれば行番号付きの FormatException。</summary>
        public ChartBook Load()
        {
            if (Charts == null) { throw new FormatException("Charts（譜面のデータ）が指定されていません。"); }
            var result = ChartBook.Parse(Charts.text);
            if (result.Value != null) { return result.Value; }
            throw new FormatException("Charts.txt: " + string.Join(" / ", result.Errors));
        }
    }
}
