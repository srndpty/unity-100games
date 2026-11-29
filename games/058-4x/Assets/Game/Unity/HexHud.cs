#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（ターン・スコア・収入・研究）、右の板（選んだ物・都市を建てる・生産・研究・手番を終える）、
    /// 左下の出来事の欄（マウスの下のマス・出来事）、都市の名前、AI の手番の帯、タイトル・遊び方・一時停止・結果。
    /// ボタンは UI Toolkit のイベントを使わず、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class HexHud
    {
        public const string Title = "あけぼの六角記";
        public const string Subtitle = "HEXA DAWN ― 30 ターンで国を育て、スコアで競う";

        public static readonly Color[] CivColors = { new(0.92f, 0.36f, 0.30f, 1f), new(0.32f, 0.56f, 0.95f, 1f) };

        private static readonly Color WindowBg = new(0.08f, 0.09f, 0.12f, 0.90f);
        private static readonly Color Border = new(0.85f, 0.74f, 0.45f, 1f);
        private static readonly Color Light = new(0.96f, 0.95f, 0.90f, 1f);
        private static readonly Color Muted = new(0.62f, 0.62f, 0.62f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.40f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.22f, 0.28f, 1f);

        private static readonly Item[] _items = { Item.Settler, Item.Warrior, Item.Archer, Item.Horseman, Item.Swordsman, Item.Catapult, Item.Granary, Item.Library, Item.Walls };

        private readonly List<HudButton> _buttons = new();
        private readonly List<VisualElement> _blockers = new();
        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[MatchFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _top;
        private readonly Label _turn;
        private readonly Label _scores;
        private readonly Label _income;
        private readonly Label _research;
        private readonly VisualElement _side;
        private readonly Label _selection;
        private readonly Label _details;
        private readonly Label _found;
        private readonly Label _next;
        private readonly VisualElement _production;
        private readonly Label[] _itemRows = new Label[_items.Length];
        private readonly Label[] _techRows = new Label[Catalog.TechCount];
        private readonly Label _endTurn;
        private readonly VisualElement _logBox;
        private readonly Label _hover;
        private readonly Label _log;
        private readonly Label _banner;
        private readonly Label[] _cityLabels = new Label[HexStage.CitySlots];
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[MatchFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _detail;
        private readonly Row[] _resultRows = new Row[MatchFlow.ResultCount];

        public HexHud(VisualElement root, Font? font)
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

            for (var i = 0; i < _cityLabels.Length; i++)
            {
                var l = Text("city-" + i, 20, Light);
                l.style.position = Position.Absolute;
                l.style.width = 160;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                l.style.borderTopLeftRadius = 6;
                l.style.borderTopRightRadius = 6;
                l.style.borderBottomLeftRadius = 6;
                l.style.borderBottomRightRadius = 6;
                _cityLabels[i] = l;
                root.Add(l);
            }

            // 上の帯
            _top = Window("top");
            Span(_top, 20, SideWidth + 30, 12, 66);
            _top.style.flexDirection = FlexDirection.Row;
            _top.style.alignItems = Align.Center;
            _top.style.justifyContent = Justify.SpaceBetween;
            root.Add(_top);
            _blockers.Add(_top);
            _turn = Text("turn", 28, Accent);
            _top.Add(_turn);
            _scores = Text("scores", 24, Light);
            _top.Add(_scores);
            _income = Text("income", 24, Light);
            _top.Add(_income);
            _research = Text("research", 24, Light);
            _top.Add(_research);

            // 右の板
            _side = Window("side");
            Right(_side, 20, SideWidth, 12, 1066);
            root.Add(_side);
            _blockers.Add(_side);
            _selection = Text("selection", 28, Accent);
            _side.Add(_selection);
            _details = Text("details", 22, Light);
            _details.style.whiteSpace = WhiteSpace.Normal;
            _details.style.marginBottom = 6;
            _side.Add(_details);
            var actions = new VisualElement { pickingMode = PickingMode.Ignore };
            actions.style.flexDirection = FlexDirection.Row;
            _side.Add(actions);
            _found = Button("found", "都市を建てる（F）", UiAction.Found);
            actions.Add(_found);
            _next = Button("next", "次の部隊（Space）", UiAction.NextUnit);
            actions.Add(_next);

            _production = new VisualElement { name = "production", pickingMode = PickingMode.Ignore };
            _side.Add(_production);
            var prodTitle = Text("production-title", 22, Accent);
            prodTitle.text = "生産を選ぶ";
            prodTitle.style.marginTop = 6;
            _production.Add(prodTitle);
            var prodGrid = Grid();
            _production.Add(prodGrid);
            for (var i = 0; i < _items.Length; i++)
            {
                _itemRows[i] = Button("item-" + i, "", UiAction.Produce, item: _items[i]);
                _itemRows[i].style.width = 256;
                prodGrid.Add(_itemRows[i]);
            }

            var techTitle = Text("research-title", 22, Accent);
            techTitle.text = "研究を選ぶ";
            techTitle.style.marginTop = 10;
            _side.Add(techTitle);
            var techGrid = Grid();
            _side.Add(techGrid);
            for (var i = 0; i < _techRows.Length; i++)
            {
                _techRows[i] = Button("tech-" + i, "", UiAction.Research, tech: (Tech)i);
                _techRows[i].style.width = 256;
                techGrid.Add(_techRows[i]);
            }

            _endTurn = Button("end-turn", "手番を終える（Enter）", UiAction.EndTurn);
            _endTurn.style.position = Position.Absolute;
            _endTurn.style.left = 22;
            _endTurn.style.right = 22;
            _endTurn.style.bottom = 14;
            _endTurn.style.fontSize = 30;
            _endTurn.style.unityTextAlign = TextAnchor.MiddleCenter;
            _endTurn.style.backgroundColor = new Color(0.55f, 0.40f, 0.12f, 1f);
            _side.Add(_endTurn);

            // 左下の出来事の欄
            _logBox = Window("log");
            Span(_logBox, 20, SideWidth + 30, 800, 1066);
            root.Add(_logBox);
            _blockers.Add(_logBox);
            _hover = Text("hover", 22, Accent);
            _logBox.Add(_hover);
            _log = Text("log-lines", 22, Light);
            _log.style.whiteSpace = WhiteSpace.Normal;
            _logBox.Add(_log);

            _banner = Text("banner", 34, Light);
            _banner.text = "相手の番です…";
            _banner.style.position = Position.Absolute;
            _banner.style.left = 300;
            _banner.style.width = 400;
            _banner.style.top = 92;
            _banner.style.unityTextAlign = TextAnchor.MiddleCenter;
            _banner.style.backgroundColor = new Color(0.15f, 0.22f, 0.40f, 0.92f);
            root.Add(_banner);

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            root.Add(_title);
            var logo = Text("title-main", 104, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            logo.style.backgroundColor = WindowBg;
            logo.style.paddingLeft = 28;
            logo.style.paddingRight = 28;
            _title.Add(logo);
            var sub = Text("title-sub", 30, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 28;
            sub.style.backgroundColor = WindowBg;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 560;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 32);
                menu.Add(_titleRows[i].Root);
                _buttons.Add(new HudButton(_titleRows[i].Root, UiAction.Menu, index: i));
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "クリックか ↑↓ と Enter で選ぶ";
            titleHint.style.marginTop = 14;
            titleHint.style.backgroundColor = WindowBg;
            _title.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            Place(_howTo, 200, 1720, 90, 990);
            _howTo.style.backgroundColor = new Color(0.06f, 0.07f, 0.10f, 0.97f);
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 25, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "赤の国（あなた）と青の国（AI）が交代で手番を進める。30 ターンの後に、スコア（都市 10・人口 3・技術 5・建物 2・探索 10 マスごとに 1）の多い方が勝ち。相手の都市と開拓者を全て失わせても勝ち。\n" +
                "・部隊をクリックして選び、青いマスをクリックで移動、赤いマスの相手をクリックで攻撃。右クリックか Esc で選択を外す。\n" +
                "・開拓者は平地・草原・丘で「都市を建てる（F）」。都市は 3 マス以上離す。最初の手番に建てよう。\n" +
                "・都市をクリックして右の板で生産を選ぶ。研究も右の板で選ぶ。灰色の物は前提の技術がまだ（押すと理由が出る）。\n" +
                "・手番の終わりに、収穫 → 研究 → 生産 → 成長 → 回復 → 視界 → スコアの順に精算する。\n" +
                "・霧の中（暗いマス）は見えない。部隊と都市の周り 2 マスが見える。遺跡に入ると研究 +15。\n" +
                "・Enter で手番を終える。Space で次の部隊。Esc で一時停止。\n\n" +
                "クリックか Enter / Esc でタイトルへ";
            _howTo.Add(how);
            _buttons.Add(new HudButton(_howTo, UiAction.Menu, index: 0));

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
                _buttons.Add(new HudButton(_pauseRows[i].Root, UiAction.Menu, index: i));
            }

            // 結果
            _result = new VisualElement { name = "result", pickingMode = PickingMode.Ignore };
            Fill(_result);
            _result.style.alignItems = Align.Center;
            _result.style.justifyContent = Justify.Center;
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 700;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 80, Accent);
            resultBox.Add(_outcome);
            _detail = Text("detail", 28, Light);
            _detail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginBottom = 16;
            resultBox.Add(_detail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 480;
                resultBox.Add(_resultRows[i].Root);
                _buttons.Add(new HudButton(_resultRows[i].Root, UiAction.Menu, index: i));
            }
        }

        public VisualElement Root { get; }

        /// <summary>
        /// パネルの座標の点にある、見えているボタンの意図（無ければ null）。押した時点の画面の版を付ける。
        /// </summary>
        public Intent? HitTest(Vector2 panelPoint, MatchFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            for (var i = _buttons.Count - 1; i >= 0; i--)
            {
                var b = _buttons[i];
                if (IsShown(b.Element) && b.Element.worldBound.Contains(panelPoint)) { return Intent.Ui(b.Action, flow.Version, b.Item, b.Tech, b.Index); }
            }

            return null;
        }

        /// <summary>HUD の板の上の点か（盤のクリックにしない）。</summary>
        public bool Blocks(Vector2 panelPoint)
        {
            foreach (var e in _blockers)
            {
                if (IsShown(e) && e.worldBound.Contains(panelPoint)) { return true; }
            }

            return false;
        }

        /// <summary>見えているボタンの中心（パネルの座標）。テストと撮影で押す場所を探す。</summary>
        public Vector2? ButtonCenter(string name)
        {
            var e = Root.Q(name);
            return e != null && IsShown(e) ? e.worldBound.center : (Vector2?)null;
        }

        private static bool IsShown(VisualElement e)
        {
            for (var x = e; x != null; x = x.parent)
            {
                if (x.resolvedStyle.display == DisplayStyle.None || x.style.display == DisplayStyle.None) { return false; }
            }

            return true;
        }

        public void Render(MatchFlow flow, Camera camera, int hoverTile)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var view = flow.View;
            var inMatch = view != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inMatch);
            Show(_side, inMatch && screen == FlowScreen.Playing);
            Show(_logBox, inMatch && screen == FlowScreen.Playing);
            Show(_banner, flow.IsAiTurn);
            if (flow.IsAiTurn) { _banner.text = flow.Spectating ? $"{Messages.CivName(flow.Match!.Active)}の番…" : "相手の番です…"; }

            if (screen == FlowScreen.Title)
            {
                _titleRows[MatchFlow.TitleStart].Set("対戦を始める", flow.MenuCursor == MatchFlow.TitleStart);
                _titleRows[MatchFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == MatchFlow.TitleHowTo);
                _titleRows[MatchFlow.TitleWatch].Set("観戦（AI 対 AI）", flow.MenuCursor == MatchFlow.TitleWatch);
                _titleRows[MatchFlow.TitleQuit].Set("終了", flow.MenuCursor == MatchFlow.TitleQuit);
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[MatchFlow.PauseResume].Set("再開", flow.MenuCursor == MatchFlow.PauseResume);
                _pauseRows[MatchFlow.PauseTitle].Set("タイトルへ", flow.MenuCursor == MatchFlow.PauseTitle);
            }

            if (inMatch) { RenderMatch(flow, view!, hoverTile); }
            RenderCityLabels(inMatch ? view : null, camera);
            if (screen == FlowScreen.Result && flow.Match != null) { RenderResult(flow); }
        }

        private void RenderMatch(MatchFlow flow, CivView view, int hoverTile)
        {
            var rules = view.Rules;
            _turn.text = $"ターン {view.Turn} / {rules.Turns}";
            _scores.text = flow.Spectating ? $"スコア 赤 {view.Score(0)} ／ 青 {view.Score(1)}" : $"スコア あなた {view.Score(0)} ／ 相手 {view.Score(1)}";
            var inc = view.LastIncome;
            _income.text = $"{(flow.Spectating ? "赤の" : "")}収入 食 {inc.Food}・生 {inc.Production}・研 {inc.Science}";
            _research.text = view.Research == Tech.None
                ? $"研究：未選択（貯え {view.ScienceStock}）"
                : $"研究：{Catalog.Of(view.Research).Name} {view.ScienceStock}/{Catalog.Of(view.Research).Cost}";
            _research.style.color = view.Research == Tech.None ? Accent : Light;

            // 選んだ物
            UnitView? unit = null;
            foreach (var u in view.MyUnits())
            {
                if (u.Id == flow.SelectedUnit) { unit = u; }
            }

            City? city = null;
            foreach (var c in view.MyCities())
            {
                if (c.Id == flow.SelectedCity) { city = c; }
            }

            if (unit is { } su)
            {
                var info = su.Info;
                _selection.text = info.Name;
                var power = info.Strength <= 0 ? "戦えない" : info.Ranged > 0 ? $"強さ {info.Strength}・遠隔 {info.Ranged}（射程 {info.Range}）" : $"強さ {info.Strength}";
                _details.text = $"体力 {su.Hp}・移動 {su.MovesLeft}/{info.Moves}・{power}\n青：行ける所（見えている物から。霧の中の敵に気づくと途中で止まる）\n赤：攻撃できる相手";
            }
            else if (city != null)
            {
                var y = view.ExpectedYield(city.Id);
                var build = city.Production == Item.None ? "なし（下から選ぶ）" : $"{Catalog.Of(city.Production).Name} {city.ProductionProgress}/{Catalog.Of(city.Production).Cost}";
                _selection.text = city.Name;
                _details.text = $"人口 {city.Pop}・食料 {city.FoodStock}/{rules.GrowthCost(city.Pop)}・体力 {city.Hp}\n収穫の見込み：食 {y.Food}・生 {y.Production}・研 {y.Science}\n生産：{build}";
            }
            else
            {
                _selection.text = "選んでいない";
                _details.text = "部隊か都市をクリックして選ぶ。";
            }

            Show(_found, unit is { Kind: Item.Settler });
            Show(_production, city != null);
            if (city != null)
            {
                for (var i = 0; i < _items.Length; i++)
                {
                    var item = _items[i];
                    var info = Catalog.Of(item);
                    var can = view.CanBuild(city.Id, item);
                    var mark = city.Production == item ? "▶ " : "";
                    var why = can == Rejection.TechNotKnown ? $"（{Catalog.Of(info.Requires).Name}）" : can == Rejection.AlreadyBuilt ? "（済み）" : "";
                    _itemRows[i].text = $"{mark}{info.Name} {info.Cost}{why}";
                    _itemRows[i].style.color = can == Rejection.None ? (city.Production == item ? Accent : Light) : Muted;
                }
            }

            for (var i = 0; i < _techRows.Length; i++)
            {
                var t = (Tech)i;
                var info = Catalog.Of(t);
                if (view.IsKnown(t))
                {
                    _techRows[i].text = $"✓ {info.Name}";
                    _techRows[i].style.color = new Color(0.55f, 0.85f, 0.55f, 1f);
                }
                else
                {
                    var current = view.Research == t;
                    var locked = view.CanResearch(t) == Rejection.PrerequisiteMissing;
                    _techRows[i].text = $"{(current ? "▶ " : "")}{info.Name} {info.Cost}{(locked ? $"（{Catalog.Of(info.Prerequisite).Name}）" : "")}";
                    _techRows[i].style.color = current ? Accent : locked ? Muted : Light;
                }
            }

            _endTurn.text = flow.Spectating ? "観戦中（Esc で一時停止）" : flow.IsHumanTurn ? "手番を終える（Enter）" : "相手の番…";

            // 出来事の欄
            if (hoverTile >= 0 && view.TerrainAt(hoverTile) is { } terrain)
            {
                var ti = Catalog.Of(terrain);
                var move = ti.Passable ? $"移動 {ti.MoveCost}" : "通れない";
                var def = ti.DefensePercent > 0 ? $"・守り +{ti.DefensePercent} %" : "";
                _hover.text = $"{Catalog.Name(terrain)}：食 {ti.Food}・生 {ti.Production}・{move}{def}{(view.HasRuin(hoverTile) ? "・遺跡" : "")}";
            }
            else
            {
                _hover.text = hoverTile >= 0 ? "まだ見ていないマス" : "";
            }

            _log.text = string.Join("\n", flow.Log);
        }

        private void RenderCityLabels(CivView? view, Camera camera)
        {
            var panel = Root.panel;
            var cities = view?.KnownCities() ?? new List<CityView>();
            for (var i = 0; i < _cityLabels.Length; i++)
            {
                var show = panel != null && i < cities.Count;
                Show(_cityLabels[i], show);
                if (!show) { continue; }
                var c = cities[i];
                _cityLabels[i].text = c.Visible ? $"{c.Name} {c.Pop}" : "？";
                var band = CivColors[c.Owner];
                _cityLabels[i].style.backgroundColor = new Color(band.r * 0.55f, band.g * 0.55f, band.b * 0.55f, c.Visible ? 0.9f : 0.6f);
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(panel!, HexLayout.Center(c.Tile) + new Vector3(0f, -36f, 0f), camera);
                _cityLabels[i].style.left = p.x - 80;
                _cityLabels[i].style.top = p.y - 12;
            }
        }

        private void RenderResult(MatchFlow flow)
        {
            var m = flow.Match!;
            _outcome.text = flow.Spectating ? (m.Winner < 0 ? "引き分け" : $"{Messages.CivName(m.Winner)}の勝ち") : flow.Outcome switch
            {
                Outcome.Win => "勝利！",
                Outcome.Loss => "敗北",
                Outcome.Draw => "引き分け",
                _ => "",
            };
            var how = m.ByElimination ? "滅亡で決着" : $"{m.Rules.Turns} ターンのスコアで決着";
            int Cities(int civ)
            {
                var n = 0;
                foreach (var c in m.Cities) { n += c.Owner == civ ? 1 : 0; }
                return n;
            }

            string Name(int civ) => flow.Spectating ? Messages.CivName(civ) : civ == MatchFlow.Human ? "あなた" : "相手";
            _detail.text = $"{how}\n{Name(0)}：スコア {m.ScoreOf(0)}・都市 {Cities(0)}・技術 {m.Civs[0].KnownCount}\n{Name(1)}：スコア {m.ScoreOf(1)}・都市 {Cities(1)}・技術 {m.Civs[1].KnownCount}";
            _resultRows[MatchFlow.ResultAgain].Set("もう一度（新しい地図）", flow.MenuCursor == MatchFlow.ResultAgain);
            _resultRows[MatchFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == MatchFlow.ResultTitle);
        }

        // ---- 部品 ----

        private Label Button(string name, string text, UiAction action, Item item = Item.None, Tech tech = Tech.None)
        {
            var b = Text(name, 22, Light);
            b.text = text;
            b.style.backgroundColor = ButtonBg;
            b.style.paddingLeft = 10;
            b.style.paddingRight = 10;
            b.style.paddingTop = 4;
            b.style.paddingBottom = 4;
            b.style.marginRight = 8;
            b.style.marginBottom = 6;
            b.style.borderTopLeftRadius = 6;
            b.style.borderTopRightRadius = 6;
            b.style.borderBottomLeftRadius = 6;
            b.style.borderBottomRightRadius = 6;
            _buttons.Add(new HudButton(b, action, item, tech));
            return b;
        }

        private static VisualElement Grid()
        {
            var g = new VisualElement { pickingMode = PickingMode.Ignore };
            g.style.flexDirection = FlexDirection.Row;
            g.style.flexWrap = Wrap.Wrap;
            return g;
        }

        /// <summary>右の板の幅。右端に寄せるので、16:10 のように横の短い画面でも切れない（パネルは高さに合わせて拡縮する）。</summary>
        private const float SideWidth = 590f;

        /// <summary>左から右の余白までの幅いっぱいに置く。</summary>
        private static void Span(VisualElement e, float left, float right, float top, float bottom)
        {
            e.style.position = Position.Absolute;
            e.style.left = left;
            e.style.right = right;
            e.style.top = top;
            e.style.height = bottom - top;
        }

        /// <summary>右端に寄せて置く。</summary>
        private static void Right(VisualElement e, float right, float width, float top, float bottom)
        {
            e.style.position = Position.Absolute;
            e.style.right = right;
            e.style.width = width;
            e.style.top = top;
            e.style.height = bottom - top;
        }

        private static void Place(VisualElement e, float left, float right, float top, float bottom)
        {
            e.style.position = Position.Absolute;
            e.style.left = left;
            e.style.width = right - left;
            e.style.top = top;
            e.style.height = bottom - top;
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
            w.style.paddingLeft = 20;
            w.style.paddingRight = 20;
            w.style.paddingTop = 10;
            w.style.paddingBottom = 10;
            return w;
        }

        private readonly struct HudButton
        {
            public HudButton(VisualElement element, UiAction action, Item item = Item.None, Tech tech = Tech.None, int index = -1)
            {
                Element = element;
                Action = action;
                Item = item;
                Tech = tech;
                Index = index;
            }

            public VisualElement Element { get; }

            public UiAction Action { get; }

            public Item Item { get; }

            public Tech Tech { get; }

            public int Index { get; }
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
