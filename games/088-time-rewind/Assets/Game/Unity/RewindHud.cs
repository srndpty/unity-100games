#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer の HUD。上の帯（問題・緑のスイッチ・世界の時刻・履歴のゲージと巻き戻しの表示）、下の帯（知らせ・操作）、
    /// 重ねる画面（タイトル・遊び方・一覧・一時停止・結果）。見た目を決める状態が変わったときだけ書き換える。
    /// </summary>
    public sealed class RewindHud
    {
        public const int ReferenceWidth = 1920;
        public const int ReferenceHeight = 1080;
        public const int GaugeWidth = 360;

        private static readonly Color _panel = new(0.05f, 0.06f, 0.10f, 0.90f);
        private static readonly Color _dim = new(0.02f, 0.02f, 0.05f, 0.62f);
        private static readonly Color _selected = new(0.95f, 0.78f, 0.25f, 1f);
        private static readonly Color _item = new(1f, 1f, 1f, 0.08f);
        private static readonly Color _muted = new(0.70f, 0.72f, 0.80f);
        private static readonly Color _disabled = new(0.40f, 0.40f, 0.45f);
        private static readonly Color _hint = new(1f, 0.93f, 0.70f);
        private static readonly Color _danger = new(1f, 0.50f, 0.48f);
        private static readonly Color _good = new(0.55f, 1f, 0.45f);

        private readonly VisualElement _root;
        private readonly VisualElement _topBar;
        private readonly Label _heading;
        private readonly Label _switches;
        private readonly Label _time;
        private readonly Label _rewind;
        private readonly VisualElement _gauge;
        private readonly VisualElement _gaugeFill;
        private readonly VisualElement _bottomBar;
        private readonly Label _notice;
        private readonly Label _guide;
        private readonly VisualElement _overlay;
        private readonly Label _overlayTitle;
        private readonly Label _overlaySubtitle;
        private readonly Label _overlayBody;
        private readonly List<Label> _menuItems = new();
        private readonly Label _overlayFooter;

        private (int Screen, int Version, int Cursor, int Round, int Cleared, int Status, long World, long Immune, bool Rewinding, int History) _shown =
            (-1, -1, -1, -1, -1, -1, -1, -1, false, -1);

        public RewindHud(VisualElement root, Font? font, int levelCount)
        {
            if (root == null) { throw new ArgumentNullException(nameof(root)); }
            _root = root;
            root.Clear();
            if (font != null) { root.style.unityFontDefinition = FontDefinition.FromFont(font); }
            root.pickingMode = PickingMode.Ignore;
            Fill(root);

            _topBar = Bar(root, top: true);
            _heading = Text(_topBar, 32, Color.white, bold: true);
            _heading.style.flexGrow = 1;
            _switches = Text(_topBar, 26, RewindPalette.Immune, bold: true);
            _switches.style.marginRight = 36;
            _time = Text(_topBar, 26, _muted, bold: false);
            _time.style.marginRight = 24;
            _time.style.width = 150;
            _time.style.unityTextAlign = TextAnchor.MiddleRight;
            _rewind = Text(_topBar, 24, RewindPalette.RewindHud, bold: true);
            _rewind.style.width = 120;
            _rewind.style.unityTextAlign = TextAnchor.MiddleRight;
            _rewind.style.marginRight = 12;
            _gauge = new VisualElement { pickingMode = PickingMode.Ignore };
            _gauge.style.width = GaugeWidth;
            _gauge.style.height = 18;
            _gauge.style.flexShrink = 0;
            _gauge.style.backgroundColor = new Color(1f, 1f, 1f, 0.12f);
            Round(_gauge, 9);
            _topBar.Add(_gauge);
            _gaugeFill = new VisualElement { pickingMode = PickingMode.Ignore };
            _gaugeFill.style.height = 18;
            _gaugeFill.style.backgroundColor = RewindPalette.RewindHud;
            Round(_gaugeFill, 9);
            _gauge.Add(_gaugeFill);

            _bottomBar = Bar(root, top: false);
            _bottomBar.style.flexDirection = FlexDirection.Column;
            _bottomBar.style.alignItems = Align.FlexStart;
            _notice = Text(_bottomBar, 26, _hint, bold: false);
            _guide = Text(_bottomBar, 20, _muted, bold: false);

            _overlay = new VisualElement { name = "overlay", pickingMode = PickingMode.Ignore };
            Fill(_overlay);
            _overlay.style.backgroundColor = _dim;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            root.Add(_overlay);
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.width = 1100;
            card.style.backgroundColor = _panel;
            card.style.alignItems = Align.Center;
            Pad(card, 40);
            Round(card, 16);
            _overlay.Add(card);
            _overlayTitle = Text(card, 72, RewindPalette.Immune, bold: true);
            _overlaySubtitle = Text(card, 28, _muted, bold: false);
            _overlaySubtitle.style.marginTop = 8;
            _overlayBody = Text(card, 24, Color.white, bold: false);
            _overlayBody.style.marginTop = 22;
            _overlayBody.style.whiteSpace = WhiteSpace.Normal;
            _overlayBody.style.width = 1000;
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleLeft;
            var menu = new VisualElement { pickingMode = PickingMode.Ignore };
            menu.style.marginTop = 24;
            card.Add(menu);
            for (var i = 0; i < Math.Max(levelCount, 3); i++)
            {
                var item = Text(menu, 28, Color.white, bold: true);
                item.style.width = 600;
                item.style.height = 56;
                item.style.marginBottom = 8;
                item.style.flexShrink = 0;
                item.style.unityTextAlign = TextAnchor.MiddleCenter;
                Round(item, 10);
                _menuItems.Add(item);
            }

            _overlayFooter = Text(card, 20, _muted, bold: false);
            _overlayFooter.style.marginTop = 18;
        }

        public string HeadingText => _heading.text;
        public string SwitchesText => _switches.text;
        public string TimeText => _time.text;
        public string RewindText => _rewind.text;
        public string NoticeText => _notice.text;
        public bool TopBarVisible => _topBar.style.display != DisplayStyle.None;
        public bool OverlayVisible => _overlay.style.display != DisplayStyle.None;
        public string OverlayTitle => _overlayTitle.text;
        public string OverlayBody => _overlayBody.text;

        /// <summary>履歴のゲージの割合（0〜1）。</summary>
        public float GaugeFraction { get; private set; }

        /// <summary>重ねる画面の選べる項目（選んでいる項目の番号と、それぞれの文）。</summary>
        public (int Selected, IReadOnlyList<string> Items) Menu
        {
            get
            {
                var items = new List<string>();
                var selected = -1;
                for (var i = 0; i < _menuItems.Count; i++)
                {
                    if (_menuItems[i].style.display == DisplayStyle.None) { continue; }
                    if (_menuItems[i].userData is true) { selected = items.Count; }
                    items.Add(_menuItems[i].text);
                }

                return (selected, items);
            }
        }

        /// <summary>最後に描いた画面の版（クリックを押した時に描かれていた画面として Flow に渡す）。</summary>
        public int ShownVersion => _shown.Version;

        /// <summary>
        /// 画面の座標（左下が原点）の下にある重ねる画面の項目の番号。なければ -1。
        /// 当たりは描いた要素の <c>worldBound</c> で決める（バッチ実行の PlayMode でも同じ経路）。
        /// </summary>
        public int HitTest(Vector2 screen)
        {
            var panel = _root.panel;
            if (panel == null || _overlay.style.display == DisplayStyle.None) { return -1; }
            var point = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, UnityEngine.Screen.height - screen.y));
            for (var i = 0; i < _menuItems.Count; i++)
            {
                if (_menuItems[i].style.display != DisplayStyle.None && _menuItems[i].worldBound.Contains(point)) { return i; }
            }

            return -1;
        }

        public void Sync(RewindFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Run;
            var key = ((int)flow.Screen, flow.ScreenVersion, flow.Cursor, flow.Round, flow.ClearedCount, (int)(run?.Status ?? 0),
                run?.WorldTick ?? -1, run?.ImmuneTick ?? -1, flow.Rewinding, run?.HistoryCount ?? -1);
            if (key == _shown) { return; }
            _shown = key;

            var playing = run != null && flow.Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result;
            Show(_topBar, playing);
            Show(_bottomBar, playing);
            if (playing) { SyncPlay(flow, run!); }

            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    Overlay(Texts.Title, Texts.Subtitle, string.Empty, Texts.TitleItems, flow.Cursor, -1,
                        $"クリアした問題　{flow.ClearedCount} / {flow.LevelCount}　　{Texts.MenuGuide}");
                    break;
                case FlowScreen.HowTo:
                    Overlay("遊び方", "時間を巻き戻して、全ての緑のスイッチを押す", string.Join("\n\n", Texts.HowTo), Texts.HowToItems, 0, -1, "Enter・Esc・クリックで戻る");
                    break;
                case FlowScreen.Select:
                    SyncSelect(flow);
                    break;
                case FlowScreen.Paused:
                    Overlay("一時停止", Texts.Heading(flow.Levels.Levels[flow.LevelIndex]), string.Empty, Texts.PauseItems, flow.Cursor, -1, Texts.MenuGuide);
                    break;
                case FlowScreen.Result:
                    Overlay(Texts.Cleared, Texts.Heading(run!.Level), string.Join("\n", Texts.ResultLines(run, flow.BestTicks(flow.LevelIndex))),
                        Texts.ResultItems, flow.Cursor, flow.HasNextLevel ? -1 : 0, flow.HasNextLevel ? Texts.MenuGuide : "最後の問題です。" + Texts.MenuGuide);
                    _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
                    break;
                default:
                    Show(_overlay, false);
                    break;
            }
        }

        private void SyncPlay(RewindFlow flow, RewindRun run)
        {
            _heading.text = Texts.Heading(run.Level);
            _switches.text = run.Immune.GreenCount > 0 ? Texts.Switches(run) + (run.GoalOpen ? "　" + Texts.GoalOpen : string.Empty) : Texts.GoalOpen;
            _time.text = Texts.Seconds(run.WorldTick);
            _rewind.text = flow.Rewinding ? "◀◀" : string.Empty;
            GaugeFraction = run.HistoryCapacity > 0 ? Mathf.Clamp01((run.HistoryCount - 1) / (float)run.HistoryCapacity) : 0f;
            _gaugeFill.style.width = GaugeWidth * GaugeFraction;
            _gaugeFill.style.backgroundColor = flow.Rewinding && run.AtOldest ? _danger : RewindPalette.RewindHud;
            _guide.text = Texts.KeyGuide;

            if (run.Status == RunStatus.Fallen) { Notice(Texts.Fallen, _danger, true); }
            else if (run.Status == RunStatus.Cleared) { Notice(Texts.Cleared, _good, true); }
            else if (flow.Rewinding && run.AtOldest) { Notice(Texts.HistoryEnd + "（緑の物は進み続ける）", RewindPalette.RewindHud, true); }
            else if (flow.Rewinding) { Notice(Texts.Rewinding, RewindPalette.RewindHud, true); }
            else { Notice(run.Level.Hint, _hint, false); }
        }

        private void SyncSelect(RewindFlow flow)
        {
            var items = new List<string>();
            for (var i = 0; i < flow.LevelCount; i++)
            {
                var level = flow.Levels.Levels[i];
                items.Add(flow.IsCleared(i) ? $"{Texts.Heading(level)}　✓ {Texts.Seconds(flow.BestTicks(i))}" : Texts.Heading(level));
            }

            Overlay("問題をえらぶ", $"クリア {flow.ClearedCount} / {flow.LevelCount}", flow.Levels.Levels[flow.Cursor].Hint, items, flow.Cursor, -1, Texts.MenuGuide);
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            _overlay.style.backgroundColor = new Color(0.02f, 0.02f, 0.05f, 0.35f);
        }

        private void Overlay(string title, string subtitle, string body, IReadOnlyList<string> items, int cursor, int disabled, string footer)
        {
            Show(_overlay, true);
            _overlay.style.backgroundColor = _dim;
            _overlayTitle.text = title;
            _overlaySubtitle.text = subtitle;
            _overlayBody.text = body;
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleLeft;
            Show(_overlayBody, body.Length > 0);
            for (var i = 0; i < _menuItems.Count; i++)
            {
                var item = _menuItems[i];
                if (i >= items.Count)
                {
                    Show(item, false);
                    item.userData = false;
                    continue;
                }

                Show(item, true);
                var selected = i == cursor;
                item.text = items[i];
                item.userData = selected;
                item.style.backgroundColor = selected ? _selected : _item;
                item.style.color = i == disabled ? _disabled : selected ? Color.black : Color.white;
            }

            _overlayFooter.text = footer;
        }

        private void Notice(string text, Color color, bool bold)
        {
            _notice.text = text;
            _notice.style.color = color;
            _notice.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
        }

        private static VisualElement Bar(VisualElement root, bool top)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            bar.style.left = 0;
            bar.style.right = 0;
            if (top) { bar.style.top = 0; }
            else { bar.style.bottom = 0; }
            bar.style.height = top ? 84 : 96;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.Center;
            bar.style.paddingLeft = 48;
            bar.style.paddingRight = 48;
            bar.style.backgroundColor = new Color(0.03f, 0.03f, 0.06f, 0.75f);
            root.Add(bar);
            return bar;
        }

        private static void Show(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static void Fill(VisualElement element)
        {
            element.style.position = Position.Absolute;
            element.style.left = 0;
            element.style.right = 0;
            element.style.top = 0;
            element.style.bottom = 0;
        }

        private static Label Text(VisualElement parent, int size, Color color, bool bold)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            parent.Add(label);
            return label;
        }

        private static void Pad(VisualElement e, float p)
        {
            e.style.paddingLeft = p;
            e.style.paddingRight = p;
            e.style.paddingTop = p;
            e.style.paddingBottom = p;
        }

        private static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r;
            e.style.borderBottomRightRadius = r;
        }
    }
}
