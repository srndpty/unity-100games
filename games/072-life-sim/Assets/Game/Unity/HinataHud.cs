#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（時刻・残り・速さのボタン）、右の住人の札（欲求の棒・目標・今の行動と理由・指示のキューと ×）、
    /// 選んだ住人の判断の候補（効用の内訳）と行動根拠ログ、左下の案内の帯（マウスの下の家具で何が起きるか・通知）、タイトル・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、表示の版が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// キューの × は描いた時の住人とキューの番号を持ち、押した意図にその番号を載せる（059・063）。
    /// </summary>
    public sealed class HinataHud
    {
        public const string Title = "ひなたの家";
        public const string Subtitle = "HINATA HOUSE ― ふたりの 1 日を、ひと言の指示で整える";

        /// <summary>札に並べる指示の数（設定の検証で、指示の上限をこれ以下に限る）。</summary>
        public const int QueueChips = 4;

        public const int CandidateLines = 4;
        public const int LogLines = 14;

        private static readonly Color WindowBg = new(0.13f, 0.11f, 0.10f, 0.96f);
        private static readonly Color BandBg = new(0.15f, 0.12f, 0.10f, 0.95f);
        private static readonly Color CardBg = new(0.21f, 0.18f, 0.15f, 1f);
        private static readonly Color Border = new(0.98f, 0.80f, 0.42f, 1f);
        private static readonly Color Light = new(0.97f, 0.95f, 0.92f, 1f);
        private static readonly Color Muted = new(0.68f, 0.64f, 0.58f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.42f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Warn = new(1f, 0.70f, 0.32f, 1f);
        private static readonly Color Alert = new(1f, 0.48f, 0.40f, 1f);
        private static readonly Color ButtonBg = new(0.26f, 0.22f, 0.19f, 1f);
        private static readonly Color ButtonOn = new(0.50f, 0.38f, 0.16f, 1f);
        private static readonly Color MeterBg = new(0.10f, 0.09f, 0.08f, 1f);

        private static readonly (GameSpeed Speed, string Label)[] Speeds =
        {
            (GameSpeed.Stopped, "‖ 止める"), (GameSpeed.Normal, "▶ 1 倍"), (GameSpeed.Fast, "▶▶ 3 倍"), (GameSpeed.Faster, "▶▶▶ 8 倍"),
        };

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _clock;
        private readonly Label _left;
        private readonly Label _speed;
        private readonly Btn[] _speeds = new Btn[Speeds.Length];

        private readonly VisualElement _side;
        private readonly Card[] _cards = new Card[HouseMap.ResidentCount];
        private readonly Label _candHead;
        private readonly Label[] _candidates = new Label[CandidateLines];
        private readonly Label _logHead;
        private readonly Label[] _log = new Label[LogLines];

        private readonly VisualElement _bottom;
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[LifeFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[LifeFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultStars;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[LifeFlow.ResultCount];

        private int _renderedVersion = -1;
        private int _renderedSerial = -1;
        private int _renderedScreen = -1;
        private int _renderedHover = -2;

        public HinataHud(VisualElement root, Font? font)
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

            // 上の帯：時刻と速さ
            _top = Band("top");
            _top.style.top = 0;
            _top.style.right = 0;
            _top.style.height = HinataLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 32, Accent);
            logo.text = Title;
            logo.style.width = 230;
            _top.Add(logo);
            _clock = Text("clock", 40, Light);
            _clock.style.width = 130;
            _top.Add(_clock);
            _left = Text("left", 22, Muted);
            _left.style.width = 520;
            _top.Add(_left);
            _speed = Text("speed", 22, Accent);
            _speed.style.flexGrow = 1;
            _speed.style.unityTextAlign = TextAnchor.MiddleRight;
            _speed.style.marginRight = 14;
            _top.Add(_speed);
            for (var s = 0; s < Speeds.Length; s++)
            {
                _speeds[s] = Button("speed-" + s, Speeds[s].Label, 20, PickTarget.Speed, (int)Speeds[s].Speed, 128, 52);
                _top.Add(_speeds[s].Root);
            }

            // 右の札：住人ごとの札、選んだ住人の判断の候補と行動根拠ログ
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = HinataLayout.TopBand;
            _side.style.bottom = 0;
            _side.style.width = HinataLayout.SidePanel;
            _side.style.backgroundColor = new Color(BandBg.r, BandBg.g, BandBg.b, 0.94f);
            _side.style.paddingLeft = 14;
            _side.style.paddingRight = 14;
            _side.style.paddingTop = 10;
            root.Add(_side);

            // × は札の見出しより先に照合する（札の中にあるので）
            var dequeues = new List<Btn>();
            for (var i = 0; i < _cards.Length; i++)
            {
                _cards[i] = new Card(i, dequeues);
                _side.Add(_cards[i].Root);
            }

            _buttons.AddRange(dequeues);
            foreach (var c in _cards) { _buttons.Add(c.Header); }

            _candHead = Text("cand-head", 19, Muted);
            _candHead.style.marginTop = 4;
            _side.Add(_candHead);
            for (var i = 0; i < _candidates.Length; i++)
            {
                _candidates[i] = Text("cand-" + i, 17, Light);
                Clip(_candidates[i]);
                _side.Add(_candidates[i]);
            }

            _logHead = Text("log-head", 19, Muted);
            _logHead.style.marginTop = 8;
            _side.Add(_logHead);
            for (var i = 0; i < _log.Length; i++)
            {
                _log[i] = Text("log-" + i, 17, Light);
                Clip(_log[i]);
                _side.Add(_log[i]);
            }

            // 左下の帯：マウスの下の案内と通知
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.right = HinataLayout.SidePanel;
            _bottom.style.height = HinataLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            _hint = Text("hint", 21, Light);
            _bottom.Add(_hint);
            _notice = Text("notice", 21, Good);
            _notice.style.marginTop = 6;
            _bottom.Add(_notice);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.06f, 0.04f, 0.03f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1040;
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
            goal.text = "住人は自分の欲求で動く。家具をクリックして、足りない行動を予約しておく";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1640;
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
            pauseBox.style.width = 620;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                _pauseRows[i].Root.style.width = 500;
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 結果（右の札は残し、ログを読めるようにする）
            _result = Overlay("result");
            _result.style.right = HinataLayout.SidePanel;
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1120;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 60, Accent);
            resultBox.Add(_outcome);
            _resultStars = Text("result-stars", 52, Accent);
            resultBox.Add(_resultStars);
            _resultDetail = Text("result-detail", 25, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _resultDetail.style.marginBottom = 14;
            resultBox.Add(_resultDetail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 460;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string ClockText => _clock.text;

        public string LeftText => _left.text;

        public string HintText => _hint.text;

        public string NoticeText => _notice.text;

        public string ResultText => _outcome.text + "\n" + _resultStars.text + "\n" + _resultDetail.text;

        public string CandidateHead => _candHead.text;

        public string LogHead => _logHead.text;

        public string CandidateText(int i) => _candidates[i].text;

        public string LogText(int i) => _log[i].text;

        public string DoingText(int resident) => _cards[resident].Doing.text;

        public string WhyText(int resident) => _cards[resident].Why.text;

        public string NeedText(int resident, NeedKind need) => _cards[resident].NeedValues[(int)need].text;

        /// <summary>欲求の棒の長さ（札の幅に対する割合、0〜100）。</summary>
        public float NeedFill(int resident, NeedKind need) => _cards[resident].NeedFills[(int)need].style.width.value.value;

        public string GoalText(int resident, int i) => _cards[resident].Goals[i].text;

        public string QueueText(int resident, int i) => _cards[resident].ChipLabels[i].text;

        public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public static string StarText(int stars) => new string('★', stars) + new string('☆', 3 - stars);


        public static string HowToText(LifeRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var end = rules.StartMinute + rules.DayTicks;
            return
                $"・{Texts.Clock(rules.StartMinute)}〜{Texts.Clock(end)} の 1 日、アオイとユウが家で暮らします。2 人は空腹・睡眠・衛生・楽しみの欲求から、効用の一番高い行動を自分で選びます\n" +
                "・2 人にはそれぞれの目標があります（右の札）。1 日の終わりに全ての目標を達成し、欲求が 0 だった時間の合計が上限以内なら勝ち。星は目標・0 の時間・欲求の平均で 1 つずつ\n" +
                "・住人をクリック（か Tab）で選び、家具をクリックすると、その住人の指示に積みます。指示は自分の判断より優先されますが、飢えると中断して料理しに行きます\n" +
                "・家具の席は 1 人ずつ予約されます（席の輪がその住人の色）。テレビは 2 人で見られます。予約で埋まっている家具は、空くまで待つか別の行動になります\n" +
                $"・出勤の日は {Texts.Clock(rules.WorkStartMinute)} までに玄関を出て、{Texts.Clock(rules.WorkEndMinute)} まで帰りません。就寝の目標は {Texts.Clock(end)} にベッドで眠っていること\n" +
                "・右の札で、今の行動と理由・前回の判断の候補と効用の内訳・行動根拠ログが見られます（PageUp／PageDown・ホイールで古い記録へ）\n" +
                "・1 日は止まった状態で始まります。目標を見て指示を積んでから Space で動かします（止めている間も指示できます）　F1〜F3：1・3・8 倍　Delete：最後の指示を取り消す　Esc：選択を外す・一時停止";
        }

        /// <summary>ボタンの画面上の範囲（テストと撮影でクリックする位置を探す）。見えていなければ空。キューの × は <paramref name="value"/> がキューの番号。</summary>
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

        /// <summary>パネルの座標の点が HUD の上か（間取りのクリックにしない所）。</summary>
        public bool IsOverHud(Vector2 p) => _top.worldBound.Contains(p) || _bottom.worldBound.Contains(p) || _side.worldBound.Contains(p);

        /// <summary>パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, LifeFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, p, flow);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, p, flow);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion);
                case FlowScreen.Result:
                    if (MenuHit(_resultRows, p, flow) is { } menu) { return menu; }
                    break;
                default:
                    break;
            }

            if (flow.Screen is not (FlowScreen.Playing or FlowScreen.Result)) { return null; }
            foreach (var b in _buttons)
            {
                if (!b.Visible || !b.Root.worldBound.Contains(p)) { continue; }
                return b.Target == PickTarget.Dequeue
                    ? Intent.PickDequeue(b.Shown, b.Value, flow.PickVersion)
                    : Intent.Pick(b.Target, b.Value, flow.PickVersion);
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, LifeFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。版・試合・画面・マウスの下のマスが前回と同じなら書き換えない。</summary>
        public void Render(LifeFlow flow, int hover)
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
                _titleRows[LifeFlow.TitleStart].Set("はじめる", flow.MenuCursor == LifeFlow.TitleStart);
                _titleRows[LifeFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == LifeFlow.TitleHowTo);
                _titleRows[LifeFlow.TitleQuit].Set("終了", flow.MenuCursor == LifeFlow.TitleQuit);
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[LifeFlow.PauseResume].Set("再開", flow.MenuCursor == LifeFlow.PauseResume);
                _pauseRows[LifeFlow.PauseTitle].Set("タイトルへ（この 1 日は残りません）", flow.MenuCursor == LifeFlow.PauseTitle);
            }

            if (!inGame) { return; }
            var clickable = screen is FlowScreen.Playing or FlowScreen.Result;
            RenderTop(flow, run!, screen == FlowScreen.Playing);
            for (var i = 0; i < _cards.Length; i++) { _cards[i].Render(flow, run!, screen == FlowScreen.Playing, clickable); }
            RenderSelected(flow, run!);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            _hint.text = HintOf(flow, run!, hover);
            _notice.text = flow.Notice.Length > 0 ? flow.Notice : "";
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        private void RenderTop(LifeFlow flow, LifeRun run, bool playing)
        {
            var rules = run.Rules;
            var end = rules.StartMinute + rules.DayTicks;
            _clock.text = Texts.Clock(Math.Min(run.Minute, end));
            var left = end - run.Minute;
            _left.text = $"1 日の終わり（{Texts.Clock(end)}）まで {left / 60} 時間 {left % 60:00} 分";
            _speed.text = flow.Speed == GameSpeed.Stopped ? "止めています（指示はできます）" : "";
            for (var s = 0; s < _speeds.Length; s++)
            {
                _speeds[s].Visible = playing;
                Show(_speeds[s].Root, playing);
                _speeds[s].On = (int)flow.Speed == _speeds[s].Value;
            }
        }

        private void RenderSelected(LifeFlow flow, LifeRun run)
        {
            var rules = run.Rules;
            if (flow.Selected == LifeFlow.NoResident)
            {
                _candHead.text = "判断の候補";
                _candidates[0].text = "住人をクリック（か Tab）すると、その住人の判断の候補と行動根拠ログを表示します";
                _candidates[0].style.color = Muted;
                for (var i = 1; i < _candidates.Length; i++) { _candidates[i].text = ""; }
                _logHead.text = "行動根拠ログ";
                foreach (var l in _log) { l.text = ""; }
                return;
            }

            var r = run.ResidentAt(flow.Selected);
            var cands = r.LastCandidates;
            var at = LastDecisionTick(r);
            _candHead.text = $"{r.Name}の判断の候補（{(at < 0 ? "まだ判断していません" : Texts.Clock(rules.StartMinute + (int)at) + " の選び直し")}・優先の段と効用の高い順）";
            for (var i = 0; i < _candidates.Length; i++)
            {
                if (i >= cands.Count)
                {
                    _candidates[i].text = "";
                    continue;
                }

                var c = cands[i];
                var available = c.Status == CandidateStatus.Available;
                _candidates[i].text = (i == 0 && available ? "▶ " : "　 ") + Texts.CandidateLine(c);
                _candidates[i].style.color = available ? Light : Muted;
            }

            var log = r.Log;
            var skip = Math.Min(flow.LogScroll, Math.Max(0, log.Count - 1));
            var first = log.Count == 0 ? 0 : skip + 1;
            var last = Math.Min(log.Count, skip + _log.Length);
            _logHead.text = $"{r.Name}の行動根拠ログ（新しい順 {first}〜{last} / {log.Count} 件・PageUp／PageDown・ホイールで送る）";
            for (var i = 0; i < _log.Length; i++)
            {
                var k = log.Count - 1 - skip - i;
                if (k < 0)
                {
                    _log[i].text = "";
                    continue;
                }

                var e = log[k];
                _log[i].text = Texts.DecisionLine(rules, e);
                _log[i].style.color = e.IsEnd ? (e.Reason is ReasonKind.StarvingInterrupt or ReasonKind.ExhaustedInterrupt or ReasonKind.TooLate ? Alert : Muted)
                    : e.Reason is ReasonKind.Starving or ReasonKind.Exhausted ? Alert : e.Reason == ReasonKind.Queued ? Accent : Light;
            }
        }

        /// <summary>直近に行動を選んだ Tick（記録になければ −1）。</summary>
        private static long LastDecisionTick(Resident r)
        {
            var log = r.Log;
            for (var i = log.Count - 1; i >= 0; i--)
            {
                if (!log[i].IsEnd) { return log[i].Tick; }
            }

            return -1;
        }

        /// <summary>マウスの下で何が起きるか（家具なら積む指示と受付の結果、住人なら選ぶ）。何もなければ操作の案内。</summary>
        public static string HintOf(LifeFlow flow, LifeRun run, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var map = run.Rules.Map;
            if (hover >= 0 && hover < map.CellCount)
            {
                var resident = HinataLayout.ResidentAt(run, hover);
                if (resident >= 0) { return $"クリックで{run.ResidentAt(resident).Name}を選ぶ"; }
                var f = HinataStage.FurnitureUnder(map, hover);
                if (f >= 0)
                {
                    var kind = map.Furniture[f].Kind;
                    var action = Texts.ActionName(Actions.Of(kind));
                    var taken = flow.IsFurnitureTaken(f) ? "（いまは予約で埋まっています。空けば使います）" : "";
                    if (flow.Preview(f) is not { } preview) { return $"{Texts.FurnitureName(kind)}：住人を選んでからクリックすると「{action}」を指示します{taken}"; }
                    var name = run.ResidentAt(preview.Command.Resident).Name;
                    return preview.Refusal == Refusal.None
                        ? $"クリックで{name}に「{action}」を指示{taken}"
                        : $"{name}に「{action}」は指示できません：{Texts.RejectText(preview.Refusal)}";
                }
            }

            return flow.Selected == LifeFlow.NoResident
                ? "住人をクリックして選ぶ ／ Tab 住人 ／ Space 止める・動かす ／ F1〜F3 速さ ／ Esc 一時停止"
                : $"{run.ResidentAt(flow.Selected).Name}を選んでいます：家具をクリックで指示を積む ／ Delete 最後の指示を取り消す ／ Esc 選択を外す";
        }

        private void RenderResult(LifeFlow flow, LifeRun run)
        {
            var rules = run.Rules;
            var won = run.Outcome == DayOutcome.Won;
            _outcome.text = Texts.OutcomeText(run);
            _outcome.style.color = won ? Accent : Alert;
            _resultStars.text = StarText(run.Stars);
            var sb = new StringBuilder();
            for (var i = 0; i < run.ResidentCount; i++)
            {
                var r = run.ResidentAt(i);
                sb.Append(r.Name).Append('：');
                for (var g = 0; g < r.Goals.Count; g++)
                {
                    if (g > 0) { sb.Append('　'); }
                    var goal = r.Goals[g];
                    sb.Append(Texts.GoalText(goal)).Append(r.IsGoalMet(goal) ? " ✓" : " ✗");
                }

                sb.Append('\n');
            }

            var zero = run.ZeroTicksTotal;
            sb.Append($"欲求が 0 だった時間 {Count(zero)} 分（上限 {Count(rules.ZeroLimit)} 分）{(zero <= rules.ZeroLimit ? " ✓" : " ✗")}　");
            sb.Append($"欲求の平均 {Texts.Percent(rules, run.NeedAverage)}（★ は {Texts.Percent(rules, rules.ThreeStarAverage)} 以上）{(run.NeedAverage >= rules.ThreeStarAverage ? " ✓" : " ✗")}\n");
            sb.Append("★ は「全ての目標」「0 の時間が上限以内」「欲求の平均」で 1 つずつ。勝ちは目標と 0 の時間の 2 つ");
            _resultDetail.text = sb.ToString();
            _resultRows[LifeFlow.ResultAgain].Set("もう一度（新しい 1 日）", flow.MenuCursor == LifeFlow.ResultAgain);
            _resultRows[LifeFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == LifeFlow.ResultTitle);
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
            l.style.paddingTop = 0;
            l.style.paddingBottom = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        /// <summary>1 行に収め、はみ出しは省略記号にする。</summary>
        private static void Clip(Label l)
        {
            l.style.overflow = Overflow.Hidden;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.textOverflow = TextOverflow.Ellipsis;
        }

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 20;
            b.style.paddingRight = 14;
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

        private static VisualElement RowBox(string name)
        {
            var r = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }

        private static Color NeedColor(LifeRules rules, NeedKind need, int value) =>
            value == 0 || (need == NeedKind.Hunger && value < rules.StarvingBelow) ? Alert : value < rules.LowBelow ? Warn : value >= rules.ContentAbove ? Good : Light;

        /// <summary>住人 1 人の札：見出し（押すと選ぶ）・今の行動・直近の判断の理由・欲求の棒・目標・指示のキュー（× で取り消し）。</summary>
        private sealed class Card
        {
            private readonly int _id;
            private readonly Label _queueEmpty;
            private readonly VisualElement[] _chips = new VisualElement[QueueChips];
            private readonly Btn[] _remove = new Btn[QueueChips];

            public Card(int id, List<Btn> dequeues)
            {
                _id = id;
                var color = (Color)HinataStage.ResidentColors[id % HinataStage.ResidentColors.Length];
                Root = new VisualElement { name = "card-" + id, pickingMode = PickingMode.Ignore };
                Root.style.backgroundColor = CardBg;
                Root.style.paddingLeft = 10;
                Root.style.paddingRight = 10;
                Root.style.paddingTop = 8;
                Root.style.paddingBottom = 8;
                Root.style.marginBottom = 8;
                Frame(Root, Muted, 2, 8);

                var head = RowBox("card-head-" + id);
                Root.Add(head);
                Header = new Btn("card-name-" + id, "", 24, PickTarget.Resident, id, 150, 40);
                Header.Label.style.color = color;
                head.Add(Header.Root);
                Doing = Text("card-doing-" + id, 19, Light);
                Doing.style.marginLeft = 10;
                Doing.style.flexGrow = 1;
                Doing.style.flexShrink = 1;
                Doing.style.whiteSpace = WhiteSpace.Normal;
                head.Add(Doing);

                Why = Text("card-why-" + id, 17, Muted);
                Why.style.marginTop = 4;
                Clip(Why);
                Root.Add(Why);

                for (var row = 0; row < 2; row++)
                {
                    var line = RowBox($"card-needs-{id}-{row}");
                    line.style.marginTop = 4;
                    Root.Add(line);
                    for (var k = 0; k < 2; k++)
                    {
                        var n = (row * 2) + k;
                        var label = Text($"need-name-{id}-{n}", 18, Muted);
                        label.text = Texts.NeedName((NeedKind)n);
                        label.style.width = 64;
                        line.Add(label);
                        var back = new VisualElement { name = $"need-bar-{id}-{n}", pickingMode = PickingMode.Ignore };
                        back.style.width = 170;
                        back.style.height = 14;
                        back.style.backgroundColor = MeterBg;
                        line.Add(back);
                        NeedFills[n] = new VisualElement { name = $"need-fill-{id}-{n}", pickingMode = PickingMode.Ignore };
                        NeedFills[n].style.height = 14;
                        back.Add(NeedFills[n]);
                        NeedValues[n] = Text($"need-value-{id}-{n}", 18, Light);
                        NeedValues[n].style.width = 70;
                        NeedValues[n].style.unityTextAlign = TextAnchor.MiddleRight;
                        NeedValues[n].style.marginRight = 16;
                        line.Add(NeedValues[n]);
                    }
                }

                var goals = RowBox("card-goals-" + id);
                goals.style.marginTop = 4;
                Root.Add(goals);
                var goalHead = Text("goal-head-" + id, 18, Muted);
                goalHead.text = "目標";
                goalHead.style.width = 52;
                goals.Add(goalHead);
                for (var g = 0; g < Goals.Length; g++)
                {
                    Goals[g] = Text($"goal-{id}-{g}", 18, Light);
                    Goals[g].style.marginRight = 16;
                    goals.Add(Goals[g]);
                }

                var queue = RowBox("card-queue-" + id);
                queue.style.marginTop = 4;
                queue.style.minHeight = 34;
                Root.Add(queue);
                var queueHead = Text("queue-head-" + id, 18, Muted);
                queueHead.text = "指示";
                queueHead.style.width = 52;
                queue.Add(queueHead);
                for (var k = 0; k < QueueChips; k++)
                {
                    var chip = RowBox($"chip-{id}-{k}");
                    chip.style.backgroundColor = ButtonBg;
                    chip.style.marginRight = 8;
                    chip.style.paddingLeft = 8;
                    Frame(chip, Muted, 1, 6);
                    queue.Add(chip);
                    _chips[k] = chip;
                    ChipLabels[k] = Text($"chip-label-{id}-{k}", 18, Light);
                    chip.Add(ChipLabels[k]);
                    _remove[k] = new Btn($"chip-x-{id}-{k}", "×", 20, PickTarget.Dequeue, -1, 34, 30);
                    _remove[k].Shown = id;
                    _remove[k].Root.style.marginLeft = 6;
                    _remove[k].Root.style.marginRight = 0;
                    chip.Add(_remove[k].Root);
                    dequeues.Add(_remove[k]);
                }

                _queueEmpty = Text("queue-empty-" + id, 18, Muted);
                queue.Add(_queueEmpty);
            }

            public VisualElement Root { get; }

            public Btn Header { get; }

            public Label Doing { get; }

            public Label Why { get; }

            public VisualElement[] NeedFills { get; } = new VisualElement[Kinds.NeedCount];

            public Label[] NeedValues { get; } = new Label[Kinds.NeedCount];

            public Label[] Goals { get; } = new Label[LifeConfig.MaxGoalsPerResident];

            public Label[] ChipLabels { get; } = new Label[QueueChips];

            public void Render(LifeFlow flow, LifeRun run, bool playing, bool clickable)
            {
                var rules = run.Rules;
                var r = run.ResidentAt(_id);
                var selected = flow.Selected == _id;
                Frame(Root, selected ? Border : Muted, 2, 8);
                Header.Visible = clickable;
                Header.On = selected;
                Header.Label.text = r.Name;
                Doing.text = Texts.DoingText(rules, r);
                Doing.style.color = r.HasActivity && r.ActionReason is ReasonKind.Starving or ReasonKind.Exhausted ? Alert : Light;
                Why.text = LastStart(rules, r);

                for (var n = 0; n < Kinds.NeedCount; n++)
                {
                    var need = (NeedKind)n;
                    var v = r.Need(need);
                    var color = NeedColor(rules, need, v);
                    NeedFills[n].style.width = Length.Percent(v * 100f / rules.NeedMax);
                    NeedFills[n].style.backgroundColor = color;
                    NeedValues[n].text = Texts.Percent(rules, v);
                    NeedValues[n].style.color = color;
                }

                for (var g = 0; g < Goals.Length; g++)
                {
                    if (g >= r.Goals.Count)
                    {
                        Goals[g].text = "";
                        continue;
                    }

                    var goal = r.Goals[g];
                    var settled = r.IsGoalMet(goal) && (!goal.IsFinalState || run.Finished);
                    Goals[g].text = GoalShort(goal) + " " + Texts.GoalProgress(r, goal, run.Finished);
                    Goals[g].style.color = settled ? Good : Light;
                }

                var queue = r.Queue;
                for (var k = 0; k < QueueChips; k++)
                {
                    var shown = k < queue.Count;
                    Show(_chips[k], shown);
                    _remove[k].Visible = shown && playing;
                    Show(_remove[k].Root, playing);
                    if (!shown) { continue; }
                    var e = queue[k];
                    _remove[k].Value = e.Id;
                    var running = r.ActionQueueEntry == e.Id;
                    ChipLabels[k].text = $"{k + 1} {Texts.FurnitureName(rules.Map.Furniture[e.Furniture].Kind)}{(running ? "（実行中）" : "")}";
                    ChipLabels[k].style.color = running ? Accent : Light;
                }

                _queueEmpty.text = queue.Count > 0 ? "" : selected && playing ? "なし（家具をクリックで積む）" : "なし";
            }

            private static string GoalShort(GoalSpec goal) => goal.Kind switch
            {
                GoalKind.Cook => "料理",
                GoalKind.Read => "読書",
                GoalKind.Work => "出勤",
                _ => "就寝",
            };

            /// <summary>直近に選んだ行動の根拠（行動根拠ログの 1 行）。</summary>
            private static string LastStart(LifeRules rules, Resident r)
            {
                var log = r.Log;
                for (var i = log.Count - 1; i >= 0; i--)
                {
                    if (!log[i].IsEnd) { return "根拠：" + Texts.DecisionLine(rules, log[i]); }
                }

                return "根拠：まだ行動を選んでいません";
            }
        }

        /// <summary>押せるボタン（照合は worldBound）。選んでいるものは明るく描く。キューの × は描いた時の番号を持つ。</summary>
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

            /// <summary>押した意図の値（キューの × は描いた時のキューの番号）。</summary>
            public int Value { get; set; }

            /// <summary>キューの × の住人。</summary>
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
