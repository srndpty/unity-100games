#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer の HUD。演奏中は上の帯（ゲーム名・点・コンボ・補正）・判定の文字・下の帯（操作）、
    /// ずれ測定の間は上の帯（押した数・補正）と下の帯、
    /// ほかの画面は重ねる画面（タイトル・一覧・説明・一時停止・結果・測定の結果・数値入力）。見た目を決める状態が変わったときだけ書き換える。
    /// 重ねる画面の項目の並びは Flow のクリックの番号と同じ。
    /// </summary>
    public sealed class RhythmHud
    {
        public const int ReferenceWidth = 1920;
        public const int ReferenceHeight = 1080;
        public const int MenuSlots = 5;

        /// <summary>この補正値以上なら、測定の結果で打鍵音の「譜面どおり」を勧める。</summary>
        public const int LargeOffsetMs = 80;

        private static readonly Color _panel = new(0.05f, 0.05f, 0.08f, 0.92f);
        private static readonly Color _dim = new(0.02f, 0.02f, 0.04f, 0.55f);
        private static readonly Color _selected = new(1f, 0.82f, 0.30f, 1f);
        private static readonly Color _item = new(1f, 1f, 1f, 0.08f);
        private static readonly Color _muted = new(0.72f, 0.72f, 0.80f);
        private static readonly Color _disabled = new(0.42f, 0.42f, 0.46f);

        private readonly VisualElement _root;
        private readonly VisualElement _topBar;
        private readonly Label _heading;
        private readonly Label _score;
        private readonly Label _combo;
        private readonly Label _offset;
        private readonly Label _judgement;
        private readonly Label _countIn;
        private readonly Label _note;
        private readonly VisualElement _bottomBar;
        private readonly Label _guide;
        private readonly VisualElement _overlay;
        private readonly Label _overlayTitle;
        private readonly Label _overlaySubtitle;
        private readonly Label _overlayBody;
        private readonly List<Label> _menuItems = new();
        private readonly Label _overlayFooter;

        private (int Screen, int Version, int Cursor, int Offset, int Round, int Determined, int Strays, int Last, bool Counting, bool CanApply, int Taps, string Entry, string? Error, TapSound Sound, string? Note) _shown =
            (-1, -1, -1, int.MinValue, -1, -1, -1, -2, false, false, -1, string.Empty, null, TapSound.OnPress, null);

        public RhythmHud(VisualElement root, Font? font)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            root.Clear();
            if (font != null) { root.style.unityFontDefinition = FontDefinition.FromFont(font); }
            root.pickingMode = PickingMode.Ignore;
            Fill(root);

            _topBar = Bar(root, top: true);
            _heading = Text(_topBar, 34, Color.white, bold: true);
            _heading.style.flexGrow = 1;
            _score = Text(_topBar, 30, Color.white, bold: true);
            _score.style.width = 220;
            _score.style.unityTextAlign = TextAnchor.MiddleRight;
            _combo = Text(_topBar, 26, _muted, bold: false);
            _combo.style.width = 220;
            _combo.style.unityTextAlign = TextAnchor.MiddleRight;
            _offset = Text(_topBar, 22, _muted, bold: false);
            _offset.style.width = 220;
            _offset.style.unityTextAlign = TextAnchor.MiddleRight;

            _judgement = Text(root, 64, Color.white, bold: true);
            _judgement.style.position = Position.Absolute;
            _judgement.style.left = 0;
            _judgement.style.right = 0;
            _judgement.style.top = 150;
            _judgement.style.unityTextAlign = TextAnchor.MiddleCenter;
            _countIn = Text(root, 48, Color.white, bold: true);
            _countIn.style.position = Position.Absolute;
            _countIn.style.left = 0;
            _countIn.style.right = 0;
            _countIn.style.top = 480;
            _countIn.style.unityTextAlign = TextAnchor.MiddleCenter;

            // 切り替わりの前の案内（譜面の note）。その小節の間だけ出す。
            _note = Text(root, 34, _selected, bold: true);
            _note.style.position = Position.Absolute;
            _note.style.left = 0;
            _note.style.right = 0;
            _note.style.top = 850;
            _note.style.height = 72;
            _note.style.unityTextAlign = TextAnchor.MiddleCenter;
            _note.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);

            _bottomBar = Bar(root, top: false);
            _guide = Text(_bottomBar, 24, _muted, bold: false);

            _overlay = new VisualElement { name = "overlay", pickingMode = PickingMode.Ignore };
            Fill(_overlay);
            _overlay.style.backgroundColor = _dim;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            root.Add(_overlay);
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.width = 1120;
            card.style.backgroundColor = _panel;
            card.style.alignItems = Align.Center;
            Pad(card, 36);
            Round(card, 16);
            _overlay.Add(card);
            _overlayTitle = Text(card, 68, _selected, bold: true);
            _overlaySubtitle = Text(card, 28, _muted, bold: false);
            _overlaySubtitle.style.marginTop = 6;
            _overlayBody = Text(card, 24, Color.white, bold: false);
            _overlayBody.style.marginTop = 20;
            _overlayBody.style.whiteSpace = WhiteSpace.Normal;
            _overlayBody.style.width = 1020;
            var menu = new VisualElement { pickingMode = PickingMode.Ignore };
            menu.style.marginTop = 22;
            card.Add(menu);
            for (var i = 0; i < MenuSlots; i++)
            {
                var item = Text(menu, 28, Color.white, bold: true);
                item.style.width = 640;
                item.style.height = 54;
                item.style.marginBottom = 8;
                item.style.flexShrink = 0;
                item.style.unityTextAlign = TextAnchor.MiddleCenter;
                Round(item, 10);
                _menuItems.Add(item);
            }

            _overlayFooter = Text(card, 20, _muted, bold: false);
            _overlayFooter.style.marginTop = 16;
        }

        public string HeadingText => _heading.text;
        public string ScoreText => _score.text;
        public string JudgementText => _judgement.text;
        public string OffsetText => _offset.text;
        public bool TopBarVisible => _topBar.style.display != DisplayStyle.None;
        public bool OverlayVisible => _overlay.style.display != DisplayStyle.None;
        public string OverlayTitle => _overlayTitle.text;
        public string OverlaySubtitle => _overlaySubtitle.text;
        public string OverlayBody => _overlayBody.text;

        /// <summary>重ねる画面の選べる項目（選んでいる項目の番号と、それぞれの文）。</summary>
        public (int Selected, IReadOnlyList<string> Items) Menu
        {
            get
            {
                var items = new List<string>();
                var selected = -1;
                for (var i = 0; i < _menuItems.Count; i++)
                {
                    if (_menuItems[i].style.display == DisplayStyle.None) { continue; }
                    if (_menuItems[i].userData is true) { selected = items.Count; }
                    items.Add(_menuItems[i].text);
                }

                return (selected, items);
            }
        }

        /// <summary>最後に描いた画面の版（クリックを押した時に描かれていた画面として Flow に渡す）。</summary>
        public int ShownVersion => _shown.Version;

        /// <summary>画面の座標（左下が原点）の下にある重ねる画面の項目の番号。なければ -1。</summary>
        public int HitTest(Vector2 screen)
        {
            var panel = _root.panel;
            if (panel == null || _overlay.style.display == DisplayStyle.None) { return -1; }
            var point = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, UnityEngine.Screen.height - screen.y));
            for (var i = 0; i < _menuItems.Count; i++)
            {
                if (_menuItems[i].style.display != DisplayStyle.None && _menuItems[i].worldBound.Contains(point)) { return i; }
            }

            return -1;
        }

        public void Sync(RhythmFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var performance = flow.Performance;
            var playing = performance != null && flow.Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result;
            var last = playing ? LastJudged(performance!, flow.Position) : -1;
            var measuring = flow.Screen == FlowScreen.Measure;
            var counting = (measuring || (playing && flow.Screen == FlowScreen.Play)) && flow.Position < 0;
            var note = playing && flow.Screen == FlowScreen.Play ? NoteOf(performance!.Chart, flow.Position) : null;
            (int Screen, int Version, int Cursor, int Offset, int Round, int Determined, int Strays, int Last, bool Counting, bool CanApply, int Taps, string Entry, string? Error, TapSound Sound, string? Note) key =
                ((int)flow.Screen, flow.ScreenVersion, flow.Cursor, flow.Offset, flow.Round, performance?.Score.Determined ?? -1,
                performance?.Score.Strays ?? -1, last, counting, flow.CanApply, measuring ? flow.TapCount : -1, flow.EntryText, flow.EntryError, flow.TapSound, note);
            if (key == _shown) { return; }
            _shown = key;

            Show(_topBar, playing || measuring);
            Show(_bottomBar, playing || measuring);
            Show(_judgement, playing && flow.Screen == FlowScreen.Play);
            Show(_countIn, key.Counting);
            Show(_note, note != null);
            _note.text = note ?? string.Empty;
            if (playing) { SyncPlay(flow, performance!, last); }
            if (measuring) { SyncMeasure(flow); }

            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    Overlay(Texts.Title, "5 つのリズムミニゲーム", $"音ずれ補正　{Texts.Offset(flow.Offset)}\n判定が厳しく早すぎると感じたら＋、遅すぎると感じたら−へ。「ずれを測る」で自動で求められる。",
                        new[] { Texts.Start, Texts.Measure, Texts.Entry, Texts.TapSoundItem(flow.TapSound) }, flow.Cursor, -1, "↑↓ 選ぶ　Enter 決定（打鍵音は切り替え）　←→ 補正 ±5 ms　クリックでも選べる");
                    break;
                case FlowScreen.Measured:
                    SyncMeasured(flow);
                    break;
                case FlowScreen.OffsetEntry:
                    Overlay(flow.EntryText + "_ ms", Texts.Entry + "（−200〜300 ms、1 ms 単位）",
                        flow.EntryError ?? $"いまの補正 {Texts.Offset(flow.Offset)}。正の値は音が遅れて聞こえる環境向け（判定を遅らせる）。",
                        new[] { Texts.Decide, Texts.Cancel }, flow.Cursor, -1, "数字キー 入力　− 符号　Backspace 消す　Enter 決定　Esc やめる");
                    _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
                    if (flow.EntryError != null) { _overlayBody.style.color = RhythmPalette.Miss; }
                    break;
                case FlowScreen.Measure:
                    Show(_overlay, false);
                    break;
                case FlowScreen.Select:
                    SyncSelect(flow);
                    break;
                case FlowScreen.Intro:
                    Overlay(flow.Chart.Title, "操作　" + Texts.Keys(flow.Chart.Kind), Texts.HowTo(flow.Chart.Kind) + "\n\n" + RuleLine(flow),
                        new[] { Texts.Begin }, 0, -1, "Enter はじめる　Esc もどる");
                    break;
                case FlowScreen.Paused:
                    Overlay("一時停止", flow.Chart.Title, string.Empty, new[] { Texts.Resume, Texts.ToList }, flow.Cursor, -1, "Esc つづける　T 一覧へ");
                    break;
                case FlowScreen.Result:
                    SyncResult(flow, performance!);
                    break;
                default:
                    Show(_overlay, false);
                    break;
            }
        }

        /// <summary>表示の位置 <paramref name="position"/> の小節に出す案内（なければ null）。</summary>
        public static string? NoteOf(Chart chart, long position) => position < 0 ? null : chart.NoteAt(chart.BarAt(position));

        /// <summary>今出している案内（テスト用。出していなければ null）。</summary>
        public string? NoteText => _note.style.display.value == DisplayStyle.None ? null : _note.text;

        private void SyncMeasure(RhythmFlow flow)
        {
            var clicks = flow.MeasureChart.Targets.Count;
            _heading.text = flow.MeasureChart.Title;
            _score.text = string.Format(CultureInfo.InvariantCulture, "{0} / {1} 回", flow.TapCount, clicks);
            _combo.text = string.Empty;
            _offset.text = "補正なしで測る";
            _guide.text = Texts.MeasureHowTo;
            _countIn.text = "よーい";
        }

        private void SyncMeasured(RhythmFlow flow)
        {
            var m = flow.Measurement;
            string title;
            string body;
            if (m is { Offset: { } offset } measured)
            {
                title = "補正 " + Texts.Offset(offset);
                body = string.Format(CultureInfo.InvariantCulture,
                    "クリック {0} 回のうち {1} 回に合わせて押せた（押した数 {2}）。ずれの中央値 {3}。\n補正を {4} から {5} にした（5 ms 単位）。",
                    measured.Clicks, measured.Matched, measured.Taps, Texts.Ms(measured.Median), Texts.Offset(flow.MeasuredFrom), Texts.Offset(offset));
                if (offset >= LargeOffsetMs && flow.TapSound == TapSound.OnPress) { body += "\n" + Texts.TapSoundHint; }
            }
            else
            {
                title = "測れませんでした";
                body = string.Format(CultureInfo.InvariantCulture,
                    "クリックに合わせて押せた回数が半分に届かなかった（{0} / {1} 回）。補正は {2} のまま。",
                    m?.Matched ?? 0, m?.Clicks ?? flow.MeasureChart.Targets.Count, Texts.Offset(flow.Offset));
            }

            Overlay(title, Calibration.MeasureTitle, body, new[] { Texts.MeasureAgain, Texts.ToTitle }, flow.Cursor, -1, "Enter 決定　Esc タイトルへ");
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            if (m?.Offset == null) { _overlayTitle.style.color = RhythmPalette.Miss; }
        }

        private static string RuleLine(RhythmFlow flow)
        {
            var rules = flow.Rules;
            return string.Format(CultureInfo.InvariantCulture,
                "良 ±{0} ms・可 ±{1} ms。どこにも当たらない押下は 1 回 {2} 点ぶん減点。{3} 点で合格、{4} 点で見事。",
                rules.GoodMs, rules.FairMs, rules.StrayPenalty, rules.PassPercent, rules.SuperbPercent);
        }

        private void SyncPlay(RhythmFlow flow, Performance performance, int last)
        {
            var score = performance.Score;
            _heading.text = performance.Chart.Title;
            _score.text = score.Percent.ToString(CultureInfo.InvariantCulture) + " 点";
            _combo.text = "コンボ " + score.Combo.ToString(CultureInfo.InvariantCulture);
            _offset.text = "補正 " + Texts.Offset(flow.Offset);
            _guide.text = "操作　" + Texts.Keys(performance.Chart.Kind) + "　　Esc 一時停止";
            _countIn.text = "よーい";
            if (last < 0)
            {
                _judgement.text = string.Empty;
                return;
            }

            var grade = score.GradeOf(last);
            var delta = score.DeltaOf(last);
            var side = grade == Grade.Fair ? (delta < 0 ? "　はやい" : "　おそい") : string.Empty;
            _judgement.text = Texts.Grade(grade) + side;
            _judgement.style.color = RhythmPalette.Of(grade);
        }

        private void SyncSelect(RhythmFlow flow)
        {
            var items = new List<string>();
            for (var i = 0; i < flow.GameCount; i++)
            {
                var rank = flow.BestRank(i);
                items.Add(rank == Rank.None ? flow.Book.Charts[i].Title : $"{flow.Book.Charts[i].Title}　［{Texts.RankName(rank)}］");
            }

            var chart = flow.Book.Charts[flow.Cursor];
            Overlay("ゲームをえらぶ", $"音ずれ補正　{Texts.Offset(flow.Offset)}（←→）", Texts.HowTo(chart.Kind), items, flow.Cursor, -1,
                "↑↓ 選ぶ　Enter 決定　←→ 補正　Esc タイトル");
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            _overlay.style.backgroundColor = new Color(0.02f, 0.02f, 0.04f, 0.30f);
        }

        private void SyncResult(RhythmFlow flow, Performance performance)
        {
            var score = performance.Score;
            var stats = flow.Stats;
            var lines = new List<string>
            {
                string.Format(CultureInfo.InvariantCulture, "良 {0}　可 {1}　ミス {2}　空打ち {3}　最大コンボ {4}",
                    score.Count(Grade.Good), score.Count(Grade.Fair), score.Count(Grade.Miss), score.Strays, score.MaxCombo),
            };
            if (stats != null)
            {
                lines.Add(stats.Count > 0
                    ? string.Format(CultureInfo.InvariantCulture, "打鍵のずれ　平均 {0}　中央値 {1}　ばらつき {2}　はやい {3}・おそい {4}",
                        Texts.Ms(stats.Mean), Texts.Ms(stats.Median), Texts.Ms(stats.Deviation).TrimStart('+'), stats.Fast, stats.Slow)
                    : "打鍵のずれ　（当たった押下がないので測れません）");
                lines.Add(string.Format(CultureInfo.InvariantCulture, "拍の配信の遅れ　最大 {0}　95% {1}　遅れて届いた入力 {2}",
                    Texts.Ms(stats.MaxLag).TrimStart('+'), Texts.Ms(stats.P95Lag).TrimStart('+'), flow.LateInputs));
            }

            var apply = flow.CanApply ? $"{Texts.ApplyOffset}（{Texts.Offset(flow.Offset)} → {Texts.Offset(flow.Suggestion)}）" : $"{Texts.ApplyOffset}（いまの補正 {Texts.Offset(flow.Offset)}）";
            Overlay(Texts.RankName(score.Rank), $"{performance.Chart.Title}　{score.Percent} 点", string.Join("\n", lines),
                new[] { Texts.Retry, apply, Texts.ToList }, flow.Cursor, flow.CanApply ? -1 : 1, "Enter 決定　C ずれを補正に反映　T 一覧へ");
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            _overlayTitle.style.color = score.Rank switch
            {
                Rank.Superb => RhythmPalette.Good,
                Rank.Pass => RhythmPalette.Fair,
                _ => RhythmPalette.Miss,
            };
        }

        /// <summary>表示の位置までに判定が決まった対象のうち、譜面で最も後ろのもの（なければ -1）。</summary>
        private static int LastJudged(Performance performance, long position)
        {
            var targets = performance.Chart.Targets;
            for (var i = targets.Count - 1; i >= 0; i--)
            {
                if (performance.Score.GradeOf(i) != Grade.None && targets[i].Sample <= position + Clock.Ms(RhythmRules.MaxWindowMs)) { return i; }
            }

            return -1;
        }

        private void Overlay(string title, string subtitle, string body, IReadOnlyList<string> items, int cursor, int disabled, string footer)
        {
            Show(_overlay, true);
            _overlay.style.backgroundColor = _dim;
            _overlayTitle.text = title;
            _overlayTitle.style.color = _selected;
            _overlaySubtitle.text = subtitle;
            _overlayBody.text = body;
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleLeft;
            _overlayBody.style.color = Color.white;
            Show(_overlayBody, body.Length > 0);
            for (var i = 0; i < _menuItems.Count; i++)
            {
                var item = _menuItems[i];
                if (i >= items.Count)
                {
                    Show(item, false);
                    item.userData = false;
                    continue;
                }

                Show(item, true);
                var selected = i == cursor;
                item.text = items[i];
                item.userData = selected;
                item.style.backgroundColor = selected ? _selected : _item;
                item.style.color = i == disabled ? _disabled : selected ? Color.black : Color.white;
            }

            _overlayFooter.text = footer;
        }

        private static VisualElement Bar(VisualElement root, bool top)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            bar.style.left = 0;
            bar.style.right = 0;
            if (top) { bar.style.top = 0; }
            else { bar.style.bottom = 0; }
            bar.style.height = top ? 84 : 72;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.Center;
            bar.style.paddingLeft = 48;
            bar.style.paddingRight = 48;
            bar.style.backgroundColor = new Color(0.03f, 0.03f, 0.06f, 0.70f);
            root.Add(bar);
            return bar;
        }

        private static void Show(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static void Fill(VisualElement element)
        {
            element.style.position = Position.Absolute;
            element.style.left = 0;
            element.style.right = 0;
            element.style.top = 0;
            element.style.bottom = 0;
        }

        private static Label Text(VisualElement parent, int size, Color color, bool bold)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            parent.Add(label);
            return label;
        }

        private static void Pad(VisualElement e, float p)
        {
            e.style.paddingLeft = p;
            e.style.paddingRight = p;
            e.style.paddingTop = p;
            e.style.paddingBottom = p;
        }

        private static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r;
            e.style.borderBottomRightRadius = r;
        }
    }
}
