#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;
using Terrain = Game.Core.Terrain;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（納品の数・残り時間・星・速さ）、下の帯（道具の札・向き・速さのボタンと案内）、
    /// 右の表（工程ごとの台数・稼働率・処理量・能力とボトルネック、マウスの下の建物の中身）、タイトル・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class KuroganeHud
    {
        public const string Title = "くろがね工房";

        /// <summary>工程の数（採掘の鉄・銅、精錬の鉄・銅、組立）。</summary>
        public const int StageCount = 5;
        public const string Subtitle = "KUROGANE WORKS ― 鉱石を板に、板を製品に";

        private static readonly Color WindowBg = new(0.10f, 0.11f, 0.13f, 0.96f);
        private static readonly Color BandBg = new(0.12f, 0.13f, 0.15f, 0.95f);
        private static readonly Color Border = new(0.95f, 0.62f, 0.25f, 1f);
        private static readonly Color Light = new(0.96f, 0.96f, 0.97f, 1f);
        private static readonly Color Muted = new(0.66f, 0.68f, 0.72f, 1f);
        private static readonly Color Accent = new(1f, 0.70f, 0.32f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.42f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.21f, 0.25f, 1f);
        private static readonly Color ButtonOn = new(0.46f, 0.30f, 0.12f, 1f);

        private static readonly BuildingKind[] Tools = { BuildingKind.Belt, BuildingKind.Splitter, BuildingKind.Miner, BuildingKind.Smelter, BuildingKind.Assembler };

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _delivered;
        private readonly Label _time;
        private readonly Label _stars;
        private readonly Label _speed;

        private readonly VisualElement _bottom;
        private readonly Btn[] _tools = new Btn[Tools.Length];
        private readonly Label _dir;
        private readonly Btn[] _speeds = new Btn[3];
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _side;
        private readonly Label _window;
        private readonly StageRow[] _rows = new StageRow[StageCount];
        private readonly Label _bottleneck;
        private readonly Label _detail;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[FactoryFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[FactoryFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultStars;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[FactoryFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;

        public KuroganeHud(VisualElement root, Font? font)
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
            _top.style.height = KuroganeLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 34, Accent);
            logo.text = Title;
            logo.style.width = 250;
            _top.Add(logo);
            _delivered = Text("delivered", 30, Light);
            _delivered.style.width = 280;
            _top.Add(_delivered);
            _time = Text("time", 28, Light);
            _time.style.width = 300;
            _top.Add(_time);
            _stars = Text("stars", 24, Accent);
            _stars.style.width = 640;
            _top.Add(_stars);
            _speed = Text("speed", 26, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_speed);

            // 下の帯：道具の札・向き・速さと案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = KuroganeLayout.BottomBand;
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
                _tools[i] = Button("tool-" + i, "", 22, PickTarget.Tool, (int)Tools[i], 210, 62);
                buttons.Add(_tools[i].Root);
            }

            _dir = Text("dir", 24, Light);
            _dir.style.marginLeft = 16;
            _dir.style.width = 260;
            buttons.Add(_dir);
            var gap = new VisualElement { pickingMode = PickingMode.Ignore };
            gap.style.flexGrow = 1;
            buttons.Add(gap);
            var speeds = new[] { (GameSpeed.Stopped, "‖ 止める"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 3 倍") };
            for (var s = 0; s < speeds.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, speeds[s].Item2, 22, PickTarget.Speed, (int)speeds[s].Item1, 130, 62);
                buttons.Add(_speeds[s].Root);
            }

            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 8;
            _bottom.Add(line);
            _hint = Text("hint", 20, Muted);
            _hint.style.width = 1200;
            line.Add(_hint);
            _notice = Text("notice", 22, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // 右の表：工程ごとの計測とボトルネック、マウスの下の建物
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = KuroganeLayout.TopBand;
            _side.style.bottom = KuroganeLayout.BottomBand;
            _side.style.width = KuroganeLayout.SidePanel;
            _side.style.backgroundColor = new Color(BandBg.r, BandBg.g, BandBg.b, 0.9f);
            _side.style.paddingLeft = 18;
            _side.style.paddingRight = 14;
            _side.style.paddingTop = 12;
            root.Add(_side);
            _window = Text("window", 24, Accent);
            _side.Add(_window);
            var header = new StageRow("header", Muted);
            header.Set("工程", "台", "稼働", "処理", "能力");
            _side.Add(header.Root);
            for (var i = 0; i < _rows.Length; i++)
            {
                _rows[i] = new StageRow("stage-" + i, Light);
                _side.Add(_rows[i].Root);
            }

            var unit = Text("unit", 17, Muted);
            unit.text = "処理・能力は製品に換算した個/分。稼働は直近の窓の割合";
            unit.style.whiteSpace = WhiteSpace.Normal;
            unit.style.marginTop = 4;
            _side.Add(unit);
            _bottleneck = Text("bottleneck", 22, Accent);
            _bottleneck.style.whiteSpace = WhiteSpace.Normal;
            _bottleneck.style.marginTop = 12;
            _side.Add(_bottleneck);
            _detail = Text("detail", 21, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginTop = 16;
            _side.Add(_detail);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.04f, 0.05f, 0.06f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1000;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 100, Accent);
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
            goal.text = "採掘・精錬・組立をコンベヤでつなぎ、制限時間内に製品を納品する";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1560;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 24, Light);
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

        public string DeliveredText => _delivered.text;

        public string TimeText => _time.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string BottleneckText => _bottleneck.text;

        public string DetailText => _detail.text;

        public string ResultText => _outcome.text + "\n" + _resultStars.text + "\n" + _resultDetail.text;

        public string ToolText(int i) => _tools[i].Label.text;

        /// <summary>工程の行の文字（工程・台・稼働・処理・能力をタブで区切る。テストの照合）。</summary>
        public string StageText(Stage stage) => _rows[(int)stage].Text;

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public static string StarText(int stars) => new string('★', stars) + new string('☆', 3 - stars);

        /// <summary>Tick を 1 倍の秒（小数 1 桁）にする。</summary>
        public static string Seconds(long ticks) => (ticks / (double)FactoryConfig.TicksPerSecond).ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>10 倍の値を小数 1 桁にする。</summary>
        public static string Tenths(long x10) => (x10 / 10).ToString(CultureInfo.InvariantCulture) + "." + (x10 % 10).ToString(CultureInfo.InvariantCulture);

        public static string Arrow(Dir dir) => dir switch
        {
            Dir.Up => "↑",
            Dir.Right => "→",
            Dir.Down => "↓",
            _ => "←",
        };

        public static string HowToText(FactoryRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return
                $"・採掘機（鉱床の上）が鉱石を掘り、精錬炉が鉱石 1 つを板 1 枚に、組立機が鉄板 {rules.IronPerProduct} ＋ 銅板 {rules.CopperPerProduct} を製品 1 個にします。製品を中央の納品口へ運びます\n" +
                "・機械は向きの方向（出口）へ渡し、出口以外の隣から受け取ります。コンベヤは向きへ運び、分岐は後ろから受け取って左右へ交互に出します。受け取れない物は消えずに待ちます\n" +
                "・左ドラッグ：コンベヤは L 字に並べます（長い方の向きが先）。他の道具は離したマスに置きます。右ドラッグ：囲んだ建物を撤去（上の物は回収）。1〜5 で道具、R で向きを回します\n" +
                $"・採掘機・精錬炉・組立機は {rules.MaxMiners}・{rules.MaxSmelters}・{rules.MaxAssemblers} 台まで。機械の左上の点は 緑＝稼働・黄＝原料待ち・赤＝出力詰まり、下の棒は作りかけの進みです\n" +
                "・右の表は工程ごとの台数・稼働率・処理量・能力です。橙の枠と ◀ がボトルネック（一番忙しい工程のうち能力が一番小さい所）。Tab でコンベヤの滞留と機械の状態を色で重ねます\n" +
                $"・{Count(rules.Target)} 個を {Seconds(rules.TimeLimit)} 秒以内に納品すると勝ち。早いほど星が増えます（★★★ {Seconds(rules.ThreeStarTicks)} 秒・★★ {Seconds(rules.TwoStarTicks)} 秒以内）。時間は工場が動いた分だけ数えます\n" +
                "・試合は止まった状態で始まります。組んでから Space で動かします（止めている間も建設・撤去できます）　F1・F2：1 倍・3 倍　Esc：ドラッグの取り消し・一時停止";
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

        /// <summary>パネルの座標の点が HUD の上か（試合の画面で、建設のドラッグを始めない・離すと取り消す所）。</summary>
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _side.worldBound.Contains(p);

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, FactoryFlow flow)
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

        private static Intent? MenuHit(Row[] rows, Vector2 p, FactoryFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。版・試合・画面・マウスの下のマスが前回と同じなら書き換えない。</summary>
        public void Render(FactoryFlow flow, int hover, FactoryReport? report)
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
                _titleRows[FactoryFlow.TitleStart].Set("はじめる", flow.MenuCursor == FactoryFlow.TitleStart);
                _titleRows[FactoryFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == FactoryFlow.TitleHowTo);
                _titleRows[FactoryFlow.TitleQuit].Set("終了", flow.MenuCursor == FactoryFlow.TitleQuit);
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[FactoryFlow.PauseResume].Set("再開", flow.MenuCursor == FactoryFlow.PauseResume);
                _pauseRows[FactoryFlow.PauseTitle].Set("タイトルへ（この試合は残りません）", flow.MenuCursor == FactoryFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderTop(flow, run!);
            RenderSide(run!, hover, report);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            RenderBottom(flow, run!, hover);
        }

        private void RenderTop(FactoryFlow flow, FactoryRun run)
        {
            var rules = run.Rules;
            _delivered.text = $"納品 {Count(run.Delivered)} / {Count(rules.Target)}";
            var left = Math.Max(0, rules.TimeLimit - run.Ticks);
            _time.text = $"残り {Seconds(left)} 秒";
            _time.style.color = left <= rules.TimeLimit / 5 ? Alert : Light;
            _stars.text = run.Result == FactoryOutcome.Won
                ? StarText(run.Stars)
                : run.Ticks <= rules.ThreeStarTicks
                    ? $"★★★ は {Seconds(rules.ThreeStarTicks)} 秒まで（あと {Seconds(rules.ThreeStarTicks - run.Ticks)} 秒）"
                    : run.Ticks <= rules.TwoStarTicks
                        ? $"★★ は {Seconds(rules.TwoStarTicks)} 秒まで（あと {Seconds(rules.TwoStarTicks - run.Ticks)} 秒）"
                        : "★ は制限時間まで";
            _speed.text = flow.Speed switch
            {
                GameSpeed.Stopped => "‖ 止めています（建設はできます）",
                GameSpeed.Fast => "▶▶ 3 倍",
                _ => "▶ 1 倍",
            };
            _speed.style.color = flow.Speed == GameSpeed.Stopped ? Light : Accent;
        }

        private void RenderSide(FactoryRun run, int hover, FactoryReport? report)
        {
            _window.text = $"工程（直近 {Seconds(Math.Min(run.Ticks, run.Rules.MeterWindow))} 秒）";
            if (report == null)
            {
                foreach (var r in _rows) { r.Set("", "", "", "", ""); }
                _bottleneck.text = "";
            }
            else
            {
                for (var i = 0; i < _rows.Length; i++)
                {
                    var s = report.Stages[i];
                    var isBottleneck = report.Bottleneck == s.Stage;
                    _rows[i].Set(
                        (isBottleneck ? "◀ " : "") + FactoryFlow.StageName(s.Stage),
                        s.Machines.ToString(CultureInfo.InvariantCulture),
                        s.Machines == 0 ? "-" : $"{s.Percent(s.Working)}%",
                        Tenths(s.PerMinuteX10),
                        s.Machines == 0 ? "-" : Tenths(s.CapacityPerMinuteX10));
                    _rows[i].Color(isBottleneck ? Accent : Light);
                }

                _bottleneck.text = DescribeBottleneck(report);
            }

            _detail.text = DetailOf(run, hover);
        }

        /// <summary>
        /// ボトルネックの説明。能力の不足は「可能性」として出し、台数を足せば直るとは断定しない。どの工程もあまり動いていないときは
        /// 工程を名指しせず、つなぎ方を確かめるよう案内する。
        /// </summary>
        public static string DescribeBottleneck(FactoryReport report)
        {
            if (report == null) { throw new ArgumentNullException(nameof(report)); }
            return report.Reason switch
            {
                BottleneckReason.Missing when report.Bottleneck is { } s => $"ボトルネック：{FactoryFlow.StageName(s)}（機械がありません）",
                BottleneckReason.CapacityLimited when report.Bottleneck is { } s
                    => $"ボトルネック：{FactoryFlow.StageName(s)}（よく動く工程のうち能力が一番小さい。台数が足りない可能性があります）",
                BottleneckReason.FlowLimited => "ボトルネック：特定できません（どの工程も半分以上止まっています。コンベヤのつなぎ方・向き・出口を確かめてください）",
                _ => "ボトルネック：動かすと計測が始まります（Space）",
            };
        }

        /// <summary>マウスの下のマスの説明（建物と中身、なければ地形）。</summary>
        public static string DetailOf(FactoryRun run, int cell)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var map = run.Rules.Map;
            if (!map.IsCell(cell)) { return "マウスを建物に重ねると中身を表示します"; }
            var at = $"（{map.XOf(cell)}, {map.YOf(cell)}）";
            var b = run.BuildingAt(cell);
            if (b == null)
            {
                return map.TerrainAt(cell) switch
                {
                    Terrain.IronOre => $"鉄鉱石の鉱床 {at}：採掘機を置けます",
                    Terrain.CopperOre => $"銅鉱石の鉱床 {at}：採掘機を置けます",
                    Terrain.Wall => $"壁 {at}：何も置けません",
                    Terrain.Delivery => $"納品口 {at}：製品だけを受け取ります",
                    _ => $"床 {at}",
                };
            }

            var head = $"{FactoryFlow.KindName(b.Kind)}（{Arrow(b.Dir)}）{at}";
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    return $"{head}\n物 {b.BeltItems.Count} 個　滞留 {b.Stall * 100 / Building.StallScale}%";
                case BuildingKind.Splitter:
                    return $"{head}\n{(b.Held is { } held ? FactoryFlow.ItemName(held.Kind) + "を持っています" : "空")}　次は{(b.NextSide == 0 ? "左" : "右")}";
                default:
                    break;
            }

            var status = b.Status switch
            {
                MachineStatus.Working => "稼働中",
                MachineStatus.Blocked => "出力詰まり",
                _ => "原料待ち",
            };
            var stage = run.StageOf(b);
            var making = b.Making is { } m && stage is { } st ? $"{FactoryFlow.ItemName(m)} {b.Progress}/{run.DurationOf(st)}" : "なし";
            var samples = Math.Max(1, b.Samples);
            var text = $"{head}\n{status}　作りかけ：{making}";
            if (b.Kind != BuildingKind.Miner) { text += $"\n入力：{Stock(b.InputA)}{(b.Kind == BuildingKind.Assembler ? "　" + Stock(b.InputB) : "")}"; }
            text += $"\n出力：{Stock(b.Output)}";
            text += $"\n稼働 {b.CountOf(MachineStatus.Working) * 100 / samples}%・原料待ち {b.CountOf(MachineStatus.Starved) * 100 / samples}%・詰まり {b.CountOf(MachineStatus.Blocked) * 100 / samples}%";
            return text;
        }

        private static string Stock(IReadOnlyList<Item> items) =>
            items.Count == 0 ? "空" : $"{FactoryFlow.ItemName(items[0].Kind)} {items.Count}";

        private void RenderBottom(FactoryFlow flow, FactoryRun run, int hover)
        {
            for (var i = 0; i < _tools.Length; i++)
            {
                var kind = Tools[i];
                var limit = run.Rules.LimitOf(kind);
                _tools[i].Visible = true;
                _tools[i].On = flow.Tool == kind;
                _tools[i].Label.text = limit == int.MaxValue
                    ? $"{i + 1} {FactoryFlow.KindName(kind)}"
                    : $"{i + 1} {FactoryFlow.KindName(kind)} {run.CountOf(kind)}/{limit}";
            }

            _dir.text = $"向き {Arrow(flow.PlaceDir)}（R）　重ね表示 {(flow.Overlay ? "入" : "切")}（Tab）";
            foreach (var s in _speeds)
            {
                s.Visible = true;
                s.On = (int)flow.Speed == s.Value;
            }

            _hint.text = PreviewHint(flow, hover) ?? (flow.Tool == BuildingKind.Belt
                ? "左ドラッグでコンベヤを L 字に並べる ／ 右ドラッグで撤去 ／ 1〜5 道具 ／ R 向き ／ Space 止める・動かす ／ Esc 一時停止"
                : $"左クリックで{FactoryFlow.KindName(flow.Tool)}を置く（出口は{Arrow(flow.PlaceDir)}）／ 右ドラッグで撤去 ／ 1〜5 道具 ／ R 向き ／ Space 止める・動かす");
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        /// <summary>マウスの下で離したら何が起きるか（拒否されるなら理由）。</summary>
        private static string? PreviewHint(FactoryFlow flow, int hover)
        {
            if (flow.Preview(hover) is not { } preview) { return null; }
            var what = Describe(preview.Command);
            return preview.Outcome.Accepted ? $"離すと{what}" : $"{what}ことはできません：{FactoryFlow.RejectText(preview.Outcome.Reason)}";
        }

        /// <summary>命令の説明（「コンベヤを並べる」など）。</summary>
        public static string Describe(FactoryCommand c) => c.Kind switch
        {
            CommandKind.Remove => "囲んだ建物を撤去する",
            CommandKind.PlaceBelts => "コンベヤを並べる",
            _ => $"{FactoryFlow.KindName(c.Building)}を{Arrow(c.Dir)}向きに置く",
        };

        private void RenderResult(FactoryFlow flow, FactoryRun run)
        {
            var won = run.Result == FactoryOutcome.Won;
            _outcome.text = won ? $"製品 {Count(run.Rules.Target)} 個を納品！" : "時間切れ";
            _outcome.style.color = won ? Accent : Alert;
            _resultStars.text = StarText(run.Stars);
            var time = won ? $"かかった時間 {Seconds(run.WonAt)} 秒（{Count(run.WonAt)} Tick）" : $"納品 {Count(run.Delivered)} / {Count(run.Rules.Target)} 個";
            _resultDetail.text = $"{time}\n組立 {Count(run.Ledger.AssemblyStarts)} 回　建設と撤去 {Count(run.Edits)} 回";
            _resultRows[FactoryFlow.ResultAgain].Set("もう一度（最初から）", flow.MenuCursor == FactoryFlow.ResultAgain);
            _resultRows[FactoryFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == FactoryFlow.ResultTitle);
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

        /// <summary>工程の表の 1 行（固定幅の列）。</summary>
        private sealed class StageRow
        {
            private static readonly int[] Widths = { 170, 46, 76, 76, 76 };
            private readonly Label[] _cells = new Label[Widths.Length];

            public StageRow(string name, Color color)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.marginTop = 4;
                for (var i = 0; i < _cells.Length; i++)
                {
                    _cells[i] = Text($"{name}-{i}", 22, color);
                    _cells[i].style.width = Widths[i];
                    _cells[i].style.unityTextAlign = i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                    Root.Add(_cells[i]);
                }
            }

            public VisualElement Root { get; }

            public string Text => string.Join("\t", Array.ConvertAll(_cells, c => c.text));

            public void Set(string stage, string machines, string busy, string rate, string capacity)
            {
                _cells[0].text = stage;
                _cells[1].text = machines;
                _cells[2].text = busy;
                _cells[3].text = rate;
                _cells[4].text = capacity;
            }

            public void Color(Color color)
            {
                foreach (var c in _cells) { c.style.color = color; }
            }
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
