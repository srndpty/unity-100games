#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（総距離と目標）、右の板（計画：車両・注文・作業の列・ボタン／再生：進み具合／結果：比較表と改善の推移とメニュー）、
    /// 下の帯（案内と出発できない理由）、地図の拠点の名前、タイトル・遊び方・一時停止。要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class HakobiHud
    {
        public const string Title = "はこびルート";
        public const string TitleGoal = "全ての注文を届けて、最適な総距離にどこまで近づけるか";

        public const string Subtitle = "HAKOBI ROUTE ― 注文をトラックに積んで、いちばん短い道で届ける";

        /// <summary>作業の列の札の数（注文の上限 × 2）。</summary>
        public const int JobSlots = RoutingConfig.MaxOrders * 2;

        /// <summary>作業の札の高さ。1 行に 5 個、最大 4 行で右の板に収まる。</summary>
        private const int JobHeight = 32;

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
        private readonly Label _distance;
        private readonly Label _seed;

        private readonly VisualElement _panel;
        private readonly VisualElement _planSection;
        private readonly Btn[] _vehicles = new Btn[RoutingConfig.MaxVehicles];
        private readonly Btn[] _orders = new Btn[RoutingConfig.MaxOrders];
        private readonly Label _jobsHeading;
        private readonly Btn[] _jobs = new Btn[JobSlots];
        private readonly Btn _undo;
        private readonly Btn _redo;
        private readonly Btn _removeLast;
        private readonly Btn _depart;

        private readonly VisualElement _playSection;
        private readonly Label _progress;
        private readonly Btn _skip;

        private readonly VisualElement _resultSection;
        private readonly Label _outcome;
        private readonly Btn[] _views = new Btn[4];
        private readonly Label _trace;
        private readonly Row[] _resultRows = new Row[RoutingFlow.ResultCount];

        private readonly VisualElement _bottom;
        private readonly Label _notice;
        private readonly Label _hint;

        private readonly VisualElement _labels;
        private readonly Label[] _siteLabels;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[RoutingFlow.TitleCount];
        private readonly Label _titleGoal;
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[RoutingFlow.PauseCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedLayout = -1;

        public HakobiHud(VisualElement root, Font? font, int siteCount)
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

            // 地図の拠点の名前（一番下）
            _labels = new VisualElement { name = "site-labels", pickingMode = PickingMode.Ignore };
            Fill(_labels);
            root.Add(_labels);
            _siteLabels = new Label[siteCount];
            for (var s = 0; s < siteCount; s++)
            {
                var l = Text("site-" + s, 22, new Color(0.15f, 0.16f, 0.19f, 1f));
                l.style.position = Position.Absolute;
                l.style.width = 160;
                l.style.unityTextAlign = TextAnchor.UpperCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                _siteLabels[s] = l;
                _labels.Add(l);
            }

            // 上の帯
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = HakobiLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 32, Accent);
            logo.text = Title;
            logo.style.width = 260;
            _top.Add(logo);
            _distance = Text("distance", 28, Light);
            _distance.style.flexGrow = 1;
            _top.Add(_distance);
            _seed = Text("seed", 20, Muted);
            _seed.style.width = 300;
            _seed.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_seed);

            // 右の板
            _panel = new VisualElement { name = "panel", pickingMode = PickingMode.Ignore };
            _panel.style.position = Position.Absolute;
            _panel.style.right = 0;
            _panel.style.top = HakobiLayout.TopBand;
            _panel.style.bottom = HakobiLayout.BottomBand;
            _panel.style.width = HakobiLayout.PanelWidth;
            _panel.style.backgroundColor = WindowBg;
            _panel.style.paddingLeft = 16;
            _panel.style.paddingRight = 16;
            _panel.style.paddingTop = 8;
            root.Add(_panel);

            _planSection = Section("plan");
            _panel.Add(_planSection);
            _planSection.Add(Heading("トラック（1〜3 キーで選ぶ）"));
            for (var v = 0; v < _vehicles.Length; v++)
            {
                _vehicles[v] = Button("vehicle-" + v, "", 20, PickTarget.Vehicle, v, 0, 568, 40);
                _vehicles[v].Label.style.unityTextAlign = TextAnchor.MiddleLeft;
                var swatch = new VisualElement { name = "vehicle-color-" + v, pickingMode = PickingMode.Ignore };
                swatch.style.width = 12;
                swatch.style.height = 26;
                swatch.style.marginLeft = 8;
                swatch.style.marginRight = 10;
                swatch.style.backgroundColor = HakobiStage.VehicleColors[v];
                _vehicles[v].Root.style.flexDirection = FlexDirection.Row;
                _vehicles[v].Root.style.justifyContent = Justify.FlexStart;
                _vehicles[v].Root.Insert(0, swatch);
                _vehicles[v].Root.style.marginBottom = 4;
                _planSection.Add(_vehicles[v].Root);
            }

            _planSection.Add(Heading("注文（押すと選んだトラックに 積む → 届ける を足す）"));
            for (var o = 0; o < _orders.Length; o++)
            {
                _orders[o] = Button("order-" + o, "", 18, PickTarget.Order, o, 0, 568, 28);
                _orders[o].Label.style.unityTextAlign = TextAnchor.MiddleLeft;
                _orders[o].Label.style.paddingLeft = 10;
                _orders[o].Root.style.alignItems = Align.Stretch;
                _orders[o].Root.style.marginBottom = 2;
                _planSection.Add(_orders[o].Root);
            }

            _jobsHeading = Heading("");
            _planSection.Add(_jobsHeading);
            var jobs = new VisualElement { name = "jobs", pickingMode = PickingMode.Ignore };
            jobs.style.flexDirection = FlexDirection.Row;
            jobs.style.flexWrap = Wrap.Wrap;
            jobs.style.minHeight = 2 * (JobHeight + 4);
            jobs.style.flexShrink = 0;
            _planSection.Add(jobs);
            for (var i = 0; i < _jobs.Length; i++)
            {
                _jobs[i] = Button("job-" + i, "", 16, PickTarget.Job, 0, i, 108, JobHeight);
                _jobs[i].Root.style.marginBottom = 4;
                jobs.Add(_jobs[i].Root);
            }

            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginTop = 6;
            _planSection.Add(row);
            _undo = Button("undo", "戻す", 20, PickTarget.Undo, 0, 0, 104, 46);
            row.Add(_undo.Root);
            _redo = Button("redo", "やり直す", 20, PickTarget.Redo, 0, 0, 120, 46);
            row.Add(_redo.Root);
            _removeLast = Button("remove-last", "末尾を外す", 20, PickTarget.RemoveLast, 0, 0, 140, 46);
            row.Add(_removeLast.Root);
            _depart = Button("depart", "出発 ▶", 24, PickTarget.Depart, 0, 0, 176, 46);
            row.Add(_depart.Root);

            _playSection = Section("play");
            _panel.Add(_playSection);
            _playSection.Add(Heading("配送中"));
            _progress = Text("progress", 22, Light);
            _progress.style.whiteSpace = WhiteSpace.Normal;
            _playSection.Add(_progress);
            _skip = Button("skip", "", 22, PickTarget.Skip, 0, 0, 300, 56);
            _skip.Root.style.marginTop = 16;
            _playSection.Add(_skip.Root);

            _resultSection = Section("result");
            _panel.Add(_resultSection);
            _outcome = Text("outcome", 44, Accent);
            _outcome.style.unityTextAlign = TextAnchor.MiddleCenter;
            _resultSection.Add(_outcome);
            _resultSection.Add(Heading("比べる（押すと地図に出す・Tab で切り替え）"));
            for (var k = 0; k < _views.Length; k++)
            {
                _views[k] = Button("view-" + k, "", 20, PickTarget.View, k, 0, 568, 46);
                _views[k].Label.style.unityTextAlign = TextAnchor.MiddleLeft;
                _views[k].Label.style.paddingLeft = 10;
                _views[k].Root.style.alignItems = Align.Stretch;
                _views[k].Root.style.marginBottom = 4;
                _resultSection.Add(_views[k].Root);
            }

            _resultSection.Add(Heading("最適化の改善の推移"));
            _trace = Text("trace", 18, Light);
            _trace.style.whiteSpace = WhiteSpace.Normal;
            _resultSection.Add(_trace);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 26);
                _resultSection.Add(_resultRows[i].Root);
            }

            // 下の帯
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = HakobiLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            _notice = Text("notice", 24, Alert);
            _bottom.Add(_notice);
            _hint = Text("hint", 19, Muted);
            _hint.style.marginTop = 4;
            _bottom.Add(_hint);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 0.45f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1100;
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

            _titleGoal = Text("title-goal", 24, Muted);
            _titleGoal.text = TitleGoal;
            _titleGoal.style.marginTop = 18;
            _titleGoal.style.whiteSpace = WhiteSpace.Normal;
            titleBox.Add(_titleGoal);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1560;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 25, Light);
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
                _pauseRows[i].Root.style.width = 520;
                pauseBox.Add(_pauseRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string DistanceText => _distance.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string OutcomeText => _outcome.text;

        public string ProgressText => _progress.text;

        public string VehicleText(int v) => _vehicles[v].Label.text;

        public string OrderText(int o) => _orders[o].Label.text;

        public string ViewText(int k) => _views[k].Label.text;

        public string JobText(int i) => _jobs[i].Label.text;

        public string SiteLabel(int s) => _siteLabels[s].text;

        public static string HowToText(RoutingFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            return
                "・地図には倉庫（四角）と配送先（丸）があり、道路でつながっています。赤く薄い道路は通行止めです\n" +
                "・注文は「どの倉庫から・どの配送先へ・どれだけ」。トラックは自分の倉庫を出て、作業の順に寄り、自分の倉庫へ戻ります\n" +
                "・右の札でトラックを選び（1〜3 キーでも）、注文の札を押すと、そのトラックの作業の列に「積む」、もう一度押すと「届ける」が足されます\n" +
                "・作業の札を押すとその作業を外します（積むを外すと届けるも外れます）。右クリックか Backspace で末尾を外し、Ctrl+Z / Ctrl+Y で戻す・やり直す\n" +
                "・積んでいる量は容量を、1 台の走る距離は上限を超えられません。足りなければ 2 便に分けたり、別のトラックに任せたりします\n" +
                $"・全ての注文を届ける案ができたら Enter か「出発」。総距離を最適値と比べ、+{flow.StarPercent(3)}% 以内で ★★★、+{flow.StarPercent(2)}% で ★★、+{flow.StarPercent(1)}% で ★、それより長ければ敗北です\n" +
                "・結果では、あなたの案・初期ルート（最安挿入）・最適化後（局所探索）・最適値を並べて地図で見比べられます\n" +
                "・再生中は Space で早送り、もう一度で最後まで。Esc で一時停止";
        }

        /// <summary>ボタンの画面上の範囲（テストと撮影でクリックする位置を探す）。見えていなければ空。</summary>
        public Rect ButtonBounds(PickTarget target, int value, int index = 0)
        {
            foreach (var b in _buttons)
            {
                if (b.Target == target && b.Value == value && b.Index == index && b.Visible) { return b.Root.worldBound; }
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

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付ける。</summary>
        public Intent? HitTest(Vector2 p, RoutingFlow flow, double time)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, p, flow, time);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, p, flow, time);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion, time);
                case FlowScreen.Result:
                    if (MenuHit(_resultRows, p, flow, time) is { } menu) { return menu; }
                    break;
                default:
                    break;
            }

            foreach (var b in _buttons)
            {
                if (!b.Visible || !b.Root.worldBound.Contains(p)) { continue; }
                return b.Target == PickTarget.Job ? Intent.PickJob(b.Value, b.Index, flow.PickVersion, time) : Intent.Pick(b.Target, b.Value, flow.PickVersion, time);
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, RoutingFlow flow, double time)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion, time); }
            }

            return null;
        }

        /// <summary>
        /// 今の Flow を描く。版・試合・画面・配置が前回と同じなら書き換えない。<paramref name="toPanel"/> はワールドの点のパネルの座標
        /// （拠点の名前の位置）、<paramref name="layout"/> は画面の大きさが変わったら変わる値。
        /// </summary>
        public void Render(RoutingFlow flow, Func<Vector3, Vector2?> toPanel, int layout)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (toPanel == null) { throw new ArgumentNullException(nameof(toPanel)); }
            if (flow.Version == _renderedVersion && flow.Serial == _renderedSerial && (int)flow.Screen == _renderedScreen && layout == _renderedLayout) { return; }
            _renderedVersion = flow.Version;
            _renderedSerial = flow.Serial;
            _renderedScreen = (int)flow.Screen;
            _renderedLayout = layout;

            var screen = flow.Screen;
            var round = flow.Round;
            var inGame = round != null && screen is FlowScreen.Planning or FlowScreen.Paused or FlowScreen.Playback or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_top, inGame);
            Show(_panel, inGame);
            Show(_bottom, inGame);
            Show(_labels, inGame);
            foreach (var b in _buttons) { b.Visible = false; }

            if (screen == FlowScreen.Title)
            {
                for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Set(Texts.Title(i), flow.MenuCursor == i); }

                // 盤を作れなかったら、タイトルに留まって理由を出す
                _titleGoal.text = flow.NoticeIsWarning ? flow.Notice : TitleGoal;
                _titleGoal.style.color = flow.NoticeIsWarning ? Alert : Muted;
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow); }

            if (screen == FlowScreen.Paused)
            {
                for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Set(Texts.Pause(i), flow.MenuCursor == i); }
            }

            if (!inGame) { return; }
            RenderLabels(round!, toPanel);
            _seed.text = $"注文 {round!.Orders.Count} 件　シード {flow.Seed}";

            var shown = screen == FlowScreen.Result ? flow.Shown : ShownPlan.Human;
            var planning = screen == FlowScreen.Planning || (screen == FlowScreen.Paused && flow.Playback == null);
            Show(_planSection, planning);
            Show(_playSection, screen == FlowScreen.Playback || (screen == FlowScreen.Paused && flow.Playback != null));
            Show(_resultSection, screen == FlowScreen.Result);
            var total = flow.TotalOf(shown);
            _distance.text = $"総距離 {total} km　　目標（★★★）{flow.TargetDistance} km 以下";
            _distance.style.color = flow.Evaluation!.IsComplete && total <= flow.TargetDistance ? Good : Light;

            if (planning) { RenderPlan(flow, round); }
            else if (screen == FlowScreen.Result) { RenderResult(flow); }
            else { RenderPlayback(flow, round); }
        }

        private void RenderLabels(DeliveryRound round, Func<Vector3, Vector2?> toPanel)
        {
            var map = round.Map;
            for (var s = 0; s < _siteLabels.Length; s++)
            {
                var l = _siteLabels[s];
                l.text = map.SiteName(s);
                if (toPanel(HakobiStage.NodeWorld(map, map.NodeOfSite(s))) is { } p)
                {
                    l.style.left = p.x - 80f;
                    l.style.top = p.y + 18f;
                    Show(l, true);
                }
                else
                {
                    Show(l, false);
                }
            }
        }

        private void RenderPlan(RoutingFlow flow, DeliveryRound round)
        {
            var plan = flow.Plan;
            var evaluation = flow.Evaluation!;
            for (var v = 0; v < _vehicles.Length; v++)
            {
                var exists = v < round.Vehicles.Count;
                Show(_vehicles[v].Root, exists);
                if (!exists) { continue; }
                var vehicle = round.Vehicles[v];
                var ev = evaluation.Vehicles[v];
                var peak = 0;
                foreach (var l in ev.Loads) { peak = Math.Max(peak, l); }
                _vehicles[v].Visible = true;
                _vehicles[v].On = v == flow.SelectedVehicle;
                _vehicles[v].Label.text = $"{v + 1} {Texts.Vehicle(v)}　{round.Map.SiteName(vehicle.Home)}　最大の積載 {peak}/{vehicle.Capacity}　距離 {ev.Distance}/{vehicle.Range}";
                _vehicles[v].Label.style.color = peak > vehicle.Capacity || ev.Distance > vehicle.Range ? Alert : Light;
            }

            for (var o = 0; o < _orders.Length; o++)
            {
                var exists = o < round.Orders.Count;
                Show(_orders[o].Root, exists);
                if (!exists) { continue; }
                _orders[o].Visible = true;
                var owner = plan.VehicleOf(o);
                var state = owner < 0 ? "未割り当て"
                    : plan.Contains(owner, Job.Deliver(o)) ? $"{Texts.Vehicle(owner)}：積む→届ける"
                    : $"{Texts.Vehicle(owner)}：積むだけ";
                _orders[o].Label.text = $"{Texts.Order(round, o)}　［{state}］";
                _orders[o].Label.style.color = owner < 0 ? Light : plan.Contains(owner, Job.Deliver(o)) ? Muted : Accent;
            }

            var selected = flow.SelectedVehicle;
            var route = plan.Route(selected);
            _jobsHeading.text = $"{Texts.Vehicle(selected)}の作業の順（押すと外す）";
            for (var i = 0; i < _jobs.Length; i++)
            {
                var b = _jobs[i];
                var exists = i < route.Count;
                Show(b.Root, exists);
                b.Value = selected;
                if (!exists) { continue; }
                b.Visible = true;
                var job = route[i];
                b.Label.text = $"{i + 1}. {(job.IsPickup ? "積" : "届")} {Texts.OrderNumber(job.Order)}";
                b.Label.style.color = evaluation.Vehicles[selected].Loads[i] > round.Vehicles[selected].Capacity ? Alert : Light;
            }

            _undo.Visible = true;
            _redo.Visible = true;
            _removeLast.Visible = true;
            _depart.Visible = true;
            _undo.Label.style.color = flow.CanUndo ? Light : Muted;
            _redo.Label.style.color = flow.CanRedo ? Light : Muted;
            _depart.On = evaluation.IsComplete;

            if (flow.Notice.Length > 0)
            {
                _notice.text = flow.Notice;
                _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
            }
            else if (evaluation.IsComplete)
            {
                _notice.text = "出発できます（Enter か「出発」）";
                _notice.style.color = Good;
            }
            else
            {
                var more = evaluation.Issues.Count > 1 ? $"（ほか {evaluation.Issues.Count - 1} 件）" : "";
                _notice.text = "まだ出発できません：" + Texts.Issue(round, evaluation.Issues[0]) + more;
                _notice.style.color = Alert;
            }

            _hint.text = "1〜3 トラックを選ぶ ／ 注文の札 積む・届ける ／ 作業の札・右クリック・Backspace 外す ／ Ctrl+Z 戻す ／ Enter 出発 ／ Esc 一時停止";
        }

        private void RenderPlayback(RoutingFlow flow, DeliveryRound round)
        {
            var playback = flow.Playback!;
            var sb = new StringBuilder();
            sb.Append($"届けた注文 {playback.DeliveredCount} / {round.Orders.Count} 件\n\n");
            for (var v = 0; v < round.Vehicles.Count; v++)
            {
                sb.Append($"{Texts.Vehicle(v)}　積載 {playback.Load(v)}/{round.Vehicles[v].Capacity}\n");
            }

            _progress.text = sb.ToString();
            _skip.Visible = true;
            _skip.Label.text = flow.FastForward ? "最後まで飛ばす（Space）" : "早送り（Space）";
            _notice.text = flow.Notice;
            _hint.text = "Space 早送り・もう一度で最後まで ／ Esc 一時停止";
        }

        private void RenderResult(RoutingFlow flow)
        {
            var grade = flow.HumanGrade!.Value;
            _outcome.text = grade.Lost ? "敗北" : Texts.Grade(grade);
            _outcome.style.color = grade.Lost ? Alert : Accent;
            for (var k = 0; k < _views.Length; k++)
            {
                var shown = (ShownPlan)k;
                var g = flow.GradeOf(shown);
                _views[k].Visible = true;
                _views[k].On = flow.Shown == shown;
                _views[k].Label.text = $"{Texts.Shown(shown)}　{flow.TotalOf(shown)} km　{Texts.Over(g)}　{Texts.Grade(g)}";
            }

            var sb = new StringBuilder();
            var trace = flow.Optimization!.Trace;
            for (var i = 0; i < trace.Count; i++)
            {
                if (i > 0) { sb.Append(" → "); }
                if (i >= 10)
                {
                    sb.Append($"…（全 {trace.Count} 段）→ {trace[trace.Count - 1].Total}");
                    break;
                }

                sb.Append($"{Texts.Improvement(trace[i].Kind)} {trace[i].Total}");
            }

            _trace.text = sb.ToString();
            for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Set(Texts.Result(i), flow.MenuCursor == i); }
            _notice.text = flow.NoticeIsWarning ? flow.Notice : grade.Lost
                ? $"最適値 {flow.TotalOf(ShownPlan.Exact)} km の +{flow.StarPercent(1)}% を超えました。初期ルートや最適化後の地図と見比べてみましょう"
                : $"全 {flow.Round!.Orders.Count} 件を届けました";
            _notice.style.color = flow.NoticeIsWarning || grade.Lost ? Alert : Good;
            _hint.text = "Tab 地図に出す案を替える ／ ↑↓ Enter で選ぶ";
        }

        private Btn Button(string name, string text, int size, PickTarget target, int value, int index, int width, int height)
        {
            var b = new Btn(name, text, size, target, value, index, width, height);
            _buttons.Add(b);
            return b;
        }

        private static Label Heading(string text)
        {
            var l = Text("heading", 20, Accent);
            l.text = text;
            l.style.marginTop = 6;
            l.style.marginBottom = 4;
            l.style.flexShrink = 0;
            return l;
        }

        private static VisualElement Section(string name)
        {
            var s = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            s.style.flexDirection = FlexDirection.Column;
            return s;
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

            public Btn(string name, string text, int size, PickTarget target, int value, int index, int width, int height)
            {
                Target = target;
                Value = value;
                Index = index;
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = width;
                Root.style.height = height;
                Root.style.flexShrink = 0;
                Root.style.marginLeft = 2;
                Root.style.marginRight = 2;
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

            /// <summary>意図の値（作業の札は描くたびに選んだ車両に替える）。</summary>
            public int Value { get; set; }

            public int Index { get; }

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

        /// <summary>メニューの行。選択の印と項目名を固定幅の列に分ける（032）。</summary>
        private sealed class Row
        {
            private readonly Label _cursor;
            private readonly Label _label;

            public Row(string name, int size)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.minHeight = size + 14;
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
