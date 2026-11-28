#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：タイトル・遊び方・右の板（残り時間・状況・4 人の札）・盤の上の見出し（よーい・勝負あり）・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、毎フレーム文字と表示の有無だけを変える。選択の印（▶）は固定幅の列に分ける（032）。
    /// </summary>
    public sealed class HanabiHud
    {
        public const string Title = "はなび広場";
        public const string Subtitle = "HANABI PLAZA ― 花火玉で最後の 1 人をめざせ";

        public static readonly string[] Names = { "あなた", "CPU 1", "CPU 2", "CPU 3" };

        public static readonly Color[] SeatColors =
        {
            new(0.95f, 0.36f, 0.32f, 1f),
            new(0.35f, 0.60f, 0.98f, 1f),
            new(0.40f, 0.82f, 0.42f, 1f),
            new(0.98f, 0.82f, 0.30f, 1f),
        };

        private static readonly Color WindowBg = new(0.08f, 0.07f, 0.14f, 0.90f);
        private static readonly Color Border = new(0.95f, 0.72f, 0.38f, 1f);
        private static readonly Color Light = new(0.97f, 0.95f, 0.92f, 1f);
        private static readonly Color Muted = new(0.72f, 0.70f, 0.80f, 1f);
        private static readonly Color Accent = new(1f, 0.80f, 0.40f, 1f);
        private static readonly Color Alert = new(1f, 0.52f, 0.45f, 1f);

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[BombFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _side;
        private readonly Label _timer;
        private readonly Label _status;
        private readonly Label[] _cardNames = new Label[Match.Seats];
        private readonly Label[] _cardStats = new Label[Match.Seats];
        private readonly VisualElement[] _cards = new VisualElement[Match.Seats];
        private readonly Label _hint;
        private readonly Label _banner;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[BombFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _detail;
        private readonly Row[] _resultRows = new Row[BombFlow.ResultCount];

        public HanabiHud(VisualElement root, Font? font)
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

            // 右の板
            _side = Window("side");
            _side.style.position = Position.Absolute;
            _side.style.right = 40;
            _side.style.top = 40;
            _side.style.width = 640;
            root.Add(_side);
            _timer = Text("timer", 44, Accent);
            _side.Add(_timer);
            _status = Text("status", 28, Alert);
            _status.style.minHeight = 40;
            _status.style.marginBottom = 8;
            _side.Add(_status);
            for (var s = 0; s < Match.Seats; s++)
            {
                var card = new VisualElement { name = "card-" + s, pickingMode = PickingMode.Ignore };
                card.style.flexDirection = FlexDirection.Row;
                card.style.alignItems = Align.Center;
                card.style.marginBottom = 10;
                var swatch = new VisualElement { name = "swatch-" + s, pickingMode = PickingMode.Ignore };
                swatch.style.width = 36;
                swatch.style.height = 36;
                swatch.style.marginRight = 16;
                swatch.style.backgroundColor = SeatColors[s];
                swatch.style.borderTopLeftRadius = 18;
                swatch.style.borderTopRightRadius = 18;
                swatch.style.borderBottomLeftRadius = 18;
                swatch.style.borderBottomRightRadius = 18;
                card.Add(swatch);
                var col = new VisualElement { pickingMode = PickingMode.Ignore };
                _cardNames[s] = Text("card-name-" + s, 30, Light);
                _cardStats[s] = Text("card-stats-" + s, 24, Muted);
                col.Add(_cardNames[s]);
                col.Add(_cardStats[s]);
                card.Add(col);
                _cards[s] = card;
                _side.Add(card);
            }

            _hint = Text("hint", 22, Muted);
            _hint.style.marginTop = 12;
            _hint.style.whiteSpace = WhiteSpace.Normal;
            _side.Add(_hint);

            // 盤の上の見出し（盤は画面の左 1,180 px ほど）
            _banner = Text("banner", 76, Accent);
            _banner.style.position = Position.Absolute;
            _banner.style.left = 0;
            _banner.style.width = 1200;
            _banner.style.top = 440;
            _banner.style.unityTextAlign = TextAnchor.MiddleCenter;
            _banner.style.unityFontStyleAndWeight = FontStyle.Bold;
            _banner.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            root.Add(_banner);

            // タイトル（盤の右の列）
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            _title.style.position = Position.Absolute;
            _title.style.top = 0;
            _title.style.bottom = 0;
            _title.style.right = 30;
            _title.style.width = 700;
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            root.Add(_title);
            var logo = Text("title-main", 104, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.Add(logo);
            var sub = Text("title-sub", 26, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 32;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 640;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 32);
                menu.Add(_titleRows[i].Root);
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "↑↓：選ぶ ／ Enter・Space：決定 ／ 強さは ←→ でも切り替え";
            titleHint.style.marginTop = 16;
            titleHint.style.backgroundColor = WindowBg;
            _title.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.backgroundColor = new Color(0.06f, 0.05f, 0.11f, 0.97f);
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 220;
            _howTo.style.right = 220;
            _howTo.style.top = 100;
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 26, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "あなた（赤）と CPU 3 人の花火玉バトル。最後まで残った 1 人の勝ち。\n" +
                "・WASD / 矢印キーで歩き、Space / J で足元に花火玉を置く。2.5 秒で破裂する。\n" +
                "・火花は十字に飛び、石灯籠（柱）で止まる。木箱は壊れ、中から道具が出ることがある。\n" +
                "・火花が花火玉に届くと、その場で続けて破裂する（連鎖）。\n" +
                "・道具：炎の札は火花が 1 マス伸び、玉の札は同時に置ける数が 1 つ増える。\n" +
                "・置いた玉の上は離れるまで歩ける。離れたら通れない。\n" +
                "・3 分で決着しなければ引き分け。やられても最後まで観戦でき、Enter で早送り。\n" +
                "・Esc で一時停止。\n\n" +
                "Enter / Space でタイトルへ";
            _howTo.Add(how);

            // 一時停止
            _pause = new VisualElement { name = "pause", pickingMode = PickingMode.Ignore };
            Fill(_pause);
            _pause.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _pause.style.alignItems = Align.Center;
            _pause.style.justifyContent = Justify.Center;
            root.Add(_pause);
            var pauseBox = Window("pause-menu");
            pauseBox.style.width = 520;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 40, Accent);
            pauseTitle.text = "一時停止";
            pauseTitle.style.marginBottom = 12;
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                pauseBox.Add(_pauseRows[i].Root);
            }

            var pauseHint = Text("pause-hint", 22, Muted);
            pauseHint.text = "押していた移動キーは押し直してください";
            pauseHint.style.marginTop = 8;
            pauseBox.Add(pauseHint);

            // 結果
            _result = new VisualElement { name = "result", pickingMode = PickingMode.Ignore };
            Fill(_result);
            _result.style.alignItems = Align.FlexEnd;
            _result.style.justifyContent = Justify.Center;
            _result.style.paddingRight = 40;
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 640;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 80, Accent);
            resultBox.Add(_outcome);
            _detail = Text("detail", 28, Light);
            _detail.style.unityTextAlign = TextAnchor.MiddleLeft;
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginBottom = 16;
            resultBox.Add(_detail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 480;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public static string Clock(int ticks)
        {
            var seconds = (ticks + FlowSettings.TickRate - 1) / FlowSettings.TickRate;
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        public void Render(BombFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var match = flow.Match;
            var inMatch = match != null && screen is FlowScreen.Playing or FlowScreen.Paused;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_side, inMatch);

            if (screen == FlowScreen.Title)
            {
                _titleRows[BombFlow.TitleStart].Set("対戦を始める", flow.MenuCursor == BombFlow.TitleStart, false);
                _titleRows[BombFlow.TitleLevel].Set($"CPU の強さ：{BombFlow.LevelLabel(flow.Level)}", flow.MenuCursor == BombFlow.TitleLevel, true);
                _titleRows[BombFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == BombFlow.TitleHowTo, false);
                _titleRows[BombFlow.TitleQuit].Set("終了", flow.MenuCursor == BombFlow.TitleQuit, false);
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[BombFlow.PauseResume].Set("再開", flow.MenuCursor == BombFlow.PauseResume, false);
                _pauseRows[BombFlow.PauseTitle].Set("タイトルへ", flow.MenuCursor == BombFlow.PauseTitle, false);
            }

            var banner = "";
            if (inMatch) { banner = RenderSide(flow, match!); }
            _banner.text = banner;
            Show(_banner, banner.Length > 0 && screen == FlowScreen.Playing);
            if (screen == FlowScreen.Result && match != null) { RenderResult(flow, match); }
        }

        /// <summary>右の板を描き、盤の上の見出しの文を返す。</summary>
        private string RenderSide(BombFlow flow, Match match)
        {
            _timer.text = $"残り {Clock(match.RemainingTicks)}";
            string status;
            var banner = "";
            if (flow.ReadyTicks > 0)
            {
                status = $"CPU：{BombFlow.LevelLabel(flow.MatchLevel)}";
                banner = "よーい……";
            }
            else if (match.IsOver)
            {
                status = "勝負あり";
                banner = match.Winner >= 0 ? $"勝負あり！ {Names[match.Winner]} の勝ち" : match.TimedOut ? "時間切れ！ 引き分け" : "相打ち！ 引き分け";
            }
            else if (flow.IsSpectating)
            {
                status = flow.FastForward ? "観戦中（早送り）　Enter で戻す" : "やられた！ 観戦中　Enter で早送り";
            }
            else
            {
                status = $"CPU：{BombFlow.LevelLabel(flow.MatchLevel)}";
            }

            _status.text = status;
            _status.style.color = flow.IsSpectating || match.IsOver ? Alert : Muted;
            for (var s = 0; s < Match.Seats; s++)
            {
                var f = match.Fighters[s];
                Show(_cards[s], f.Present);
                _cardNames[s].text = Names[s] + (f.Alive ? "" : "　― やられた");
                _cardNames[s].style.color = f.Alive ? Light : Muted;
                _cardStats[s].text = $"火力 {f.Range}　玉 {f.Capacity}（置いている {f.Placed}）";
            }

            _hint.text = "WASD・矢印：歩く ／ Space・J：花火玉 ／ Esc：一時停止";
            return banner;
        }

        private void RenderResult(BombFlow flow, Match match)
        {
            _outcome.text = flow.Outcome switch
            {
                Outcome.Win => "優勝！",
                Outcome.Loss => "負け",
                _ => "引き分け",
            };
            var reason = match.Winner >= 0 ? $"{Names[match.Winner]} が最後の 1 人" : match.TimedOut ? "時間切れ" : "最後の人たちが同時にやられた";
            var lines = $"{reason}（{Clock(match.Tick)}）\n";
            for (var rank = 1; rank <= Match.Seats; rank++)
            {
                for (var s = 0; s < Match.Seats; s++)
                {
                    if (match.Rank(s) == rank) { lines += $"\n{rank} 位　{Names[s]}"; }
                }
            }

            _detail.text = lines + $"\n\nCPU：{BombFlow.LevelLabel(flow.MatchLevel)}";
            _resultRows[BombFlow.ResultAgain].Set("もう一度（新しい盤）", flow.MenuCursor == BombFlow.ResultAgain, false);
            _resultRows[BombFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == BombFlow.ResultTitle, false);
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
        }

        private static void Show(VisualElement e, bool visible) => e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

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

        private static VisualElement Window(string name)
        {
            var w = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            w.style.backgroundColor = WindowBg;
            w.style.borderTopWidth = 2;
            w.style.borderBottomWidth = 2;
            w.style.borderLeftWidth = 2;
            w.style.borderRightWidth = 2;
            w.style.borderTopColor = Border;
            w.style.borderBottomColor = Border;
            w.style.borderLeftColor = Border;
            w.style.borderRightColor = Border;
            w.style.borderTopLeftRadius = 10;
            w.style.borderTopRightRadius = 10;
            w.style.borderBottomLeftRadius = 10;
            w.style.borderBottomRightRadius = 10;
            w.style.paddingLeft = 24;
            w.style.paddingRight = 24;
            w.style.paddingTop = 14;
            w.style.paddingBottom = 14;
            return w;
        }

        /// <summary>メニューの 1 行：選択の印・項目名・右の印の列を固定幅に分ける（032）。</summary>
        private sealed class Row
        {
            private readonly Label _cursor;
            private readonly Label _label;
            private readonly Label _right;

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
                _right = Text(name + "-right", size, Accent);
                _right.style.width = 48;
                Root.Add(_right);
            }

            public VisualElement Root { get; }

            public void Set(string label, bool selected, bool cycles)
            {
                _label.text = label;
                _cursor.text = selected ? "▶" : "";
                _label.style.color = selected ? Accent : Light;
                _right.text = selected && cycles ? "⇆" : "";
            }
        }
    }
}
