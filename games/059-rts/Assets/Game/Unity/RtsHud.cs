#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;
using Space = Game.Core.Space;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（資源・人口・時間・モードの案内）、右の板（選んだ物・指示・生産キュー）、
    /// 下の出来事の欄（マウスの下の物・出来事）、タイトル・遊び方・一時停止・結果。
    /// ボタンは UI Toolkit のイベントを使わず、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class RtsHud
    {
        public const string Title = "砂礫の砦";

        /// <summary>生産キューの行の数（設定の <see cref="GameConfig.QueueLimit"/> はこれ以下に限る）。</summary>
        public const int QueueRows = 5;
        public const string Subtitle = "SANDSTONE KEEP ― 資源を集め、兵を作り、相手の本拠地を壊す";

        private static readonly Color WindowBg = new(0.07f, 0.08f, 0.10f, 0.92f);
        private static readonly Color Border = new(0.78f, 0.66f, 0.42f, 1f);
        private static readonly Color Light = new(0.96f, 0.95f, 0.90f, 1f);
        private static readonly Color Muted = new(0.60f, 0.60f, 0.60f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.40f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.22f, 0.28f, 1f);
        private static readonly Color ButtonOff = new(0.14f, 0.15f, 0.17f, 1f);

        private static readonly UnitKind[] _barracksUnits = { UnitKind.Infantry, UnitKind.Archer, UnitKind.Siege };

        private readonly List<HudButton> _buttons = new();
        private readonly List<VisualElement> _blockers = new();
        private readonly StringBuilder _sb = new();
        private readonly VisualElement _top;
        private readonly Label _resources;
        private readonly Label _clock;
        private readonly Label _hint;
        private readonly VisualElement _side;
        private readonly Label _selection;
        private readonly Label _details;
        private readonly Label _stop;
        private readonly Label _attackMove;
        private readonly Label _buildBarracks;
        private readonly Label _buildDepot;
        private readonly Label _trainWorker;
        private readonly Label[] _trainSoldiers = new Label[3];
        private readonly Label _queueTitle;
        private readonly Label[] _queue = new Label[QueueRows];
        private readonly Label _cancelFoundation;
        private readonly VisualElement _logBox;
        private readonly Label _hover;
        private readonly Label _log;
        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[RtsFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[RtsFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[RtsFlow.ResultCount];
        private readonly int[] _queueEntries = new int[QueueRows];
        private string _logText = "";
        private int _logChanges = -1;

        public RtsHud(VisualElement root, Font? font)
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

            // 上の帯
            _top = Window("top");
            Place(_top, RtsLayout.MapLeft, RtsLayout.MapLeft + RtsLayout.MapWidth, 8, RtsLayout.MapPanelTop - 8);
            _top.style.flexDirection = FlexDirection.Row;
            _top.style.alignItems = Align.Center;
            _top.style.justifyContent = Justify.SpaceBetween;
            _top.style.paddingTop = 2;
            _top.style.paddingBottom = 2;
            root.Add(_top);
            _blockers.Add(_top);
            _resources = Text("resources", 26, Light);
            _top.Add(_resources);
            _hint = Text("hint", 24, Accent);
            _top.Add(_hint);
            _clock = Text("clock", 26, Light);
            _top.Add(_clock);

            // 右の板
            _side = Window("side");
            Place(_side, 1480, 1904, 8, 1072);
            root.Add(_side);
            _blockers.Add(_side);
            _selection = Text("selection", 30, Accent);
            _side.Add(_selection);
            _details = Text("details", 22, Light);
            _details.style.whiteSpace = WhiteSpace.Normal;
            _details.style.minHeight = 150;
            _side.Add(_details);
            var grid = Grid();
            _side.Add(grid);
            _stop = Button(grid, "stop", "停止（S）", UiAction.Stop);
            _attackMove = Button(grid, "attack-move", "攻撃移動（A）", UiAction.AttackMove);
            _buildBarracks = Button(grid, "build-barracks", "", UiAction.Build, building: BuildingKind.Barracks);
            _buildDepot = Button(grid, "build-depot", "", UiAction.Build, building: BuildingKind.Depot);
            _trainWorker = Button(grid, "train-worker", "", UiAction.Train, unit: UnitKind.Worker);
            for (var i = 0; i < _trainSoldiers.Length; i++) { _trainSoldiers[i] = Button(grid, "train-" + _barracksUnits[i], "", UiAction.Train, unit: _barracksUnits[i]); }
            _cancelFoundation = Button(grid, "cancel-foundation", "基礎を取り消す（全額を返す）", UiAction.CancelFoundation);
            _cancelFoundation.style.width = 380;
            _queueTitle = Text("queue-title", 22, Accent);
            _queueTitle.text = "生産キュー（押すと取り消し・全額を返す）";
            _queueTitle.style.marginTop = 8;
            _side.Add(_queueTitle);
            for (var i = 0; i < _queue.Length; i++)
            {
                _queue[i] = Button(_side, "queue-" + i, "", UiAction.CancelTrain, index: i);
                _queue[i].style.width = 380;
            }

            var always = Grid();
            always.style.position = Position.Absolute;
            always.style.left = 20;
            always.style.right = 20;
            always.style.bottom = 12;
            _side.Add(always);
            Button(always, "select-army", "全ての兵（Space）", UiAction.SelectArmy);
            Button(always, "select-idle", "暇な作業員（Tab）", UiAction.SelectIdleWorker);
            var pause = Button(always, "pause", "一時停止（Esc）", UiAction.Pause);
            pause.style.width = 380;

            // 下の出来事の欄
            _logBox = Window("log");
            Place(_logBox, RtsLayout.MapLeft, RtsLayout.MapLeft + RtsLayout.MapWidth, RtsLayout.MapPanelBottom + 8, 1072);
            root.Add(_logBox);
            _blockers.Add(_logBox);
            _hover = Text("hover", 22, Accent);
            _logBox.Add(_hover);
            _log = Text("log-lines", 22, Light);
            _log.style.whiteSpace = WhiteSpace.Normal;
            _logBox.Add(_log);

            // タイトル
            _title = Overlay("title", 0f);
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
            sub.style.backgroundColor = WindowBg;
            sub.style.paddingLeft = 16;
            sub.style.paddingRight = 16;
            sub.style.marginBottom = 28;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 520;
            _title.Add(menu);
            string[] titleItems = { "対戦を始める", "遊び方", "終了" };
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-" + i, 38);
                _titleRows[i].Set(titleItems[i], false);
                menu.Add(_titleRows[i].Root);
                _buttons.Add(new HudButton(_titleRows[i].Root, UiAction.Menu, index: i));
            }

            // 遊び方
            _howTo = Overlay("howto", 0.75f);
            root.Add(_howTo);
            var how = Window("howto-box");
            how.style.width = 1300;
            _howTo.Add(how);
            var howTitle = Text("howto-title", 40, Accent);
            howTitle.text = "遊び方";
            how.Add(howTitle);
            var howText = Text("howto-text", 25, Light);
            howText.style.whiteSpace = WhiteSpace.Normal;
            howText.text =
                "あなたは青（左上）、相手の CPU は赤（右下）。相手の本拠地を壊せば勝ち、自分の本拠地を壊されたら負けです。\n\n" +
                "・左クリックで自分のユニットや建物を選ぶ。左ドラッグで囲んで複数を選ぶ（Shift で足す・外す）。\n" +
                "・右クリックで指示：地面＝移動、敵＝攻撃、鉱石・木材＝採掘（作業員）、自分の基礎＝建設の続き。\n" +
                "・作業員を選んで B（兵舎）・V（補給所）を押し、置き場所を左クリック。資源は置いた瞬間に払います。\n" +
                "・建物を選ぶと右の板で生産を予約できます（本拠地＝作業員、兵舎＝歩兵・弓兵・攻城）。予約は押すと取り消せます。\n" +
                "・A を押してから左クリックで攻撃移動（途中の敵と戦いながら進む）。S で停止。Space で全ての兵、Tab で暇な作業員を選ぶ。\n" +
                "・人口が足りないと生産が止まります。補給所で増やしましょう。歩兵は近接、弓兵は遠くから、攻城は建物に強い。\n" +
                "・Esc：モードをやめる → 選択を外す → 一時停止。";
            how.Add(howText);
            var back = Text("howto-back", 26, Accent);
            back.text = "Enter / Esc / クリックで戻る";
            back.style.marginTop = 16;
            how.Add(back);
            _buttons.Add(new HudButton(how, UiAction.Menu, index: 0));

            // 一時停止
            _pause = Overlay("pause", 0.6f);
            root.Add(_pause);
            var pauseBox = Window("pause-box");
            pauseBox.style.width = 520;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 44, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            string[] pauseItems = { "続ける", "タイトルへ" };
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-" + i, 36);
                _pauseRows[i].Set(pauseItems[i], false);
                pauseBox.Add(_pauseRows[i].Root);
                _buttons.Add(new HudButton(_pauseRows[i].Root, UiAction.Menu, index: i));
            }

            // 結果
            _result = Overlay("result", 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 760;
            _result.Add(resultBox);
            _outcome = Text("outcome", 64, Accent);
            _outcome.style.unityFontStyleAndWeight = FontStyle.Bold;
            resultBox.Add(_outcome);
            _resultDetail = Text("result-detail", 25, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.marginBottom = 16;
            resultBox.Add(_resultDetail);
            string[] resultItems = { "もう一度（新しい試合）", "タイトルへ" };
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-" + i, 36);
                _resultRows[i].Set(resultItems[i], false);
                resultBox.Add(_resultRows[i].Root);
                _buttons.Add(new HudButton(_resultRows[i].Root, UiAction.Menu, index: i));
            }
        }

        public VisualElement Root { get; }

        /// <summary>パネルの座標の点にある、見えているボタンの意図（無ければ null）。押した時点の画面の版を付ける。</summary>
        public Intent? HitTest(Vector2 panelPoint, RtsFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            for (var i = _buttons.Count - 1; i >= 0; i--)
            {
                var b = _buttons[i];
                if (!IsShown(b.Element) || !b.Element.worldBound.Contains(panelPoint)) { continue; }

                // 予約の取り消しは、描いた行の予約の番号で指す（押すまでに先頭が完成して並びがずれても、別の予約を取り消さない）。
                var index = b.Action == UiAction.CancelTrain ? _queueEntries[b.Index] : b.Index;
                return Intent.Ui(b.Action, flow.Version, b.Unit, b.Building, index, selection: flow.SelectionVersion);
            }

            return null;
        }

        /// <summary>HUD の板・画面の上の点か（面のクリックにしない）。</summary>
        public bool Blocks(Vector2 panelPoint)
        {
            foreach (var e in _blockers)
            {
                if (IsShown(e) && e.worldBound.Contains(panelPoint)) { return true; }
            }

            return IsShown(_title) || IsShown(_howTo) || IsShown(_pause) || IsShown(_result);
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

        public void Render(RtsFlow flow, Vec2i? hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var match = flow.Match;
            var inMatch = match != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_top, inMatch);
            Show(_side, inMatch);
            Show(_logBox, inMatch);
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Select(screen == FlowScreen.Title && flow.MenuCursor == i); }
            for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Select(screen == FlowScreen.Paused && flow.MenuCursor == i); }
            for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Select(screen == FlowScreen.Result && flow.MenuCursor == i); }
            if (!inMatch) { return; }
            var m = match!;
            var t = m.TreasuryOf(RtsFlow.Human);
            _resources.text = $"鉱石 {t.Ore}　木材 {t.Wood}　人口 {m.SupplyUsed(RtsFlow.Human)} / {m.SupplyCap(RtsFlow.Human)}";
            _clock.text = $"時間 {Messages.Clock(m.Tick)}";
            _hint.text = flow.Mode switch
            {
                PointerMode.Place => $"{Messages.BuildingName(flow.PlaceKind)}を置く：左クリック（Shift で続ける）・右クリック / Esc でやめる",
                PointerMode.AttackMove => "攻撃移動：行き先を左クリック・右クリック / Esc でやめる",
                _ => "",
            };
            RenderSelection(flow, m);
            RenderLog(flow, m, hover);
            if (screen == FlowScreen.Result) { RenderResult(flow, m); }
        }

        private void RenderSelection(RtsFlow flow, Match m)
        {
            var rules = m.Rules;
            var units = flow.Selected;
            var building = flow.SelectedBuilding >= 0 ? m.BuildingById(flow.SelectedBuilding) : null;
            var hasWorker = false;
            var hasUnits = units.Count > 0;
            foreach (var id in units)
            {
                if (m.UnitById(id) is { Kind: UnitKind.Worker }) { hasWorker = true; }
            }

            Show(_stop, hasUnits);
            Show(_attackMove, hasUnits);
            Show(_buildBarracks, hasWorker);
            Show(_buildDepot, hasWorker);
            var t = m.TreasuryOf(RtsFlow.Human);
            SetButton(_buildBarracks, $"兵舎（B） {Messages.Cost(rules.CostOf(BuildingKind.Barracks))}", t.CanAfford(rules.CostOf(BuildingKind.Barracks)));
            SetButton(_buildDepot, $"補給所（V） {Messages.Cost(rules.CostOf(BuildingKind.Depot))}", t.CanAfford(rules.CostOf(BuildingKind.Depot)));
            var isBase = building is { Kind: BuildingKind.Base, Complete: true };
            var isBarracks = building is { Kind: BuildingKind.Barracks, Complete: true };
            Show(_trainWorker, isBase);
            SetButton(_trainWorker, $"作業員 {Messages.Cost(rules.CostOf(UnitKind.Worker))}", t.CanAfford(rules.CostOf(UnitKind.Worker)));
            for (var i = 0; i < _trainSoldiers.Length; i++)
            {
                var k = _barracksUnits[i];
                Show(_trainSoldiers[i], isBarracks);
                SetButton(_trainSoldiers[i], $"{Messages.UnitName(k)} {Messages.Cost(rules.CostOf(k))}", t.CanAfford(rules.CostOf(k)));
            }

            Show(_cancelFoundation, building is { Complete: false });
            var queue = building?.Queue;
            Show(_queueTitle, (isBase || isBarracks) && queue != null);
            for (var i = 0; i < _queue.Length; i++)
            {
                var show = queue != null && (isBase || isBarracks) && i < queue.Count;
                Show(_queue[i], show);
                if (!show) { continue; }
                var k = queue![i];
                _queueEntries[i] = queue.EntryId(i);
                var state = i != 0 ? "" : queue.Blocked switch
                {
                    QueueBlock.Supply => "　人口が足りない",
                    QueueBlock.NoSpace => "　出る所がない",
                    _ => $"　{queue.Progress * 100 / rules.TrainTicks(k)}%",
                };
                _queue[i].text = $"{i + 1}. {Messages.UnitName(k)}{state}　×";
            }

            _sb.Clear();
            if (building != null)
            {
                _selection.text = Messages.BuildingName(building.Kind) + (building.Complete ? "" : "（建設中）");
                _sb.Append("体力 ").Append(building.Hp).Append(" / ").Append(rules.MaxHp(building.Kind)).Append('\n');
                if (!building.Complete)
                {
                    _sb.Append("進み ").Append(building.Progress * 100 / rules.BuildTicks(building.Kind)).Append("%（作業員 ").Append(building.Builders).Append(" 人）\n");
                    _sb.Append("作業員を選んで右クリックで続きを建てる");
                }
                else if (building.Kind == BuildingKind.Depot)
                {
                    _sb.Append("人口の上限 +").Append(rules.Supply(BuildingKind.Depot));
                }
                else if (building.Kind == BuildingKind.Base)
                {
                    _sb.Append("資源の納め先。壊されたら負け");
                }
            }
            else if (units.Count == 1 && m.UnitById(units[0]) is { } u)
            {
                _selection.text = Messages.UnitName(u.Kind);
                Describe(u, rules);
            }
            else if (units.Count > 1)
            {
                _selection.text = $"{units.Count} 体を選択";
                var counts = new int[4];
                foreach (var id in units)
                {
                    if (m.UnitById(id) is { } x) { counts[(int)x.Kind]++; }
                }

                for (var k = 0; k < counts.Length; k++)
                {
                    if (counts[k] > 0) { _sb.Append(Messages.UnitName((UnitKind)k)).Append(' ').Append(counts[k]).Append("　"); }
                }
            }
            else if (flow.Inspected >= 0 && (m.UnitById(flow.Inspected) is { } foe))
            {
                _selection.text = "相手の" + Messages.UnitName(foe.Kind);
                Describe(foe, rules);
            }
            else if (flow.Inspected >= 0 && m.BuildingById(flow.Inspected) is { } fb)
            {
                _selection.text = "相手の" + Messages.BuildingName(fb.Kind);
                _sb.Append("体力 ").Append(fb.Hp).Append(" / ").Append(rules.MaxHp(fb.Kind));
            }
            else
            {
                _selection.text = "何も選んでいません";
                _sb.Append("左クリック・左ドラッグで選ぶ");
            }

            _details.text = _sb.ToString();
        }

        private void Describe(Unit u, GameRules rules)
        {
            _sb.Append("体力 ").Append(u.Hp).Append(" / ").Append(rules.MaxHp(u.Kind)).Append('\n');
            _sb.Append("指示：").Append(Messages.OrderName(u)).Append('\n');
            _sb.Append("実行：").Append(Messages.PhaseName(u.Phase)).Append('\n');
            if (u.CarryAmount > 0) { _sb.Append(Messages.ResourceName(u.CarryKind)).Append(' ').Append(u.CarryAmount).Append(" を運んでいる"); }
        }

        private void RenderLog(RtsFlow flow, Match m, Vec2i? hover)
        {
            _hover.text = hover is { } h ? HoverText(flow, m, h) : "";
            if (_logChanges == flow.Changes) { return; }
            _logChanges = flow.Changes;
            var text = string.Join("\n", flow.Log);
            if (text != _logText)
            {
                _logText = text;
                _log.text = text;
            }
        }

        private static string HoverText(RtsFlow flow, Match m, Vec2i p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= m.Grid.Width * Space.Cell || p.Y >= m.Grid.Height * Space.Cell) { return ""; }
            if (flow.UnitAt(p, RtsFlow.Human) is { } u) { return $"{Messages.UnitName(u.Kind)}（{Messages.OrderName(u)}）"; }
            if (flow.UnitAt(p, RtsFlow.Computer) is { } e) { return $"相手の{Messages.UnitName(e.Kind)}"; }
            if (flow.NodeAt(p) is { } n) { return $"{Messages.ResourceName(n.Kind)} 残り {n.Amount}"; }
            if (flow.BuildingAt(p, RtsFlow.Human) is { } b) { return Messages.BuildingName(b.Kind) + (b.Complete ? "" : "（建設中）"); }
            if (flow.BuildingAt(p, RtsFlow.Computer) is { } fb) { return "相手の" + Messages.BuildingName(fb.Kind); }
            return m.Grid.IsRock(Space.CellOf(p.X), Space.CellOf(p.Y)) ? "岩" : "";
        }

        private void RenderResult(RtsFlow flow, Match m)
        {
            _outcome.text = flow.Outcome switch
            {
                Outcome.Win => "勝利！",
                Outcome.Loss => "敗北…",
                _ => "引き分け",
            };
            var me = flow.Stats[RtsFlow.Human];
            var cpu = flow.Stats[RtsFlow.Computer];
            _resultDetail.text =
                $"時間 {Messages.Clock(m.Tick)}\n" +
                $"作ったユニット　あなた {me.Trained}・相手 {cpu.Trained}\n" +
                $"倒したユニット　あなた {me.Kills}・相手 {cpu.Kills}\n" +
                $"壊した建物　あなた {me.Razed}・相手 {cpu.Razed}\n" +
                $"集めた資源　あなた {me.Gathered}・相手 {cpu.Gathered}";
        }

        // ---- 部品 ----

        private Label Button(VisualElement parent, string name, string text, UiAction action, UnitKind unit = UnitKind.Worker, BuildingKind building = BuildingKind.Base, int index = -1)
        {
            var b = Text(name, 22, Light);
            b.text = text;
            b.style.backgroundColor = ButtonBg;
            b.style.width = 186;
            b.style.height = 40;
            b.style.marginRight = 6;
            b.style.marginBottom = 6;
            b.style.paddingLeft = 8;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.borderTopLeftRadius = 6;
            b.style.borderTopRightRadius = 6;
            b.style.borderBottomLeftRadius = 6;
            b.style.borderBottomRightRadius = 6;
            parent.Add(b);
            _buttons.Add(new HudButton(b, action, unit, building, index));
            return b;
        }

        private static void SetButton(Label b, string text, bool enabled)
        {
            b.text = text;
            b.style.color = enabled ? Light : Muted;
            b.style.backgroundColor = enabled ? ButtonBg : ButtonOff;
        }

        private static VisualElement Grid()
        {
            var g = new VisualElement { pickingMode = PickingMode.Ignore };
            g.style.flexDirection = FlexDirection.Row;
            g.style.flexWrap = Wrap.Wrap;
            return g;
        }

        private static VisualElement Overlay(string name, float dim)
        {
            var o = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Fill(o);
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            o.style.backgroundColor = new Color(0f, 0f, 0f, dim);
            return o;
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

        private static void Show(VisualElement e, bool visible)
        {
            var d = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) { e.style.display = d; }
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
            public HudButton(VisualElement element, UiAction action, UnitKind unit = UnitKind.Worker, BuildingKind building = BuildingKind.Base, int index = -1)
            {
                Element = element;
                Action = action;
                Unit = unit;
                Building = building;
                Index = index;
            }

            public VisualElement Element { get; }

            public UiAction Action { get; }

            public UnitKind Unit { get; }

            public BuildingKind Building { get; }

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
                Select(selected);
            }

            public void Select(bool selected)
            {
                var c = selected ? "▶" : "";
                if (_cursor.text != c) { _cursor.text = c; }
                _label.style.color = selected ? Accent : Light;
            }
        }
    }
}
