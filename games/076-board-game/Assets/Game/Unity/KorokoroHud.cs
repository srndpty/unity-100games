#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（ラウンド・手番の順・早送り）、右のプレイヤーの表（手番の順にコイン・周回・状態）と
    /// サイコロの種類の選択、下の帯（知らせと操作の案内）、盤のマスの札、タイトル・遊び方・手番の順の発表・一時停止・結果の窓。
    /// 要素は作るときに 1 度だけ組み、描くときの鍵（画面・受付の版・試合・写しの版・選んだサイコロ・早送り・メニュー・知らせ・画面の大きさ）が前回と同じなら書き換えない。
    /// 操作はキーだけなので、要素はクリックを受けない。
    /// </summary>
    public sealed class KorokoroHud
    {
        public const string Subtitle = "KOROKORO SUGOROKU ― サイコロを選んで振り、10 ラウンドでコインを集める";

        private static readonly Color WindowBg = new(0.08f, 0.10f, 0.14f, 0.96f);
        private static readonly Color BandBg = new(0.10f, 0.12f, 0.16f, 0.96f);
        private static readonly Color Border = new(0.95f, 0.80f, 0.40f, 1f);
        private static readonly Color Light = new(0.94f, 0.95f, 0.97f, 1f);
        private static readonly Color Muted = new(0.62f, 0.66f, 0.72f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.36f, 1f);
        private static readonly Color Good = new(0.52f, 0.92f, 0.60f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.44f, 1f);
        private static readonly Color BoxBg = new(0.18f, 0.21f, 0.27f, 1f);
        private static readonly Color BoxOn = new(0.44f, 0.34f, 0.12f, 1f);
        private static readonly Color RowLit = new(0.36f, 0.30f, 0.12f, 1f);
        private static readonly Color TagDark = new(0.12f, 0.13f, 0.16f, 1f);

        private readonly VisualElement _top;
        private readonly Label _round;
        private readonly Label _order;
        private readonly Label _fast;

        private readonly VisualElement _side;
        private readonly VisualElement[] _rows = new VisualElement[PartyConfig.Players];
        private readonly VisualElement[] _swatches = new VisualElement[PartyConfig.Players];
        private readonly Label[] _names = new Label[PartyConfig.Players];
        private readonly Label[] _coins = new Label[PartyConfig.Players];
        private readonly Label[] _laps = new Label[PartyConfig.Players];
        private readonly Label[] _states = new Label[PartyConfig.Players];
        private readonly int[] _rowSeat = { 0, 1, 2, 3 };
        private readonly VisualElement[] _dieBoxes = new VisualElement[2];
        private readonly Label _dieNote;

        private readonly VisualElement _bottom;
        private readonly Label _notice;
        private readonly Label _hint;

        private readonly VisualElement _labels;
        private readonly Label[] _squareTags;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[PartyFlow.TitleItems];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _orderBox;
        private readonly Label _orderText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[PartyFlow.PauseItems];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label[] _standings = new Label[PartyConfig.Players];
        private readonly Row[] _resultRows = new Row[PartyFlow.ResultItems];

        private (int Screen, int Input, int Match, int View, int Die, bool Fast, int Menu, string Notice, int Layout) _rendered = (-1, -1, -1, -1, -1, false, -1, "", -1);

        public KorokoroHud(VisualElement root, Font? font, BoardLayout board)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // マスの札（一番下）
            _labels = new VisualElement { name = "square-tags", pickingMode = PickingMode.Ignore };
            Fill(_labels);
            root.Add(_labels);
            _squareTags = new Label[board.Count];
            for (var s = 0; s < _squareTags.Length; s++)
            {
                var kind = board.KindAt(s);
                var l = Text("square-tag-" + s, 19, kind == SquareKind.Start ? TagDark : Light);
                l.style.position = Position.Absolute;
                l.style.width = 120;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                l.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                _squareTags[s] = l;
                _labels.Add(l);
            }

            // 上の帯
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = KorokoroLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 30, Accent);
            logo.text = Texts.Title;
            logo.style.width = 230;
            _top.Add(logo);
            _round = Text("round", 28, Light);
            _round.style.width = 260;
            _top.Add(_round);
            _order = Text("order", 24, Light);
            _order.style.flexGrow = 1;
            _top.Add(_order);
            _fast = Text("fast", 24, Accent);
            _fast.style.width = 200;
            _fast.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_fast);

            // 右のプレイヤーの表とサイコロ
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.width = KorokoroLayout.SidePanel;
            _side.style.top = KorokoroLayout.TopBand;
            _side.style.bottom = KorokoroLayout.BottomBand;
            _side.style.backgroundColor = WindowBg;
            _side.style.paddingLeft = 20;
            _side.style.paddingRight = 20;
            _side.style.paddingTop = 16;
            root.Add(_side);
            var heading = Text("players-heading", 22, Accent);
            heading.text = "プレイヤー（手番の順）";
            heading.style.marginBottom = 8;
            _side.Add(heading);
            for (var r = 0; r < _rows.Length; r++)
            {
                var row = new VisualElement { name = "player-row-" + r, pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = 64;
                row.style.paddingLeft = 8;
                row.style.marginBottom = 4;
                row.style.flexShrink = 0;
                Round(row, 8);
                var swatch = new VisualElement { name = "player-color-" + r, pickingMode = PickingMode.Ignore };
                swatch.style.width = 30;
                swatch.style.height = 30;
                swatch.style.marginRight = 12;
                swatch.style.flexShrink = 0;
                Round(swatch, 15);
                row.Add(swatch);
                _swatches[r] = swatch;
                _names[r] = Text("player-name-" + r, 26, Light);
                _names[r].style.width = 120;
                _names[r].style.flexShrink = 0;
                _names[r].style.unityFontStyleAndWeight = FontStyle.Bold;
                row.Add(_names[r]);
                _coins[r] = Text("player-coins-" + r, 26, Accent);
                _coins[r].style.width = 150;
                _coins[r].style.flexShrink = 0;
                row.Add(_coins[r]);
                _laps[r] = Text("player-laps-" + r, 22, Light);
                _laps[r].style.width = 70;
                _laps[r].style.flexShrink = 0;
                row.Add(_laps[r]);
                _states[r] = Text("player-state-" + r, 22, Muted);
                _states[r].style.flexGrow = 1;
                row.Add(_states[r]);
                _rows[r] = row;
                _side.Add(row);
            }

            var dieHeading = Text("die-heading", 22, Accent);
            dieHeading.text = "サイコロ";
            dieHeading.style.marginTop = 24;
            dieHeading.style.marginBottom = 8;
            _side.Add(dieHeading);
            var dice = new VisualElement { name = "dice", pickingMode = PickingMode.Ignore };
            dice.style.flexDirection = FlexDirection.Row;
            _side.Add(dice);
            for (var d = 0; d < _dieBoxes.Length; d++)
            {
                var box = new VisualElement { name = "die-" + d, pickingMode = PickingMode.Ignore };
                box.style.width = 250;
                box.style.height = 76;
                box.style.marginRight = d == 0 ? 20 : 0;
                box.style.flexShrink = 0;
                box.style.alignItems = Align.Center;
                box.style.justifyContent = Justify.Center;
                Frame(box, Muted, 2, 8);
                var label = Text("die-label-" + d, 24, Light);
                label.text = (d == 0 ? "← " : "→ ") + Texts.DieName((DieKind)d);
                box.Add(label);
                _dieBoxes[d] = box;
                dice.Add(box);
            }

            _dieNote = Text("die-note", 20, Muted);
            _dieNote.style.marginTop = 8;
            _dieNote.style.whiteSpace = WhiteSpace.Normal;
            _side.Add(_dieNote);

            // 下の帯
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = KorokoroLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            _notice = Text("notice", 30, Light);
            _bottom.Add(_notice);
            _hint = Text("hint", 20, Muted);
            _hint.style.marginTop = 8;
            _bottom.Add(_hint);

            // 手番の順の発表（盤の領域の中央）
            _orderBox = BoardRegion("order-reveal");
            root.Add(_orderBox);
            var orderWindow = Window("order-window");
            orderWindow.style.width = 560;
            orderWindow.style.alignItems = Align.Center;
            _orderBox.Add(orderWindow);
            var orderTitle = Text("order-title", 40, Accent);
            orderTitle.text = "手番の順";
            orderWindow.Add(orderTitle);
            _orderText = Text("order-text", 30, Light);
            _orderText.style.marginTop = 8;
            _orderText.style.unityTextAlign = TextAnchor.MiddleLeft;
            orderWindow.Add(_orderText);
            var orderFoot = Text("order-foot", 20, Muted);
            orderFoot.text = "Space で始める";
            orderFoot.style.marginTop = 10;
            orderWindow.Add(orderFoot);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 0.55f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 1100;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 100, Accent);
            name.text = Texts.Title;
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
            howFoot.text = "Space か Enter で試合を始める（Esc でタイトルへ）";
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

            // 結果（盤の領域の中央。右の表は見えたまま）
            _result = BoardRegion("result");
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 860;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 52, Accent);
            _outcome.style.marginBottom = 10;
            resultBox.Add(_outcome);
            for (var i = 0; i < _standings.Length; i++)
            {
                _standings[i] = Text("standing-" + i, 30, Light);
                _standings[i].style.width = 640;
                resultBox.Add(_standings[i]);
            }

            var rows = new VisualElement { name = "result-rows", pickingMode = PickingMode.Ignore };
            rows.style.flexDirection = FlexDirection.Row;
            rows.style.marginTop = 16;
            resultBox.Add(rows);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 30);
                _resultRows[i].Root.style.marginLeft = 12;
                _resultRows[i].Root.style.marginRight = 12;
                _resultRows[i].Root.style.flexShrink = 0;
                rows.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string RoundText => _round.text;

        public string OrderText => _order.text;

        public string FastText => _fast.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string OutcomeText => _outcome.text;

        public string StandingText(int i) => _standings[i].text;

        public string OrderRevealText => _orderText.text;

        public VisualElement SquareTag(int square) => _squareTags[square];

        public string CoinsText(int seat) => _coins[RowOf(seat)].text;

        public string LapsText(int seat) => _laps[RowOf(seat)].text;

        public string StateText(int seat) => _states[RowOf(seat)].text;

        /// <summary>座席の行が表の上から何番目か。</summary>
        public int RowOf(int seat) => Array.IndexOf(_rowSeat, seat);

        public bool RowLitFor(int seat) => _rows[RowOf(seat)].resolvedStyle.backgroundColor.a > 0f;

        /// <summary>サイコロの種類の枠が選ばれて見えるか。</summary>
        public bool DieBoxOn(DieKind kind) => _dieBoxes[(int)kind].resolvedStyle.backgroundColor == BoxOn;

        public bool Visible(string name) => Root.Q(name) is { } e && e.resolvedStyle.display == DisplayStyle.Flex;

        public void Render(PartyFlow flow, string notice, NoticeTone tone, Func<Vector3, Vector2?> toPanel, int layout)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (toPanel == null) { throw new ArgumentNullException(nameof(toPanel)); }
            var key = ((int)flow.Screen, flow.InputVersion, flow.MatchNumber, flow.View.Version, (int)flow.SelectedDie, flow.Fast, flow.MenuIndex, (notice ?? "") + (int)tone, layout);
            if (key == _rendered) { return; }
            _rendered = key;

            var screen = flow.Screen;
            var match = flow.Match;
            var inGame = match != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_orderBox, screen == FlowScreen.Playing && flow.Phase == PlayPhase.OrderReveal);
            Show(_top, inGame);
            Show(_side, inGame);
            Show(_bottom, inGame);
            RenderSquareTags(flow, toPanel);

            if (screen == FlowScreen.Title)
            {
                for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Set(i == PartyFlow.TitleStart ? "はじめる" : "終わる", flow.MenuIndex == i); }
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = Texts.HowTo(flow.Config, flow.Board); }
            if (screen == FlowScreen.Paused)
            {
                for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Set(i == PartyFlow.PauseResume ? "続ける" : "タイトルへ", flow.MenuIndex == i); }
            }

            _notice.text = notice ?? "";
            _notice.style.color = tone switch { NoticeTone.Good => Good, NoticeTone.Bad => Alert, _ => Light };
            if (!inGame) { return; }
            RenderTop(flow, match!);
            RenderPlayers(flow, match!);
            RenderDice(flow);
            _hint.text = Hint(flow);
            if (_orderBox.style.display == DisplayStyle.Flex) { _orderText.text = OrderLines(match!); }
            if (screen == FlowScreen.Result) { RenderResult(flow, match!); }
        }

        private void RenderSquareTags(PartyFlow flow, Func<Vector3, Vector2?> toPanel)
        {
            var board = flow.Board;
            var config = flow.Config;
            for (var s = 0; s < _squareTags.Length; s++)
            {
                var at = toPanel(KorokoroLayout.SquareWorld(board, s) + new Vector3(0f, KorokoroStage.TagRise, 0f));
                Show(_squareTags[s], at != null);
                if (at is not { } p) { continue; }
                _squareTags[s].text = Texts.SquareTag(board.KindAt(s), config);
                _squareTags[s].style.left = p.x;
                _squareTags[s].style.top = p.y;
            }
        }

        private void RenderTop(PartyFlow flow, PartyMatch match)
        {
            _round.text = Texts.Round(Math.Min(flow.View.Round, match.Rounds - 1), match.Rounds);
            var names = new string[PartyConfig.Players];
            var lit = KorokoroStage.Highlighted(flow);
            for (var i = 0; i < names.Length; i++)
            {
                var seat = match.OrderAt(i);
                names[i] = (seat == lit ? "▶" : "") + Texts.SeatName(seat);
            }

            _order.text = "手番の順：" + string.Join(" → ", names);
            _fast.text = flow.Fast ? "早送り中（F）" : "";
        }

        private void RenderPlayers(PartyFlow flow, PartyMatch match)
        {
            var view = flow.View;
            var lit = KorokoroStage.Highlighted(flow);
            for (var r = 0; r < _rows.Length; r++)
            {
                var seat = match.OrderAt(r);
                _rowSeat[r] = seat;
                _swatches[r].style.backgroundColor = KorokoroStage.SeatColors[seat];
                Frame(_swatches[r], seat == PartyFlow.HumanSeat ? Color.white : TagDark, 3, 15);
                _names[r].text = Texts.SeatName(seat);
                _coins[r].text = $"コイン {view.CoinsOf(seat)}";
                _laps[r].text = $"{view.LapsOf(seat)} 周";
                _states[r].text = seat == lit ? "▶ 手番" : view.RestingOf(seat) ? "次は休み" : "";
                _states[r].style.color = seat == lit ? Accent : Alert;
                _rows[r].style.backgroundColor = seat == lit ? RowLit : Color.clear;
            }
        }

        private void RenderDice(PartyFlow flow)
        {
            for (var d = 0; d < _dieBoxes.Length; d++)
            {
                var on = (int)flow.SelectedDie == d;
                _dieBoxes[d].style.backgroundColor = on ? BoxOn : BoxBg;
                Frame(_dieBoxes[d], on ? Border : Muted, 2, 8);
                _dieBoxes[d].style.opacity = flow.CanRoll ? 1f : 0.55f;
            }

            _dieNote.text = flow.CanRoll
                ? "あなたの番：種類を選んで Space で振る"
                : flow.Screen == FlowScreen.Playing && flow.Phase == PlayPhase.CpuThinking ? $"{Texts.SeatName(flow.TurnSeat)} が考えています" : "";
        }

        private static string Hint(PartyFlow flow) => flow.Screen switch
        {
            FlowScreen.Result => "↑↓ Enter で選ぶ ／ R 新しい試合 ／ T タイトル",
            FlowScreen.Paused => "↑↓ Enter で選ぶ ／ Esc 続ける",
            _ when flow.CanRoll => "← → でサイコロを選ぶ ／ Space で振る ／ F 早送り ／ Esc 一時停止",
            _ => "F 早送り ／ Esc 一時停止",
        };

        private static string OrderLines(PartyMatch match)
        {
            var lines = new string[PartyConfig.Players];
            for (var i = 0; i < lines.Length; i++) { lines[i] = $"{i + 1}.　{Texts.SeatName(match.OrderAt(i))}"; }
            return string.Join("\n", lines);
        }

        private void RenderResult(PartyFlow flow, PartyMatch match)
        {
            _outcome.text = Texts.Outcome(match);
            _outcome.style.color = match.Ranks()[PartyFlow.HumanSeat] == 1 ? Accent : Light;
            var rows = Texts.Standings(match);
            for (var i = 0; i < _standings.Length; i++) { _standings[i].text = i < rows.Count ? rows[i] : ""; }
            for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Set(i == PartyFlow.ResultRematch ? "もう一度（新しい試合）" : "タイトルへ", flow.MenuIndex == i); }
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
            b.style.paddingLeft = 24;
            b.style.paddingRight = 24;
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

        /// <summary>上下の帯と右の表を除いた盤の領域（窓を中央に置く）。</summary>
        private static VisualElement BoardRegion(string name)
        {
            var o = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            o.style.position = Position.Absolute;
            o.style.left = 0;
            o.style.right = KorokoroLayout.SidePanel;
            o.style.top = KorokoroLayout.TopBand;
            o.style.bottom = KorokoroLayout.BottomBand;
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            return o;
        }

        private static void Round(VisualElement w, int radius)
        {
            w.style.borderTopLeftRadius = radius;
            w.style.borderTopRightRadius = radius;
            w.style.borderBottomLeftRadius = radius;
            w.style.borderBottomRightRadius = radius;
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
            Round(w, radius);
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
