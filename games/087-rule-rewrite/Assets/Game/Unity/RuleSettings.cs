#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値と、語・問題・解答手順のデータ。ビルド前の検証も同じ値で行う。</summary>
    [CreateAssetMenu(fileName = "RuleSettings", menuName = "Game/Rule Settings")]
    public sealed class RuleSettings : ScriptableObject
    {
        [Tooltip("押し続けたとき 2 回目が出るまでの Tick（60 Tick = 1 秒）")]
        public int RepeatDelayTicks = 14;

        [Tooltip("3 回目以降の間隔の Tick")]
        public int RepeatIntervalTicks = 7;

        [Tooltip("1 マス滑る演出の Tick（0 で滑らない）")]
        public int SlideTicks = 6;

        [Tooltip("勝ってから結果の画面に移るまでの Tick")]
        public int WinDelayTicks = 40;

        [Range(0f, 1f)]
        public float Volume = 0.3f;

        public TextAsset? Words;
        public TextAsset? Levels;
        public TextAsset? Solutions;

        public FlowSettings Flow => new()
        {
            RepeatDelayTicks = RepeatDelayTicks,
            RepeatIntervalTicks = RepeatIntervalTicks,
            SlideTicks = SlideTicks,
            WinDelayTicks = WinDelayTicks,
        };

        /// <summary>範囲外の値・読めないデータを理由付きで返す（null なら正しい）。</summary>
        public string? Validate()
        {
            string? flow = Flow.Validate();
            if (flow != null) { return flow; }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { return $"Volume は 0〜1 です（{Volume}）。"; }
            if (Words == null || Levels == null || Solutions == null) { return "Words・Levels・Solutions のデータを指定してください。"; }
            try
            {
                Load();
            }
            catch (FormatException e)
            {
                return e.Message;
            }

            return null;
        }

        /// <summary>データを読む。誤りがあれば行番号付きの FormatException。</summary>
        public (WordBook Words, LevelBook Levels, SolutionBook Solutions) Load()
        {
            var words = Parse("Words.txt", WordBook.Parse(Text(Words)));
            var levels = Parse("Levels.txt", LevelBook.Parse(Text(Levels), words));
            var solutions = Parse("Solutions.txt", SolutionBook.Parse(Text(Solutions), levels.Count));
            return (words, levels, solutions);
        }

        private static string Text(TextAsset? asset) => asset != null ? asset.text : throw new FormatException("データが指定されていません。");

        private static T Parse<T>(string name, ParseResult<T> result)
            where T : class
        {
            if (result.Value != null) { return result.Value; }
            throw new FormatException($"{name}: {string.Join(" / ", result.Errors)}");
        }
    }
}
