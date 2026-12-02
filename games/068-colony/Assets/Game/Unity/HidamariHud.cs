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
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日・昼夜・備蓄・生存・速さ）、下の帯（道具の札・速さのボタンと案内）、
    /// 右の札（住民の切り替え・欲求・行動と理由・候補の効用・行動の記録・優先度表・マウスの下の説明）、タイトル・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// 優先度表のボタンは、描いた時の値を持ち、押した意図にその値を載せる（063）。
    /// </summary>
    public sealed class HidamariHud
    {
        public const string Title = "ひだまり開拓地";
        public const string Subtitle = "HIDAMARI COLONY ― 3 人で 7 日を生き延びる";

        public const int CandidateLines = 5;
        public const int LogLines = 6;

        private static readonly Color WindowBg = new(0.10f, 0.11f, 0.10f, 0.96f);
        private static readonly Color BandBg = new(0.12f, 0.13f, 0.12f, 0.95f);
        private static readonly Color Border = new(0.96f, 0.78f, 0.36f, 1f);
        private static readonly Color Light = new(0.96f, 0.96f, 0.94f, 1f);
        private static readonly Color Muted = new(0.66f, 0.68f, 0.64f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.40f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.42f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.22f, 0.20f, 1f);
        private static readonly Color ButtonOn = new(0.46f, 0.36f, 0.14f, 1f);

        private static readonly ToolKind[] Tools =
        {
            ToolKind.Bed, ToolKind.Stove, ToolKind.Shelf, ToolKind.Stockpile, ToolKind.Field, ToolKind.Wall, ToolKind.Door, ToolKind.Torch,
            ToolKind.Table, ToolKind.Floor, ToolKind.Chop,
        };

        private readonly List<Btn> _buttons = new();
        private readonly List<Candidate> _sorted = new();
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _clock;
        private readonly Label _stock;
        private readonly Label _alive;
        private readonly Label _speed;

        private readonly VisualElement _bottom;
        private readonly Btn[] _tools = new Btn[Tools.Length];
        private readonly Btn[] _speeds = new Btn[3];
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _side;
        private readonly Btn[] _tabs = new Btn[ColonyConfig.ColonistCount];
        private readonly Label _needs;
        private readonly Label _action;
        private readonly Label _reason;
        private readonly Label[] _candidates = new Label[CandidateLines];
        private readonly Label[] _log = new Label[LogLines];
        private readonly Label[] _priorityNames = new Label[ColonyConfig.ColonistCount];
        private readonly Btn[,] _priorities = new Btn[ColonyConfig.ColonistCount, Kinds.JobCount];
        private readonly Label _detail;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[ColonyFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[ColonyFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultStars;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[ColonyFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;

        public HidamariHud(VisualElement root, Font? font)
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
            _top.style.height = HidamariLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 30, Accent);
            logo.text = Title;
            logo.style.width = 270;
            _top.Add(logo);
            _day = Text("day", 28, Light);
            _day.style.width = 190;
            _top.Add(_day);
            _clock = Text("clock", 24, Light);
            _clock.style.width = 300;
            _top.Add(_clock);
            _stock = Text("stock", 24, Light);
            _stock.style.width = 470;
            _top.Add(_stock);
            _alive = Text("alive", 24, Good);
            _alive.style.width = 230;
            _top.Add(_alive);
            _speed = Text("speed", 24, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_speed);

            // 下の帯：道具の札・速さと案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = HidamariLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.paddingTop = 6;
            root.Add(_bottom);
            var buttons = new VisualElement { pickingMode = PickingMode.Ignore };
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            _bottom.Add(buttons);
            for (var i = 0; i < Tools.Length; i++)
            {
                _tools[i] = Button("tool-" + i, ToolLabel(Tools[i]), 20, PickTarget.Tool, (int)Tools[i], 124, 58);
                buttons.Add(_tools[i].Root);
            }

            var gap = new VisualElement { pickingMode = PickingMode.Ignore };
            gap.style.flexGrow = 1;
            buttons.Add(gap);
            var speeds = new[] { (GameSpeed.Stopped, "‖ 止める"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 3 倍") };
            for (var s = 0; s < speeds.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, speeds[s].Item2, 20, PickTarget.Speed, (int)speeds[s].Item1, 118, 58);
                buttons.Add(_speeds[s].Root);
            }

            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 8;
            _bottom.Add(line);
            _hint = Text("hint", 20, Muted);
            _hint.style.width = 1150;
            line.Add(_hint);
            _notice = Text("notice", 21, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // 右の札：住民と優先度表
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = HidamariLayout.TopBand;
            _side.style.bottom = HidamariLayout.BottomBand;
            _side.style.width = HidamariLayout.SidePanel;
            _side.style.backgroundColor = new Color(BandBg.r, BandBg.g, BandBg.b, 0.92f);
            _side.style.paddingLeft = 16;
            _side.style.paddingRight = 14;
            _side.style.paddingTop = 10;
            root.Add(_side);
            var tabs = new VisualElement { pickingMode = PickingMode.Ignore };
            tabs.style.flexDirection = FlexDirection.Row;
            _side.Add(tabs);
            for (var i = 0; i < _tabs.Length; i++)
            {
                _tabs[i] = Button("tab-" + i, "", 22, PickTarget.Colonist, i, 180, 44);
                tabs.Add(_tabs[i].Root);
            }

            _needs = Text("needs", 21, Light);
            _needs.style.marginTop = 6;
            _side.Add(_needs);
            _action = Text("action", 21, Accent);
            _action.style.whiteSpace = WhiteSpace.Normal;
            _side.Add(_action);
            _reason = Text("reason", 20, Light);
            _reason.style.whiteSpace = WhiteSpace.Normal;
            _side.Add(_reason);
            var candHead = Text("cand-head", 19, Muted);
            candHead.text = "前回の判断の候補（効用の高い順）";
            candHead.style.marginTop = 6;
            _side.Add(candHead);
            for (var i = 0; i < _candidates.Length; i++)
            {
                _candidates[i] = Text("cand-" + i, 18, Light);
                _side.Add(_candidates[i]);
            }

            var logHead = Text("log-head", 19, Muted);
            logHead.text = "行動の記録（新しい順）";
            logHead.style.marginTop = 6;
            _side.Add(logHead);
            for (var i = 0; i < _log.Length; i++)
            {
                _log[i] = Text("log-" + i, 17, Light);
                _side.Add(_log[i]);
            }

            var tableHead = new VisualElement { pickingMode = PickingMode.Ignore };
            tableHead.style.flexDirection = FlexDirection.Row;
            tableHead.style.marginTop = 8;
            _side.Add(tableHead);
            var corner = Text("prio-corner", 19, Muted);
            corner.text = "優先度";
            corner.style.width = 110;
            tableHead.Add(corner);
            for (var j = 0; j < Kinds.JobCount; j++)
            {
                var h = Text("prio-head-" + j, 19, Muted);
                h.text = Texts.JobName((JobKind)j);
                h.style.width = 88;
                h.style.unityTextAlign = TextAnchor.MiddleCenter;
                tableHead.Add(h);
            }

            for (var i = 0; i < ColonyConfig.ColonistCount; i++)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginTop = 3;
                _side.Add(row);
                _priorityNames[i] = Text("prio-name-" + i, 21, Light);
                _priorityNames[i].style.width = 110;
                row.Add(_priorityNames[i]);
                for (var j = 0; j < Kinds.JobCount; j++)
                {
                    var b = Button($"prio-{i}-{j}", "", 20, PickTarget.Priority, (i * Kinds.JobCount) + j, 82, 34);
                    _priorities[i, j] = b;
                    row.Add(b.Root);
                }
            }

            var prioHint = Text("prio-hint", 17, Muted);
            prioHint.text = "左クリックで 1→2→3→4→しない、右クリックで戻す。1 が最優先";
            prioHint.style.marginTop = 4;
            _side.Add(prioHint);
            _detail = Text("detail", 18, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginTop = 6;
            _side.Add(_detail);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.04f, 0.05f, 0.04f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1000;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 96, Accent);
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
            goal.text = "住民には直接命じない。設計図と区画と優先度で、暮らしを整える";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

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
            _resultDetail = Text("result-detail", 28, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _resultDetail.style.marginBottom = 14;
            resultBox.Add(_resultDetail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 440;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string DayText => _day.text;

        public string ClockText => _clock.text;

        public string StockText => _stock.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string NeedsText => _needs.text;

        public string ActionText => _action.text;

        public string ReasonText => _reason.text;

        public string DetailText => _detail.text;

        public string ResultText => _outcome.text + "\n" + _resultStars.text + "\n" + _resultDetail.text;

        public string ToolText(int i) => _tools[i].Label.text;

        public string CandidateText(int i) => _candidates[i].text;

        public string LogText(int i) => _log[i].text;

        /// <summary>優先度表のボタンの文字（テストの照合）。</summary>
        public string PriorityText(int colonist, JobKind job) => _priorities[colonist, (int)job].Label.text;

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public static string StarText(int stars) => new string('★', stars) + new string('☆', 3 - stars);

        /// <summary>Tick を 1 倍の秒（整数）にする。</summary>
        public static string Seconds(long ticks) => (ticks / ColonyConfig.TicksPerSecond).ToString(CultureInfo.InvariantCulture);

        public static string ToolLabel(ToolKind tool) => $"{(tool == ToolKind.Chop ? "C" : ((int)tool % 10).ToString(CultureInfo.InvariantCulture))} {Texts.ToolName(tool)}";

        public static string PriorityLabel(int value) => value == 0 ? "しない" : value.ToString(CultureInfo.InvariantCulture);

        public static string HowToText(ColonyRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return
                $"・住民 3 人が {rules.Days} 日を生き延びれば勝ち（1 人でも残れば勝ち、全員倒れたら負け）。住民には直接命じず、設計図・区画・伐採の印・優先度表で間接に指示します\n" +
                "・住民は空腹・休息と仕事の優先度から、効用の一番高い行動を自分で選びます。右の札で、何をなぜしているか・前回の判断の候補・行動の記録が見られます\n" +
                $"・食べ物：畑（濃い茶色の土の上）に植え、育った作物を調理台で食事にします（作物 {rules.CropsPerMeal} → 食事 1）。生の作物は飢えたときしか食べません。飢えると仕事を中断し、飢えが続くと倒れます\n" +
                $"・木材：木に伐採の印を付けると切り倒して {rules.ChopYield} 本落とします。設計図は木材を運び込んでから建てます。資材置き場・食料棚に物を集めると運ぶ距離が縮みます\n" +
                "・夜は暗く、作業が半分の速さになります。たいまつの周りは明るいままです。ベッドで眠ると地面より早く休めます。テーブルで食べると早く食べ終えます\n" +
                "・左ドラッグ：今の道具で矩形に置く（伐採は印）。右ドラッグ：矩形の設計図・区画・印を取り消す。1〜0 と C で道具、Tab で住民の札を切り替え\n" +
                "・試合は止まった状態で始まります。指示を出してから Space で動かします（止めている間も指示できます）　F1・F2：1 倍・3 倍　Esc：ドラッグの取り消し・一時停止";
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
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _side.worldBound.Contains(p);

        /// <summary>
        /// パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。
        /// 右ボタンは優先度表のボタンだけに効く（1 つ戻す）。優先度の意図には、描いた時の値を載せる（063）。
        /// </summary>
        public Intent? HitTest(Vector2 p, ColonyFlow flow, PointerButton button = PointerButton.Left)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (button == PointerButton.Left)
            {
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
            }

            if (flow.Screen != FlowScreen.Playing) { return null; }
            foreach (var b in _buttons)
            {
                if (!b.Visible || !b.Root.worldBound.Contains(p)) { continue; }
                if (b.Target == PickTarget.Priority)
                {
                    return Intent.PickPriority(b.Value / Kinds.JobCount, (JobKind)(b.Value % Kinds.JobCount), b.Shown, button, flow.PickVersion);
                }

                return button == PointerButton.Left ? Intent.Pick(b.Target, b.Value, flow.PickVersion) : null;
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, ColonyFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。版・試合・画面・マウスの下のマスが前回と同じなら書き換えない。</summary>
        public void Render(ColonyFlow flow, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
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
            Show(_side, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);
            foreach (var b in _buttons) { b.Visible = false; }

            if (screen == FlowScreen.Title)
            {
                _titleRows[ColonyFlow.TitleStart].Set("はじめる", flow.MenuCursor == ColonyFlow.TitleStart);
                _titleRows[ColonyFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == ColonyFlow.TitleHowTo);
                _titleRows[ColonyFlow.TitleQuit].Set("終了", flow.MenuCursor == ColonyFlow.TitleQuit);
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[ColonyFlow.PauseResume].Set("再開", flow.MenuCursor == ColonyFlow.PauseResume);
                _pauseRows[ColonyFlow.PauseTitle].Set("タイトルへ（この試合は残りません）", flow.MenuCursor == ColonyFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderTop(flow, run!);
            RenderSide(flow, run!, hover, screen == FlowScreen.Playing);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            RenderBottom(flow, hover);
        }

        private void RenderTop(ColonyFlow flow, ColonyRun run)
        {
            var rules = run.Rules;
            _day.text = $"{run.Day} 日目 / {rules.Days}";
            var t = run.TimeOfDay;
            _clock.text = run.IsNight ? $"夜（朝まで {Seconds(rules.DayTicks - t)} 秒）" : $"昼（夜まで {Seconds(rules.NightStart - t)} 秒）";
            _clock.style.color = run.IsNight ? new Color(0.62f, 0.72f, 1f, 1f) : Light;
            _stock.text = $"食事 {Count(run.Stock(ItemKind.Meal))}　作物 {Count(run.Stock(ItemKind.Crop))}　木材 {Count(run.Stock(ItemKind.Wood))}";
            _alive.text = $"生存 {run.AliveCount} / {run.ColonistCount}";
            _alive.style.color = run.AliveCount == run.ColonistCount ? Good : Alert;
            _speed.text = flow.Speed switch
            {
                GameSpeed.Stopped => "‖ 止めています（指示はできます）",
                GameSpeed.Fast => "▶▶ 3 倍",
                _ => "▶ 1 倍",
            };
            _speed.style.color = flow.Speed == GameSpeed.Stopped ? Light : Accent;
        }

        private void RenderSide(ColonyFlow flow, ColonyRun run, int hover, bool playing)
        {
            var rules = run.Rules;
            for (var i = 0; i < _tabs.Length; i++)
            {
                var c = run.ColonistAt(i);
                _tabs[i].Visible = playing;
                _tabs[i].On = flow.Selected == i;
                _tabs[i].Label.text = c.Alive ? c.Name : c.Name + "（倒）";
                _tabs[i].Label.style.color = (Color)HidamariStage.ColonistColors[i];
            }

            var s = run.ColonistAt(flow.Selected);
            _needs.text = $"空腹 {Texts.Percent(s.Hunger)}　休息 {Texts.Percent(s.Rest)}{(s.Hunger < rules.StarvingBelow ? "　飢餓" : s.Hunger < rules.HungryBelow ? "　空腹" : "")}{(s.Rest < rules.TiredBelow ? "　疲れ" : "")}";
            _needs.style.color = s.Hunger < rules.StarvingBelow ? Alert : Light;
            _action.text = !s.Alive ? "倒れています" : $"行動：{Texts.ActionName(s.Action)}{Where(rules.Map, s.ActionTarget)}{(s.CarryCount > 0 ? $"（{Texts.ItemName(s.CarryItem)} {s.CarryCount} を運搬中）" : "")}";
            _reason.text = "理由：" + LastStart(s);

            _sorted.Clear();
            var cands = s.LastCandidates;
            for (var i = 0; i < cands.Count; i++) { _sorted.Add(cands[i]); }
            _sorted.Sort((a, b) => b.Utility != a.Utility ? b.Utility.CompareTo(a.Utility) : a.Action.CompareTo(b.Action));
            for (var i = 0; i < _candidates.Length; i++)
            {
                if (i >= _sorted.Count)
                {
                    _candidates[i].text = i == 0 ? "（まだ判断していません）" : "";
                    continue;
                }

                var c = _sorted[i];
                _candidates[i].text = $"{(i == 0 && c.Available ? "▶ " : "　 ")}{Texts.ActionName(c.Action)}　効用 {c.Utility}{(c.Available ? "" : "　対象なし")}";
                _candidates[i].style.color = c.Available ? Light : Muted;
            }

            var log = s.Log;
            for (var i = 0; i < _log.Length; i++)
            {
                if (i >= log.Count)
                {
                    _log[i].text = "";
                    continue;
                }

                var e = log[log.Count - 1 - i];
                _log[i].text = $"{e.Tick / rules.DayTicks + 1} 日 {Seconds(e.Tick % rules.DayTicks)} 秒　{Texts.EntryText(e)}";
                _log[i].style.color = e.IsEnd && e.Reason is ReasonKind.StarvingInterrupt or ReasonKind.ExhaustedInterrupt or ReasonKind.Collapsed ? Alert : Light;
            }

            for (var i = 0; i < ColonyConfig.ColonistCount; i++)
            {
                var c = run.ColonistAt(i);
                _priorityNames[i].text = c.Name;
                _priorityNames[i].style.color = (Color)HidamariStage.ColonistColors[i];
                for (var j = 0; j < Kinds.JobCount; j++)
                {
                    var b = _priorities[i, j];
                    var v = c.PriorityOf((JobKind)j);
                    b.Visible = playing;
                    b.Shown = v;
                    b.On = v == 1;
                    b.Label.text = PriorityLabel(v);
                    b.Label.style.color = v == 0 ? Muted : Light;
                }
            }

            _detail.text = DetailOf(run, hover);
        }

        private static string Where(ColonyMap map, int cell) => map.IsCell(cell) ? $"（{map.XOf(cell)}, {map.YOf(cell)}）" : "";

        /// <summary>直近に始めた行動の理由の文（記録になければ空）。</summary>
        private static string LastStart(Colonist c)
        {
            var log = c.Log;
            for (var i = log.Count - 1; i >= 0; i--)
            {
                if (!log[i].IsEnd) { return Texts.StartText(log[i]); }
            }

            return "まだ行動を選んでいません";
        }

        /// <summary>マウスの下のマスの説明（設備・設計図・木・作物・物の山・地面）。</summary>
        public static string DetailOf(ColonyRun run, int cell)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var rules = run.Rules;
            var map = rules.Map;
            if (!map.IsCell(cell)) { return "マウスを地図に重ねると、そのマスの様子を表示します"; }
            var at = $"（{map.XOf(cell)}, {map.YOf(cell)}）";
            var parts = new List<string>();
            var kind = run.StructureAt(cell);
            if (kind != StructureKind.None)
            {
                parts.Add(run.IsBuilt(cell)
                    ? Texts.StructureName(kind)
                    : $"{Texts.StructureName(kind)}の設計図（木材 {run.DeliveredAt(cell)}/{rules.CostOf(kind)}・作業 {run.WorkAt(cell) * 100 / Math.Max(1, rules.WorkOf(kind))}%）");
                if (kind == StructureKind.Field)
                {
                    parts.Add(!run.Planted(cell) ? "未植え" : run.Ripe(cell) ? "収穫できる" : $"育成中（あと {Seconds(run.ReadyAt(cell) - run.Tick)} 秒）");
                }
            }

            if (run.TreeAt(cell)) { parts.Add(run.ChopMarked(cell) ? "木（伐採の印あり）" : "木"); }
            var (item, count) = run.PileAt(cell);
            if (item != ItemKind.None && count > 0) { parts.Add($"{Texts.ItemName(item)} {count}/{run.CapacityAt(cell)}"); }
            if (parts.Count == 0)
            {
                parts.Add(map.GroundAt(cell) switch
                {
                    Ground.Soil => "肥沃な土（畑を作れます）",
                    Ground.Rock => "岩（通れません）",
                    Ground.Water => "水（通れません）",
                    _ => "草地",
                });
            }

            if (run.IsNight) { parts.Add(run.LitByTorch(cell) ? "明るい" : "暗い（作業は半分の速さ）"); }
            return at + " " + string.Join("・", parts);
        }

        private void RenderBottom(ColonyFlow flow, int hover)
        {
            for (var i = 0; i < _tools.Length; i++)
            {
                _tools[i].Visible = true;
                _tools[i].On = flow.Tool == Tools[i];
            }

            foreach (var s in _speeds)
            {
                s.Visible = true;
                s.On = (int)flow.Speed == s.Value;
            }

            _hint.text = PreviewHint(flow, hover)
                ?? $"左ドラッグで{Texts.ToolName(flow.Tool)}{(flow.Tool == ToolKind.Chop ? "の印を付ける" : "を置く")} ／ 右ドラッグで取消 ／ 1〜0・C 道具 ／ Tab 住民 ／ Space 止める・動かす ／ Esc 一時停止";
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        /// <summary>マウスの下で離したら何が起きるか（拒否されるなら理由）。</summary>
        private static string? PreviewHint(ColonyFlow flow, int hover)
        {
            if (flow.Preview(hover) is not { } preview) { return null; }
            var what = Describe(preview.Command);
            return preview.Outcome.Accepted ? $"離すと{what}" : $"{what}ことはできません：{Texts.RejectText(preview.Outcome.Reason)}";
        }

        /// <summary>命令の説明（「畑を作る」など）。</summary>
        public static string Describe(ColonyCommand c) => c.Kind switch
        {
            CommandKind.Cancel => "囲んだ設計図・区画・印を取り消す",
            CommandKind.Chop => "囲んだ木に伐採の印を付ける",
            CommandKind.Priority => "優先度を変える",
            _ => Kinds.IsZone(c.Structure) ? $"{Texts.StructureName(c.Structure)}を作る" : $"{Texts.StructureName(c.Structure)}の設計図を置く",
        };

        private void RenderResult(ColonyFlow flow, ColonyRun run)
        {
            var won = run.Result == ColonyOutcome.Won;
            var meals = run.Stock(ItemKind.Meal);
            var crops = run.Stock(ItemKind.Crop);
            _outcome.text = won ? $"{run.Rules.Days} 日を生き延びた！" : "全員が倒れました";
            _outcome.style.color = won ? Accent : Alert;
            _resultStars.text = won ? StarText(run.Rules.StarsFor(run.AliveCount, (int)Math.Min(int.MaxValue, meals), (int)Math.Min(int.MaxValue, crops))) : StarText(0);
            var l = run.Ledger;
            var time = won ? $"生存 {run.AliveCount} / {run.ColonistCount} 人　残りの食事 {Count(meals)}・作物 {Count(crops)}" : $"{run.Day} 日目に全員が倒れました";
            _resultDetail.text = $"{time}\n建てた設備 {Count(l.Built)}　調理 {Count(l.MealsCooked)} 食　収穫 {Count(l.Harvests)} 回　伐採 {Count(l.TreesChopped)} 本\n" +
                $"★★★ は全員生存で食料（食事＋作物 {run.Rules.CropsPerMeal} つで 1 食）が {run.Rules.ThreeStarFood} 食以上";
            _resultRows[ColonyFlow.ResultAgain].Set("もう一度（新しい開拓地）", flow.MenuCursor == ColonyFlow.ResultAgain);
            _resultRows[ColonyFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == ColonyFlow.ResultTitle);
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

        /// <summary>押せるボタン（照合は worldBound）。選んでいるものは明るく描く。優先度のボタンは描いた時の値を持つ。</summary>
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

            /// <summary>優先度のボタンに描いた値。</summary>
            public int Shown { get; set; }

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
