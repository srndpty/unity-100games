#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（時刻・速さ・時計の停止・遅れの合計）、路線の下の列車の表（状態・今の遅れ・停車の列）、
    /// 下の帯（知らせと操作の案内）、駅名と列車の札、タイトル・遊び方・一時停止・結果の窓。要素は作るときに 1 度だけ組み、
    /// 描くときの鍵（画面・試合・Tick・版・選択・速さ・知らせ・画面の大きさ）が前回と同じなら書き換えない。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class TansenHud
    {
        public const string Title = "たんせん指令";
        public const string Subtitle = "TANSEN DISPATCH ― 単線の進路を開いて、3 本の列車をダイヤどおりに走らせる";

        private static readonly Color WindowBg = new(0.08f, 0.10f, 0.14f, 0.96f);
        private static readonly Color BandBg = new(0.10f, 0.12f, 0.16f, 0.96f);
        private static readonly Color Border = new(0.95f, 0.80f, 0.40f, 1f);
        private static readonly Color Light = new(0.94f, 0.95f, 0.97f, 1f);
        private static readonly Color Muted = new(0.62f, 0.66f, 0.72f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.36f, 1f);
        private static readonly Color Good = new(0.52f, 0.92f, 0.60f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.44f, 1f);
        private static readonly Color ButtonBg = new(0.18f, 0.21f, 0.27f, 1f);
        private static readonly Color ButtonOn = new(0.44f, 0.34f, 0.12f, 1f);

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _clock;
        private readonly Btn[] _speeds = new Btn[ClockConfig.MaxSpeeds];
        private readonly Btn _halt;
        private readonly Label _delay;

        private readonly VisualElement _table;
        private readonly VisualElement[] _rows = new VisualElement[RailConfig.MaxTrains];
        private readonly Label[] _states = new Label[RailConfig.MaxTrains];
        private readonly Label[] _stops = new Label[RailConfig.MaxTrains];

        private readonly VisualElement _bottom;
        private readonly Label _notice;
        private readonly Label _hint;

        private readonly VisualElement _labels;
        private readonly Label[] _stationLabels;
        private readonly Label[] _trainTags = new Label[RailConfig.MaxTrains];

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[DispatchFlow.TitleItems];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[DispatchFlow.PauseItems];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _outcomeDetail;
        private readonly Row[] _resultRows = new Row[DispatchFlow.ResultItems];

        private (int Screen, int Match, int Tick, int Version, int Pick, int Selected, int Speed, bool Halted, int Menu, string Notice, int Layout) _rendered = (-1, -1, -1, -1, -1, -1, -1, false, -1, "", -1);

        public TansenHud(VisualElement root, Font? font, TrackLayout layout)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // 駅名と列車の札（一番下）
            _labels = new VisualElement { name = "world-labels", pickingMode = PickingMode.Ignore };
            Fill(_labels);
            root.Add(_labels);
            _stationLabels = new Label[layout.StationCount];
            for (var s = 0; s < _stationLabels.Length; s++)
            {
                var l = Text("station-" + s, 26, Light);
                l.style.position = Position.Absolute;
                l.style.width = 160;
                l.style.unityTextAlign = TextAnchor.UpperCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                _stationLabels[s] = l;
                _labels.Add(l);
            }

            for (var t = 0; t < _trainTags.Length; t++)
            {
                var l = Text("train-tag-" + t, 20, TansenStage.TrainColors[t]);
                l.style.position = Position.Absolute;
                l.style.width = 120;
                l.style.unityTextAlign = TextAnchor.LowerCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                _trainTags[t] = l;
                _labels.Add(l);
            }

            // 上の帯
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = TansenLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 30, Accent);
            logo.text = Title;
            logo.style.width = 230;
            _top.Add(logo);
            _clock = Text("clock", 28, Light);
            _clock.style.width = 420;
            _top.Add(_clock);
            for (var i = 0; i < _speeds.Length; i++)
            {
                _speeds[i] = Button("speed-" + i, "", 22, PickTarget.Speed, i, 84, 48);
                _top.Add(_speeds[i].Root);
            }

            _halt = Button("halt", "", 22, PickTarget.Halt, 0, 190, 48);
            _halt.Root.style.marginLeft = 12;
            _top.Add(_halt.Root);
            _delay = Text("delay", 26, Light);
            _delay.style.flexGrow = 1;
            _delay.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_delay);

            // 列車の表
            _table = new VisualElement { name = "table", pickingMode = PickingMode.Ignore };
            _table.style.position = Position.Absolute;
            _table.style.left = 0;
            _table.style.right = 0;
            _table.style.bottom = TansenLayout.BottomBand;
            _table.style.height = TansenLayout.TablePanel;
            _table.style.backgroundColor = WindowBg;
            _table.style.paddingLeft = 20;
            _table.style.paddingRight = 20;
            _table.style.paddingTop = 10;
            root.Add(_table);
            var heading = Text("table-heading", 20, Accent);
            heading.text = "列車　　　今の状態・今の遅れ　　　　　　　　　停車駅と発の予定（▶ 次の停車、発った駅は実際の遅れ）";
            heading.style.marginBottom = 6;
            _table.Add(heading);
            for (var t = 0; t < _rows.Length; t++)
            {
                var row = new VisualElement { name = "train-row-" + t, pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = 58;
                row.style.flexShrink = 0;
                var swatch = new VisualElement { name = "train-color-" + t, pickingMode = PickingMode.Ignore };
                swatch.style.width = 14;
                swatch.style.height = 38;
                swatch.style.marginRight = 12;
                swatch.style.flexShrink = 0;
                swatch.style.backgroundColor = TansenStage.TrainColors[t];
                row.Add(swatch);
                _states[t] = Text("train-state-" + t, 22, Light);
                _states[t].style.width = 560;
                _states[t].style.flexShrink = 0;
                row.Add(_states[t]);
                _stops[t] = Text("train-stops-" + t, 21, Light);
                _stops[t].style.flexGrow = 1;
                _stops[t].style.flexShrink = 1;
                _stops[t].style.whiteSpace = WhiteSpace.Normal;
                row.Add(_stops[t]);
                _rows[t] = row;
                _table.Add(row);
            }

            // 下の帯
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = TansenLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            _notice = Text("notice", 24, Light);
            _bottom.Add(_notice);
            _hint = Text("hint", 19, Muted);
            _hint.style.marginTop = 4;
            _bottom.Add(_hint);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1240;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 100, Accent);
            name.text = Title;
            titleBox.Add(name);
            var sub = Text("title-sub", 26, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 24;
            titleBox.Add(sub);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 36);
                _titleRows[i].Root.style.width = 420;
                titleBox.Add(_titleRows[i].Root);
            }

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1600;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 24, Light);
            _howToText.style.whiteSpace = WhiteSpace.Normal;
            _howToText.style.marginTop = 10;
            howBox.Add(_howToText);
            var howFoot = Text("howto-foot", 24, Muted);
            howFoot.text = "クリックか Enter で運行を始める（Esc でタイトルへ）";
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

            // 結果（路線と表が見えるよう、上の帯と路線の間の空きに置く）
            _result = new VisualElement { name = "result", pickingMode = PickingMode.Ignore };
            _result.style.position = Position.Absolute;
            _result.style.left = 0;
            _result.style.right = 0;
            _result.style.top = TansenLayout.TopBand + 12;
            _result.style.alignItems = Align.Center;
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1100;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 44, Accent);
            resultBox.Add(_outcome);
            _outcomeDetail = Text("outcome-detail", 22, Light);
            _outcomeDetail.style.whiteSpace = WhiteSpace.Normal;
            _outcomeDetail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _outcomeDetail.style.marginBottom = 10;
            resultBox.Add(_outcomeDetail);
            // 項目は横に並べて枠を低く保つ
            var rows = new VisualElement { name = "result-rows", pickingMode = PickingMode.Ignore };
            rows.style.flexDirection = FlexDirection.Row;
            resultBox.Add(rows);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 26);
                _resultRows[i].Root.style.marginLeft = 12;
                _resultRows[i].Root.style.marginRight = 12;
                _resultRows[i].Root.style.flexShrink = 0;
                rows.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string ClockText => _clock.text;

        public string DelayText => _delay.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string OutcomeText => _outcome.text;

        public string OutcomeDetailText => _outcomeDetail.text;

        public string StateText(int train) => _states[train].text;

        public string StopsText(int train) => _stops[train].text;

        public Label StateLabel(int train) => _states[train];

        public Label StationLabel(int station) => _stationLabels[station];

        public static string HowToText(DispatchFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var config = flow.Config;
            var clock = flow.Settings;
            var speeds = new string[clock.Speeds.Length];
            for (var i = 0; i < speeds.Length; i++) { speeds[i] = $"{i + 1} {Texts.Speed(clock.Speeds[i])}"; }
            return
                "・単線に駅が 4 つ。駅には 2 本の番線があり、ここでだけ列車どうしが行き違えます。列車は時刻表どおりに自動で走り、あなたは信号から信号への「進路」を開きます\n" +
                "・信号をクリックして始点に選び、行き先の信号（水色の輪）か線路をクリックすると、その間の閉塞を予約して信号が緑になります。進路のない信号の先へ列車は進めません\n" +
                "・他の列車がいる・予約している閉塞や、反対向きに使われている単線へは開けません（理由が下に出ます）。Shift＋クリックで「待ち」に積むと、空いたときに自動で開きます。右クリックで取り消し\n" +
                "・線路の色：赤＝列車がいる、緑＝予約済み、橙＝待ちの進路、灰＝空き。単線の上の矢印は今の向きです\n" +
                "・列車どうしが互いの行く手をふさいで動けなくなると「立ち往生」で事故（敗北）。単線の途中の信号まで入れても、先の駅が埋まっていれば進めません\n" +
                $"・全ての列車が出口へ抜けたら完走。遅れの合計で星が決まります：{Texts.StarGuide(config)}。打ち切り {Texts.Clock(config.Deadline)} を過ぎると敗北\n" +
                $"・速さ {string.Join(" / ", speeds)}、Space で時計を止める（止めている間も進路は開ける）、Esc で一時停止";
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

        /// <summary>パネルの座標の点が HUD の帯・表・窓の上か（路線のクリックにしない）。</summary>
        public bool Covers(Vector2 p, FlowScreen screen)
        {
            if (screen is FlowScreen.Title or FlowScreen.HowTo or FlowScreen.Paused) { return true; }
            if (_top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _table.worldBound.Contains(p)) { return true; }
            return screen == FlowScreen.Result;
        }

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。</summary>
        public Intent? HitTest(Vector2 p, DispatchFlow flow, double time)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, p, flow, time);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, p, flow, time);
                case FlowScreen.Result:
                    return MenuHit(_resultRows, p, flow, time);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion, time);
                default:
                    break;
            }

            foreach (var b in _buttons)
            {
                if (b.Visible && b.Root.worldBound.Contains(p)) { return Intent.Pick(b.Target, b.Value, flow.PickVersion, time); }
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, DispatchFlow flow, double time)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion, time); }
            }

            return null;
        }

        /// <summary>
        /// 今の Flow を描く。<paramref name="notice"/> は下の帯に出す知らせ（<paramref name="noticeGood"/> なら緑、そうでなければ赤）、<paramref name="toPanel"/> はワールドの点のパネルの座標、
        /// <paramref name="trainHead"/> は列車の先頭のワールドの点（線路の上にいなければ null）、<paramref name="layout"/> は画面の大きさが変わったら変わる値。
        /// </summary>
        public void Render(DispatchFlow flow, string notice, bool noticeGood, Func<Vector3, Vector2?> toPanel, Func<int, Vector3?> trainHead, int layout)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (toPanel == null) { throw new ArgumentNullException(nameof(toPanel)); }
            if (trainHead == null) { throw new ArgumentNullException(nameof(trainHead)); }
            var run = flow.Run;
            var key = ((int)flow.Screen, flow.Match, run?.Tick ?? -1, run?.Version ?? -1, flow.PickVersion, flow.SelectedSignal, flow.SpeedIndex, flow.Halted, flow.MenuIndex, (notice ?? "") + (noticeGood ? "+" : "-"), layout);
            if (key == _rendered) { return; }
            _rendered = key;

            var screen = flow.Screen;
            var inGame = run != null && screen is FlowScreen.Running or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_table, inGame);
            Show(_bottom, inGame);
            Show(_labels, true);
            foreach (var b in _buttons) { b.Visible = false; }
            RenderStations(flow.Layout, toPanel);

            if (screen == FlowScreen.Title)
            {
                for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Set(Texts.Title(i), flow.MenuIndex == i); }
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow); }
            if (screen == FlowScreen.Paused)
            {
                for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Set(Texts.Pause(i), flow.MenuIndex == i); }
            }

            for (var t = 0; t < _trainTags.Length; t++)
            {
                var tag = _trainTags[t];
                if (!inGame || t >= run!.TrainCount || trainHead(t) is not { } head || toPanel(head) is not { } p)
                {
                    Show(tag, false);
                    continue;
                }

                tag.text = Texts.Train(run, t);
                tag.style.left = p.x - 60f;
                tag.style.top = p.y - 52f;
                Show(tag, true);
            }

            _notice.text = notice ?? "";
            _notice.style.color = noticeGood ? Good : Alert;
            if (!inGame) { return; }
            RenderTop(flow, run!);
            RenderTable(run!);
            _hint.text = Hint(flow);
            if (screen == FlowScreen.Result) { RenderResult(flow, run!); }
        }

        private void RenderStations(TrackLayout layout, Func<Vector3, Vector2?> toPanel)
        {
            for (var s = 0; s < _stationLabels.Length; s++)
            {
                var l = _stationLabels[s];
                l.text = Texts.Station(layout, s);

                // 駅の 2 番線（副本線）の下の中央
                var at = StationWorld(layout, s);
                if (toPanel(at) is { } p)
                {
                    l.style.left = p.x - 80f;
                    l.style.top = p.y + 6f;
                    Show(l, true);
                }
                else
                {
                    Show(l, false);
                }
            }
        }

        /// <summary>駅名の札を置くワールドの点（駅の番線の中央の下）。</summary>
        public static Vector3 StationWorld(TrackLayout layout, int station)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var min = float.MaxValue;
            var max = float.MinValue;
            var low = 0f;
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var section = layout.SectionAt(s);
                if (section.Station != station || section.Kind != SectionKind.Platform) { continue; }
                foreach (var p in TansenStage.SectionPoints(layout, s))
                {
                    min = Mathf.Min(min, p.x);
                    max = Mathf.Max(max, p.x);
                    low = Mathf.Min(low, p.y);
                }
            }

            return new Vector3((min + max) / 2f, low - TansenStage.SignalSide - 0.1f, 0f);
        }

        private void RenderTop(DispatchFlow flow, RailRun run)
        {
            _clock.text = $"時刻 {Texts.Clock(run.Tick)}　／ 打ち切り {Texts.Clock(run.Deadline)}";
            for (var i = 0; i < _speeds.Length; i++)
            {
                var b = _speeds[i];
                var exists = i < flow.SpeedCount;
                Show(b.Root, exists);
                if (!exists) { continue; }
                b.Visible = flow.Screen == FlowScreen.Running;
                b.Label.text = Texts.Speed(flow.Settings.Speeds[i]);
                b.On = i == flow.SpeedIndex;
            }

            _halt.Visible = flow.Screen == FlowScreen.Running;
            _halt.Label.text = flow.Halted ? "▶ 時計を動かす" : "■ 時計を止める";
            _halt.On = flow.Halted;
            var total = run.TotalDelay();
            var stars = Grade.StarsFor(total, run.Config);
            // 敗北（立ち往生・打ち切り）の後は星を出さない
            var lost = run.Status is RunStatus.Deadlock or RunStatus.Timeout;
            _delay.text = $"遅れの合計 {Texts.Delay(total)}　{(lost ? "敗北" : new string('★', stars) + new string('☆', 3 - stars))}";
            _delay.style.color = lost ? Alert : stars >= 3 ? Good : stars >= 1 ? Light : Alert;
        }

        private void RenderTable(RailRun run)
        {
            for (var t = 0; t < _rows.Length; t++)
            {
                var exists = t < run.TrainCount;
                Show(_rows[t], exists);
                if (!exists) { continue; }
                var late = run.CurrentLateness(t);
                _states[t].text = $"{Texts.Train(run, t)}　{Texts.TrainState(run, t)}　{(late > 0 ? "遅れ " + Texts.Delay(late) : "")}";
                _states[t].style.color = late > 0 ? Alert : Light;
                _stops[t].text = Texts.Stops(run, t);
            }
        }

        private static string Hint(DispatchFlow flow)
        {
            if (flow.Screen == FlowScreen.Result) { return "Enter 新しい運行 ／ R 同じ運行をやり直す ／ T タイトル"; }
            if (flow.Screen == FlowScreen.Paused) { return "↑↓ Enter で選ぶ ／ Esc 続ける"; }
            if (flow.SelectedSignal >= 0)
            {
                return $"始点 {flow.Layout.SignalAt(flow.SelectedSignal).Name}：行き先の信号（水色の輪）か線路をクリック ／ Shift＋クリックで待ちに積む ／ 同じ信号か Esc で選択を外す";
            }

            return "信号をクリックして始点を選ぶ ／ 右クリックで進路・待ちを取り消す ／ 1〜3 速さ ／ Space 時計を止める ／ Esc 一時停止";
        }

        private void RenderResult(DispatchFlow flow, RailRun run)
        {
            var grade = Grade.Of(run);
            _outcome.text = grade.Won ? Texts.Grade(grade) : run.Status == RunStatus.Deadlock ? "立ち往生（事故）" : "打ち切り";
            _outcome.style.color = grade.Won ? Accent : Alert;
            _outcomeDetail.text = $"{Texts.Outcome(run)}\n遅れの合計 {Texts.Delay(grade.TotalDelay)}（{Texts.StarGuide(run.Config)}）";
            for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Set(Texts.Result(i), flow.MenuIndex == i); }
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
                Root.style.flexShrink = 0;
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

            /// <summary>この描画で押せるか（押せないボタンはクリックの照合に使わない）。</summary>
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
