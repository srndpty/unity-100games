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
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：タイトル・遊び方・上の帯（日・天気・所持金）・下の帯（体力・道具・持ち物・対象・案内）・
    /// 1 日目の手順・店・一時停止・夜の報告・結果。要素は作るときに 1 度だけ組み、毎フレーム文字と表示の有無だけを変える。
    /// 選択の印（▶）は固定幅の列に分ける（032）。
    /// </summary>
    public sealed class HidamariHud
    {
        public const string Title = "ひだまり農園";
        public const string Subtitle = "HIDAMARI FARM ― 7 日で畑をひらき、目標の所持金をめざそう";

        private static readonly Color WindowBg = new(0.13f, 0.10f, 0.07f, 0.90f);
        private static readonly Color Border = new(0.93f, 0.78f, 0.45f, 1f);
        private static readonly Color Light = new(0.98f, 0.96f, 0.90f, 1f);
        private static readonly Color Muted = new(0.80f, 0.75f, 0.66f, 1f);
        private static readonly Color Accent = new(1f, 0.84f, 0.42f, 1f);
        private static readonly Color Good = new(0.62f, 0.92f, 0.52f, 1f);
        private static readonly Color Alert = new(1f, 0.55f, 0.45f, 1f);
        private static readonly Color Rain = new(0.55f, 0.78f, 1f, 1f);

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[FarmFlow.TitleCount];
        private readonly Label _titleNotice;
        private readonly VisualElement _howTo;
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _weather;
        private readonly Label _money;
        private readonly VisualElement _bottom;
        private readonly Label _energy;
        private readonly VisualElement _energyFill;
        private readonly Label _tools;
        private readonly Label _bag;
        private readonly Label _target;
        private readonly Label _hint;
        private readonly Label _notice;
        private readonly VisualElement _guide;
        private readonly VisualElement _shop;
        private readonly Row[] _shopRows = new Row[FarmConfig.CropCount];
        private readonly Label _shopInfo;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[FarmFlow.PauseCount];
        private readonly Label _pauseProblem;
        private readonly VisualElement _confirm;
        private readonly Label _confirmQuestion;
        private readonly Row[] _confirmRows = new Row[FarmFlow.ConfirmCount];
        private readonly VisualElement _night;
        private readonly Label _nightTitle;
        private readonly Label _nightBody;
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _detail;
        private readonly Label _resultNotice;
        private readonly Row[] _resultRows = new Row[FarmFlow.ResultCount];

        public HidamariHud(VisualElement root, Font? font)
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

            // 上の帯（地図の上、高さ 64 px ほど）
            _top = Band("top");
            _top.style.top = 0;
            _top.style.height = 62;
            root.Add(_top);
            _day = Text("day", 32, Accent);
            _day.style.width = 360;
            _top.Add(_day);
            _weather = Text("weather", 28, Light);
            _weather.style.flexGrow = 1;
            _top.Add(_weather);
            _money = Text("money", 32, Light);
            _money.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_money);

            // 下の帯（地図の下、高さ 136 px ほど）
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.height = 134;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            root.Add(_bottom);
            var line1 = Line("bottom-1");
            _bottom.Add(line1);
            // 体力：ゲージ（残りの割合）と数
            var energyBox = new VisualElement { name = "energy-box", pickingMode = PickingMode.Ignore };
            energyBox.style.flexDirection = FlexDirection.Row;
            energyBox.style.alignItems = Align.Center;
            energyBox.style.width = 340;
            line1.Add(energyBox);
            var energyName = Text("energy-name", 26, Light);
            energyName.text = "体力";
            energyName.style.marginRight = 12;
            energyBox.Add(energyName);
            var track = new VisualElement { name = "energy-track", pickingMode = PickingMode.Ignore };
            track.style.width = 200;
            track.style.height = 24;
            track.style.backgroundColor = new Color(0.25f, 0.20f, 0.15f, 1f);
            track.style.borderTopWidth = 2;
            track.style.borderBottomWidth = 2;
            track.style.borderLeftWidth = 2;
            track.style.borderRightWidth = 2;
            track.style.borderTopColor = Border;
            track.style.borderBottomColor = Border;
            track.style.borderLeftColor = Border;
            track.style.borderRightColor = Border;
            track.style.borderTopLeftRadius = 6;
            track.style.borderTopRightRadius = 6;
            track.style.borderBottomLeftRadius = 6;
            track.style.borderBottomRightRadius = 6;
            track.style.overflow = Overflow.Hidden;
            energyBox.Add(track);
            _energyFill = new VisualElement { name = "energy-fill", pickingMode = PickingMode.Ignore };
            _energyFill.style.height = Length.Percent(100);
            _energyFill.style.backgroundColor = Good;
            track.Add(_energyFill);
            _energy = Text("energy", 24, Good);
            _energy.style.marginLeft = 12;
            energyBox.Add(_energy);
            _tools = Text("tools", 28, Light);
            _tools.style.flexGrow = 1;
            line1.Add(_tools);
            _bag = Text("bag", 24, Muted);
            _bag.style.unityTextAlign = TextAnchor.MiddleRight;
            line1.Add(_bag);
            var line2 = Line("bottom-2");
            _bottom.Add(line2);
            _target = Text("target", 26, Accent);
            _target.style.flexGrow = 1;
            _target.style.flexShrink = 0;
            line2.Add(_target);
            _notice = Text("notice", 26, Alert);
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;

            // 長い理由は 1 行に切り詰める（全文は一時停止の画面に出す）
            _notice.style.maxWidth = 1240;
            _notice.style.whiteSpace = WhiteSpace.NoWrap;
            _notice.style.overflow = Overflow.Hidden;
            _notice.style.textOverflow = TextOverflow.Ellipsis;
            line2.Add(_notice);
            _hint = Text("hint", 22, Muted);
            _bottom.Add(_hint);

            // 1 日目の手順（地図の左下の草地の上）
            _guide = Window("guide");
            _guide.style.position = Position.Absolute;
            _guide.style.left = 110;
            _guide.style.bottom = 150;
            _guide.style.width = 700;
            _guide.style.backgroundColor = new Color(0.13f, 0.10f, 0.07f, 0.78f);
            root.Add(_guide);
            var guideTitle = Text("guide-title", 26, Accent);
            guideTitle.text = "はじめての畑";
            _guide.Add(guideTitle);
            var guideBody = Text("guide-body", 22, Light);
            guideBody.style.whiteSpace = WhiteSpace.Normal;
            guideBody.text =
                "① 1 クワで畑の土を耕す　② 右上の種屋（Space）で種を買う\n" +
                "③ 3 種で種をまく　④ 2 じょうろで水をやる\n" +
                "⑤ 家の戸口で寝ると、水が入った作物が 1 夜育つ\n" +
                "⑥ 実ったら Space で収穫し、右下の出荷箱へ（その夜に売れる）";
            _guide.Add(guideBody);

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            _title.style.backgroundColor = new Color(0f, 0f, 0f, 0.35f);
            root.Add(_title);
            var logo = Text("title-main", 110, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.Add(logo);
            var sub = Text("title-sub", 28, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 28;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 560;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 32);
                menu.Add(_titleRows[i].Root);
            }

            _titleNotice = Text("title-notice", 24, Alert);
            _titleNotice.style.marginTop = 12;
            _titleNotice.style.whiteSpace = WhiteSpace.Normal;
            _titleNotice.style.maxWidth = 1200;
            _title.Add(_titleNotice);
            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "↑↓：選ぶ ／ Enter・Space：決定";
            titleHint.style.marginTop = 10;
            _title.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.backgroundColor = new Color(0.10f, 0.08f, 0.05f, 0.97f);
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 200;
            _howTo.style.right = 200;
            _howTo.style.top = 90;
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 25, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "7 日間で畑を育てて出荷し、最後の夜の精算で目標の所持金に届けば成功。\n" +
                "・WASD / 矢印で歩く（違う方向を短く押すと向きだけ変わる）。向いている隣のマスに Space / J で道具を使う。\n" +
                "・1 クワ：耕す　2 じょうろ：水やり　3 種：まく（Q / E で種を切り替え）。実った作物はどの道具でも収穫できる。\n" +
                "・作物は、水が入った夜の数で育つ。水をやらなかった夜は育たない。雨の朝は耕した土に水が入る。\n" +
                "・種屋（右上の台）で種を買う。出荷箱（右下）に入れた収穫物は、その夜に売れる。\n" +
                "・耕す・水やり・種まきは体力を使う。家の戸口で寝ると翌朝に戻る。毎朝自動でセーブする。\n" +
                "・Esc で一時停止（セーブしてタイトルへ戻れる。タイトルの「続きから」で再開）。\n\n" +
                "Enter / Space でタイトルへ";
            _howTo.Add(how);

            // 店
            _shop = Overlay("shop");
            root.Add(_shop);
            var shopBox = Window("shop-box");
            shopBox.style.width = 1040;
            _shop.Add(shopBox);
            var shopTitle = Text("shop-title", 40, Accent);
            shopTitle.text = "種屋";
            shopTitle.style.marginBottom = 8;
            shopBox.Add(shopTitle);
            for (var i = 0; i < _shopRows.Length; i++)
            {
                _shopRows[i] = new Row("shop-row-" + i, 28);
                shopBox.Add(_shopRows[i].Root);
            }

            _shopInfo = Text("shop-info", 26, Light);
            _shopInfo.style.marginTop = 12;
            _shopInfo.style.whiteSpace = WhiteSpace.Normal;
            shopBox.Add(_shopInfo);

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

            _pauseProblem = Text("pause-problem", 24, Alert);
            _pauseProblem.style.marginTop = 8;
            _pauseProblem.style.whiteSpace = WhiteSpace.Normal;
            pauseBox.Add(_pauseProblem);
            var pauseHint = Text("pause-hint", 22, Muted);
            pauseHint.text = "押していた移動キーは押し直してください";
            pauseHint.style.marginTop = 8;
            pauseBox.Add(pauseHint);

            // 上書き・保存せずに離れることの確認
            _confirm = Overlay("confirm");
            root.Add(_confirm);
            var confirmBox = Window("confirm-box");
            confirmBox.style.width = 1000;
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

            // 夜の報告
            _night = Overlay("night");
            root.Add(_night);
            _night.style.backgroundColor = new Color(0.02f, 0.03f, 0.10f, 0.72f);
            var nightBox = Window("night-box");
            nightBox.style.width = 720;
            _night.Add(nightBox);
            _nightTitle = Text("night-title", 42, Accent);
            _nightTitle.style.marginBottom = 10;
            nightBox.Add(_nightTitle);
            _nightBody = Text("night-body", 28, Light);
            _nightBody.style.whiteSpace = WhiteSpace.Normal;
            nightBox.Add(_nightBody);

            // 結果
            _result = Overlay("result");
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 820;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 76, Accent);
            resultBox.Add(_outcome);
            _detail = Text("detail", 26, Light);
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginBottom = 16;
            resultBox.Add(_detail);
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

        public static string Gold(long money) => $"{money:#,0} G";

        public void Render(FarmFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var s = flow.State;
            var inGame = s != null && screen is FlowScreen.Farm or FlowScreen.Shop or FlowScreen.Paused or FlowScreen.Night or FlowScreen.Result or FlowScreen.Confirm;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_shop, screen == FlowScreen.Shop);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_confirm, screen == FlowScreen.Confirm);
            Show(_night, screen == FlowScreen.Night);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_bottom, inGame);
            Show(_guide, s != null && screen == FlowScreen.Farm && s.Day == 1);

            if (screen == FlowScreen.Title)
            {
                _titleRows[FarmFlow.TitleStart].Set("はじめから", flow.MenuCursor == FarmFlow.TitleStart, true);
                _titleRows[FarmFlow.TitleContinue].Set("続きから", flow.MenuCursor == FarmFlow.TitleContinue, flow.CanContinue);
                _titleRows[FarmFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == FarmFlow.TitleHowTo, true);
                _titleRows[FarmFlow.TitleQuit].Set("終了", flow.MenuCursor == FarmFlow.TitleQuit, true);
                _titleNotice.text = flow.Notice;
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[FarmFlow.PauseResume].Set("再開", flow.MenuCursor == FarmFlow.PauseResume, true);
                _pauseRows[FarmFlow.PauseSaveTitle].Set("セーブしてタイトルへ", flow.MenuCursor == FarmFlow.PauseSaveTitle, true);
                _pauseRows[FarmFlow.PauseLeave].Set("セーブせずにタイトルへ", flow.MenuCursor == FarmFlow.PauseLeave, true);
                Show(_pauseRows[FarmFlow.PauseLeave].Root, flow.PauseItems > FarmFlow.PauseLeave);
                _pauseProblem.text = flow.SaveProblem;
                Show(_pauseProblem, flow.SaveProblem.Length > 0);
            }

            if (screen == FlowScreen.Confirm)
            {
                _confirmQuestion.text = flow.ConfirmQuestion;
                _confirmRows[FarmFlow.ConfirmNo].Set("やめる", flow.MenuCursor == FarmFlow.ConfirmNo, true);
                var yes = flow.Confirming switch
                {
                    ConfirmKind.StartNew => "置き換えて、はじめから",
                    ConfirmKind.SaveTitle => "置き換えて、タイトルへ",
                    _ => "セーブせずにタイトルへ",
                };
                _confirmRows[FarmFlow.ConfirmYes].Set(yes, flow.MenuCursor == FarmFlow.ConfirmYes, true);
            }

            if (!inGame) { return; }
            RenderBands(flow, s!);
            if (screen == FlowScreen.Shop) { RenderShop(flow, s!); }
            if (screen == FlowScreen.Night) { RenderNight(flow, s!); }
            if (screen == FlowScreen.Result) { RenderResult(flow, s!); }
        }

        private void RenderBands(FarmFlow flow, FarmState s)
        {
            var r = s.Rules;
            _day.text = s.Finished ? $"{r.Days} 日目の夜" : $"{s.Day} 日目 / {r.Days}";
            var today = s.IsRainToday ? "雨" : "晴れ";
            var tomorrow = s.Day < r.Days ? (Weather.IsRain(s.Seed, s.Day + 1, r) ? "雨" : "晴れ") : "―";
            _weather.text = $"天気：{today}　明日：{tomorrow}";
            _weather.style.color = s.IsRainToday ? Rain : Light;
            _money.text = $"所持金 {Gold(s.Money)}　目標 {Gold(r.GoalMoney)}";
            _money.style.color = s.Money >= r.GoalMoney ? Good : Light;

            var energyColor = s.Energy * 4 < r.MaxEnergy ? Alert : s.Energy * 2 < r.MaxEnergy ? Accent : Good;
            _energy.text = $"{s.Energy}";
            _energy.style.color = energyColor;
            _energyFill.style.width = Length.Percent(EnergyPercent(s.Energy, r.MaxEnergy));
            _energyFill.style.backgroundColor = energyColor;
            var seedName = r.Crop(s.SeedChoice).Name;
            _tools.text =
                Tool(s.Tool == Game.Core.Tool.Hoe, "1 クワ") + "　" +
                Tool(s.Tool == Game.Core.Tool.Can, "2 じょうろ") + "　" +
                Tool(s.Tool == Game.Core.Tool.Seeds, $"3 種：{seedName} ×{s.SeedCount(s.SeedChoice)}") + "　Q / E 種";
            var bag = new StringBuilder();
            for (var c = 0; c < FarmConfig.CropCount; c++)
            {
                if (s.ProduceCount(c) > 0) { bag.Append(bag.Length == 0 ? "収穫物 " : "・").Append(r.Crop(c).Name).Append('×').Append(s.ProduceCount(c)); }
            }

            long boxed = 0;
            for (var c = 0; c < FarmConfig.CropCount; c++) { boxed += (long)s.BinCount(c) * r.Crop(c).SellPrice; }
            if (boxed > 0) { bag.Append(bag.Length == 0 ? "" : "　").Append("出荷箱 ").Append(Gold(boxed)); }
            _bag.text = bag.ToString();
            _target.text = TargetText(s);
            _notice.text = flow.Notice;
            _hint.text = "WASD・矢印：歩く ／ Space・J：使う ／ 1・2・3：道具 ／ Q・E：種 ／ Esc：一時停止" + (flow.SaveProblem.Length > 0 ? "　※ セーブできていません" : "");
        }

        private static string Tool(bool selected, string label) => selected ? $"［{label}］" : label;

        /// <summary>向いているマスの説明。</summary>
        public static string TargetText(FarmState s)
        {
            var f = s.Farmer;
            int x = f.TargetX, y = f.TargetY;
            switch (FarmMap.At(x, y))
            {
                case Game.Core.Ground.Bed: return "家の戸口：寝て次の日へ";
                case Game.Core.Ground.Shop: return "種屋：種を買う";
                case Game.Core.Ground.ShipBox: return "出荷箱：収穫物を全て入れる（今夜精算）";
                case Game.Core.Ground.Field:
                    var p = s.PlotAt(x, y);
                    if (!p.Tilled) { return "畑：まだ耕していない"; }
                    var water = p.Watered ? "水あり" : "水なし";
                    if (!p.HasCrop) { return $"畑：耕した土（{water}）"; }
                    var c = s.Rules.Crop(p.Crop);
                    if (p.IsMature(s.Rules)) { return $"{c.Name}：実った！（Space で収穫）"; }
                    if (p.Growth >= c.GrowDays) { return $"{c.Name}：また実るまで あと {p.Regrow} 夜（{water}）"; }
                    return $"{c.Name}：{p.Growth} / {c.GrowDays} 夜（{water}）";
                default:
                    return "";
            }
        }

        private void RenderShop(FarmFlow flow, FarmState s)
        {
            var r = s.Rules;
            for (var i = 0; i < _shopRows.Length; i++)
            {
                var c = r.Crop(i);
                var regrow = c.Regrows ? $"その後 {c.RegrowDays} 夜ごと" : "1 回";
                var fits = c.GrowDays <= r.Days - s.Day;
                var label = $"{c.Name}　{c.SeedPrice} G　実るまで {c.GrowDays} 夜・{regrow}　売値 {c.SellPrice} G" + (fits ? "" : "　（最後の日までに実らない）");
                _shopRows[i].Set(label, flow.ShopCursor == i, fits);
            }

            var cost = (long)r.Crop(flow.ShopCursor).SeedPrice * flow.ShopCount;
            _shopInfo.text =
                $"{r.Crop(flow.ShopCursor).Name}の種 × {flow.ShopCount}　＝ {Gold(cost)}（所持金 {Gold(s.Money)}・持っている種 {s.SeedCount(flow.ShopCursor)}）\n" +
                (flow.Notice.Length > 0 ? flow.Notice + "\n" : "") +
                "↑↓：種を選ぶ ／ ←→・Q E：数 ／ Space・Enter：買う ／ Esc：閉じる";
        }

        private void RenderNight(FarmFlow flow, FarmState s)
        {
            var n = flow.LastNight;
            if (n == null) { return; }
            _nightTitle.text = $"{n.Day} 日目の夜";
            var b = new StringBuilder();
            b.Append("出荷の売上：").Append(Gold(n.Sales)).Append('\n');
            b.Append("育った作物：").Append(n.Grew).Append(" マス");
            if (n.Matured > 0) { b.Append("（うち実った ").Append(n.Matured).Append(" マス）"); }
            b.Append('\n');
            if (n.Finished)
            {
                b.Append("\n7 日間が終わりました。\n所持金 ").Append(Gold(s.Money)).Append("（目標 ").Append(Gold(s.Rules.GoalMoney)).Append("）\n\nEnter・Space で結果へ");
            }
            else
            {
                b.Append(n.RainTomorrow ? "朝は雨。耕した土に水が入った\n" : "朝は晴れ\n");
                if (flow.Notice.Length > 0) { b.Append(flow.Notice).Append('\n'); }
                b.Append("\nEnter・Space で ").Append(s.Day).Append(" 日目の朝へ").Append(flow.SaveProblem.Length > 0 ? "（セーブできていません）" : "（セーブしました）");
            }

            _nightBody.text = b.ToString();
        }

        private void RenderResult(FarmFlow flow, FarmState s)
        {
            var r = s.Rules;
            _outcome.text = s.Succeeded ? "目標達成！" : "目標に届かず";
            _outcome.style.color = s.Succeeded ? Good : Alert;
            var b = new StringBuilder();
            b.Append("所持金 ").Append(Gold(s.Money)).Append("（目標 ").Append(Gold(r.GoalMoney)).Append("・はじめ ").Append(Gold(r.StartMoney)).Append("）\n");
            b.Append("売上 ").Append(Gold(s.TotalSales)).Append("　種代 ").Append(Gold(s.TotalSeedCost)).Append("　損益 ").Append(Gold(s.TotalSales - s.TotalSeedCost)).Append("\n\n");
            for (var d = 1; d <= r.Days; d++)
            {
                b.Append(d).Append(" 日目　売上 ").Append(Gold(s.SalesOn(d))).Append("　種代 ").Append(Gold(s.SeedCostOn(d))).Append('\n');
            }

            _detail.text = b.ToString();
            _resultNotice.text = flow.Notice;
            Show(_resultNotice, flow.Notice.Length > 0);
            _resultRows[FarmFlow.ResultAgain].Set("もう一度（新しい天気）", flow.MenuCursor == FarmFlow.ResultAgain, true);
            _resultRows[FarmFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == FarmFlow.ResultTitle, true);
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

        /// <summary>体力のゲージの長さ（0〜100 %）。</summary>
        public static float EnergyPercent(int energy, int max) => max <= 0 ? 0f : Mathf.Clamp01(energy / (float)max) * 100f;

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
            b.style.right = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 40;
            b.style.paddingRight = 40;
            b.style.backgroundColor = new Color(0.10f, 0.08f, 0.05f, 0.92f);
            return b;
        }

        private static VisualElement Line(string name)
        {
            var l = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            l.style.flexDirection = FlexDirection.Row;
            l.style.alignItems = Align.Center;
            l.style.marginTop = 6;
            return l;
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

        /// <summary>メニューの 1 行：選択の印と項目名の列を固定幅に分ける（032）。選べない項目は薄く描く。</summary>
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

            public void Set(string label, bool selected, bool enabled)
            {
                _label.text = label;
                _cursor.text = selected ? "▶" : "";
                _label.style.color = !enabled ? Muted : selected ? Accent : Light;
            }
        }
    }
}
