#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日・運んだ人数・星・速さ）、下の帯（路線の札と削除・速さのボタンと案内）、
    /// タイトル・遊び方・一時停止・結果。要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class MusubiHud
    {
        public const string Title = "むすび線";
        public const string Subtitle = "MUSUBI LINE ― 駅と駅を結んで、乗客を同じ形の駅へ";

        private static readonly Color WindowBg = new(0.10f, 0.11f, 0.14f, 0.96f);
        private static readonly Color BandBg = new(0.12f, 0.13f, 0.16f, 0.94f);
        private static readonly Color Border = new(0.95f, 0.80f, 0.40f, 1f);
        private static readonly Color Light = new(0.96f, 0.96f, 0.98f, 1f);
        private static readonly Color Muted = new(0.68f, 0.70f, 0.76f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.36f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.44f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.22f, 0.28f, 1f);
        private static readonly Color ButtonOn = new(0.44f, 0.34f, 0.12f, 1f);

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _delivered;
        private readonly Label _stars;
        private readonly Label _speed;

        private readonly VisualElement _bottom;
        private readonly Btn[] _lines = new Btn[MetroConfig.MaxLines];
        private readonly Btn[] _removes = new Btn[MetroConfig.MaxLines];
        private readonly Btn[] _speeds = new Btn[3];
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[MetroFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[MetroFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultStars;
        private readonly Label _detail;
        private readonly Row[] _resultRows = new Row[MetroFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;

        public MusubiHud(VisualElement root, Font? font)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // 上の帯
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = MusubiLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 34, Accent);
            logo.text = Title;
            logo.style.width = 220;
            _top.Add(logo);
            _day = Text("day", 28, Light);
            _day.style.width = 260;
            _top.Add(_day);
            _delivered = Text("delivered", 28, Light);
            _delivered.style.width = 360;
            _top.Add(_delivered);
            _stars = Text("stars", 26, Accent);
            _stars.style.width = 520;
            _top.Add(_stars);
            _speed = Text("speed", 28, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_speed);

            // 下の帯：路線の札・削除・速さと案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = MusubiLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.paddingTop = 6;
            root.Add(_bottom);
            var buttons = new VisualElement { pickingMode = PickingMode.Ignore };
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            _bottom.Add(buttons);
            for (var k = 0; k < _lines.Length; k++)
            {
                _lines[k] = Button("line-" + k, "", 22, PickTarget.Line, k, 250, 62);
                var swatch = new VisualElement { name = "line-color-" + k, pickingMode = PickingMode.Ignore };
                swatch.style.width = 14;
                swatch.style.height = 40;
                swatch.style.marginRight = 10;
                swatch.style.backgroundColor = MusubiStage.LineColors[k];
                _lines[k].Root.style.flexDirection = FlexDirection.Row;
                _lines[k].Root.Insert(0, swatch);
                buttons.Add(_lines[k].Root);
                _removes[k] = Button("remove-" + k, "×", 26, PickTarget.Remove, k, 56, 62);
                _removes[k].Root.style.marginRight = 18;
                buttons.Add(_removes[k].Root);
            }

            var gap = new VisualElement { pickingMode = PickingMode.Ignore };
            gap.style.flexGrow = 1;
            buttons.Add(gap);
            var speeds = new[] { (GameSpeed.Stopped, "‖ 止める"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 2 倍") };
            for (var s = 0; s < speeds.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, speeds[s].Item2, 22, PickTarget.Speed, (int)speeds[s].Item1, 140, 62);
                buttons.Add(_speeds[s].Root);
            }

            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 6;
            _bottom.Add(line);
            _hint = Text("hint", 20, Muted);
            _hint.style.width = 1100;
            line.Add(_hint);
            _notice = Text("notice", 22, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 0.45f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1000;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 104, Accent);
            name.text = Title;
            titleBox.Add(name);
            var sub = Text("title-sub", 28, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 24;
            titleBox.Add(sub);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 36);
                _titleRows[i].Root.style.width = 420;
                titleBox.Add(_titleRows[i].Root);
            }

            var goal = Text("title-goal", 24, Muted);
            goal.text = "混雑で駅があふれるまで、できるだけ多くの乗客を運ぶ";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1500;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 26, Light);
            _howToText.style.whiteSpace = WhiteSpace.Normal;
            _howToText.style.marginTop = 10;
            howBox.Add(_howToText);
            var howFoot = Text("howto-foot", 24, Muted);
            howFoot.text = "クリックか Enter でタイトルへ";
            howFoot.style.marginTop = 16;
            howBox.Add(howFoot);

            // 一時停止
            _pause = Overlay("pause");
            root.Add(_pause);
            var pauseBox = Window("pause-box");
            pauseBox.style.width = 600;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                _pauseRows[i].Root.style.width = 480;
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1100;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 60, Accent);
            resultBox.Add(_outcome);
            _resultStars = Text("result-stars", 52, Accent);
            resultBox.Add(_resultStars);
            _detail = Text("detail", 28, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detail.style.marginBottom = 14;
            resultBox.Add(_detail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 440;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string DayText => _day.text;

        public string DeliveredText => _delivered.text;

        public string StarsText => _stars.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string ResultText => _outcome.text + "\n" + _resultStars.text + "\n" + _detail.text;

        public string LineText(int k) => _lines[k].Label.text;

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public static string StarText(int stars) => new string('★', stars) + new string('☆', 3 - stars);

        /// <summary>駅の呼び名（形と番号、番号は 1 から）。</summary>
        public static string StationName(MetroRules rules, int station)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return $"{MetroFlow.ShapeName(rules.ShapeOf(station))}{station + 1}";
        }

        public static string HowToText(MetroRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var limit = rules.CrowdLimit / (FlowSettings.StepRate / FlowSettings.StepsPerTick);
            return
                "・駅には ○ △ □ の形があります。乗客は小さな形で描かれ、その形の駅（どれでも）へ行きたがっています\n" +
                "・駅から駅へ左ドラッグすると路線を引けます。路線は 3 本（赤・青・黄）まで、1 本に列車が 1 本走って往復します\n" +
                "・路線の端の駅から別の駅へドラッグすると延長、端から隣の駅へ戻すようにドラッグすると端の区間を外します。1〜3 キーか下の札で延ばす路線を選び、× か Delete で削除します\n" +
                "・乗客は今の路線で目的の形に近づく列車にだけ乗り、乗り換えもします。路線を変えるとすぐに経路を考え直します。どこへも行けない乗客は薄く描かれます\n" +
                $"・駅で {rules.CrowdThreshold} 人を超えて待つと赤い円弧が伸びます（減れば戻ります）。1 周（1 倍で約 {limit} 秒）するとその駅があふれて終わりです\n" +
                "・乗客は日ごとに速く現れます。運んだ人数と生き延びた日数を競います\n" +
                "・Space：止める／再開（止めている間も路線を引けます）　F1・F2：1 倍・2 倍　右クリック：ドラッグの取り消し　Esc：一時停止";
        }

        /// <summary>ボタンの画面上の範囲（テストと撮影でクリックする位置を探す）。見えていなければ空。</summary>
        public Rect ButtonBounds(PickTarget target, int value)
        {
            foreach (var b in _buttons)
            {
                if (b.Target == target && b.Value == value && b.Visible) { return b.Root.worldBound; }
            }

            return Rect.zero;
        }

        public Rect MenuRowBounds(FlowScreen screen, int i) => screen switch
        {
            FlowScreen.Title => _titleRows[i].Root.worldBound,
            FlowScreen.Paused => _pauseRows[i].Root.worldBound,
            FlowScreen.Result => _resultRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        /// <summary>パネルの座標の点が HUD の上か（試合の画面で、ドラッグを始めない・離すと取り消す所）。</summary>
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p);

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, MetroFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, p, flow);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, p, flow);
                case FlowScreen.Result:
                    return MenuHit(_resultRows, p, flow);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion);
                default:
                    break;
            }

            foreach (var b in _buttons)
            {
                if (b.Visible && b.Root.worldBound.Contains(p)) { return Intent.Pick(b.Target, b.Value, flow.PickVersion); }
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, MetroFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。版・試合・画面が前回と同じなら書き換えない。</summary>
        public void Render(MetroFlow flow, Vec2i? pointer = null)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            // ドラッグ中は指している駅が変わったら案内を書き換える
            var hover = pointer is { } at ? flow.StationAt(at) : -2;
            if (flow.Version == _renderedVersion && flow.Serial == _renderedSerial && (int)flow.Screen == _renderedScreen && hover == _renderedHover) { return; }
            _renderedHover = hover;
            _renderedVersion = flow.Version;
            _renderedSerial = flow.Serial;
            _renderedScreen = (int)flow.Screen;

            var screen = flow.Screen;
            var run = flow.Run;
            var inGame = run != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);
            foreach (var b in _buttons) { b.Visible = false; }

            if (screen == FlowScreen.Title)
            {
                _titleRows[MetroFlow.TitleStart].Set("はじめる", flow.MenuCursor == MetroFlow.TitleStart);
                _titleRows[MetroFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == MetroFlow.TitleHowTo);
                _titleRows[MetroFlow.TitleQuit].Set("終了", flow.MenuCursor == MetroFlow.TitleQuit);
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[MetroFlow.PauseResume].Set("再開", flow.MenuCursor == MetroFlow.PauseResume);
                _pauseRows[MetroFlow.PauseTitle].Set("タイトルへ（この試合は残りません）", flow.MenuCursor == MetroFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderTop(flow, run!);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            RenderBottom(flow, run!, pointer);
        }

        private void RenderTop(MetroFlow flow, MetroRun run)
        {
            _day.text = $"{run.Day + 1} 日目";
            _delivered.text = $"運んだ {Count(run.Delivered)} 人";
            var rules = run.Rules;
            var next = run.Stars switch
            {
                0 => "最初の 1 人で ★",
                1 => $"{Count(rules.TwoStarDelivered)} 人で ★★",
                2 => $"{Count(rules.ThreeStarDelivered)} 人で ★★★",
                _ => "★★★ 達成",
            };
            _stars.text = $"{StarText(run.Stars)}　{next}";
            _speed.text = flow.Speed switch
            {
                GameSpeed.Stopped => "‖ 止めています（路線は引けます）",
                GameSpeed.Fast => "▶▶ 2 倍",
                _ => "▶ 1 倍",
            };
            _speed.style.color = flow.Speed == GameSpeed.Stopped ? Light : Accent;
        }

        private void RenderBottom(MetroFlow flow, MetroRun run, Vec2i? pointer)
        {
            for (var k = 0; k < _lines.Length; k++)
            {
                var line = run.Lines[k];
                _lines[k].Visible = true;
                _lines[k].On = flow.SelectedLine == k;
                _lines[k].Label.text = line == null
                    ? $"{k + 1} {MetroFlow.LineName(k)}（空き）"
                    : line.Retiring ? $"{k + 1} {MetroFlow.LineName(k)}（廃止中）" : $"{k + 1} {MetroFlow.LineName(k)} {line.Stops.Count} 駅 {line.Train.Riders.Count} 人";
                _removes[k].Visible = line != null && !line.Retiring;
                Show(_removes[k].Root, line != null && !line.Retiring);
            }

            foreach (var s in _speeds)
            {
                s.Visible = true;
                s.On = (int)flow.Speed == s.Value;
            }

            var selected = run.Lines[flow.SelectedLine];
            _hint.text = DragHint(flow, pointer) ?? (selected == null
                ? $"駅から駅へ左ドラッグで{MetroFlow.LineName(flow.SelectedLine)}を引く ／ 1〜3 路線を選ぶ ／ 右クリック 取り消し ／ Space 止める ／ Esc 一時停止"
                : $"{MetroFlow.LineName(flow.SelectedLine)}の端（{StationName(run.Rules, selected.First)}・{StationName(run.Rules, selected.Last)}）から延ばす・隣へ戻すと外す ／ 新しい路線は空いている色を 1〜3 で選ぶ ／ Delete 削除");
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        private void RenderResult(MetroFlow flow, MetroRun run)
        {
            _outcome.text = $"{StationName(run.Rules, run.LostStation)} があふれて運行終了";
            _outcome.style.color = Alert;
            _resultStars.text = StarText(run.Stars);
            _detail.text = $"運んだ乗客 {Count(run.Delivered)} 人　{run.Day + 1} 日目まで運行\n" +
                $"乗車 {Count(run.Counters.Boarded)} 回（うち乗り換え {Count(run.Counters.Transferred)} 回）　路線の編集 {Count(run.Counters.Edits)} 回";
            _resultRows[MetroFlow.ResultAgain].Set("もう一度（新しい試合）", flow.MenuCursor == MetroFlow.ResultAgain);
            _resultRows[MetroFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == MetroFlow.ResultTitle);
        }

        private Btn Button(string name, string text, int size, PickTarget target, int value, int width, int height)
        {
            var b = new Btn(name, text, size, target, value, width, height);
            _buttons.Add(b);
            return b;
        }

        private static Label Heading(string text)
        {
            var l = Text("heading", 22, Accent);
            l.text = text;
            l.style.marginTop = 10;
            l.style.marginBottom = 4;
            return l;
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
        }

        /// <summary>ドラッグ中に駅の上にいれば、離したときの編集（「赤線を延ばす」など。拒否されるなら理由）。</summary>
        private static string? DragHint(MetroFlow flow, Vec2i? pointer)
        {
            if (pointer is not { } at || flow.Preview(at) is not { } preview) { return null; }
            return preview.Outcome.Accepted ? $"離すと{MetroFlow.Describe(preview.Command)}" : $"{MetroFlow.Describe(preview.Command)}ことはできません：{MetroFlow.RejectText(preview.Outcome.Reason)}";
        }

        private static void Show(VisualElement? e, bool visible)
        {
            if (e != null) { e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }
        }

        private static Label Text(string name, int size, Color color)
        {
            var l = new Label { name = name, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.marginBottom = 0;
            l.style.marginTop = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
            b.style.right = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 20;
            b.style.paddingRight = 20;
            b.style.backgroundColor = BandBg;
            return b;
        }

        private static VisualElement Overlay(string name)
        {
            var o = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Fill(o);
            o.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            return o;
        }

        private static void Frame(VisualElement w, Color color, int width, int radius)
        {
            w.style.borderTopWidth = width;
            w.style.borderBottomWidth = width;
            w.style.borderLeftWidth = width;
            w.style.borderRightWidth = width;
            w.style.borderTopColor = color;
            w.style.borderBottomColor = color;
            w.style.borderLeftColor = color;
            w.style.borderRightColor = color;
            w.style.borderTopLeftRadius = radius;
            w.style.borderTopRightRadius = radius;
            w.style.borderBottomLeftRadius = radius;
            w.style.borderBottomRightRadius = radius;
        }

        private static VisualElement Window(string name)
        {
            var w = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            w.style.backgroundColor = WindowBg;
            Frame(w, Border, 2, 10);
            w.style.paddingLeft = 28;
            w.style.paddingRight = 28;
            w.style.paddingTop = 16;
            w.style.paddingBottom = 18;
            return w;
        }

        /// <summary>押せるボタン（照合は worldBound）。選んでいるものは明るく描く。</summary>
        private sealed class Btn
        {
            private bool _on;

            public Btn(string name, string text, int size, PickTarget target, int value, int width, int height)
            {
                Target = target;
                Value = value;
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = width;
                Root.style.height = height;
                Root.style.marginLeft = 3;
                Root.style.marginRight = 3;
                Root.style.alignItems = Align.Center;
                Root.style.justifyContent = Justify.Center;
                Root.style.backgroundColor = ButtonBg;
                Frame(Root, Muted, 2, 6);
                Label = Text(name + "-label", size, Light);
                Label.text = text;
                Label.style.unityTextAlign = TextAnchor.MiddleCenter;
                Root.Add(Label);
            }

            public VisualElement Root { get; }

            public Label Label { get; }

            public PickTarget Target { get; }

            public int Value { get; }

            /// <summary>この描画で出したか（出していないボタンはクリックの照合に使わない）。</summary>
            public bool Visible { get; set; }

            public bool On
            {
                get => _on;
                set
                {
                    if (_on == value) { return; }
                    _on = value;
                    Root.style.backgroundColor = value ? ButtonOn : ButtonBg;
                    Frame(Root, value ? Border : Muted, 2, 6);
                }
            }
        }

        private sealed class Row
        {
            private readonly Label _cursor;
            private readonly Label _label;

            public Row(string name, int size)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.minHeight = size + 16;
                _cursor = Text(name + "-cursor", size, Accent);
                _cursor.style.width = 48;
                Root.Add(_cursor);
                _label = Text(name + "-label", size, Light);
                _label.style.flexGrow = 1;
                Root.Add(_label);
            }

            public VisualElement Root { get; }

            public void Set(string label, bool selected)
            {
                _label.text = label;
                _cursor.text = selected ? "▶" : "";
                _label.style.color = selected ? Accent : Light;
            }
        }
    }
}
