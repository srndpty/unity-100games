#nullable enable
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// ステージ。5 種の描画（<see cref="MinigameView"/>）のうち今のゲームの 1 つだけを出し、背景の色と拍のランプを描く。
    /// 演奏していない画面では、選んでいるゲームの止まった絵を出す。
    /// </summary>
    public sealed class RhythmStageView : MonoBehaviour
    {
        public const int Lamps = Clock.StepsPerBar / Clock.StepsPerBeat;

        [SerializeField] private MinigameView[] _views = System.Array.Empty<MinigameView>();
        [SerializeField] private SpriteRenderer? _backdrop;
        [SerializeField] private SpriteRenderer? _floor;
        [SerializeField] private SpriteRenderer[] _lamps = System.Array.Empty<SpriteRenderer>();

        /// <summary>最後に描いたゲームの種類（テスト用）。</summary>
        public GameKind? Shown { get; private set; }

        public IReadOnlyList<MinigameView> Views => _views;

        /// <summary>今の拍のランプの番号（-1 なら消えている。テスト用）。</summary>
        public int LitLamp { get; private set; } = -1;

        public void Show(RhythmFlow flow)
        {
            if (flow == null) { throw new System.ArgumentNullException(nameof(flow)); }
            var book = flow.Book;
            switch (flow.Screen)
            {
                case FlowScreen.Play:
                case FlowScreen.Paused:
                case FlowScreen.Result:
                    var performance = flow.Performance;
                    if (performance == null) { goto default; }
                    var position = flow.Screen == FlowScreen.Result ? performance.Chart.Length : flow.Position;
                    var (press, release) = LastInputs(flow, position);
                    Show(new StageMoment(performance.Chart, performance, position, press, release));
                    break;
                case FlowScreen.Select:
                    Show(Idle(book.Charts[flow.Cursor]));
                    break;
                case FlowScreen.Intro:
                    Show(Idle(flow.Chart));
                    break;
                case FlowScreen.Measure:
                    // ずれ測定は拍のランプだけ（ミニゲームの絵は出さない）。
                    Show(new StageMoment(flow.MeasureChart, null, flow.Position, null, null), views: false);
                    break;
                case FlowScreen.Measured:
                    Show(Idle(flow.MeasureChart), views: false);
                    break;
                default:
                    Show(Idle(book.Charts[0]));
                    break;
            }
        }

        public static StageMoment Idle(Chart chart) => new(chart, null, -1, null, null);

        /// <summary>譜面の位置の絵を描く。<paramref name="views"/> が false ならミニゲームの絵を全て隠し、拍のランプだけを描く。</summary>
        public void Show(in StageMoment moment, bool views = true)
        {
            var kind = moment.Chart.Kind;
            Shown = views ? kind : null;
            foreach (var view in _views)
            {
                var active = views && view.Kind == kind;
                if (view.gameObject.activeSelf != active) { view.gameObject.SetActive(active); }
                if (active) { view.Show(moment); }
            }

            if (_backdrop != null) { _backdrop.color = views ? RhythmPalette.Backdrop(kind) : RhythmPalette.Background; }
            if (_floor != null) { _floor.color = views ? RhythmPalette.Floor(kind) : RhythmPalette.Background; }

            // 拍のランプ：今の拍を光らせる（休止の小節は全て消す）。
            var (beat, from, _) = moment.Playing ? moment.BeatAt() : (-1, 0L, 0L);
            var perBar = Clock.StepsPerBar / Clock.StepsPerBeat;
            var resting = beat >= 0 && moment.Chart.IsRest(beat / perBar);
            LitLamp = beat >= 0 && !resting ? beat % perBar : -1;
            var flash = beat >= 0 ? Mathf.Clamp01(1f - (moment.Age(from) / 0.25f)) : 0f;
            for (var i = 0; i < _lamps.Length; i++)
            {
                var lit = i == LitLamp;
                var on = i == 0 ? RhythmPalette.Accent(kind) : RhythmPalette.Light;
                _lamps[i].color = lit ? Color.Lerp(on * 0.8f, on, flash) : RhythmPalette.Dim;
            }
        }

        /// <summary>Prefab の組み立ての誤り（描画が 5 種そろっているか・部品があるか）。</summary>
        public List<string> StructureProblems()
        {
            var problems = new List<string>();
            if (_backdrop == null || _floor == null) { problems.Add("Backdrop・Floor がありません。"); }
            if (_lamps.Length != Lamps || System.Array.Exists(_lamps, l => l == null)) { problems.Add($"拍のランプが {Lamps} 個そろっていません。"); }
            foreach (GameKind kind in System.Enum.GetValues(typeof(GameKind)))
            {
                var found = System.Array.FindAll(_views, v => v != null && v.Kind == kind);
                if (found.Length != 1) { problems.Add($"{kind} の描画が {found.Length} 個あります（1 個が必要）。"); continue; }
                foreach (var missing in found[0].Missing()) { problems.Add($"{kind} の部品 {missing} がありません。"); }
            }

            return problems;
        }

        private static (InputRecord? Press, InputRecord? Release) LastInputs(RhythmFlow flow, long position)
        {
            InputRecord? press = null;
            InputRecord? release = null;
            var records = flow.Records;
            for (var i = records.Count - 1; i >= 0 && (press == null || release == null); i--)
            {
                var r = records[i];
                if (r.Round != flow.Round || r.Sample > position || r.Result is InputResult.Rejected or InputResult.Foreign) { continue; }
                if (r.Down) { press ??= r; }
                else { release ??= r; }
            }

            return (press, release);
        }
    }
}
