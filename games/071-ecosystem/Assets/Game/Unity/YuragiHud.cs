#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日・期限まで・速さ）、下の帯（道具の札と残り回数・速さのボタン・説明と案内）、
    /// 右の札（3 種の数・個体数のグラフ・出来事の累計・マウスの下のマス）、タイトル・開始前の設定・遊び方・一時停止・結果（大きなグラフと絶滅日）。
    /// 要素は作るときに 1 度だけ組み、表示の版・Tick・マウスの下が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class YuragiHud
    {
        public const string Title = "ゆらぎの野";
        public const string Subtitle = "YURAGI FIELD ― 草と草食と肉食を、期限の日まで共存させる";

        public static readonly Color GrassLine = new(0.45f, 0.85f, 0.35f, 1f);
        public static readonly Color HerbivoreLine = new(0.98f, 0.90f, 0.62f, 1f);
        public static readonly Color CarnivoreLine = new(1f, 0.45f, 0.32f, 1f);

        private static readonly Color WindowBg = new(0.09f, 0.11f, 0.10f, 0.96f);
        private static readonly Color BandBg = new(0.10f, 0.12f, 0.11f, 0.95f);
        private static readonly Color Border = new(0.62f, 0.86f, 0.50f, 1f);
        private static readonly Color Light = new(0.96f, 0.96f, 0.94f, 1f);
        private static readonly Color Muted = new(0.64f, 0.68f, 0.64f, 1f);
        private static readonly Color Accent = new(0.74f, 0.94f, 0.50f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.42f, 1f);
        private static readonly Color ButtonBg = new(0.18f, 0.21f, 0.19f, 1f);
        private static readonly Color ButtonOn = new(0.26f, 0.42f, 0.20f, 1f);
        private static readonly Color GraphBg = new(0.05f, 0.06f, 0.05f, 1f);

        private static readonly ToolKind[] _tools =
        {
            ToolKind.ReleaseHerbivore, ToolKind.ReleaseCarnivore, ToolKind.CullHerbivore, ToolKind.CullCarnivore, ToolKind.Plant, ToolKind.Burn,
        };

        private static readonly (GameSpeed Speed, string Label)[] _speedButtons =
        {
            (GameSpeed.Stopped, "‖ 停止"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 4 倍"), (GameSpeed.Fastest, "▶▶▶ 16 倍"),
        };

        private static readonly string[] _setupNames = { "草食の初期数", "肉食の初期数", "草の再生", "シード" };

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _left;
        private readonly Label _speed;

        private readonly VisualElement _bottom;
        private readonly Btn[] _toolButtons = new Btn[_tools.Length];
        private readonly Btn[] _speeds = new Btn[_speedButtons.Length];
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _side;
        private readonly Label[] _counts = new Label[3];
        private readonly PopulationGraph _graph;
        private readonly Label _tally;
        private readonly Label _detail;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[EcoFlow.TitleCount];
        private readonly VisualElement _setup;
        private readonly Label[] _setupValues = new Label[_setupNames.Length];
        private readonly Row[] _setupRows = new Row[EcoFlow.SetupCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[EcoFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultDetail;
        private readonly PopulationGraph _resultGraph;
        private readonly Row[] _resultRows = new Row[EcoFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;
        private long _renderedTick = -1;

        // 試合ごとに 1 度だけ設定から読む値（Flow.Config は深い複製なので毎フレーム読まない）
        private int _configSerial = -1;
        private int _days = 1;
        private int _dayTicks = 1;

        public YuragiHud(VisualElement root, Font? font)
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
            _top.style.height = YuragiLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 30, Accent);
            logo.text = Title;
            logo.style.width = 230;
            _top.Add(logo);
            _day = Text("day", 28, Light);
            _day.style.width = 300;
            _top.Add(_day);
            _left = Text("left", 22, Muted);
            _left.style.width = 640;
            _top.Add(_left);
            _speed = Text("speed", 24, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_speed);

            // 下の帯：道具の札・速さと案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = YuragiLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.paddingTop = 8;
            root.Add(_bottom);
            var buttons = new VisualElement { pickingMode = PickingMode.Ignore };
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            _bottom.Add(buttons);
            for (var i = 0; i < _tools.Length; i++)
            {
                _toolButtons[i] = Button("tool-" + i, "", 19, PickTarget.Tool, (int)_tools[i], 180, 66);
                buttons.Add(_toolButtons[i].Root);
            }

            var gap = new VisualElement { pickingMode = PickingMode.Ignore };
            gap.style.flexGrow = 1;
            buttons.Add(gap);
            for (var s = 0; s < _speedButtons.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, _speedButtons[s].Label, 19, PickTarget.Speed, (int)_speedButtons[s].Speed, 118, 66);
                buttons.Add(_speeds[s].Root);
            }

            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 8;
            _bottom.Add(line);
            _hint = Text("hint", 20, Muted);
            _hint.style.width = 980;
            line.Add(_hint);
            _notice = Text("notice", 21, Accent);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // 右の札：数・グラフ・累計・マウスの下
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = YuragiLayout.TopBand;
            _side.style.bottom = YuragiLayout.BottomBand;
            _side.style.width = YuragiLayout.SidePanel;
            _side.style.backgroundColor = new Color(BandBg.r, BandBg.g, BandBg.b, 0.92f);
            _side.style.paddingLeft = 18;
            _side.style.paddingRight = 16;
            _side.style.paddingTop = 12;
            root.Add(_side);
            var colors = new[] { GrassLine, HerbivoreLine, CarnivoreLine };
            for (var i = 0; i < _counts.Length; i++)
            {
                _counts[i] = Text("count-" + i, 24, colors[i]);
                _side.Add(_counts[i]);
            }

            var graphHead = Text("graph-head", 18, Muted);
            graphHead.text = "推移（線ごとにその最大を上端に。草は総量。縦線は 5 日ごと、赤は絶滅）";
            graphHead.style.whiteSpace = WhiteSpace.Normal;
            graphHead.style.marginTop = 8;
            _side.Add(graphHead);
            _graph = new PopulationGraph("graph", 290f);
            _graph.style.marginTop = 4;
            _side.Add(_graph);
            _tally = Text("tally", 19, Light);
            _tally.style.whiteSpace = WhiteSpace.Normal;
            _tally.style.marginTop = 10;
            _side.Add(_tally);
            _detail = Text("detail", 19, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginTop = 10;
            _side.Add(_detail);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.03f, 0.05f, 0.03f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1080;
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
            goal.text = "動物には命じない。放つ・間引く・植える・焼くで、増えすぎと絶滅の波をならす";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

            // 開始前の設定（地図の上の配置が見えるよう、右の札の位置に出す）
            _setup = new VisualElement { name = "setup", pickingMode = PickingMode.Ignore };
            _setup.style.position = Position.Absolute;
            _setup.style.right = 0;
            _setup.style.top = 0;
            _setup.style.bottom = 0;
            _setup.style.width = YuragiLayout.SidePanel;
            _setup.style.justifyContent = Justify.Center;
            root.Add(_setup);
            var setupBox = Window("setup-box");
            _setup.Add(setupBox);
            var setupTitle = Text("setup-title", 40, Accent);
            setupTitle.text = "開始前の設定";
            setupBox.Add(setupTitle);
            for (var i = 0; i < _setupNames.Length; i++)
            {
                var row = new VisualElement { name = "setup-line-" + i, pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginTop = 8;
                setupBox.Add(row);
                _setupRows[i] = new Row("setup-row-" + i, 24);
                _setupRows[i].Root.style.width = 220;
                row.Add(_setupRows[i].Root);
                row.Add(Button($"adjust-{i}-0", "−", 26, PickTarget.Adjust, (i * 2) + 0, 52, 46).Root);
                _setupValues[i] = Text("setup-value-" + i, 26, Light);
                _setupValues[i].style.width = 150;
                _setupValues[i].style.unityTextAlign = TextAnchor.MiddleCenter;
                row.Add(_setupValues[i]);
                row.Add(Button($"adjust-{i}-1", "＋", 26, PickTarget.Adjust, (i * 2) + 1, 52, 46).Root);
            }

            for (var i = EcoFlow.SetupBegin; i < EcoFlow.SetupCount; i++)
            {
                _setupRows[i] = new Row("setup-row-" + i, 30);
                _setupRows[i].Root.style.marginTop = 10;
                setupBox.Add(_setupRows[i].Root);
            }

            var setupHint = Text("setup-hint", 18, Muted);
            setupHint.style.whiteSpace = WhiteSpace.Normal;
            setupHint.style.marginTop = 12;
            setupHint.text = "↑↓ で行を選び、←→ か −＋ で変える。シードは数字キーで打ち込めます（Backspace で 1 桁消す）。\n左の地図は、この設定とシードで始まる配置です。";
            setupBox.Add(setupHint);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1600;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 23, Light);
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
            pauseBox.style.width = 640;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                _pauseRows[i].Root.style.width = 560;
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1300;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 54, Accent);
            resultBox.Add(_outcome);
            var legend = Text("result-legend", 20, Muted);
            legend.text = "緑 草（総量）　黄 草食　赤 肉食（線ごとにその最大を上端に。赤い縦線は絶滅）";
            resultBox.Add(legend);
            _resultGraph = new PopulationGraph("result-graph", 380f);
            _resultGraph.style.width = 1200;
            _resultGraph.style.marginTop = 6;
            resultBox.Add(_resultGraph);
            _resultDetail = Text("result-detail", 23, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _resultDetail.style.marginTop = 10;
            _resultDetail.style.marginBottom = 12;
            resultBox.Add(_resultDetail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 30);
                _resultRows[i].Root.style.width = 560;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string DayText => _day.text;

        public string SpeedText => _speed.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string DetailText => _detail.text;

        public string TallyText => _tally.text;

        public string ResultText => _outcome.text + "\n" + _resultDetail.text;

        public string CountText(Species species) => _counts[(int)species].text;

        public string ToolText(ToolKind tool) => _toolButtons[(int)tool].Label.text;

        public string SetupValueText(int row) => _setupValues[row].text;

        /// <summary>右の札のグラフに描いた点の数（テストの照合）。</summary>
        public int GraphPoints => _graph.Points;

        /// <summary>右の札のグラフの最後の点（テストの照合）。</summary>
        public Sample? GraphLast => _graph.Last;

        /// <summary>結果のグラフに描いた点の数。</summary>
        public int ResultGraphPoints => _resultGraph.Points;

        /// <summary>結果の大きなグラフが直前の描画で描いた点の数（3 系列の合計、間引いた後）。</summary>
        public int ResultGraphDrawn => _resultGraph.DrawnPoints;

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>道具の札の文字：キー・名前・残り回数。</summary>
        public static string ToolLabel(ToolKind tool, int left) => $"{(int)tool + 1} {Texts.ToolName(tool)}\n残り {left} 回";

        /// <summary>草の総量の割合（草地の全てが上限なら 100%）。</summary>
        public static int GrassPercent(long total, int meadows, int max) => meadows <= 0 || max <= 0 ? 0 : (int)Math.Min(100, total * 100 / ((long)meadows * max));

        public static string HowToText(EcoConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return
                $"・草地に草が育ち、草食が草を食べて増え、肉食が草食を捕まえて増えます。{config.Days} 日（1 日 {config.DayTicks} Tick）の間、草・草食・肉食の 3 種が 1 つも絶えなければ勝ち。どれかが 0 になったら負けです。\n" +
                "・放っておくと、草食が増えて草を食べ減らし、遅れて肉食が増えて草食を食べ減らし、やがてどちらかが絶えます。増えすぎた所を間引き、減った種を放ち、草を植え・焼いて波をならしてください。\n" +
                $"・数字キー 1〜6 か下の札で道具を選び、地図をクリック（放つ）・ドラッグ（間引く・植える・焼く、1 辺 {config.MaxAreaSide} マスまで）します。" +
                "介入は次の Tick の始めに当たり、回数に限りがあります。緑の範囲は受け付け、赤は拒否（理由は下に出ます）。黄色の枠は予定した介入です。\n" +
                "・Space で時間を止める／動かす。止めている間も介入を予定できます。F1〜F3 か札で 1 倍・4 倍・16 倍。右クリックか Esc でドラッグを取り消し、Esc で一時停止。\n" +
                "・右の札のグラフは 3 種の推移です。草食の山の後に肉食の山が来るのが、捕食者と獲物の波です。マウスの下のマスの草と動物も右に出ます。\n" +
                "・開始前の設定で初期数・草の再生の速さ・シードを選べます。同じ設定とシードなら、同じ介入で同じ推移になります。";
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
            FlowScreen.Setup when i >= EcoFlow.SetupBegin => _setupRows[i].Root.worldBound,
            FlowScreen.Paused => _pauseRows[i].Root.worldBound,
            FlowScreen.Result => _resultRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        /// <summary>パネルの座標の点が HUD の上か（試合の画面で、ドラッグを始めない・離すと取り消す所）。</summary>
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _side.worldBound.Contains(p);

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする（左ボタンだけ）。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, EcoFlow flow, PointerButton button = PointerButton.Left)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (button != PointerButton.Left) { return null; }
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, 0, p, flow);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, 0, p, flow);
                case FlowScreen.Result:
                    return MenuHit(_resultRows, 0, p, flow);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion);
                case FlowScreen.Setup:
                    // 値の行は押しても始めない（Flow はメニューの決定で始める）。始める・戻るの行と −＋ だけ
                    if (MenuHit(_setupRows, EcoFlow.SetupBegin, p, flow) is { } row) { return row; }
                    break;
                case FlowScreen.Playing:
                    break;
                default:
                    return null;
            }

            foreach (var b in _buttons)
            {
                if (b.Visible && b.Root.worldBound.Contains(p)) { return Intent.Pick(b.Target, b.Value, flow.PickVersion); }
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, int from, Vector2 p, EcoFlow flow)
        {
            for (var i = from; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。版・試合・画面・Tick・マウスの下のマスが前回と同じなら書き換えない。</summary>
        public void Render(EcoFlow flow, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var eco = flow.Eco;
            var tick = eco?.Tick ?? -1;
            if (flow.Version == _renderedVersion && flow.Serial == _renderedSerial && (int)flow.Screen == _renderedScreen && hover == _renderedHover && tick == _renderedTick) { return; }
            _renderedHover = hover;
            _renderedVersion = flow.Version;
            _renderedSerial = flow.Serial;
            _renderedScreen = (int)flow.Screen;
            _renderedTick = tick;
            if (_configSerial != flow.Serial)
            {
                var config = flow.Config;
                _days = Math.Max(1, config.Days);
                _dayTicks = Math.Max(1, config.DayTicks);
                _configSerial = flow.Serial;
            }

            var screen = flow.Screen;
            var inGame = eco != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_setup, screen == FlowScreen.Setup);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_side, inGame && screen != FlowScreen.Result);
            Show(_bottom, inGame && screen != FlowScreen.Result);
            foreach (var b in _buttons) { b.Visible = false; }

            switch (screen)
            {
                case FlowScreen.Title:
                    _titleRows[EcoFlow.TitleStart].Set("はじめる", flow.MenuCursor == EcoFlow.TitleStart);
                    _titleRows[EcoFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == EcoFlow.TitleHowTo);
                    _titleRows[EcoFlow.TitleQuit].Set("終了", flow.MenuCursor == EcoFlow.TitleQuit);
                    return;
                case FlowScreen.Setup:
                    RenderSetup(flow);
                    return;
                case FlowScreen.HowTo:
                    _howToText.text = HowToText(flow.Config);
                    return;
                case FlowScreen.Paused:
                    _pauseRows[EcoFlow.PauseResume].Set("再開", flow.MenuCursor == EcoFlow.PauseResume);
                    _pauseRows[EcoFlow.PauseTitle].Set("タイトルへ（この試合は残りません）", flow.MenuCursor == EcoFlow.PauseTitle);
                    break;
                default:
                    break;
            }

            if (!inGame) { return; }
            RenderTop(flow, eco!);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, eco!);
                return;
            }

            RenderSide(eco!, hover);
            RenderBottom(flow, eco!, hover);
        }

        private void RenderSetup(EcoFlow flow)
        {
            var s = flow.SetupValue;
            _setupValues[EcoFlow.SetupHerbivores].text = Count(s.Herbivores);
            _setupValues[EcoFlow.SetupCarnivores].text = Count(s.Carnivores);
            _setupValues[EcoFlow.SetupRegrow].text = Texts.RegrowName(s.RegrowLevel);
            _setupValues[EcoFlow.SetupSeed].text = s.Seed.ToString(CultureInfo.InvariantCulture);
            for (var i = 0; i < _setupNames.Length; i++) { _setupRows[i].Set(_setupNames[i], flow.MenuCursor == i); }
            _setupRows[EcoFlow.SetupBegin].Set("この設定ではじめる", flow.MenuCursor == EcoFlow.SetupBegin);
            _setupRows[EcoFlow.SetupBack].Set("タイトルへ戻る", flow.MenuCursor == EcoFlow.SetupBack);
            foreach (var b in _buttons)
            {
                if (b.Target == PickTarget.Adjust) { b.Visible = true; }
            }
        }

        private void RenderTop(EcoFlow flow, Ecosystem eco)
        {
            _day.text = $"{eco.Day} / {_days} 日目";
            var left = Math.Max(0, eco.EndTick - eco.Tick);
            _left.text = eco.IsFinished ? "" : $"期限まで {left / _dayTicks} 日と {left % _dayTicks} Tick（Tick {Count(eco.Tick)}）";
            _speed.text = flow.Speed == GameSpeed.Stopped ? "‖ 停止中（Space で進める）" : $"▶ {Texts.SpeedName(flow.Speed)}";
            _speed.style.color = flow.Speed == GameSpeed.Stopped ? Alert : Accent;
        }

        private void RenderSide(Ecosystem eco, int hover)
        {
            var map = eco.Map;
            var last = eco.Log.Last;
            _counts[(int)Species.Grass].text = $"■ 草　{GrassPercent(last.GrassTotal, map.MeadowCount, eco.GrassMax)}%（草のあるマス {Count(last.GrassCells)}）";
            _counts[(int)Species.Herbivore].text = $"■ 草食　{Count(last.Herbivores)} 頭";
            _counts[(int)Species.Carnivore].text = $"■ 肉食　{Count(last.Carnivores)} 頭";
            _graph.Set(eco, _dayTicks);
            var t = eco.Tally;
            _tally.text =
                $"生まれた　草食 {Count(t.Births(Animal.Herbivore))}・肉食 {Count(t.Births(Animal.Carnivore))}\n" +
                $"飢えた　草食 {Count(t.Starved(Animal.Herbivore))}・肉食 {Count(t.Starved(Animal.Carnivore))}\n" +
                $"寿命　草食 {Count(t.OldAge(Animal.Herbivore))}・肉食 {Count(t.OldAge(Animal.Carnivore))}\n" +
                $"捕食 {Count(t.Predations)}（逃した {Count(t.Misses)}）　芽吹き {Count(t.Sprouts)}";
            _detail.text = DetailOf(eco, hover);
        }

        /// <summary>マウスの下のマスの説明（地面・草・動物）。地図の外なら空。</summary>
        public static string DetailOf(Ecosystem eco, int cell)
        {
            if (eco == null) { throw new ArgumentNullException(nameof(eco)); }
            var map = eco.Map;
            if (cell < 0 || cell >= map.CellCount) { return ""; }
            var p = map.PointOf(cell);
            var head = $"（{p.X}, {p.Y}）";
            switch (map.GroundAt(cell))
            {
                case Ground.Rock:
                    return head + "岩：通れず、草も育たない";
                case Ground.Water:
                    return head + "水：通れない。隣の草地は草がよく育つ";
                default:
                    break;
            }

            var text = $"{head}草 {eco.GrassAt(cell)} / {eco.GrassMax}" + (map.IsWaterside(cell) ? "（水辺）" : "");
            if (eco.BurnLeft(cell) > 0) { text += $"　焼け跡（あと {eco.BurnLeft(cell)} Tick 育たない）"; }
            if (eco.HerbivoreAt(p) is { } h) { text += $"\n草食 #{h.Id}　エネルギー {h.Energy}　年齢 {h.Age}"; }
            if (eco.CarnivoreAt(p) is { } c) { text += $"\n肉食 #{c.Id}　エネルギー {c.Energy}　年齢 {c.Age}"; }
            return text;
        }

        private void RenderBottom(EcoFlow flow, Ecosystem eco, int hover)
        {
            for (var i = 0; i < _tools.Length; i++)
            {
                var b = _toolButtons[i];
                b.Visible = true;
                b.Label.text = ToolLabel(_tools[i], eco.UsesAvailable(EcoFlow.KindOf(_tools[i])));
                b.On = flow.Tool == _tools[i];
            }

            for (var s = 0; s < _speeds.Length; s++)
            {
                _speeds[s].Visible = true;
                _speeds[s].On = flow.Speed == _speedButtons[s].Speed;
            }

            _hint.text = PreviewHint(flow, hover) ?? $"{Texts.ToolName(flow.Tool)}：{Texts.ToolHint(flow.Tool)}";
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Accent;
        }

        /// <summary>マウスの下（ドラッグ中はその範囲）で何が起きるか。地図の外なら null。</summary>
        private static string? PreviewHint(EcoFlow flow, int hover)
        {
            if (flow.Preview(hover) is not { } p) { return null; }
            var what = Texts.ToolName(p.Intervention);
            var a = p.Intervention.Area;
            var size = p.Intervention.IsRelease ? "" : $"（{a.Columns} × {a.Rows}）";
            return p.Refusal == Refusal.None ? $"{what}{size}：離すと予定します" : $"{what}{size}：{Texts.RefusalText(p.Refusal)}";
        }

        private void RenderResult(EcoFlow flow, Ecosystem eco)
        {
            var won = eco.Outcome == Outcome.Won;
            _outcome.text = Texts.OutcomeText(eco);
            _outcome.style.color = won ? Accent : Alert;
            _resultGraph.Set(eco, _dayTicks);
            var t = eco.Tally;
            var peaks = $"最大　草食 {Count(MaxOf(eco, Species.Herbivore))} 頭・肉食 {Count(MaxOf(eco, Species.Carnivore))} 頭";
            _resultDetail.text = $"{peaks}　生まれた　草食 {Count(t.Births(Animal.Herbivore))}・肉食 {Count(t.Births(Animal.Carnivore))}　捕食 {Count(t.Predations)}\n" +
                $"介入　放つ {Count(t.Released(Animal.Herbivore) + t.Released(Animal.Carnivore))} 頭・間引く {Count(t.Culled(Animal.Herbivore) + t.Culled(Animal.Carnivore))} 頭・" +
                $"植える {Count(t.Planted)} 回・焼く {Count(t.Burned)} 回　シード {eco.Setup.Seed}";
            _resultRows[EcoFlow.ResultAgain].Set("もう一度（同じ設定・新しいシード）", flow.MenuCursor == EcoFlow.ResultAgain);
            _resultRows[EcoFlow.ResultSetup].Set("設定を変える", flow.MenuCursor == EcoFlow.ResultSetup);
            _resultRows[EcoFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == EcoFlow.ResultTitle);
        }

        private static int MaxOf(Ecosystem eco, Species species)
        {
            var max = 0;
            var samples = eco.Log.Samples;
            for (var i = 0; i < samples.Count; i++) { max = Math.Max(max, samples[i].CountOf(species)); }
            return max;
        }

        private Btn Button(string name, string text, int size, PickTarget target, int value, int width, int height)
        {
            var b = new Btn(name, text, size, target, value, width, height);
            _buttons.Add(b);
            return b;
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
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

        /// <summary>メニューの行。選択の印（▶）は固定幅の列に置き、選び直しで項目名を動かさない（032）。</summary>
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
                _cursor.style.width = 40;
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

        /// <summary>
        /// 個体数の推移の折れ線（横は Tick 0〜期限、縦は系列ごとにその最大を上端に。草は総量）。5 日ごとの縦線を薄く、絶滅した Tick を赤い縦線で描く。
        /// 記録の点が増えたか試合が替わったときだけ描き直す。描く点は記録そのもの（間引かない。最大 1 試合ぶん）。
        /// </summary>
        private sealed class PopulationGraph : VisualElement
        {
            private static readonly Color Grid = new(1f, 1f, 1f, 0.10f);
            private static readonly Color Extinct = new(1f, 0.3f, 0.25f, 0.9f);
            private static readonly Species[] _species = { Species.Grass, Species.Herbivore, Species.Carnivore };

            private Ecosystem? _eco;
            private int _points;
            private int _dayTicks = 1;
            private long _maxGrass = 1;
            private int _maxHerbivores = 1;
            private int _maxCarnivores = 1;
            private readonly List<int> _drawn = new();

            public PopulationGraph(string name, float height)
            {
                this.name = name;
                pickingMode = PickingMode.Ignore;
                style.height = height;
                style.backgroundColor = GraphBg;
                generateVisualContent += Draw;
            }

            public int Points => _points;

            public Sample? Last => _eco == null || _points == 0 ? null : _eco.Log.Samples[_points - 1];

            public void Set(Ecosystem eco, int dayTicks)
            {
                var samples = eco.Log.Samples;
                if (ReferenceEquals(eco, _eco) && samples.Count == _points) { return; }
                if (!ReferenceEquals(eco, _eco))
                {
                    _eco = eco;
                    _points = 0;
                    _maxGrass = 1;
                    _maxHerbivores = 1;
                    _maxCarnivores = 1;
                }

                _dayTicks = Math.Max(1, dayTicks);
                for (var i = _points; i < samples.Count; i++)
                {
                    var s = samples[i];
                    _maxGrass = Math.Max(_maxGrass, s.GrassTotal);
                    _maxHerbivores = Math.Max(_maxHerbivores, s.Herbivores);
                    _maxCarnivores = Math.Max(_maxCarnivores, s.Carnivores);
                }

                _points = samples.Count;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext ctx)
            {
                var r = contentRect;
                if (_eco == null || r.width <= 0 || r.height <= 0 || _points == 0) { return; }
                var eco = _eco;
                var samples = eco.Log.Samples;
                var end = Math.Max(1, eco.EndTick);
                var p = ctx.painter2D;
                float X(long tick) => r.xMin + (r.width * Mathf.Clamp01(tick / (float)end));
                float Y(float fraction) => r.yMax - 4f - ((r.height - 8f) * Mathf.Clamp01(fraction));

                p.lineWidth = 1f;
                p.strokeColor = Grid;
                for (var t = 5L * _dayTicks; t < end; t += 5L * _dayTicks)
                {
                    p.BeginPath();
                    p.MoveTo(new Vector2(X(t), r.yMin));
                    p.LineTo(new Vector2(X(t), r.yMax));
                    p.Stroke();
                }

                // 描く点は表示の幅に比例する（長い系列でも列ごとに最初・最小・最大・最後の 4 点まで、レビュー P2-4）
                var columns = Math.Max(1, Mathf.CeilToInt(r.width));
                Line(p, samples, end, columns, Species.Grass, X, Y, GrassLine, _maxGrass);
                Line(p, samples, end, columns, Species.Herbivore, X, Y, HerbivoreLine, _maxHerbivores);
                Line(p, samples, end, columns, Species.Carnivore, X, Y, CarnivoreLine, _maxCarnivores);

                p.strokeColor = Extinct;
                p.lineWidth = 3f;
                foreach (var species in _species)
                {
                    var at = eco.ExtinctAt(species);
                    if (at < 0) { continue; }
                    p.BeginPath();
                    p.MoveTo(new Vector2(X(at), r.yMin));
                    p.LineTo(new Vector2(X(at), r.yMax));
                    p.Stroke();
                }
            }

            /// <summary>直前の描画で描いた点の数（3 系列の合計。テスト用）。</summary>
            public int DrawnPoints { get; private set; }

            private void Line(Painter2D p, IReadOnlyList<Sample> samples, long end, int columns, Species species, Func<long, float> x, Func<float, float> y, Color color, long max)
            {
                if (species == Species.Grass) { DrawnPoints = 0; }
                GraphSampling.Select(samples, _points, end, columns, species, _drawn);
                DrawnPoints += _drawn.Count;
                p.strokeColor = color;
                p.lineWidth = 2.5f;
                p.BeginPath();
                for (var k = 0; k < _drawn.Count; k++)
                {
                    var s = samples[_drawn[k]];
                    var at = new Vector2(x(s.Tick), y(GraphSampling.ValueOf(s, species) / (float)max));
                    if (k == 0) { p.MoveTo(at); }
                    else { p.LineTo(at); }
                }

                p.Stroke();
            }
        }
    }
}
