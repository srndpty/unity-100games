#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則・画面・音量）と、部屋・解答のデータ。ビルド前の検証も同じ値で行う。</summary>
    [CreateAssetMenu(fileName = "GravitySettings", menuName = "Game/Gravity Settings")]
    public sealed class GravitySettings : ScriptableObject
    {
        [Tooltip("規則の値（速さ・ジャンプ・落下・猶予・押し出しの上限・カメラが回る Tick・倒れてから戻るまで）。解答は既定値で作ってあるので、変えたらビルド前の検証で解けるかを確かめる")]
        public GravityConfig Rules = new();

        [Tooltip("メニューで押し続けたとき 2 回目が出るまでの Tick（60 Tick = 1 秒）")]
        public int RepeatDelayTicks = 14;

        [Tooltip("3 回目以降の間隔の Tick")]
        public int RepeatIntervalTicks = 7;

        [Tooltip("ゴールに入ってから結果の画面に移るまでの Tick")]
        public int WinDelayTicks = 45;

        [Range(0f, 1f)]
        public float Volume = 0.3f;

        public TextAsset? Rooms;
        public TextAsset? Solutions;

        public FlowSettings Flow => new()
        {
            RepeatDelayTicks = RepeatDelayTicks,
            RepeatIntervalTicks = RepeatIntervalTicks,
            WinDelayTicks = WinDelayTicks,
        };

        /// <summary>範囲外の値・読めないデータを理由付きで返す（null なら正しい）。</summary>
        public string? Validate()
        {
            var flow = Flow.Validate();
            if (flow != null) { return flow; }
            if (Rules == null) { return "Rules がありません。"; }
            try { Rules.Validate(); }
            catch (ArgumentOutOfRangeException e) { return e.Message; }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { return $"Volume は 0〜1 です（{Volume}）。"; }
            if (Rooms == null || Solutions == null) { return "Rooms・Solutions のデータを指定してください。"; }
            try { Load(); }
            catch (FormatException e) { return e.Message; }
            return null;
        }

        /// <summary>データを読む。誤りがあれば行番号付きの FormatException。</summary>
        public (RoomBook Rooms, SolutionBook Solutions) Load()
        {
            var rooms = Parse("Rooms.txt", RoomBook.Parse(Text(Rooms)));
            var solutions = Parse("Solutions.txt", SolutionBook.Parse(Text(Solutions), rooms.Count));
            return (rooms, solutions);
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
