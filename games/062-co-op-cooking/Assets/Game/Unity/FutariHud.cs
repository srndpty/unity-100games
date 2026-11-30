#nullable enable
using System;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（残り時間・注文の札・得点）・下の帯（2 人の操作と拒否の理由）・
    /// タイトル・遊び方・よーい・一時停止・そこまで・結果（注文履歴）。要素は作るときに 1 度だけ組み、毎フレーム文字と表示の有無だけを変える。
    /// 選択の印（▶）は固定幅の列に分ける（032）。
    /// </summary>
    public sealed class FutariHud
    {
        public const string Title = "ふたり厨房";
        public const string Subtitle = "FUTARI KITCHEN ― ふたりで切って、焼いて、盛って、出す";

        /// <summary>注文の札の数（同時に並ぶ注文の上限はこれ以下に検証する）。</summary>
        public const int OrderCards = 4;

        /// <summary>結果の注文履歴の列の行数（2 列）。</summary>
        public const int HistoryRows = 14;

        private static readonly Color WindowBg = new(0.10f, 0.09f, 0.12f, 0.92f);
        private static readonly Color Border = new(0.98f, 0.80f, 0.42f, 1f);
        private static readonly Color Light = new(0.98f, 0.96f, 0.92f, 1f);
        private static readonly Color Muted = new(0.75f, 0.73f, 0.70f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.36f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.50f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.42f, 1f);
        private static readonly Color P1 = new(1f, 0.62f, 0.42f, 1f);
        private static readonly Color P2 = new(0.50f, 0.80f, 1f, 1f);

        private readonly VisualElement _top;
        private readonly Label _time;
        private readonly Label _score;
        private readonly Card[] _cards = new Card[OrderCards];
        private readonly VisualElement _bottom;
        private readonly Label[] _keys = new Label[2];
        private readonly Label[] _notices = new Label[2];
        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[CookFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _ready;
        private readonly Label _readyText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[CookFlow.PauseCount];
        private readonly VisualElement _finish;
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _stars;
        private readonly Label _detail;
        private readonly Label[] _history = new Label[2];
        private readonly Row[] _resultRows = new Row[CookFlow.ResultCount];

        public FutariHud(VisualElement root, Font? font)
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

            // 上の帯：残り時間・注文の札・得点
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = 132;
            root.Add(_top);
            _time = Text("time", 44, Light);
            _time.style.width = 230;
            _top.Add(_time);
            var cards = new VisualElement { name = "cards", pickingMode = PickingMode.Ignore };
            cards.style.flexDirection = FlexDirection.Row;
            cards.style.flexGrow = 1;
            _top.Add(cards);
            for (var i = 0; i < _cards.Length; i++)
            {
                _cards[i] = new Card("order-" + i);
                cards.Add(_cards[i].Root);
            }

            _score = Text("score", 34, Light);
            _score.style.width = 300;
            _score.style.unityTextAlign = TextAnchor.MiddleRight;
            _score.style.whiteSpace = WhiteSpace.Normal;
            _top.Add(_score);

            // 下の帯：2 人の操作と拒否の理由
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = 92;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            for (var p = 0; p < 2; p++)
            {
                var line = new VisualElement { name = "player-" + p, pickingMode = PickingMode.Ignore };
                line.style.flexDirection = FlexDirection.Row;
                line.style.alignItems = Align.Center;
                _bottom.Add(line);
                _keys[p] = Text("keys-" + p, 24, p == 0 ? P1 : P2);
                _keys[p].style.width = 1100;
                line.Add(_keys[p]);
                _notices[p] = Text("notice-" + p, 24, Alert);
                _notices[p].style.flexGrow = 1;
                _notices[p].style.unityTextAlign = TextAnchor.MiddleRight;
                line.Add(_notices[p]);
            }

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            _title.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            root.Add(_title);
            var logo = Text("title-main", 120, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.Add(logo);
            var sub = Text("title-sub", 30, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 28;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 620;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 32);
                menu.Add(_titleRows[i].Root);
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "W S・↑↓：選ぶ ／ Enter・F・.：決定";
            titleHint.style.marginTop = 10;
            menu.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.backgroundColor = new Color(0.05f, 0.045f, 0.06f, 1f);
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 160;
            _howTo.style.right = 160;
            _howTo.style.top = 80;
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 25, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "上に並ぶ注文の料理を作って提供口へ出す。3 分の営業で目標の得点に届けば成功。\n" +
                "・1P は WASD で歩く、F で持つ・置く、G を押している間まな板で切る。2P は矢印・.（ピリオド）・/（スラッシュ）。\n" +
                "・向いている台（色の枠）に作用する。人も台も物は 1 つまで。まな板で同時に切れるのは 1 人。\n" +
                "・箱から食材を取る → まな板で切る →（肉・魚は）コンロに置いて焼く → 皿置き場の皿に盛る → 提供口へ。\n" +
                "・皿は作業台に置いて、切った物・焼いた物を載せていく。生のまま・焦げた物は盛れない（ゴミ箱へ）。\n" +
                "・焼き上がった物をコンロに置いたままにすると焦げる（！が赤くなったら急いで）。\n" +
                "・早く出すほどチップが増える。注文が待ちきれずに消えると減点。\n" +
                "・トマトサラダ＝切ったトマト＋切った菜っ葉 ／ 焼き肉丼＝焼いた肉＋ごはん ／ 焼き魚の盛り合わせ＝焼いた魚＋切った菜っ葉＋切ったトマト\n" +
                "・1 人で遊ぶときは 2P を CPU が動かす。Esc で一時停止。\n\n" +
                "Enter でタイトルへ";
            _howTo.Add(how);

            // よーい
            _ready = Overlay("ready");
            _ready.style.backgroundColor = new Color(0f, 0f, 0f, 0.25f);
            root.Add(_ready);
            _readyText = Text("ready-text", 110, Accent);
            _readyText.style.unityFontStyleAndWeight = FontStyle.Bold;
            _ready.Add(_readyText);

            // 一時停止
            _pause = Overlay("pause");
            root.Add(_pause);
            var pauseBox = Window("pause-menu");
            pauseBox.style.width = 560;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 40, Accent);
            pauseTitle.text = "一時停止";
            pauseTitle.style.marginBottom = 12;
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 32);
                pauseBox.Add(_pauseRows[i].Root);
            }

            var pauseHint = Text("pause-hint", 22, Muted);
            pauseHint.text = "押していたキーは押し直してください";
            pauseHint.style.marginTop = 8;
            pauseBox.Add(pauseHint);

            // そこまで
            _finish = Overlay("finish");
            _finish.style.backgroundColor = new Color(0f, 0f, 0f, 0.3f);
            root.Add(_finish);
            var finishText = Text("finish-text", 110, Accent);
            finishText.text = "そこまで！";
            finishText.style.unityFontStyleAndWeight = FontStyle.Bold;
            _finish.Add(finishText);

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1500;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 64, Accent);
            resultBox.Add(_outcome);
            _stars = Text("stars", 48, Accent);
            resultBox.Add(_stars);
            _detail = Text("detail", 28, Light);
            _detail.style.marginBottom = 10;
            resultBox.Add(_detail);
            var historyBox = new VisualElement { name = "history", pickingMode = PickingMode.Ignore };
            historyBox.style.flexDirection = FlexDirection.Row;
            historyBox.style.marginBottom = 12;
            resultBox.Add(historyBox);
            for (var i = 0; i < _history.Length; i++)
            {
                _history[i] = Text("history-" + i, 21, Light);
                _history[i].style.width = 720;
                _history[i].style.whiteSpace = WhiteSpace.Normal;
                historyBox.Add(_history[i]);
            }

            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 520;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        /// <summary>結果の注文履歴の 2 列の文（テストで Core の履歴と照合する）。</summary>
        public string HistoryText => _history[0].text + "\n" + _history[1].text;

        /// <summary>出している注文の札の数。</summary>
        public int VisibleCards
        {
            get
            {
                var n = 0;
                foreach (var c in _cards)
                {
                    if (c.Root.style.display == DisplayStyle.Flex) { n++; }
                }

                return n;
            }
        }

        public static string Clock(int ticks)
        {
            var seconds = (ticks + FlowSettings.TickRate - 1) / FlowSettings.TickRate;
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        /// <summary>レシピの部品の書き方（例：切ったトマト＋切った菜っ葉）。</summary>
        public static string PartsText(RecipeBook book, int recipe)
        {
            var parts = book.RecipeParts(recipe);
            var b = new StringBuilder();
            for (var i = 0; i < parts.Count; i++)
            {
                if (i > 0) { b.Append('＋'); }
                b.Append(book.NodeName(parts[i]));
            }

            return b.ToString();
        }

        /// <summary>注文履歴の 1 行。</summary>
        public static string HistoryLine(Shift s, OrderRecord o)
        {
            var name = s.Book.RecipeName(o.Recipe);
            var result = o.Outcome switch
            {
                OrderOutcome.Served => $"提供（{o.Chef + 1}P）{Clock(o.ResolvedTick)}",
                OrderOutcome.Expired => "期限切れ",
                OrderOutcome.Unserved => "時間切れ",
                _ => "待ち",
            };
            var points = o.Points >= 0 ? $"+{o.Points}" : o.Points.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return $"{o.Id + 1,2}. {name} ／ {result} ／ {points}";
        }

        public void Render(CookFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var s = flow.Shift;
            var inGame = s != null && screen is FlowScreen.Ready or FlowScreen.Kitchen or FlowScreen.Paused or FlowScreen.Finish or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_ready, screen == FlowScreen.Ready);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_finish, screen == FlowScreen.Finish);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);

            if (screen == FlowScreen.Title)
            {
                _titleRows[CookFlow.TitleDuo].Set("ふたりで遊ぶ", flow.MenuCursor == CookFlow.TitleDuo);
                _titleRows[CookFlow.TitleSolo].Set("ひとりで遊ぶ（相方は CPU）", flow.MenuCursor == CookFlow.TitleSolo);
                _titleRows[CookFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == CookFlow.TitleHowTo);
                _titleRows[CookFlow.TitleQuit].Set("終了", flow.MenuCursor == CookFlow.TitleQuit);
            }

            if (screen == FlowScreen.Ready)
            {
                var left = flow.PhaseTicksLeft;
                _readyText.text = left > FlowSettings.TickRate ? "よーい" : "スタート！";
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[CookFlow.PauseResume].Set("再開", flow.MenuCursor == CookFlow.PauseResume);
                _pauseRows[CookFlow.PauseTitle].Set("タイトルへ", flow.MenuCursor == CookFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderBands(flow, s!);
            if (screen == FlowScreen.Result) { RenderResult(flow, s!); }
        }

        private void RenderBands(CookFlow flow, Shift s)
        {
            _time.text = Clock(s.RemainingTicks);
            _time.style.color = s.RemainingTicks <= 10 * FlowSettings.TickRate ? Alert : Light;
            _score.text = $"得点 {s.Score}\n目標 {s.TargetScore}";
            _score.style.color = s.Succeeded ? Good : Light;

            var pending = s.PendingOrders();
            for (var i = 0; i < _cards.Length; i++)
            {
                var card = _cards[i];
                if (i >= pending.Count)
                {
                    Show(card.Root, false);
                    continue;
                }

                var o = pending[i];
                Show(card.Root, true);
                card.Name.text = s.Book.RecipeName(o.Recipe);
                card.Parts.text = PartsText(s.Book, o.Recipe);
                var left = Math.Max(0, o.DeadlineTick - s.Tick);
                var ratio = Mathf.Clamp01(left / (float)s.OrderLifetimeTicks);
                card.Fill.style.width = Length.Percent(ratio * 100f);
                card.Fill.style.backgroundColor = ratio < 0.25f ? Alert : ratio < 0.5f ? Accent : Good;
            }

            _keys[0].text = "1P ／ WASD：歩く ／ F：持つ・置く ／ G：切る（押している間） ／ Esc：一時停止";
            _keys[1].text = flow.Mode == TeamMode.Solo
                ? $"2P ／ CPU（{BotText(flow.Bot.Task)}）"
                : "2P ／ 矢印：歩く ／ .（ピリオド）：持つ・置く ／ /（スラッシュ）：切る（押している間）";
            _notices[0].text = flow.Notice(0);
            _notices[1].text = flow.Notice(1);
        }

        /// <summary>操縦役のしていることの書き方。</summary>
        public static string BotText(BotTask task) => task switch
        {
            BotTask.TakeFood => "食材を取りに行く",
            BotTask.TakePlate => "皿を取る",
            BotTask.PlacePlate => "皿を置く",
            BotTask.AddToPlate or BotTask.ScoopToPlate => "皿に盛る",
            BotTask.ToBoard => "まな板へ",
            BotTask.Chop => "切っている",
            BotTask.TakeChopped => "切った物を取る",
            BotTask.ToStove => "コンロへ",
            BotTask.TakeCooked => "焼けた物を取る",
            BotTask.TakePlateToServe or BotTask.Serve => "料理を出す",
            BotTask.Trash or BotTask.Clear => "片づける",
            _ => "待っている",
        };

        private void RenderResult(CookFlow flow, Shift s)
        {
            _outcome.text = s.Succeeded ? "目標達成！" : "目標に届かず";
            _outcome.style.color = s.Succeeded ? Good : Alert;
            _stars.text = new string('★', s.Stars) + new string('☆', 3 - s.Stars);
            int served = 0, expired = 0;
            foreach (var o in s.History)
            {
                if (o.Outcome == OrderOutcome.Served) { served++; }
                if (o.Outcome == OrderOutcome.Expired) { expired++; }
            }

            var mode = flow.Mode == TeamMode.Solo ? "ひとり＋CPU" : "ふたり";
            _detail.text = $"得点 {s.Score}（目標 {s.TargetScore}） ／ 提供 {served}・期限切れ {expired} ／ {mode}";
            var cols = new[] { new StringBuilder(), new StringBuilder() };
            var shown = Math.Min(s.History.Count, HistoryRows * 2);
            for (var i = 0; i < shown; i++)
            {
                var b = cols[i / HistoryRows];
                if (b.Length > 0) { b.Append('\n'); }
                b.Append(HistoryLine(s, s.History[i]));
            }

            if (s.History.Count > shown) { cols[1].Append($"\nほか {s.History.Count - shown} 件"); }
            _history[0].text = cols[0].ToString();
            _history[1].text = cols[1].ToString();
            _resultRows[CookFlow.ResultAgain].Set("もう一度（新しい注文）", flow.MenuCursor == CookFlow.ResultAgain);
            _resultRows[CookFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == CookFlow.ResultTitle);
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

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
            b.style.right = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 36;
            b.style.paddingRight = 36;
            b.style.backgroundColor = new Color(0.08f, 0.07f, 0.10f, 0.94f);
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
            w.style.paddingLeft = 24;
            w.style.paddingRight = 24;
            w.style.paddingTop = 14;
            w.style.paddingBottom = 14;
            return w;
        }

        /// <summary>注文の札：料理名・部品・待ち時間のゲージ。</summary>
        private sealed class Card
        {
            public Card(string name)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = 306;
                Root.style.height = 114;
                Root.style.marginRight = 14;
                Root.style.paddingLeft = 12;
                Root.style.paddingRight = 12;
                Root.style.paddingTop = 6;
                Root.style.backgroundColor = new Color(0.98f, 0.94f, 0.84f, 1f);
                Frame(Root, Border, 3, 8);
                Name = Text(name + "-name", 28, new Color(0.25f, 0.15f, 0.08f, 1f));
                Name.style.unityFontStyleAndWeight = FontStyle.Bold;
                Root.Add(Name);
                Parts = Text(name + "-parts", 17, new Color(0.35f, 0.28f, 0.22f, 1f));
                Parts.style.whiteSpace = WhiteSpace.Normal;
                Parts.style.height = 48;
                Root.Add(Parts);
                var track = new VisualElement { name = name + "-track", pickingMode = PickingMode.Ignore };
                track.style.height = 12;
                track.style.backgroundColor = new Color(0.55f, 0.50f, 0.45f, 1f);
                Root.Add(track);
                Fill = new VisualElement { name = name + "-fill", pickingMode = PickingMode.Ignore };
                Fill.style.height = Length.Percent(100);
                track.Add(Fill);
            }

            public VisualElement Root { get; }

            public Label Name { get; }

            public Label Parts { get; }

            public VisualElement Fill { get; }
        }

        /// <summary>メニューの 1 行：選択の印と項目名の列を固定幅に分ける（032）。</summary>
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
