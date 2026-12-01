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
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日付・資金・人口・速さ）、右のパネル（需要の棒・電力・月報・マスの情報・推移のグラフ）、
    /// 下の帯（道具・速さ・重ね表示のボタンと案内）、タイトル・遊び方・一時停止・結果。要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class AkariHud
    {
        public const string Title = "あかり町";
        public const string Subtitle = "AKARI TOWN ― 道路と電気で、まちに灯りをともす";

        private static readonly Color WindowBg = new(0.08f, 0.10f, 0.16f, 0.96f);
        private static readonly Color BandBg = new(0.06f, 0.07f, 0.11f, 0.96f);
        private static readonly Color Border = new(0.98f, 0.80f, 0.36f, 1f);
        private static readonly Color Light = new(0.95f, 0.96f, 1f, 1f);
        private static readonly Color Muted = new(0.66f, 0.70f, 0.80f, 1f);
        private static readonly Color Accent = new(1f, 0.84f, 0.36f, 1f);
        private static readonly Color Good = new(0.56f, 0.92f, 0.56f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.44f, 1f);
        private static readonly Color ButtonBg = new(0.17f, 0.20f, 0.30f, 1f);
        private static readonly Color ButtonOn = new(0.48f, 0.36f, 0.10f, 1f);
        private static readonly Color BarBg = new(0.14f, 0.16f, 0.22f, 1f);

        /// <summary>住宅・商業・工業の色（区画の色と同じ）。</summary>
        public static readonly Color[] ZoneColors = { new(0.45f, 0.86f, 0.45f, 1f), new(0.45f, 0.70f, 1f, 1f), new(1f, 0.78f, 0.30f, 1f) };

        private static readonly string[] ZoneNames = { "住宅", "商業", "工業" };

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _date;
        private readonly Label _funds;
        private readonly Label _population;
        private readonly Label _speed;

        private readonly VisualElement _panel;
        private readonly DemandBar[] _demand = new DemandBar[Zones.Count];
        private readonly Label _power;
        private readonly Label _report;
        private readonly Label _warning;
        private readonly Label _hover;
        private readonly HistoryGraph _populationGraph;
        private readonly HistoryGraph _demandGraph;

        private readonly VisualElement _bottom;
        private readonly Btn[] _tools = new Btn[7];
        private readonly Btn[] _speeds = new Btn[3];
        private readonly Btn _overlay;
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[CityFlow.TitleCount];
        private readonly Label _goal;
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[CityFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _stars;
        private readonly Label _detail;
        private readonly HistoryGraph _resultGraph;
        private readonly Row[] _resultRows = new Row[CityFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;
        private int _graphMonths = -1;
        private int _graphSerial = -1;

        public AkariHud(VisualElement root, Font? font)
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
            _top.style.height = AkariLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 34, Accent);
            logo.text = Title;
            logo.style.width = 200;
            _top.Add(logo);
            _date = Text("date", 28, Light);
            _date.style.width = 360;
            _top.Add(_date);
            _funds = Text("funds", 28, Light);
            _funds.style.width = 520;
            _top.Add(_funds);
            _population = Text("population", 28, Light);
            _population.style.width = 400;
            _top.Add(_population);
            _speed = Text("speed", 28, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_speed);

            // 右のパネル
            _panel = new VisualElement { name = "panel", pickingMode = PickingMode.Ignore };
            _panel.style.position = Position.Absolute;
            _panel.style.right = 0;
            _panel.style.top = AkariLayout.TopBand;
            _panel.style.bottom = AkariLayout.BottomBand;
            _panel.style.width = AkariLayout.RightPanel;
            _panel.style.backgroundColor = new Color(0.07f, 0.08f, 0.12f, 0.94f);
            _panel.style.paddingLeft = 20;
            _panel.style.paddingRight = 20;
            _panel.style.paddingTop = 12;
            root.Add(_panel);
            _panel.Add(Heading("需要（右へ伸びるほど求められている）"));
            for (var k = 0; k < Zones.Count; k++)
            {
                _demand[k] = new DemandBar(ZoneNames[k], ZoneColors[k]);
                _panel.Add(_demand[k].Root);
            }

            _power = Text("power", 22, Light);
            _power.style.marginTop = 10;
            _panel.Add(_power);
            _report = Text("report", 22, Light);
            _report.style.whiteSpace = WhiteSpace.Normal;
            _panel.Add(_report);
            _warning = Text("warning", 22, Alert);
            _warning.style.whiteSpace = WhiteSpace.Normal;
            _panel.Add(_warning);
            _panel.Add(Heading("人口（黄）と税収（白）の推移"));
            _populationGraph = new HistoryGraph("population-graph", 150);
            _panel.Add(_populationGraph);
            _panel.Add(Heading("需要の推移（緑 住宅・青 商業・橙 工業）"));
            _demandGraph = new HistoryGraph("demand-graph", 110);
            _panel.Add(_demandGraph);
            _hover = Text("hover", 21, Muted);
            _hover.style.whiteSpace = WhiteSpace.Normal;
            _hover.style.marginTop = 8;
            _panel.Add(_hover);

            // 下の帯：道具・速さ・重ね表示と案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = AkariLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.paddingTop = 6;
            root.Add(_bottom);
            var buttons = new VisualElement { pickingMode = PickingMode.Ignore };
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            _bottom.Add(buttons);
            for (var t = 0; t < _tools.Length; t++)
            {
                var tool = (BuildTool)t;
                _tools[t] = Button("tool-" + t, "", 19, PickTarget.Tool, t, 168, 66);
                buttons.Add(_tools[t].Root);
                _tools[t].Label.text = $"{KeyOf(tool)} {CityFlow.ToolName(tool)}";
            }

            var gap = new VisualElement { pickingMode = PickingMode.Ignore };
            gap.style.width = 24;
            buttons.Add(gap);
            var speeds = new[] { (GameSpeed.Stopped, "‖ 止める"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 3 倍") };
            for (var s = 0; s < speeds.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, speeds[s].Item2, 20, PickTarget.Speed, (int)speeds[s].Item1, 120, 66);
                buttons.Add(_speeds[s].Root);
            }

            _overlay = Button("overlay", "P 電力表示", 20, PickTarget.Overlay, 0, 150, 66);
            buttons.Add(_overlay.Root);
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 6;
            _bottom.Add(line);
            _hint = Text("hint", 20, Muted);
            _hint.style.width = 1080;
            line.Add(_hint);
            _notice = Text("notice", 22, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.02f, 0.03f, 0.06f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 980;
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

            _goal = Text("title-goal", 24, Muted);
            _goal.style.marginTop = 18;
            titleBox.Add(_goal);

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
            pauseBox.style.width = 560;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                _pauseRows[i].Root.style.width = 420;
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1180;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 64, Accent);
            resultBox.Add(_outcome);
            _stars = Text("stars", 48, Accent);
            resultBox.Add(_stars);
            _detail = Text("detail", 28, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detail.style.marginBottom = 10;
            resultBox.Add(_detail);
            _resultGraph = new HistoryGraph("result-graph", 200);
            _resultGraph.style.width = 1000;
            _resultGraph.style.marginBottom = 14;
            resultBox.Add(_resultGraph);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 420;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string DateText => _date.text;

        public string FundsText => _funds.text;

        public string PopulationText => _population.text;

        public string NoticeText => _notice.text;

        public string PowerText => _power.text;

        public string ReportText => _report.text;

        public string HoverText => _hover.text;

        public string ResultText => _outcome.text + "\n" + _stars.text + "\n" + _detail.text;

        public string WarningText => _warning.text;

        /// <summary>推移のグラフに描いている月の数（テストの照合）。</summary>
        public int GraphPoints => _populationGraph.Points;

        public static string Money(long amount) => (amount < 0 ? "−" : "") + Math.Abs(amount).ToString("N0", CultureInfo.InvariantCulture) + " 円";

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public static string DateOf(int month) => $"{(month / 12) + 1} 年 {(month % 12) + 1} 月";

        public static string KeyOf(BuildTool tool) => tool == BuildTool.Bulldoze ? "0" : ((int)tool + 1).ToString(CultureInfo.InvariantCulture);

        public static string HowToText(CityRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return
                $"・左端の入口（外へ続く道路）から道路（1）をつなぎ、住宅（3）・商業（4）・工業（5）の区画を左ドラッグで塗ります。道路・電線は L 字、区画は四角に塗れます\n" +
                $"・発電所（6）を建てると電気が届きます。電気は発電所・電線（2）・区画どうしが隣り合っていれば伝わります。道路だけでは伝わりません\n" +
                $"・発電所 1 基で灯せる区画は {rules.PlantCapacity} まで。足りないと発電所から遠い区画から停電します。電気の届かない区画は決して育ちません\n" +
                $"・住宅は道路で {rules.CommuteDistance} マス以内に働き口（商業・工業）が、商業は客（住宅）が要ります。育たない区画には理由の印が出ます（⚡停電・道路なし・通勤）\n" +
                "・右の需要の棒が伸びている種類を増やすと、月ごとに建物が育ちます。窓が灯っていれば通電しています。外の景気で需要は勝手に動きます\n" +
                $"・お金が足りない建設はできません（撤去 1 マス {rules.BulldozeCost} 円）。維持費で資金が {rules.BankruptMonths} か月続けて負になると破産です\n" +
                "・P 電力の重ね表示 ／ Space 時間を止める ／ F1・F2 1 倍・3 倍 ／ 右クリック ドラッグの取り消し ／ Esc 一時停止\n" +
                $"・{rules.Months / 12} 年（{rules.Months} か月）以内に人口 {Count(rules.GoalPopulation)} 人で勝ち。早いほど星が増えます（星 3：{rules.ThreeStarMonth} か月目まで、星 2：{rules.TwoStarMonth} か月目まで）";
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

        /// <summary>パネルの座標の点が HUD の上か（試合の画面で、マップのドラッグを始めない所）。</summary>
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _panel.worldBound.Contains(p);

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, CityFlow flow)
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

        private static Intent? MenuHit(Row[] rows, Vector2 p, CityFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。<paramref name="hover"/> はマウスの下のマス。版・試合・画面・マスが前回と同じなら書き換えない。</summary>
        public void Render(CityFlow flow, Vec2i? hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var hoverKey = hover is { } h ? CityRules.Index(h.X, h.Y) : -1;
            if (flow.Version == _renderedVersion && flow.Serial == _renderedSerial && (int)flow.Screen == _renderedScreen && hoverKey == _renderedHover) { return; }
            _renderedVersion = flow.Version;
            _renderedSerial = flow.Serial;
            _renderedScreen = (int)flow.Screen;
            _renderedHover = hoverKey;

            var screen = flow.Screen;
            var run = flow.Run;
            var inGame = run != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_panel, inGame && screen != FlowScreen.Result);
            Show(_bottom, inGame && screen != FlowScreen.Result);
            foreach (var b in _buttons) { b.Visible = false; }

            if (screen == FlowScreen.Title)
            {
                _titleRows[CityFlow.TitleStart].Set("はじめる", flow.MenuCursor == CityFlow.TitleStart);
                _titleRows[CityFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == CityFlow.TitleHowTo);
                _titleRows[CityFlow.TitleQuit].Set("終了", flow.MenuCursor == CityFlow.TitleQuit);
                _goal.text = $"目標：{flow.Rules.Months / 12} 年以内に人口 {Count(flow.Rules.GoalPopulation)} 人";
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[CityFlow.PauseResume].Set("再開", flow.MenuCursor == CityFlow.PauseResume);
                _pauseRows[CityFlow.PauseTitle].Set("タイトルへ（この町は残りません）", flow.MenuCursor == CityFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderTop(flow, run!);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            RenderPanel(flow.Serial, run!, hover);
            RenderBottom(flow);
        }

        private void RenderTop(CityFlow flow, CityRun run)
        {
            _date.text = $"{DateOf(run.Month)}（{run.Month + 1} / {run.Rules.Months} か月）";
            var last = run.History.Count > 0 ? run.History[run.History.Count - 1] : (MonthReport?)null;
            var change = last is { } r ? r.FundsEnd - r.FundsStart : 0;
            _funds.text = $"資金 {Money(run.Funds)}" + (last != null ? $"（先月 {(change >= 0 ? "+" : "")}{Money(change)}）" : "");
            _funds.style.color = run.Funds < 0 ? Alert : Light;
            _population.text = $"人口 {Count(run.Population)} / {Count(run.Rules.GoalPopulation)} 人";
            _population.style.color = run.Population >= run.Rules.GoalPopulation ? Good : Light;
            _speed.text = flow.Speed switch
            {
                GameSpeed.Stopped => "‖ 止めています",
                GameSpeed.Fast => "▶▶ 3 倍",
                _ => "▶ 1 倍",
            };
        }

        private void RenderPanel(int serial, CityRun run, Vec2i? hover)
        {
            for (var k = 0; k < Zones.Count; k++) { _demand[k].Set(run.Demand(k)); }
            var conn = run.Connectivity;
            _power.text = $"電力：通電 {conn.PoweredZones} / {conn.Zones} 区画（容量 {conn.Capacity}、発電所 {conn.Plants} 基）";
            _power.style.color = conn.ShortZones > 0 || conn.PoweredZones < conn.Zones ? Alert : Light;
            if (run.History.Count > 0)
            {
                var r = run.History[run.History.Count - 1];
                _report.text = $"先月：税収 {Money(r.Tax)} − 維持費 {Money(r.Upkeep)} − 建設 {Money(r.Construction)}\n仕事 {Count(run.Jobs)}　景気 {(r.Economy >= 0 ? "+" : "")}{r.Economy}";
            }
            else
            {
                _report.text = $"月の維持費 {Money(run.Upkeep)}　今月の建設 {Money(run.Construction)}";
            }

            _warning.text = run.NegativeMonths > 0
                ? $"資金が負です。あと {run.Rules.BankruptMonths - run.NegativeMonths} か月で破産します"
                : conn.ShortZones > 0 ? $"発電所が足りません（{conn.ShortZones} 区画が停電）" : "";
            _hover.text = hover is { } h ? Describe(run, h) : "マスにマウスを乗せると、育たない理由が分かります";
            if (_graphMonths != run.History.Count || _graphSerial != serial * 2)
            {
                _graphMonths = run.History.Count;
                _graphSerial = serial * 2;
                SetGraphs(run, _populationGraph, _demandGraph);
            }
        }

        private void RenderBottom(CityFlow flow)
        {
            for (var t = 0; t < _tools.Length; t++)
            {
                _tools[t].Visible = true;
                _tools[t].On = flow.Tool == (BuildTool)t;
            }

            foreach (var s in _speeds)
            {
                s.Visible = true;
                s.On = (int)flow.Speed == s.Value;
            }

            _overlay.Visible = true;
            _overlay.On = flow.PowerOverlay;
            var tool = flow.Tool;
            var cost = tool == BuildTool.Plant ? $"{Money(flow.Rules.PlantCost)} / 基" : $"{Money(flow.Rules.CostOf(tool))} / マス";
            _hint.text = $"{CityFlow.ToolName(tool)}（{cost}）：左ドラッグで{(tool is BuildTool.Road or BuildTool.Line ? "線" : tool == BuildTool.Plant ? "置く（2 × 2）" : "四角")} ／ 右クリック 取り消し ／ Space 止める ／ Esc 一時停止";
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        private void RenderResult(CityFlow flow, CityRun run)
        {
            _outcome.text = run.Result switch
            {
                CityOutcome.Won => "目標達成！",
                CityOutcome.Bankrupt => "破産",
                _ => "期限切れ",
            };
            _outcome.style.color = run.Result == CityOutcome.Won ? Accent : Alert;
            _stars.text = new string('★', run.Stars) + new string('☆', 3 - run.Stars);
            _detail.text = run.Result switch
            {
                CityOutcome.Won => $"{DateOf(run.WinMonth - 1)}（{run.WinMonth} か月目）に人口 {Count(run.Population)} 人",
                CityOutcome.Bankrupt => $"{run.Month} か月目に破産（人口 {Count(run.Population)} 人）",
                _ => $"{run.Month} か月で人口 {Count(run.Population)} 人（目標 {Count(run.Rules.GoalPopulation)} 人）",
            } + $"\n資金 {Money(run.Funds)}　区画 {run.Connectivity.Zones}　発電所 {run.Connectivity.Plants} 基";
            if (_graphMonths != run.History.Count || _graphSerial != (flow.Serial * 2) + 1)
            {
                _graphMonths = run.History.Count;
                _graphSerial = (flow.Serial * 2) + 1;
                SetGraphs(run, _resultGraph, null, withTax: false);
            }

            _resultRows[CityFlow.ResultAgain].Set("もう一度（新しい町）", flow.MenuCursor == CityFlow.ResultAgain);
            _resultRows[CityFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == CityFlow.ResultTitle);
        }

        private static void SetGraphs(CityRun run, HistoryGraph population, HistoryGraph? demand, bool withTax = true)
        {
            var months = run.Rules.Months;
            var n = run.History.Count;
            var pop = new float[n];
            var tax = new float[n];
            var r = new float[n];
            var c = new float[n];
            var i = new float[n];
            var maxTax = 1f;
            for (var m = 0; m < n; m++)
            {
                var h = run.History[m];
                pop[m] = h.PopulationEnd;
                tax[m] = h.Tax;
                maxTax = Mathf.Max(maxTax, h.Tax);
                r[m] = h.Residential;
                c[m] = h.Commercial;
                i[m] = h.Industrial;
            }

            var top = Mathf.Max(run.Rules.GoalPopulation, MaxOf(pop)) * 1.05f;
            var series = withTax ? new[] { (Scale(tax, top / (maxTax * 1.05f)), Light), (pop, Accent) } : new[] { (pop, Accent) };
            population.Set(months, 0f, top, run.Rules.GoalPopulation, series);
            demand?.Set(months, -CityConfig.MaxDemand, CityConfig.MaxDemand, 0f, new[] { (r, ZoneColors[0]), (c, ZoneColors[1]), (i, ZoneColors[2]) });
        }

        private static float MaxOf(float[] v)
        {
            var m = 0f;
            foreach (var x in v) { m = Mathf.Max(m, x); }
            return m;
        }

        private static float[] Scale(float[] v, float k)
        {
            var o = new float[v.Length];
            for (var j = 0; j < v.Length; j++) { o[j] = v[j] * k; }
            return o;
        }

        /// <summary>マスの説明（育たない理由が分かるように）。</summary>
        public static string Describe(CityRun run, Vec2i cell)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var i = CityRules.Index(cell.X, cell.Y);
            var t = run.Tile(i);
            var conn = run.Connectivity;
            var head = $"({cell.X}, {cell.Y}) ";
            if (run.Rules.GroundAt(i) == Ground.Water) { return head + "川（建てられない）"; }
            if (i == run.Rules.Entrance) { return head + "外へつながる道路の入口"; }
            string Mark(bool ok) => ok ? "○" : "×";
            switch (t.Facility)
            {
                case Facility.None: return head + "空き地";
                case Facility.Road: return head + $"道路（入口と{(conn.RoadLinked(i) ? "つながっています" : "つながっていません")}）";
                case Facility.Line: return head + $"電線（電気が{(conn.PowerDistance(i) != Connectivity.Unreached ? "来ています" : "来ていません")}）";
                case Facility.RoadLine: return head + $"電線つき道路（入口と{(conn.RoadLinked(i) ? "つながっています" : "つながっていません")}）";
                case Facility.Plant: return head + $"発電所（区画 {run.Rules.PlantCapacity} まで）";
                default:
                    var kind = Zones.KindOf(t.Facility);
                    var amount = kind == Zones.Residential ? $"住人 {run.Rules.Residents(t.Level)}" : $"仕事 {run.Rules.Jobs(t.Level)}";
                    var reach = kind == Zones.Residential ? "働き口" : kind == Zones.Commercial ? "客" : "外への道";
                    return head + $"{ZoneNames[kind]} 段階 {t.Level}（{amount}）\n電気 {Mark(conn.Powered(i))}　道路 {Mark(conn.RoadAccess(i))}　{reach} {Mark(conn.Reach(i))}　→ {(conn.CanGrow(i) ? "育ちます" : "育ちません")}";
            }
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

        /// <summary>需要の棒：中央が 0、右へ正・左へ負（−1000〜1000）。</summary>
        private sealed class DemandBar
        {
            private readonly VisualElement _fill;
            private readonly Label _value;
            private readonly Color _color;

            public DemandBar(string name, Color color)
            {
                _color = color;
                Root = new VisualElement { pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.height = 34;
                var label = Text("demand-label", 22, color);
                label.text = name;
                label.style.width = 70;
                Root.Add(label);
                var track = new VisualElement { pickingMode = PickingMode.Ignore };
                track.style.width = 380;
                track.style.height = 20;
                track.style.backgroundColor = BarBg;
                Root.Add(track);
                var mid = new VisualElement { pickingMode = PickingMode.Ignore };
                mid.style.position = Position.Absolute;
                mid.style.left = Length.Percent(50);
                mid.style.width = 2;
                mid.style.top = 0;
                mid.style.bottom = 0;
                mid.style.backgroundColor = Muted;
                track.Add(mid);
                _fill = new VisualElement { pickingMode = PickingMode.Ignore };
                _fill.style.position = Position.Absolute;
                _fill.style.top = 2;
                _fill.style.bottom = 2;
                track.Add(_fill);
                _value = Text("demand-value", 20, Light);
                _value.style.width = 90;
                _value.style.unityTextAlign = TextAnchor.MiddleRight;
                Root.Add(_value);
            }

            public VisualElement Root { get; }

            public void Set(int demand)
            {
                var half = Mathf.Clamp(Mathf.Abs(demand) / (float)CityConfig.MaxDemand, 0f, 1f) * 50f;
                _fill.style.width = Length.Percent(half);
                _fill.style.left = Length.Percent(demand >= 0 ? 50f : 50f - half);
                _fill.style.backgroundColor = demand >= 0 ? _color : Alert;
                _value.text = (demand > 0 ? "+" : demand < 0 ? "−" : "") + Math.Abs(demand).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>月ごとの推移の折れ線（横は期限までの月、縦は <c>min</c>〜<c>max</c>）。目安の線（目標・0）を点線で描く。</summary>
        private sealed class HistoryGraph : VisualElement
        {
            private (float[] Values, Color Color)[] _series = Array.Empty<(float[], Color)>();
            private int _months = 1;
            private float _min;
            private float _max = 1f;
            private float _guide;

            public HistoryGraph(string name, float height)
            {
                this.name = name;
                pickingMode = PickingMode.Ignore;
                style.height = height;
                style.backgroundColor = BarBg;
                generateVisualContent += Draw;
            }

            public int Points => _series.Length == 0 ? 0 : _series[0].Values.Length;

            public void Set(int months, float min, float max, float guide, (float[] Values, Color Color)[] series)
            {
                _months = Mathf.Max(1, months);
                _min = min;
                _max = max > min ? max : min + 1f;
                _guide = guide;
                _series = series;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext ctx)
            {
                var r = contentRect;
                if (r.width <= 0 || r.height <= 0) { return; }
                var p = ctx.painter2D;
                float X(int m) => r.xMin + (r.width * (m + 1) / _months);
                float Y(float v) => r.yMax - (r.height * Mathf.Clamp01((v - _min) / (_max - _min)));

                p.strokeColor = Muted;
                p.lineWidth = 1f;
                var gy = Y(_guide);
                for (var x = r.xMin; x < r.xMax; x += 12f)
                {
                    p.BeginPath();
                    p.MoveTo(new Vector2(x, gy));
                    p.LineTo(new Vector2(Mathf.Min(x + 6f, r.xMax), gy));
                    p.Stroke();
                }

                foreach (var (values, color) in _series)
                {
                    if (values.Length == 0) { continue; }
                    p.strokeColor = color;
                    p.lineWidth = 2.5f;
                    p.BeginPath();
                    p.MoveTo(new Vector2(r.xMin, Y(values[0])));
                    for (var m = 0; m < values.Length; m++) { p.LineTo(new Vector2(X(m), Y(values[m]))); }
                    p.Stroke();
                }
            }
        }
    }
}
