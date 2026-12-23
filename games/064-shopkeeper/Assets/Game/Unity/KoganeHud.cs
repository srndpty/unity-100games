#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日・資金・利益・流行）、下の帯（操作の案内と結果の案内）、
    /// 朝の品の表（仕入れ・陳列・値札のボタン）、交渉の窓、夜の報告、タイトル・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、毎フレーム文字と表示の有無だけを変える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// 選択の印（▶）は固定幅の列に分ける（032）。
    /// </summary>
    public sealed class KoganeHud
    {
        public const string Title = "こがね商店";
        public const string Subtitle = "KOGANE SHOP ― 7 日間の仕入れと値付けと駆け引き";

        private static readonly Color WindowBg = new(0.13f, 0.10f, 0.07f, 0.95f);
        private static readonly Color Border = new(0.93f, 0.74f, 0.32f, 1f);
        private static readonly Color Light = new(0.98f, 0.96f, 0.90f, 1f);
        private static readonly Color Muted = new(0.76f, 0.72f, 0.64f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.30f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.50f, 1f);
        private static readonly Color Alert = new(1f, 0.52f, 0.44f, 1f);
        private static readonly Color Hot = new(1f, 0.55f, 0.35f, 1f);
        private static readonly Color Cold = new(0.55f, 0.72f, 1f, 1f);
        private static readonly Color ButtonBg = new(0.30f, 0.22f, 0.12f, 1f);
        private static readonly Color ButtonOff = new(0.20f, 0.17f, 0.14f, 1f);
        private static readonly Color RowSelected = new(0.36f, 0.28f, 0.12f, 0.9f);

        private readonly List<Btn> _buttons = new();
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _funds;
        private readonly Label _trend;
        private readonly VisualElement _bottom;
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _morning;
        private readonly ItemRow[] _rows = new ItemRow[ShopConfig.ItemCount];
        private readonly Label _capacity;
        private readonly Btn _open;

        private readonly VisualElement _deal;
        private readonly Label _who;
        private readonly Label _what;
        private readonly Label _speech;
        private readonly Label _mood;
        private readonly Label _offer;
        private readonly Btn _offerDown;
        private readonly Btn _offerUp;
        private readonly Btn _offerButton;
        private readonly Btn _accept;
        private readonly Btn _decline;
        private readonly Label _status;

        private readonly VisualElement _night;
        private readonly Label _nightTitle;
        private readonly Label _nightBody;
        private readonly Btn _nightNext;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[ShopFlow.TitleCount];
        private readonly Label _titleNotice;
        private readonly VisualElement _howTo;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[ShopFlow.PauseCount];
        private readonly Label _pauseProblem;
        private readonly Label _saveWarning;
        private readonly VisualElement _confirm;
        private readonly Label _confirmQuestion;
        private readonly Row[] _confirmRows = new Row[ShopFlow.ConfirmCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _stars;
        private readonly Label _detail;
        private readonly Label _days;
        private readonly Label _resultNotice;
        private readonly Row[] _resultRows = new Row[ShopFlow.ResultCount];

        public KoganeHud(VisualElement root, Font? font)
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

            // 上の帯：日・資金と利益・流行
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = 84;
            root.Add(_top);
            _day = Text("day", 32, Light);
            _day.style.width = 470;
            _top.Add(_day);
            _funds = Text("funds", 30, Light);
            _funds.style.width = 720;
            _top.Add(_funds);
            _trend = Text("trend", 28, Light);
            _trend.style.flexGrow = 1;
            _trend.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_trend);

            // 下の帯：操作の案内と結果の案内
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = 60;
            root.Add(_bottom);
            _hint = Text("hint", 22, Muted);
            _hint.style.width = 1100;
            _bottom.Add(_hint);
            _notice = Text("notice", 24, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            _bottom.Add(_notice);

            // 朝：品の表
            _morning = Window("morning");
            _morning.style.backgroundColor = new Color(0.11f, 0.085f, 0.06f, 1f);
            _morning.style.position = Position.Absolute;
            _morning.style.left = 16;
            _morning.style.top = 96;
            _morning.style.width = 1000;
            _morning.style.paddingTop = 8;
            _morning.style.paddingBottom = 8;
            _morning.style.paddingLeft = 12;
            _morning.style.paddingRight = 12;
            root.Add(_morning);
            _morning.Add(ItemRow.Header());
            for (var i = 0; i < _rows.Length; i++)
            {
                _rows[i] = new ItemRow(i, this);
                _morning.Add(_rows[i].Root);
            }

            var foot = new VisualElement { pickingMode = PickingMode.Ignore };
            foot.style.flexDirection = FlexDirection.Row;
            foot.style.alignItems = Align.Center;
            foot.style.marginTop = 8;
            _morning.Add(foot);
            _capacity = Text("capacity", 22, Muted);
            _capacity.style.flexGrow = 1;
            foot.Add(_capacity);
            _open = Button("open", "開店する（Enter）", 28, PickTarget.Open, 0, 300, 52);
            foot.Add(_open.Root);

            // 営業：交渉の窓
            _deal = Window("deal");
            _deal.style.backgroundColor = new Color(0.11f, 0.085f, 0.06f, 1f);
            _deal.style.position = Position.Absolute;
            _deal.style.left = 40;
            _deal.style.right = 40;
            _deal.style.bottom = 72;
            _deal.style.height = 290;
            _deal.style.flexDirection = FlexDirection.Row;
            root.Add(_deal);
            var left = new VisualElement { pickingMode = PickingMode.Ignore };
            left.style.width = 900;
            _deal.Add(left);
            _who = Text("who", 32, Accent);
            left.Add(_who);
            _what = Text("what", 26, Light);
            _what.style.whiteSpace = WhiteSpace.Normal;
            left.Add(_what);
            _speech = Text("speech", 34, Light);
            _speech.style.marginTop = 14;
            _speech.style.whiteSpace = WhiteSpace.Normal;
            left.Add(_speech);
            _mood = Text("mood", 26, Hot);
            _mood.style.marginTop = 12;
            left.Add(_mood);
            _status = Text("status", 30, Muted);
            _status.style.marginTop = 30;
            _status.style.whiteSpace = WhiteSpace.Normal;
            left.Add(_status);

            var right = new VisualElement { pickingMode = PickingMode.Ignore };
            right.style.flexGrow = 1;
            right.style.alignItems = Align.Center;
            _deal.Add(right);
            var offerRow = new VisualElement { pickingMode = PickingMode.Ignore };
            offerRow.style.flexDirection = FlexDirection.Row;
            offerRow.style.alignItems = Align.Center;
            right.Add(offerRow);
            _offerDown = Button("offer-down", "−", 40, PickTarget.OfferDown, 0, 80, 70);
            offerRow.Add(_offerDown.Root);
            _offer = Text("offer", 54, Accent);
            _offer.style.width = 330;
            _offer.style.unityTextAlign = TextAnchor.MiddleCenter;
            offerRow.Add(_offer);
            _offerUp = Button("offer-up", "＋", 40, PickTarget.OfferUp, 0, 80, 70);
            offerRow.Add(_offerUp.Root);
            var actions = new VisualElement { pickingMode = PickingMode.Ignore };
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 18;
            right.Add(actions);
            _offerButton = Button("offer-go", "値段を出す（Enter）", 26, PickTarget.Offer, 0, 260, 64);
            actions.Add(_offerButton.Root);
            _accept = Button("accept", "受け入れる（Y）", 26, PickTarget.Accept, 0, 260, 64);
            actions.Add(_accept.Root);
            _decline = Button("decline", "断る（N）", 26, PickTarget.Decline, 0, 180, 64);
            actions.Add(_decline.Root);

            // 夜の報告
            _night = Overlay("night");
            root.Add(_night);
            var nightBox = Window("night-box");
            nightBox.style.width = 900;
            nightBox.style.alignItems = Align.Center;
            _night.Add(nightBox);
            _nightTitle = Text("night-title", 46, Accent);
            _nightTitle.style.marginBottom = 10;
            nightBox.Add(_nightTitle);
            _nightBody = Text("night-body", 28, Light);
            _nightBody.style.whiteSpace = WhiteSpace.Normal;
            _nightBody.style.marginBottom = 16;
            nightBox.Add(_nightBody);
            _nightNext = Button("night-next", "次の日へ（Enter）", 30, PickTarget.Next, 0, 360, 64);
            nightBox.Add(_nightNext.Root);

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            _title.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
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
            menu.style.width = 560;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 34);
                menu.Add(_titleRows[i].Root);
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "クリック・↑↓ で選び、Enter で決定";
            titleHint.style.marginTop = 10;
            menu.Add(titleHint);
            _titleNotice = Text("title-notice", 24, Alert);
            _titleNotice.style.marginTop = 16;
            _titleNotice.style.maxWidth = 1500;
            _titleNotice.style.whiteSpace = WhiteSpace.Normal;
            _title.Add(_titleNotice);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.backgroundColor = new Color(0.07f, 0.055f, 0.04f, 1f);
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 150;
            _howTo.style.right = 150;
            _howTo.style.top = 60;
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 25, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "あなたは道具屋の店主。7 日間で、はじめの資金 1,500 G をどれだけ増やせるか。\n" +
                "・朝：問屋で品を仕入れ（Z）、倉庫から棚へ並べ（X）、値札を付ける（← →、基準の 50〜200%）。棚に並べられるのは 8 種まで\n" +
                "・朝に今日の「流行」（よく売れて高く買ってもらえる）と「不人気」の品が分かる。卸値は日ごとに変わる\n" +
                "・営業：お客さまが棚を見て品を手に取り、カウンターへ来る。値札が高すぎる品は手に取られにくい\n" +
                "・交渉：値段を ↑↓ で決めて Enter で出す（3 回まで）。高すぎると言い返され、出しすぎると機嫌（♥）が減って帰ってしまう\n" +
                "・言い返されたら Y で受け入れる、もう一度出す、N で断る。決まらなければ品は棚へ戻る。高すぎる値段には、はじめに考えていた額しか言わない\n" +
                "・夜：売上と、仕入れ値（先に仕入れた物から）を引いた粗利が分かる。毎朝、自動でセーブする\n" +
                "・7 日後の利益（資金 − 1,500 G）が目標に届けば成功。売れ残った在庫は利益に数えない\n" +
                "・お客さまは 5 種類：子ども（予算が少ない）・冒険者（道具と薬）・貴婦人（装飾）・商人（値切りが強い）・お年寄り（薬と食品）\n\n" +
                "クリックか Enter でタイトルへ";
            _howTo.Add(how);

            // 一時停止
            _pause = Overlay("pause");
            root.Add(_pause);
            var pauseBox = Window("pause-menu");
            pauseBox.style.width = 1100;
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

            _pauseProblem = Text("pause-problem", 24, Alert);
            _pauseProblem.style.marginTop = 10;
            _pauseProblem.style.whiteSpace = WhiteSpace.Normal;
            pauseBox.Add(_pauseProblem);

            // 今朝のセーブがない印（取引の案内とは別の場所に、保存できるまで出す）
            _saveWarning = Text("save-warning", 24, Alert);
            _saveWarning.text = "※ 今朝のセーブができていません（Esc で理由とやり直し）";
            _saveWarning.style.position = Position.Absolute;
            _saveWarning.style.top = 92;
            _saveWarning.style.right = 16;
            _saveWarning.style.paddingLeft = 12;
            _saveWarning.style.paddingRight = 12;
            _saveWarning.style.backgroundColor = WindowBg;
            root.Add(_saveWarning);

            // 上書き・保存せずに離れることの確認
            _confirm = Overlay("confirm");
            root.Add(_confirm);
            var confirmBox = Window("confirm-box");
            confirmBox.style.width = 1100;
            _confirm.Add(confirmBox);
            _confirmQuestion = Text("confirm-question", 28, Light);
            _confirmQuestion.style.whiteSpace = WhiteSpace.Normal;
            _confirmQuestion.style.marginBottom = 16;
            confirmBox.Add(_confirmQuestion);
            for (var i = 0; i < _confirmRows.Length; i++)
            {
                _confirmRows[i] = new Row("confirm-row-" + i, 32);
                confirmBox.Add(_confirmRows[i].Root);
            }

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.65f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1300;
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
            _days = Text("days", 22, Muted);
            _days.style.whiteSpace = WhiteSpace.Normal;
            _days.style.marginBottom = 14;
            resultBox.Add(_days);
            _resultNotice = Text("result-notice", 24, Alert);
            _resultNotice.style.whiteSpace = WhiteSpace.Normal;
            _resultNotice.style.marginBottom = 12;
            resultBox.Add(_resultNotice);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 520;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string NoticeText => _notice.text;

        public string FundsText => _funds.text;

        public string ResultText => _detail.text + "\n" + _days.text;

        public string NightText => _nightBody.text;

        public string SpeechText => _speech.text;

        public string OfferText => _offer.text;

        /// <summary>品の行の文（テストで Core と照合する）。</summary>
        public string RowText(int item) => _rows[item].Text;

        /// <summary>一時停止の「タイトルへ」の行：どの朝から続けられるか、失う進みがあるか（P2-5）。今朝のセーブがなければ、選んだ後に確かめる。</summary>
        public static string PauseTitleText(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            return flow.Standing switch
            {
                SaveStanding.Current => $"タイトルへ（{flow.SavedDay} 日目の朝のセーブから続けられます）",
                SaveStanding.DayInProgress => $"タイトルへ（今日の進みは残りません。続きは {flow.SavedDay} 日目の朝から）",
                SaveStanding.Behind => $"タイトルへ（今朝のセーブがありません。続きは {flow.SavedDay} 日目の朝から）",
                _ => "タイトルへ（この店のセーブがありません）",
            };
        }

        public static string Money(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture) + " G";

        public static string Signed(long amount) => (amount >= 0 ? "+" : "−") + Money(Math.Abs(amount));

        public static string CategoryName(Category c) => c switch
        {
            Category.Tool => "道具",
            Category.Medicine => "薬",
            Category.Food => "食品",
            Category.Accessory => "装飾",
            _ => c.ToString(),
        };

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
            FlowScreen.Confirm => _confirmRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        /// <summary>
        /// パネルの座標の点が指すボタン・メニューの行を意図にする。何もなければ null。時刻は呼ぶ側が付け直すので NaN にしておく。
        /// </summary>
        public Intent? HitTest(Vector2 p, ShopFlow flow)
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
                case FlowScreen.Confirm:
                    return MenuHit(_confirmRows, p, flow);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, flow.PickVersion);
                default:
                    break;
            }

            foreach (var b in _buttons)
            {
                if (b.Visible && b.Root.worldBound.Contains(p)) { return Intent.Pick(b.Target, b.Value, flow.PickVersion); }
            }

            if (flow.Screen == FlowScreen.Morning)
            {
                for (var i = 0; i < _rows.Length; i++)
                {
                    if (_rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Row, i, flow.PickVersion); }
                }
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, ShopFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, flow.PickVersion); }
            }

            return null;
        }

        public void Render(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var run = flow.Run;
            var inGame = run != null && screen is FlowScreen.Morning or FlowScreen.Business or FlowScreen.Night or FlowScreen.Paused or FlowScreen.Result or FlowScreen.Confirm;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_confirm, screen == FlowScreen.Confirm);
            Show(_saveWarning, flow.SaveFailed && (screen is FlowScreen.Morning or FlowScreen.Business or FlowScreen.Night));
            Show(_top, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);
            Show(_morning, screen == FlowScreen.Morning);
            Show(_deal, screen == FlowScreen.Business);
            Show(_night, screen == FlowScreen.Night);
            foreach (var b in _buttons) { b.Visible = false; }

            if (screen == FlowScreen.Title)
            {
                _titleRows[ShopFlow.TitleStart].Set("はじめから", flow.MenuCursor == ShopFlow.TitleStart);
                _titleRows[ShopFlow.TitleContinue].Set(flow.CanContinue ? "続きから（朝のセーブ）" : "続きから（セーブなし）", flow.MenuCursor == ShopFlow.TitleContinue, flow.CanContinue);
                _titleRows[ShopFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == ShopFlow.TitleHowTo);
                _titleRows[ShopFlow.TitleQuit].Set("終了", flow.MenuCursor == ShopFlow.TitleQuit);
                _titleNotice.text = flow.Notice;
                _titleNotice.style.color = flow.NoticeIsWarning ? Alert : Good;
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[ShopFlow.PauseResume].Set("再開", flow.MenuCursor == ShopFlow.PauseResume);
                _pauseRows[ShopFlow.PauseTitle].Set(PauseTitleText(flow), flow.MenuCursor == ShopFlow.PauseTitle);
                _pauseRows[ShopFlow.PauseSave].Set("今朝のセーブをやり直す", flow.MenuCursor == ShopFlow.PauseSave);
                Show(_pauseRows[ShopFlow.PauseSave].Root, flow.PauseItems > ShopFlow.PauseSave);
                Show(_pauseProblem, flow.SaveFailed);
                _pauseProblem.text = flow.SaveProblem + "\nセーブに入るのは今朝の始めの状態です。遊び続ければ、次の朝にもやり直します";
            }

            if (screen == FlowScreen.Confirm)
            {
                _confirmQuestion.text = flow.ConfirmQuestion;
                _confirmRows[ShopFlow.ConfirmNo].Set("やめる", flow.MenuCursor == ShopFlow.ConfirmNo);
                var yes = flow.Confirming switch
                {
                    ConfirmKind.StartNew => "置き換えて、はじめから",
                    ConfirmKind.SaveMorning => "今朝のセーブで置き換える",
                    _ => "セーブせずにタイトルへ",
                };
                _confirmRows[ShopFlow.ConfirmYes].Set(yes, flow.MenuCursor == ShopFlow.ConfirmYes);
            }

            if (!inGame) { return; }
            RenderBands(flow, run!);
            if (screen == FlowScreen.Morning) { RenderMorning(flow, run!); }
            if (screen == FlowScreen.Business) { RenderDeal(flow, run!); }
            if (screen == FlowScreen.Night) { RenderNight(run!); }
            if (screen == FlowScreen.Result) { RenderResult(flow, run!); }
        }

        private void RenderBands(ShopFlow flow, ShopRun run)
        {
            var phase = flow.Screen switch
            {
                FlowScreen.Morning => "朝",
                FlowScreen.Business => $"営業 お客さま {Math.Max(1, run.NextVisitor)} / {run.Plan.Visitors.Count}",
                FlowScreen.Night => "夜",
                _ => run.Phase == Phase.Morning ? "朝" : run.Phase == Phase.Business ? "営業" : "夜",
            };
            _day.text = $"{run.Day} 日目 / {run.Rules.Days}　{phase}";
            _funds.text = $"資金 {Money(run.Funds)}　利益 {Signed(run.Profit)}（目標 {Money(run.Rules.GoalProfit)}）";
            _funds.style.color = run.Succeeded ? Good : Light;
            _trend.text = $"流行：{run.Rules.Item(run.Plan.HotItem).Name}　不人気：{run.Rules.Item(run.Plan.ColdItem).Name}";
            _hint.text = flow.Screen switch
            {
                FlowScreen.Morning => "↑↓ 品を選ぶ ／ Z 仕入れ ／ X 棚へ ／ C 下げる ／ ← → 値札 ／ Enter 開店 ／ Esc 一時停止",
                FlowScreen.Business => "↑↓ 値段 ／ Enter 値段を出す ／ Y 受け入れる ／ N 断る ／ Esc 一時停止",
                FlowScreen.Night => "Enter 次の日へ ／ Esc 一時停止",
                _ => "",
            };
            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        private void RenderMorning(ShopFlow flow, ShopRun run)
        {
            for (var i = 0; i < _rows.Length; i++) { _rows[i].Render(flow, run, i); }
            _capacity.text = $"倉庫 {run.WarehouseTotal} / {run.Rules.WarehouseCapacity} 個　棚 {run.ShelfKinds} / {ShopConfig.ShelfKinds} 種（1 種 {run.Rules.ShelfPerItem} 個まで）";
            _open.Visible = true;
        }

        private void RenderDeal(ShopFlow flow, ShopRun run)
        {
            var v = flow.Visitor;
            var haggling = flow.Visit == Visit.Haggling && run.Deal != null;
            Show(_speech, haggling);
            Show(_mood, haggling);
            Show(_offer.parent, haggling);
            Show(_offerButton.Root.parent, haggling);
            Show(_status, !haggling);
            _who.text = v == null ? "" : $"{run.Rules.Type(v.Type).Name}のお客さま";
            if (!haggling)
            {
                _what.text = "";
                _status.text = flow.Visit switch
                {
                    Visit.Entering when flow.VisitItem >= 0 => $"{run.Rules.Item(flow.VisitItem).Name}を手に取って、カウンターへ来ます…",
                    Visit.Entering => "棚を見ています…",
                    Visit.Leaving when flow.VisitItem < 0 => "見るだけで帰りました",
                    Visit.Leaving when run.LastDeal?.State == DealState.Sold => $"{run.Rules.Item(flow.VisitItem).Name}を {Money(run.LastDeal.Price)} で買って帰りました",
                    Visit.Leaving => "買わずに帰りました（品は棚へ戻ります）",
                    _ => "",
                };
                return;
            }

            var d = run.Deal!;
            var item = run.Rules.Item(d.Item);
            _what.text = $"{item.Name}（{CategoryName(item.Category)}・基準 {Money(item.BasePrice)}・卸値 {Money(run.Plan.Wholesale(d.Item))}）　値札 {Money(d.TagPrice)}";
            _speech.text = d.State == DealState.Countered
                ? (d.Mood < d.MaxMood ? $"「高すぎるよ… {Money(d.Counter)} なら買うけど」" : $"「うーん、{Money(d.Counter)} なら買うよ」")
                : "「これをください。いくらかな？」";
            _mood.text = "機嫌 " + new string('♥', d.Mood) + new string('♡', d.MaxMood - d.Mood) + $"　値段を出せるのはあと {d.OffersLeft} 回";
            _offer.text = Money(flow.OfferPrice);
            _offerDown.Visible = true;
            _offerUp.Visible = true;
            _offerButton.Visible = true;
            _offerButton.Enabled = d.OffersLeft > 0;
            _accept.Visible = true;
            _accept.Enabled = d.State == DealState.Countered;
            _accept.Label.text = d.State == DealState.Countered ? $"{Money(d.Counter)} で売る（Y）" : "受け入れる（Y）";
            _decline.Visible = true;
        }

        private void RenderNight(ShopRun run)
        {
            var s = run.Today;
            var last = run.Day >= run.Rules.Days;
            _nightTitle.text = $"{run.Day} 日目の夜";
            _nightBody.text =
                $"売上 {Money(s.Revenue)}　売れた品の仕入れ値 {Money(s.Cogs)}　粗利 {Signed(s.GrossProfit)}\n" +
                $"今日の仕入れ {Money(s.Purchases)}\n" +
                $"お客さま {s.Visitors} 人：売れた {s.Sold} ／ 決まらず {s.Walked} ／ 見るだけ {s.Browsed}\n" +
                $"資金 {Money(run.Funds)}（利益 {Signed(run.Profit)}、目標 {Money(run.Rules.GoalProfit)}）";
            _nightNext.Label.text = last ? "結果を見る（Enter）" : "次の日へ（Enter）";
            _nightNext.Visible = true;
        }

        private void RenderResult(ShopFlow flow, ShopRun run)
        {
            _outcome.text = run.Succeeded ? "目標達成！" : "目標に届かず";
            _outcome.style.color = run.Succeeded ? Good : Alert;
            _stars.text = new string('★', run.Stars) + new string('☆', 3 - run.Stars);
            var t = run.Ledger.Totals(run.Rules.StartFunds);
            _detail.text =
                $"7 日後の利益 {Signed(run.Profit)}（目標 {Money(run.Rules.GoalProfit)}）　資金 {Money(run.Funds)}\n" +
                $"売上 {Money(t.Revenue)} − 仕入れ {Money(t.Purchases)}　（売れた品の仕入れ値 {Money(t.Cogs)}、売れ残りの仕入れ値 {Money(t.RemainingCost)}）";
            var b = new StringBuilder("日ごと（売上 / 粗利 / 売れた数）\n");
            foreach (var s in run.Stats)
            {
                if (s.Day > 1) { b.Append(s.Day % 3 == 1 ? "\n" : " ／ "); }
                b.Append($"{s.Day} 日目 {Money(s.Revenue)} / {Signed(s.GrossProfit)} / {s.Sold} 個");
            }

            _days.text = b.ToString();
            _resultNotice.text = flow.Notice;
            Show(_resultNotice, flow.Notice.Length > 0);
            _resultRows[ShopFlow.ResultAgain].Set("もう一度（新しい 7 日間）", flow.MenuCursor == ShopFlow.ResultAgain);
            _resultRows[ShopFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == ShopFlow.ResultTitle);
        }

        // ---- 部品 ----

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
            b.style.paddingLeft = 24;
            b.style.paddingRight = 24;
            b.style.backgroundColor = new Color(0.10f, 0.08f, 0.06f, 0.95f);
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

        private static Label Cell(VisualElement row, string name, int width, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var l = Text(name, size, color);
            l.style.width = width;
            l.style.unityTextAlign = align;
            row.Add(l);
            return l;
        }

        /// <summary>押せるボタン（照合は worldBound）。押せない状態は暗く描くだけで、押せば Core が理由を付けて拒否する。</summary>
        private sealed class Btn
        {
            private bool _enabled = true;

            public Btn(string name, string text, int size, PickTarget target, int value, int width, int height)
            {
                Target = target;
                Value = value;
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = width;
                Root.style.height = height;
                Root.style.marginLeft = 4;
                Root.style.marginRight = 4;
                Root.style.alignItems = Align.Center;
                Root.style.justifyContent = Justify.Center;
                Root.style.backgroundColor = ButtonBg;
                Frame(Root, Border, 2, 6);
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

            public bool Enabled
            {
                get => _enabled;
                set
                {
                    if (_enabled == value) { return; }
                    _enabled = value;
                    Root.style.backgroundColor = value ? ButtonBg : ButtonOff;
                    Label.style.color = value ? Light : Muted;
                }
            }
        }

        /// <summary>朝の品の 1 行：印・名前・流行・卸値・問屋・倉庫・棚・値札と − ＋・仕入れ・棚へ・下げる。</summary>
        private sealed class ItemRow
        {
            private readonly Label _cursor;
            private readonly Label _name;
            private readonly Label _trend;
            private readonly Label _wholesale;
            private readonly Label _supply;
            private readonly Label _warehouse;
            private readonly Label _shelf;
            private readonly Label _tag;
            private readonly Btn _down;
            private readonly Btn _up;
            private readonly Btn _buy;
            private readonly Btn _shelve;
            private readonly Btn _unshelve;

            public ItemRow(int item, KoganeHud hud)
            {
                Root = new VisualElement { name = "row-" + item, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.height = 62;
                Root.style.marginTop = 2;
                _cursor = Cell(Root, "row-cursor-" + item, 28, 24, Accent);
                _name = Cell(Root, "row-name-" + item, 140, 24, Light);
                _trend = Cell(Root, "row-trend-" + item, 70, 20, Hot);
                _wholesale = Cell(Root, "row-wholesale-" + item, 80, 22, Light, TextAnchor.MiddleRight);
                _supply = Cell(Root, "row-supply-" + item, 56, 22, Muted, TextAnchor.MiddleRight);
                _warehouse = Cell(Root, "row-warehouse-" + item, 56, 22, Light, TextAnchor.MiddleRight);
                _shelf = Cell(Root, "row-shelf-" + item, 56, 22, Light, TextAnchor.MiddleRight);
                _down = hud.Button("row-down-" + item, "−", 22, PickTarget.TagDown, item, 40, 48);
                Root.Add(_down.Root);
                _tag = Cell(Root, "row-tag-" + item, 130, 20, Accent, TextAnchor.MiddleCenter);
                _tag.style.whiteSpace = WhiteSpace.Normal;
                _up = hud.Button("row-up-" + item, "＋", 22, PickTarget.TagUp, item, 40, 48);
                Root.Add(_up.Root);
                _buy = hud.Button("row-buy-" + item, "仕入れ", 20, PickTarget.Buy, item, 84, 48);
                Root.Add(_buy.Root);
                _shelve = hud.Button("row-shelve-" + item, "棚へ", 20, PickTarget.Shelve, item, 70, 48);
                Root.Add(_shelve.Root);
                _unshelve = hud.Button("row-unshelve-" + item, "下げる", 20, PickTarget.Unshelve, item, 76, 48);
                Root.Add(_unshelve.Root);
            }

            public VisualElement Root { get; }

            public string Text => $"{_name.text} {_trend.text} {_wholesale.text} {_supply.text} {_warehouse.text} {_shelf.text} {_tag.text}";

            public static VisualElement Header()
            {
                var h = new VisualElement { name = "row-header", pickingMode = PickingMode.Ignore };
                h.style.flexDirection = FlexDirection.Row;
                h.style.height = 30;
                Cell(h, "h-cursor", 28, 18, Muted);
                Cell(h, "h-name", 140, 18, Muted).text = "品（基準価格）";
                Cell(h, "h-trend", 70, 18, Muted).text = "今日";
                Cell(h, "h-wholesale", 80, 18, Muted, TextAnchor.MiddleRight).text = "卸値";
                Cell(h, "h-supply", 56, 18, Muted, TextAnchor.MiddleRight).text = "問屋";
                Cell(h, "h-warehouse", 56, 18, Muted, TextAnchor.MiddleRight).text = "倉庫";
                Cell(h, "h-shelf", 56, 18, Muted, TextAnchor.MiddleRight).text = "棚";
                Cell(h, "h-tag", 226, 18, Muted, TextAnchor.MiddleCenter).text = "値札";
                return h;
            }

            public void Render(ShopFlow flow, ShopRun run, int item)
            {
                var rule = run.Rules.Item(item);
                var selected = flow.Row == item;
                Root.style.backgroundColor = selected ? RowSelected : new Color(0f, 0f, 0f, 0f);
                _cursor.text = selected ? "▶" : "";
                _name.text = $"{rule.Name}（{rule.BasePrice}）";
                var hot = item == run.Plan.HotItem;
                var cold = item == run.Plan.ColdItem;
                _trend.text = hot ? "流行" : cold ? "不人気" : "";
                _trend.style.color = hot ? Hot : Cold;
                _wholesale.text = run.Plan.Wholesale(item).ToString(CultureInfo.InvariantCulture);
                _supply.text = run.SupplyLeft[item].ToString(CultureInfo.InvariantCulture);
                _warehouse.text = run.Warehouse[item].ToString(CultureInfo.InvariantCulture);
                _shelf.text = run.Shelf[item].ToString(CultureInfo.InvariantCulture);
                _tag.text = $"{run.Tags[item]}%\n{Money(run.TagPrice(item))}";
                _down.Visible = true;
                _up.Visible = true;
                _buy.Visible = true;
                _shelve.Visible = true;
                _unshelve.Visible = true;
                _buy.Enabled = run.CheckBuy(item, 1) == Reject.None;
                _shelve.Enabled = run.CheckShelve(item, 1) == Reject.None;
                _unshelve.Enabled = run.CheckUnshelve(item, 1) == Reject.None;
                _down.Enabled = run.Tags[item] > ShopConfig.MinTag;
                _up.Enabled = run.Tags[item] < ShopConfig.MaxTag;
            }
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

            public void Set(string label, bool selected, bool enabled = true)
            {
                _label.text = label;
                _cursor.text = selected ? "▶" : "";
                _label.style.color = !enabled ? Muted : selected ? Accent : Light;
            }
        }
    }
}
