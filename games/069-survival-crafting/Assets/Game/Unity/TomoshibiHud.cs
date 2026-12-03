#nullable enable
using System;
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
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（日・区間と残り時間・体力と空腹のゲージ・たいまつ・闇の警告）、
    /// 下の帯（所持品の枠・前の物の案内・拒否の理由）、右の札（レシピ 10 枚：キー・材料の手持ち・作れない理由）、タイトル・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、表示の元（画面の版・試合・Tick・所持品の版・採集）が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// 所持品の枠の意図には、描いた時の品目を載せる（063。当てるときに変わっていたら Core が拒否する）。
    /// </summary>
    public sealed class TomoshibiHud
    {
        public const string Title = "灯火の三夜";
        public const string Subtitle = "TOMOSHIBI ― 火を絶やさず、3 日を生き延びる";

        private static readonly Color WindowBg = new(0.09f, 0.09f, 0.11f, 0.96f);
        private static readonly Color BandBg = new(0.10f, 0.10f, 0.12f, 0.94f);
        private static readonly Color Border = new(0.98f, 0.70f, 0.30f, 1f);
        private static readonly Color Light = new(0.96f, 0.95f, 0.92f, 1f);
        private static readonly Color Muted = new(0.62f, 0.62f, 0.64f, 1f);
        private static readonly Color Accent = new(1f, 0.76f, 0.36f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Alert = new(1f, 0.48f, 0.40f, 1f);
        private static readonly Color NightColor = new(0.62f, 0.72f, 1f, 1f);
        private static readonly Color DuskColor = new(1f, 0.66f, 0.46f, 1f);
        private static readonly Color SlotBg = new(0.18f, 0.18f, 0.20f, 1f);
        private static readonly Color CardBg = new(0.16f, 0.16f, 0.18f, 1f);
        private static readonly Color CardOk = new(0.20f, 0.26f, 0.18f, 1f);
        private static readonly Color CardEdge = new(0.30f, 0.30f, 0.32f, 1f);

        private readonly TomoshibiIcons _icons;
        private readonly VisualElement _top;
        private readonly Label _day;
        private readonly Label _clock;
        private readonly Gauge _health;
        private readonly Gauge _hunger;
        private readonly Label _torch;
        private readonly Label _dark;

        private readonly VisualElement _bottom;
        private readonly Slot[] _slots = new Slot[SurvivalConfig.MaxSlots];
        private readonly ItemKind[] _drawn = new ItemKind[SurvivalConfig.MaxSlots];
        private readonly Label _hint;
        private readonly Label _notice;

        private readonly VisualElement _side;
        private readonly Card[] _cards = new Card[SurvivalConfig.RecipeCount];
        private readonly StringBuilder _sb = new();

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[SurvivalFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[SurvivalFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultStars;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[SurvivalFlow.ResultCount];

        private (int Version, int Serial, int Screen, long Tick, int Inventory, int Gather) _rendered = (-1, -1, -1, -1, -1, -2);

        public TomoshibiHud(VisualElement root, Font? font, TomoshibiIcons icons)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            _icons = icons ?? throw new ArgumentNullException(nameof(icons));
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
            _top.style.right = 0;
            _top.style.height = TomoshibiLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 32, Accent);
            logo.text = Title;
            logo.style.width = 200;
            _top.Add(logo);
            _day = Text("day", 28, Light);
            _day.style.width = 170;
            _top.Add(_day);
            _clock = Text("clock", 26, Light);
            _clock.style.width = 340;
            _top.Add(_clock);
            _health = new Gauge("health", "体力", new Color(0.86f, 0.30f, 0.28f, 1f));
            _top.Add(_health.Root);
            _hunger = new Gauge("hunger", "空腹", new Color(0.90f, 0.66f, 0.24f, 1f));
            _top.Add(_hunger.Root);
            _torch = Text("torch", 22, Accent);
            _torch.style.width = 200;
            _torch.style.marginLeft = 10;
            _top.Add(_torch);
            _dark = Text("dark", 24, Alert);
            _dark.style.flexGrow = 1;
            _dark.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_dark);

            // 下の帯：所持品の枠と案内（右の札の左まで）
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.right = TomoshibiLayout.SidePanel;
            _bottom.style.height = TomoshibiLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.paddingTop = 8;
            root.Add(_bottom);
            var slots = new VisualElement { pickingMode = PickingMode.Ignore };
            slots.style.flexDirection = FlexDirection.Row;
            _bottom.Add(slots);
            for (var i = 0; i < _slots.Length; i++)
            {
                _slots[i] = new Slot("slot-" + i);
                slots.Add(_slots[i].Root);
            }

            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginTop = 10;
            _bottom.Add(line);
            _hint = Text("hint", 21, Light);
            _hint.style.width = 900;
            line.Add(_hint);
            _notice = Text("notice", 22, Alert);
            _notice.style.flexGrow = 1;
            _notice.style.unityTextAlign = TextAnchor.MiddleRight;
            line.Add(_notice);

            // 右の札：レシピ
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = TomoshibiLayout.TopBand;
            _side.style.bottom = 0;
            _side.style.width = TomoshibiLayout.SidePanel;
            _side.style.backgroundColor = BandBg;
            _side.style.paddingLeft = 14;
            _side.style.paddingRight = 14;
            _side.style.paddingTop = 8;
            root.Add(_side);
            var head = Text("craft-head", 22, Muted);
            head.text = "クラフト（1〜0 キー / 札のクリック）";
            head.style.marginBottom = 4;
            _side.Add(head);
            for (var i = 0; i < _cards.Length; i++)
            {
                _cards[i] = new Card("recipe-" + i);
                _side.Add(_cards[i].Root);
            }

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.02f, 0.02f, 0.05f, 0.55f);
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
            goal.text = "昼に集めて作り、夜は明かりの中で過ごす";
            goal.style.marginTop = 18;
            titleBox.Add(goal);

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1600;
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
            pauseBox.style.width = 640;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                _pauseRows[i].Root.style.width = 560;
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
            _resultDetail = Text("result-detail", 26, Light);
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

        public string DayText => _day.text;

        public string ClockText => _clock.text;

        public string HealthText => _health.Text;

        public string HungerText => _hunger.Text;

        public string DarkText => _dark.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        public string ResultText => _outcome.text + "\n" + _resultStars.text + "\n" + _resultDetail.text;

        /// <summary>枠 <paramref name="slot"/> に描いた品目と数（テストの照合）。見えていない枠は (None, 0)。</summary>
        public (ItemKind Item, int Count) SlotShown(int slot) => _slots[slot].Visible ? (_drawn[slot], _slots[slot].Shown) : (ItemKind.None, 0);

        /// <summary>見えている枠の数。</summary>
        public int VisibleSlots
        {
            get
            {
                var n = 0;
                foreach (var s in _slots)
                {
                    if (s.Visible) { n++; }
                }

                return n;
            }
        }

        /// <summary>レシピの札の文（テストの照合）。</summary>
        public string CardText(int recipe) => _cards[recipe].Name.text + "\n" + _cards[recipe].Inputs.text + "\n" + _cards[recipe].Reason.text;

        /// <summary>レシピの札を作れる色で描いたか。</summary>
        public bool CardReady(int recipe) => _cards[recipe].Ready;

        public static string StarText(int stars) => new string('★', stars) + new string('☆', 3 - stars);

        /// <summary>Tick を秒（切り上げ）の文字にする。</summary>
        public static string Seconds(long ticks) => ((Math.Max(0, ticks) + SurvivalConfig.TicksPerSecond - 1) / SurvivalConfig.TicksPerSecond).ToString(CultureInfo.InvariantCulture);

        public static string HowToText(SurvivalRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return "・WASD / 矢印で歩く。E で前の物（なければ足元の物）を採る。歩くと採集は止まる。\n" +
                "・1〜0 キーか右の札のクリックでクラフト。材料が足りない・入らない・火から遠いときは理由が出て、何も減らない。\n" +
                $"・下の持ち物の枠を左クリックで使う（食べる・たいまつを灯す・近くの火にくべる）、右クリックで 1 個捨てる。持ち物は {rules.Slots} 枠、背負い袋で ＋{rules.BackpackSlots}。\n" +
                $"・1 日 = 昼 → 夕 → 夜（{Seconds(rules.DayTicks)} 秒）。夜に明かり（燃えている火・手に持つたいまつ）の外へ {Seconds(rules.DarkGrace)} 秒より長くいると体力が減る。\n" +
                "・火は燃料が減って消える。枝・草・丸太をくべて保つ。木を切るには斧、大岩を割るにはつるはしが要る。\n" +
                "・空腹が 0 になると体力が減る。木の実はそのまま食べられ、火の近くで焼くとよく満たされる。\n" +
                $"・{rules.Days} 日目の夜明けまで体力が残れば勝ち。闇の被害なし・体力 {rules.ThreeStarHealth} 以上で星が増える。Esc / Space で一時停止。";
        }

        /// <summary>枠の画面上の範囲（テストと撮影でクリックする位置を探す）。見えていなければ空。</summary>
        public Rect SlotBounds(int slot) => _slots[slot].Visible ? _slots[slot].Root.worldBound : Rect.zero;

        /// <summary>レシピの札の画面上の範囲。</summary>
        public Rect CardBounds(int recipe) => _cards[recipe].Root.worldBound;

        public Rect MenuRowBounds(FlowScreen screen, int i) => screen switch
        {
            FlowScreen.Title => _titleRows[i].Root.worldBound,
            FlowScreen.Paused => _pauseRows[i].Root.worldBound,
            FlowScreen.Result => _resultRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        /// <summary>
        /// パネルの座標の点が指すメニューの行・枠・札を意図にする。何もなければ null。時刻は呼ぶ側が付け直す。
        /// 右ボタンは所持品の枠だけに効く（1 個捨てる）。
        /// </summary>
        public Intent? HitTest(Vector2 p, SurvivalFlow flow, bool right = false)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (!right)
            {
                switch (flow.Screen)
                {
                    case FlowScreen.Title:
                        return MenuHit(_titleRows, p, flow);
                    case FlowScreen.Paused:
                        return MenuHit(_pauseRows, p, flow);
                    case FlowScreen.Result:
                        return MenuHit(_resultRows, p, flow);
                    case FlowScreen.HowTo:
                        return Intent.Press(InputButton.Confirm);
                    default:
                        break;
                }
            }

            if (flow.Screen != FlowScreen.Playing) { return null; }
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Visible || !_slots[i].Root.worldBound.Contains(p)) { continue; }

                // 空として描いた枠のクリックは何もしない。押した時刻まで Tick を進める間に物が入っても、見ていない物を使う・捨てることはない
                return _drawn[i] == ItemKind.None ? null : Intent.Slot(i, _drawn[i], right);
            }

            if (right) { return null; }
            for (var i = 0; i < _cards.Length; i++)
            {
                if (_cards[i].Root.worldBound.Contains(p)) { return Intent.Craft(i); }
            }

            return null;
        }

        private static Intent? MenuHit(Row[] rows, Vector2 p, SurvivalFlow flow)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Menu(i, flow.Version); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。表示の元が前回と同じなら書き換えない。</summary>
        public void Render(SurvivalFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Run;
            var key = (flow.Version, flow.Serial, (int)flow.Screen, run?.Tick ?? -1, run?.Inventory.Version ?? -1, run?.GatherCell ?? -2);
            if (key == _rendered) { return; }
            _rendered = key;

            var screen = flow.Screen;
            var inGame = run != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inGame);
            Show(_side, inGame);
            Show(_bottom, inGame && screen != FlowScreen.Result);

            if (screen == FlowScreen.Title)
            {
                _titleRows[SurvivalFlow.TitleStart].Set("はじめる", flow.MenuCursor == SurvivalFlow.TitleStart);
                _titleRows[SurvivalFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == SurvivalFlow.TitleHowTo);
                _titleRows[SurvivalFlow.TitleQuit].Set("終了", flow.MenuCursor == SurvivalFlow.TitleQuit);
            }

            if (screen == FlowScreen.HowTo) { _howToText.text = HowToText(flow.Rules); }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[SurvivalFlow.PauseResume].Set("再開", flow.MenuCursor == SurvivalFlow.PauseResume);
                _pauseRows[SurvivalFlow.PauseTitle].Set("タイトルへ（この試合は残りません）", flow.MenuCursor == SurvivalFlow.PauseTitle);
            }

            if (!inGame) { return; }
            RenderTop(run!);
            RenderCards(run!);
            if (screen == FlowScreen.Result)
            {
                RenderResult(flow, run!);
                return;
            }

            RenderBottom(flow, run!);
        }

        private void RenderTop(SurvivalRun run)
        {
            var rules = run.Rules;
            _day.text = $"{run.Day} 日目 / {rules.Days}";
            var t = run.TimeOfDay;
            var last = run.Day == rules.Days;
            switch (run.Phase)
            {
                case DayPhase.Night when run.Result == RunResult.Won:
                    _clock.text = "夜が明けた";
                    _clock.style.color = Accent;
                    break;
                case DayPhase.Day:
                    _clock.text = $"昼（夕方まで {Seconds(rules.DuskStart - t)} 秒）";
                    _clock.style.color = Light;
                    break;
                case DayPhase.Dusk:
                    _clock.text = $"夕（夜まで {Seconds(rules.NightStart - t)} 秒）";
                    _clock.style.color = DuskColor;
                    break;
                default:
                    _clock.text = $"夜（{(last ? "生還" : "夜明け")}まで {Seconds(rules.DayTicks - t)} 秒）";
                    _clock.style.color = NightColor;
                    break;
            }

            _health.Set(run.Health, rules.HealthMax);
            _hunger.Set(run.Hunger, rules.HungerMax);
            _torch.text = run.TorchFuel > 0 ? $"たいまつ {Seconds(run.TorchFuel)} 秒" : "";
            if (run.Phase == DayPhase.Night && run.DarkTicks > 0)
            {
                _dark.text = run.DarkTicks <= rules.DarkGrace ? $"闇の中！ {Seconds(rules.DarkGrace - run.DarkTicks + 1)} 秒で傷つく" : "闇に傷つけられている！ 明かりへ";
                _dark.style.color = Alert;
            }
            else
            {
                _dark.text = run.Phase == DayPhase.Night ? "明かりの中" : run.Phase == DayPhase.Dusk ? "夜までに明かりを" : "";
                _dark.style.color = run.Phase == DayPhase.Night ? Good : DuskColor;
            }
        }

        private void RenderCards(SurvivalRun run)
        {
            var recipes = run.Rules.Recipes;
            for (var i = 0; i < _cards.Length; i++)
            {
                var recipe = recipes[i];
                var c = _cards[i];
                var outcome = run.Check(SurvivalCommand.Craft(i));
                var icon = recipe.Output switch
                {
                    RecipeOutput.Fire => TomoshibiAtlas.FireTile(recipe.Fire),
                    RecipeOutput.Backpack => TomoshibiAtlas.Backpack,
                    _ => TomoshibiAtlas.ItemTile(recipe.Item),
                };
                c.SetIcon(_icons.Get(icon));
                c.Key.text = Texts.Key(i);
                var condition = Texts.Condition(recipe);
                var count = recipe.Output == RecipeOutput.Item && recipe.Count > 1 ? $" ×{recipe.Count}" : "";
                c.Name.text = condition.Length > 0 ? $"{recipe.Name}{count}　〈{condition}〉" : recipe.Name + count;
                _sb.Clear();
                foreach (var (item, need) in recipe.Inputs)
                {
                    if (_sb.Length > 0) { _sb.Append('・'); }
                    _sb.Append(Texts.Item(item)).Append(' ').Append(run.Inventory.Total(item).ToString(CultureInfo.InvariantCulture)).Append('/').Append(need.ToString(CultureInfo.InvariantCulture));
                }

                c.Inputs.text = _sb.ToString();
                c.Reason.text = outcome.Accepted ? "作れる" : Texts.Refusal(outcome.Reason);
                c.Ready = outcome.Accepted;
            }
        }

        private void RenderBottom(SurvivalFlow flow, SurvivalRun run)
        {
            var inv = run.Inventory;
            for (var i = 0; i < _slots.Length; i++)
            {
                var visible = i < inv.SlotCount;
                _slots[i].Visible = visible;
                Show(_slots[i].Root, visible);
                if (!visible) { continue; }
                var item = inv.ItemAt(i);
                _drawn[i] = item;
                _slots[i].Set(item == ItemKind.None ? null : _icons.Get(TomoshibiAtlas.ItemTile(item)), inv.CountAt(i), item == ItemKind.None ? "" : Texts.Item(item));
            }

            _hint.text = HintOf(run);
            _notice.text = flow.Notice;
        }

        /// <summary>前の物と手の届く火の案内。</summary>
        public static string HintOf(SurvivalRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            string what;
            if (run.GatherCell >= 0)
            {
                var total = Math.Max(1, run.GatherTotal);
                what = $"採集中：{Texts.Node(run.NodeAt(run.GatherCell))} {run.GatherProgress * 100 / total}%（歩くと止まる）";
            }
            else if (run.GatherTarget is var target and >= 0)
            {
                var outcome = run.Check(SurvivalCommand.Gather());
                what = outcome.Accepted ? $"E：{Texts.Node(run.NodeAt(target))}を採る" : $"E：{Texts.Node(run.NodeAt(target))}（{Texts.Refusal(outcome.Reason)}）";
            }
            else
            {
                what = "E：近くに採れる物がない";
            }

            // くべる先の火（上限の火しかなければ一番近い火）を出す。くべる命令と同じ選び方
            var fire = run.FeedTarget();
            if (fire < 0) { fire = run.NearestFire(false); }
            if (fire < 0) { return what; }
            var fuel = run.FuelAt(fire);
            return what + $"　手の届く火：{Texts.Fire(run.FireAt(fire))}（{(fuel > 0 ? $"残り {Seconds(fuel)} 秒" : "消えている")}）";
        }

        private void RenderResult(SurvivalFlow flow, SurvivalRun run)
        {
            var rules = run.Rules;
            var won = run.Result == RunResult.Won;
            _outcome.text = won ? $"{rules.Days} 日を生き延びた！" : Texts.Cause(run.Cause);
            _outcome.style.color = won ? Accent : Alert;
            _resultStars.text = StarText(run.Stars);
            var l = run.Ledger;
            var head = won ? $"体力 {run.Health} / {rules.HealthMax}　闇の被害 {l.DarkDamage}" : $"{run.Day} 日目の{Texts.Phase(run.Phase)}に倒れました（{Seconds(run.Tick)} 秒）";
            _resultDetail.text = $"{head}\n採集 {l.Gathers} 回　食事 {l.Meals} 回　置いた火 {l.FiresPlaced}　くべた {l.Feeds} 回\n" +
                $"★ 生き延びる　★ 闇の被害なし　★ 体力 {rules.ThreeStarHealth} 以上で終える";
            _resultRows[SurvivalFlow.ResultAgain].Set("もう一度（新しい試合）", flow.MenuCursor == SurvivalFlow.ResultAgain);
            _resultRows[SurvivalFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == SurvivalFlow.ResultTitle);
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

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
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

        /// <summary>ゲージ：名前・値の文字と、割合の棒。</summary>
        private sealed class Gauge
        {
            private readonly string _caption;
            private readonly Label _label;
            private readonly VisualElement _fill;

            public Gauge(string name, string caption, Color color)
            {
                _caption = caption;
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = 250;
                Root.style.marginRight = 14;
                _label = Text(name + "-label", 20, Light);
                Root.Add(_label);
                var back = new VisualElement { pickingMode = PickingMode.Ignore };
                back.style.height = 14;
                back.style.backgroundColor = new Color(0.22f, 0.22f, 0.24f, 1f);
                Root.Add(back);
                _fill = new VisualElement { name = name + "-fill", pickingMode = PickingMode.Ignore };
                _fill.style.height = 14;
                _fill.style.backgroundColor = color;
                back.Add(_fill);
            }

            public VisualElement Root { get; }

            public string Text => _label.text;

            public void Set(int value, int max)
            {
                _label.text = $"{_caption} {value.ToString(CultureInfo.InvariantCulture)} / {max.ToString(CultureInfo.InvariantCulture)}";
                _fill.style.width = Length.Percent(100f * Mathf.Clamp01(value / (float)Math.Max(1, max)));
                _label.style.color = value * 4 < max ? Alert : Light;
            }
        }

        /// <summary>所持品の枠：アイコン・数・名前。</summary>
        private sealed class Slot
        {
            private readonly VisualElement _icon;
            private readonly Label _count;
            private readonly Label _name;

            public Slot(string name)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.width = 78;
                Root.style.height = 80;
                Root.style.marginRight = 6;
                Root.style.backgroundColor = SlotBg;
                Frame(Root, Muted, 2, 6);
                _icon = new VisualElement { name = name + "-icon", pickingMode = PickingMode.Ignore };
                _icon.style.position = Position.Absolute;
                _icon.style.left = 10;
                _icon.style.top = 2;
                _icon.style.width = 56;
                _icon.style.height = 56;
                Root.Add(_icon);
                _count = Text(name + "-count", 22, Light);
                _count.style.position = Position.Absolute;
                _count.style.right = 4;
                _count.style.top = 32;
                Root.Add(_count);
                _name = Text(name + "-name", 15, Muted);
                _name.style.position = Position.Absolute;
                _name.style.left = 4;
                _name.style.bottom = 1;
                Root.Add(_name);
            }

            public VisualElement Root { get; }

            public bool Visible { get; set; }

            public int Shown { get; private set; }

            public void Set(Sprite? icon, int count, string label)
            {
                Shown = count;
                _icon.style.backgroundImage = icon == null ? new StyleBackground(StyleKeyword.None) : new StyleBackground(icon);
                _count.text = count > 1 ? count.ToString(CultureInfo.InvariantCulture) : "";
                _name.text = label;
            }
        }

        /// <summary>レシピの札：キー・アイコン・名前と条件・材料の手持ち・作れない理由。作れる札は緑に描く。</summary>
        private sealed class Card
        {
            private readonly VisualElement _icon;
            private bool _ready = true;

            public Card(string name)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.height = 86;
                Root.style.marginBottom = 4;
                Root.style.paddingLeft = 6;
                Key = Text(name + "-key", 30, Accent);
                Key.style.width = 34;
                Key.style.unityTextAlign = TextAnchor.MiddleCenter;
                Root.Add(Key);
                _icon = new VisualElement { name = name + "-icon", pickingMode = PickingMode.Ignore };
                _icon.style.width = 56;
                _icon.style.height = 56;
                _icon.style.marginRight = 8;
                Root.Add(_icon);
                var lines = new VisualElement { pickingMode = PickingMode.Ignore };
                lines.style.flexGrow = 1;
                Root.Add(lines);
                Name = Text(name + "-name", 22, Light);
                lines.Add(Name);
                Inputs = Text(name + "-inputs", 19, Light);
                lines.Add(Inputs);
                Reason = Text(name + "-reason", 17, Muted);
                lines.Add(Reason);
                Ready = false;
            }

            public VisualElement Root { get; }

            public Label Key { get; }

            public Label Name { get; }

            public Label Inputs { get; }

            public Label Reason { get; }

            public bool Ready
            {
                get => _ready;
                set
                {
                    if (_ready == value) { return; }
                    _ready = value;
                    Root.style.backgroundColor = value ? CardOk : CardBg;
                    Frame(Root, value ? Good : CardEdge, 2, 6);
                    Reason.style.color = value ? Good : Alert;
                    Inputs.style.color = value ? Light : Muted;
                }
            }

            public void SetIcon(Sprite sprite) => _icon.style.backgroundImage = new StyleBackground(sprite);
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
