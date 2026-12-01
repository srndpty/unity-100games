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
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（時計・予約の札・売上）・下の帯（操作の案内と拒否の理由）・
    /// タイトル・遊び方・一時停止・営業終了・結果。要素は作るときに 1 度だけ組み、毎フレーム文字と表示の有無だけを変える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// 選択の印（▶）は固定幅の列に分ける（032）。
    /// </summary>
    public sealed class KomaHud
    {
        public const string Title = "こまねずみ食堂";
        public const string Subtitle = "KOMANEZUMI DINER ― 予約して、歩いて、さばききる";

        /// <summary>予約の札の数（予約の列の上限はこれ以下に検証する）。</summary>
        public const int TaskCards = 6;

        private static string FormatYen(long amount) => $"¥{amount * 100:N0}";

        private static readonly Color WindowBg = new(0.12f, 0.09f, 0.08f, 0.94f);
        private static readonly Color Border = new(0.96f, 0.76f, 0.40f, 1f);
        private static readonly Color Light = new(0.98f, 0.96f, 0.92f, 1f);
        private static readonly Color Muted = new(0.78f, 0.74f, 0.68f, 1f);
        private static readonly Color Accent = new(1f, 0.80f, 0.34f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.50f, 1f);
        private static readonly Color Alert = new(1f, 0.52f, 0.44f, 1f);
        private static readonly Color CardBg = new(0.99f, 0.95f, 0.86f, 1f);
        private static readonly Color CardInk = new(0.25f, 0.15f, 0.08f, 1f);

        private readonly VisualElement _top;
        private readonly Label _clock;
        private readonly Label _sales;
        private readonly TaskCard[] _cards = new TaskCard[TaskCards];
        private readonly VisualElement _bottom;
        private readonly Label _hint;
        private readonly Label _notice;
        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[DinerFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[DinerFlow.PauseCount];
        private readonly VisualElement _closing;
        private readonly Label _closingSales;
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _stars;
        private readonly Label _detail;
        private readonly Label _breakdown;
        private readonly Row[] _resultRows = new Row[DinerFlow.ResultCount];

        public KomaHud(VisualElement root, Font? font)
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

            // 上の帯：時計・予約の札・売上
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = 128;
            root.Add(_top);
            _clock = Text("clock", 34, Light);
            _clock.style.width = 250;
            _clock.style.whiteSpace = WhiteSpace.Normal;
            _top.Add(_clock);
            var cards = new VisualElement { name = "cards", pickingMode = PickingMode.Ignore };
            cards.style.flexDirection = FlexDirection.Row;
            cards.style.flexGrow = 1;
            _top.Add(cards);
            for (var i = 0; i < _cards.Length; i++)
            {
                _cards[i] = new TaskCard("task-" + i, i);
                cards.Add(_cards[i].Root);
            }

            _sales = Text("sales", 32, Light);
            _sales.style.width = 290;
            _sales.style.unityTextAlign = TextAnchor.MiddleRight;
            _sales.style.whiteSpace = WhiteSpace.Normal;
            _top.Add(_sales);

            // 下の帯：操作の案内と拒否の理由
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = 64;
            root.Add(_bottom);
            _hint = Text("hint", 24, Light);
            _hint.style.width = 1150;
            _bottom.Add(_hint);
            _notice = Text("notice", 24, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            _bottom.Add(_notice);

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            _title.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            root.Add(_title);
            var logo = Text("title-main", 116, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.Add(logo);
            var sub = Text("title-sub", 30, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 28;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 560;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 34);
                menu.Add(_titleRows[i].Root);
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "クリック・W S・↑↓ で選び、Enter で決定";
            titleHint.style.marginTop = 10;
            menu.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.backgroundColor = new Color(0.07f, 0.055f, 0.05f, 1f);
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 150;
            _howTo.style.right = 150;
            _howTo.style.top = 70;
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 25, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "あなたは食堂のたった 1 人の給仕。クリックで仕事を予約すると、給仕が上の札の順に歩いて片付けていく。\n" +
                "・行列のお客さま → 空いた席の順にクリック：案内（人数が入る席だけ）\n" +
                "・席をクリック：その席に今要る仕事（メモの吹き出し＝注文を取る、フォーク＝料理を運ぶ、コイン＝お会計、食器＝片付け）\n" +
                "・料理口の料理をクリック：その料理を席へ運ぶ。料理は厨房の料理人が注文の順に作る\n" +
                "・お客さまは待たされると満足度のゲージが減り（枠が赤い間）、0 になると払わずに帰る。満足度が高いほどチップが増える\n" +
                "・席が空く前でも「お会計 → 片付け → 案内」を続けて予約できる。予約は 6 件まで\n" +
                "・右クリック：選んだお客さまを外す／最後の予約を取り消す。上の札のクリックでも取り消せる（始めた仕事は取り消せない）\n" +
                "・お客さまは 5 種類：学生・会社員（せっかち）・カップル・家族（3〜4 人で気長）・お年寄り（気長）\n" +
                "・営業 4 分。閉店後に残ったお客さまの対応を終えると売上が確定し、目標に届けば成功。Esc で一時停止\n\n" +
                "クリックか Enter でタイトルへ";
            _howTo.Add(how);

            // 一時停止
            _pause = Overlay("pause");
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
                _pauseRows[i] = new Row("pause-row-" + i, 32);
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 営業終了
            _closing = Overlay("closing");
            _closing.style.backgroundColor = new Color(0f, 0f, 0f, 0.35f);
            root.Add(_closing);
            var closingText = Text("closing-text", 96, Accent);
            closingText.text = "本日の営業終了";
            closingText.style.unityFontStyleAndWeight = FontStyle.Bold;
            _closing.Add(closingText);
            _closingSales = Text("closing-sales", 44, Light);
            _closing.Add(_closingSales);

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1240;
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
            _breakdown = Text("breakdown", 24, Muted);
            _breakdown.style.whiteSpace = WhiteSpace.Normal;
            _breakdown.style.marginBottom = 14;
            resultBox.Add(_breakdown);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 520;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        /// <summary>結果の内訳の文（テストで Core の数と照合する）。</summary>
        public string ResultText => _detail.text + "\n" + _breakdown.text;

        /// <summary>出している予約の札の文（テストで Core の列と照合する）。</summary>
        public string CardText(int i) => _cards[i].Root.style.display == DisplayStyle.Flex ? _cards[i].Body.text : "";

        public string SalesText => _sales.text;

        public string NoticeText => _notice.text;

        /// <summary>予約の札の画面上の範囲（テストと撮影でクリックする位置を探す）。</summary>
        public Rect CardBounds(int i) => _cards[i].Root.worldBound;

        public Rect MenuRowBounds(FlowScreen screen, int i) => screen switch
        {
            FlowScreen.Title => _titleRows[i].Root.worldBound,
            FlowScreen.Paused => _pauseRows[i].Root.worldBound,
            FlowScreen.Result => _resultRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        public static string KindName(CustomerKind k) => k switch
        {
            CustomerKind.Student => "学生",
            CustomerKind.Worker => "会社員",
            CustomerKind.Couple => "カップル",
            CustomerKind.Family => "家族",
            CustomerKind.Elder => "お年寄り",
            _ => k.ToString(),
        };

        /// <summary>席の名前（床に描いた A〜F と同じ）。</summary>
        public static string TableName(int table) => ((char)('A' + table)).ToString();

        public static string Clock(int ticks)
        {
            var seconds = (Math.Max(0, ticks) + FlowSettings.TickRate - 1) / FlowSettings.TickRate;
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        /// <summary>予約の札の文。</summary>
        public static string TaskText(Day day, WaiterTask t)
        {
            var who = t.Party >= 0 ? $"{KindName(day.Parties[t.Party].Kind)} {day.Parties[t.Party].Size} 人" : "";
            var table = $"席 {TableName(t.Table)}";
            return t.Kind switch
            {
                TaskKind.Seat => $"案内\n{who} → {table}",
                TaskKind.TakeOrder => $"注文を取る\n{table}",
                TaskKind.Serve => $"料理を運ぶ\n料理口 → {table}",
                TaskKind.Checkout => $"お会計\n{table}",
                TaskKind.Clear => $"片付け\n{table} → 返却口",
                _ => t.Kind.ToString(),
            };
        }

        /// <summary>
        /// パネルの座標の点が指すボタン（メニューの行・予約の札・遊び方の窓）を意図にする。何もなければ null。
        /// 時刻は呼ぶ側が付け直すので NaN にしておく。
        /// </summary>
        public Intent? HitTest(Vector2 p, DinerFlow flow)
        {
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    for (var i = 0; i < _titleRows.Length; i++)
                    {
                        if (_titleRows[i].Root.worldBound.Contains(p)) { return Intent.MenuPick(i, flow.Version); }
                    }

                    return null;
                case FlowScreen.HowTo:
                    return Intent.MenuPick(0, flow.Version);
                case FlowScreen.Paused:
                    for (var i = 0; i < _pauseRows.Length; i++)
                    {
                        if (_pauseRows[i].Root.worldBound.Contains(p)) { return Intent.MenuPick(i, flow.Version); }
                    }

                    return null;
                case FlowScreen.Result:
                    for (var i = 0; i < _resultRows.Length; i++)
                    {
                        if (_resultRows[i].Root.worldBound.Contains(p)) { return Intent.MenuPick(i, flow.Version); }
                    }

                    return null;
                case FlowScreen.Service:
                    var day = flow.Day;
                    if (day == null) { return null; }
                    for (var i = 0; i < _cards.Length && i < day.Tasks.Count; i++)
                    {
                        if (_cards[i].Root.worldBound.Contains(p)) { return Intent.CancelTask(day.Tasks[i].Id); }
                    }

                    return null;
                default:
                    return null;
            }
        }

        /// <summary>点が HUD の帯の上か（帯の上のクリックは店に通さない）。</summary>
        public bool Blocks(Vector2 p) =>
            (_top.style.display == DisplayStyle.Flex && _top.worldBound.Contains(p)) || (_bottom.style.display == DisplayStyle.Flex && _bottom.worldBound.Contains(p));

        public void Render(DinerFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var day = flow.Day;
            var inGame = day != null && screen is FlowScreen.Service or FlowScreen.Paused or FlowScreen.Closing or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_closing, screen == FlowScreen.Closing);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);

            if (screen == FlowScreen.Title)
            {
                _titleRows[DinerFlow.TitleStart].Set("開店する", flow.MenuCursor == DinerFlow.TitleStart);
                _titleRows[DinerFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == DinerFlow.TitleHowTo);
                _titleRows[DinerFlow.TitleQuit].Set("終了", flow.MenuCursor == DinerFlow.TitleQuit);
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[DinerFlow.PauseResume].Set("再開", flow.MenuCursor == DinerFlow.PauseResume);
                _pauseRows[DinerFlow.PauseTitle].Set("タイトルへ", flow.MenuCursor == DinerFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderBands(flow, day!);
            if (screen == FlowScreen.Closing) { _closingSales.text = $"売上 {FormatYen(day!.Sales)}（目標 {FormatYen(day.TargetSales)}）"; }
            if (screen == FlowScreen.Result) { RenderResult(flow, day!); }
        }

        private void RenderBands(DinerFlow flow, Day day)
        {
            if (!day.IsAfterHours)
            {
                var left = day.OpenTicks - day.Tick;
                _clock.text = $"営業中\n残り {Clock(left)}";
                _clock.style.color = left <= 20 * FlowSettings.TickRate ? Accent : Light;
            }
            else
            {
                _clock.text = $"閉店後\n残り {day.InsideCount} 組";
                _clock.style.color = Accent;
            }

            _sales.text = $"売上 {FormatYen(day.Sales)}\n目標 {FormatYen(day.TargetSales)}";
            _sales.style.color = day.Succeeded ? Good : Light;
            for (var i = 0; i < _cards.Length; i++)
            {
                var card = _cards[i];
                if (i >= day.Tasks.Count)
                {
                    Show(card.Root, false);
                    continue;
                }

                var t = day.Tasks[i];
                Show(card.Root, true);
                card.Body.text = TaskText(day, t);
                card.State.text = t.Started ? "実行中" : i == 0 ? "向かっている" : "×で取り消し";
                card.State.style.color = t.Started ? new Color(0.2f, 0.5f, 0.2f, 1f) : new Color(0.55f, 0.35f, 0.25f, 1f);
            }

            _hint.text = flow.SelectedParty >= 0
                ? $"{KindName(day.Parties[flow.SelectedParty].Kind)} {day.Parties[flow.SelectedParty].Size} 人を選択中：空いた席をクリックして案内 ／ 右クリックで選択をやめる"
                : "お客さま・席・料理口をクリックして予約 ／ 右クリック：最後の予約を取り消す ／ Esc：一時停止";
            _notice.text = flow.Notice;
        }

        private void RenderResult(DinerFlow flow, Day day)
        {
            _outcome.text = day.Succeeded ? "目標達成！" : "目標に届かず";
            _outcome.style.color = day.Succeeded ? Good : Alert;
            _stars.text = new string('★', day.Stars) + new string('☆', 3 - day.Stars);
            _detail.text = $"売上 {FormatYen(day.Sales)}（目標 {FormatYen(day.TargetSales)}）\n" +
                $"お会計 {day.PaidCount} 組 ／ 怒って帰った {day.AngryCount} 組 ／ 入れなかった {day.TurnedAway} 組 ／ 閉店で帰った {day.ClosedOutCount} 組 ／ 平均の満足度 {day.AverageSatisfaction}";
            // 種類ごとの「お会計の組 / 入店した組」（行列が満杯で入れなかった組は入店に含めない）
            var b = new StringBuilder("お客さまの種類ごと（お会計 / 入店した組）\n");
            for (var k = 0; k < DinerConfig.TypeCount; k++)
            {
                var kind = (CustomerKind)k;
                int came = 0, paid = 0;
                long sales = 0;
                foreach (var p in day.Parties)
                {
                    if (p.Kind != kind) { continue; }
                    came++;
                    if (p.State == PartyState.Paid)
                    {
                        paid++;
                        sales += p.Payment;
                    }
                }

                if (k == 3) { b.Append('\n'); }
                else if (k > 0) { b.Append(" ／ "); }
                b.Append($"{KindName(kind)} {paid}/{came} 組 {FormatYen(sales)}");
            }

            _breakdown.text = b.ToString();
            _resultRows[DinerFlow.ResultAgain].Set("もう 1 日（新しいお客さま）", flow.MenuCursor == DinerFlow.ResultAgain);
            _resultRows[DinerFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == DinerFlow.ResultTitle);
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
            b.style.paddingLeft = 30;
            b.style.paddingRight = 30;
            b.style.backgroundColor = new Color(0.10f, 0.08f, 0.07f, 0.95f);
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

        /// <summary>予約の札：順番・作業の文・状態。</summary>
        private sealed class TaskCard
        {
            public TaskCard(string name, int index)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = 212;
                Root.style.height = 108;
                Root.style.marginRight = 10;
                Root.style.paddingLeft = 10;
                Root.style.paddingRight = 8;
                Root.style.paddingTop = 4;
                Root.style.backgroundColor = CardBg;
                Frame(Root, Border, 3, 8);
                var head = new VisualElement { pickingMode = PickingMode.Ignore };
                head.style.flexDirection = FlexDirection.Row;
                head.style.justifyContent = Justify.SpaceBetween;
                Root.Add(head);
                var number = Text(name + "-number", 24, new Color(0.85f, 0.42f, 0.12f, 1f));
                number.text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                number.style.unityFontStyleAndWeight = FontStyle.Bold;
                head.Add(number);
                State = Text(name + "-state", 16, CardInk);
                head.Add(State);
                Body = Text(name + "-body", 20, CardInk);
                Body.style.whiteSpace = WhiteSpace.Normal;
                Root.Add(Body);
            }

            public VisualElement Root { get; }

            public Label Body { get; }

            public Label State { get; }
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
