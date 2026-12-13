#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer の HUD。上の帯（問題・手数）、右の一覧（今成り立っている規則／問題の一覧）、下の帯（ヒント・操作）、
    /// 中央の知らせ、重ねる画面（タイトル・遊び方・一時停止・結果）。見た目を決める状態が変わったときだけ書き換える。
    /// </summary>
    public sealed class RuleHud
    {
        public const int ReferenceWidth = 1920;
        public const int ReferenceHeight = 1080;

        /// <summary>右の一覧の幅（参照解像度の px）。盤の範囲（<see cref="RuleStageView.BoardArea"/>）と 16:10 でも重ならない。</summary>
        public const int SideWidth = 440;

        private static readonly Color _panel = new(0.05f, 0.05f, 0.09f, 0.88f);
        private static readonly Color _dim = new(0.02f, 0.02f, 0.05f, 0.72f);
        private static readonly Color _selected = new(0.95f, 0.78f, 0.25f, 1f);
        private static readonly Color _item = new(1f, 1f, 1f, 0.08f);
        private static readonly Color _muted = new(0.70f, 0.72f, 0.80f);
        private static readonly Color _disabled = new(0.40f, 0.40f, 0.45f);
        private static readonly Color _hint = new(1f, 0.93f, 0.70f);

        private readonly VisualElement _root;
        private readonly VisualElement _topBar;
        private readonly Label _levelLabel;
        private readonly Label _counterLabel;
        private readonly VisualElement _side;
        private readonly Label _sideHeading;
        private readonly VisualElement _ruleList;
        private readonly VisualElement _grid;
        private readonly List<Label> _cards = new();
        private readonly Label _sideDetail;
        private readonly VisualElement _bottomBar;
        private readonly Label _hintLabel;
        private readonly Label _guideLabel;
        private string _bannerText = string.Empty;
        private readonly VisualElement _overlay;
        private readonly Label _overlayTitle;
        private readonly Label _overlaySubtitle;
        private readonly Label _overlayBody;
        private readonly VisualElement _menu;
        private readonly List<Label> _menuItems = new();
        private readonly Label _overlayFooter;
        private readonly List<Label> _ruleLabels = new();
        private readonly StringBuilder _builder = new();

        private (int Screen, int Version, int Cursor, int Round, int PuzzleVersion, int Cleared, int Status) _shown = (-1, -1, -1, -1, -1, -1, -1);

        public RuleHud(VisualElement root, Font? font, int levelCount)
        {
            if (root == null) { throw new ArgumentNullException(nameof(root)); }
            _root = root;
            root.Clear();
            if (font != null) { root.style.unityFontDefinition = FontDefinition.FromFont(font); }
            root.pickingMode = PickingMode.Ignore;
            Fill(root);

            // 横は画面の両端・右端にそろえる（パネルは高さで拡縮するので、16:10〜21:9 で横の長さが変わる）。
            _topBar = Box(root, 0, 0, ReferenceWidth, 104, new Color(0, 0, 0, 0));
            Stretch(_topBar);
            _topBar.style.flexDirection = FlexDirection.Row;
            _topBar.style.justifyContent = Justify.SpaceBetween;
            _topBar.style.alignItems = Align.Center;
            _topBar.style.paddingLeft = 48;
            _topBar.style.paddingRight = 48;
            _levelLabel = Text(_topBar, 34, Color.white, bold: true);
            _counterLabel = Text(_topBar, 28, _muted, bold: false);

            _side = Box(root, 0, 116, SideWidth, 860, _panel);
            _side.style.left = StyleKeyword.Auto;
            _side.style.right = 32;
            Pad(_side, 28);
            _sideHeading = Text(_side, 26, _muted, bold: true);
            _sideHeading.style.marginBottom = 16;
            _ruleList = new VisualElement { pickingMode = PickingMode.Ignore };
            _side.Add(_ruleList);
            _grid = new VisualElement { pickingMode = PickingMode.Ignore };
            _grid.style.flexDirection = FlexDirection.Row;
            _grid.style.flexWrap = Wrap.Wrap;
            _side.Add(_grid);
            for (int i = 0; i < levelCount; i++)
            {
                var card = Text(_grid, 22, Color.white, bold: true);
                card.style.width = 64;
                card.style.height = 64;
                card.style.marginRight = 8;
                card.style.marginBottom = 8;
                card.style.flexShrink = 0;
                card.style.unityTextAlign = TextAnchor.MiddleCenter;
                card.style.whiteSpace = WhiteSpace.Normal;
                Round(card, 8);
                _cards.Add(card);
            }

            _sideDetail = Text(_side, 24, Color.white, bold: false);
            _sideDetail.style.marginTop = 20;
            _sideDetail.style.whiteSpace = WhiteSpace.Normal;

            _bottomBar = Box(root, 0, 984, ReferenceWidth, 96, new Color(0, 0, 0, 0));
            Stretch(_bottomBar);
            _bottomBar.style.paddingLeft = 48;
            _bottomBar.style.paddingRight = 48;
            _bottomBar.style.justifyContent = Justify.Center;
            _hintLabel = Text(_bottomBar, 24, _hint, bold: false);
            _guideLabel = Text(_bottomBar, 20, _muted, bold: false);


            _overlay = new VisualElement { name = "overlay", pickingMode = PickingMode.Ignore };
            Fill(_overlay);
            _overlay.style.backgroundColor = _dim;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            root.Add(_overlay);
            var card0 = new VisualElement { pickingMode = PickingMode.Ignore };
            card0.style.width = 1100;
            card0.style.backgroundColor = _panel;
            card0.style.alignItems = Align.Center;
            Pad(card0, 44);
            Round(card0, 16);
            _overlay.Add(card0);
            _overlayTitle = Text(card0, 72, new Color(1f, 0.86f, 0.30f), bold: true);
            _overlaySubtitle = Text(card0, 28, _muted, bold: false);
            _overlaySubtitle.style.marginTop = 8;
            _overlayBody = Text(card0, 24, Color.white, bold: false);
            _overlayBody.style.marginTop = 24;
            _overlayBody.style.whiteSpace = WhiteSpace.Normal;
            _overlayBody.style.width = 1000;
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            _menu = new VisualElement { pickingMode = PickingMode.Ignore };
            _menu.style.marginTop = 28;
            card0.Add(_menu);
            for (int i = 0; i < 3; i++)
            {
                var item = Text(_menu, 30, Color.white, bold: true);
                item.style.width = 520;
                item.style.height = 60;
                item.style.marginBottom = 10;
                item.style.unityTextAlign = TextAnchor.MiddleCenter;
                Round(item, 10);
                _menuItems.Add(item);
            }

            _overlayFooter = Text(card0, 20, _muted, bold: false);
            _overlayFooter.style.marginTop = 20;
        }

        public string LevelText => _levelLabel.text;
        public string CounterText => _counterLabel.text;
        /// <summary>行き詰まり・クリアの知らせ（下の帯のヒントの代わりに出す。なければ空）。</summary>
        public string BannerText => _bannerText;
        public bool OverlayVisible => _overlay.style.display != DisplayStyle.None;
        public string OverlayTitle => _overlayTitle.text;
        public string OverlayBody => _overlayBody.text;

        /// <summary>規則の一覧の各行（色の指定を除いた文）。</summary>
        public IReadOnlyList<string> RuleLines
        {
            get
            {
                var lines = new List<string>();
                foreach (var label in _ruleLabels)
                {
                    if (label.style.display != DisplayStyle.None) { lines.Add(label.userData as string ?? string.Empty); }
                }

                return lines;
            }
        }

        /// <summary>重ねる画面の選べる項目（選んでいる項目の番号と、それぞれの文）。</summary>
        public (int Selected, IReadOnlyList<string> Items) Menu
        {
            get
            {
                var items = new List<string>();
                int selected = -1;
                for (int i = 0; i < _menuItems.Count; i++)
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
        /// 画面の座標（左下が原点）の下にある項目の番号：重ねる画面のボタン、または一覧の札。なければ -1。
        /// 当たりは UI Toolkit のイベントではなく、描いた要素の <c>worldBound</c> で決める（バッチ実行の PlayMode でも同じ経路）。
        /// </summary>
        public int HitTest(Vector2 screen)
        {
            var panel = _root.panel;
            if (panel == null) { return -1; }
            var point = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, UnityEngine.Screen.height - screen.y));
            if (_overlay.style.display != DisplayStyle.None)
            {
                for (int i = 0; i < _menuItems.Count; i++)
                {
                    if (_menuItems[i].style.display != DisplayStyle.None && _menuItems[i].worldBound.Contains(point)) { return i; }
                }

                return -1;
            }

            if (_grid.style.display != DisplayStyle.None)
            {
                for (int i = 0; i < _cards.Count; i++)
                {
                    if (_cards[i].worldBound.Contains(point)) { return i; }
                }
            }

            return -1;
        }

        public void Sync(RuleFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var puzzle = flow.Puzzle;
            var key = ((int)flow.Screen, flow.ScreenVersion, flow.Cursor, flow.Round, puzzle?.Version ?? -1, flow.ClearedCount, (int)(puzzle?.Status ?? 0));
            if (key == _shown) { return; }
            _shown = key;

            bool playing = flow.Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result;
            Show(_topBar, playing);
            Show(_bottomBar, playing || flow.Screen == FlowScreen.Select);
            Show(_side, playing || flow.Screen == FlowScreen.Select);
            Show(_ruleList, playing);
            Show(_grid, flow.Screen == FlowScreen.Select);
            Show(_sideDetail, flow.Screen == FlowScreen.Select);

            if (playing && puzzle != null)
            {
                var level = flow.Levels.Levels[flow.LevelIndex];
                _levelLabel.text = Texts.LevelLabel(level);
                _counterLabel.text = Texts.Counter(puzzle);
                _sideHeading.text = "今のルール";
                SyncRules(puzzle.Rules, flow.Words);
                _guideLabel.text = Texts.KeyGuide;
                if (puzzle.Status == PuzzleStatus.Stuck && flow.Screen == FlowScreen.Play) { Hint(Texts.Stuck, new Color(1f, 0.55f, 0.50f), true); }
                else if (puzzle.Status == PuzzleStatus.Won && flow.Screen == FlowScreen.Play) { Hint(Texts.Won, new Color(0.55f, 1f, 0.45f), true); }
                else { Hint(level.Hint, _hint, false); }
            }
            else
            {
                Hint(string.Empty, _hint, false);
            }

            if (flow.Screen == FlowScreen.Select) { SyncSelect(flow); }

            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    Overlay(Texts.Title, Texts.Subtitle, $"クリアした問題　{flow.ClearedCount} / {flow.Levels.Count}", Texts.TitleItems, flow.Cursor, -1, Texts.MenuGuide);
                    break;
                case FlowScreen.HowTo:
                    Overlay("遊び方", "ルールは盤の上の言葉で決まる", string.Join("\n\n", Texts.HowTo), Texts.HowToItems, 0, -1, "Enter・Esc・クリックで戻る");
                    break;
                case FlowScreen.Paused:
                    Overlay("一時停止", Texts.LevelLabel(flow.Levels.Levels[flow.LevelIndex]), string.Empty, Texts.PauseItems, flow.Cursor, -1, Texts.MenuGuide);
                    break;
                case FlowScreen.Result:
                    int best = flow.BestMoves(flow.LevelIndex);
                    Overlay(
                        Texts.Won,
                        Texts.LevelLabel(flow.Levels.Levels[flow.LevelIndex]),
                        $"手数 {puzzle!.Moves}　戻した {puzzle.Undos}　この起動での最少 {best} 手",
                        Texts.ResultItems,
                        flow.Cursor,
                        flow.HasNextLevel ? -1 : 0,
                        flow.HasNextLevel ? Texts.MenuGuide : "最後の問題です。" + Texts.MenuGuide);
                    break;
                default:
                    Show(_overlay, false);
                    break;
            }
        }

        private void SyncRules(RuleSet rules, WordBook words)
        {
            var distinct = Texts.DistinctRules(rules);
            while (_ruleLabels.Count < distinct.Count)
            {
                var label = Text(_ruleList, 30, Color.white, bold: true);
                label.enableRichText = true;
                label.style.marginBottom = 10;
                _ruleLabels.Add(label);
            }

            for (int i = 0; i < _ruleLabels.Count; i++)
            {
                var label = _ruleLabels[i];
                if (i >= distinct.Count)
                {
                    Show(label, false);
                    continue;
                }

                var rule = distinct[i];
                _builder.Clear();
                Colored(Word.Noun(rule.Subject), words);
                _builder.Append(' ');
                Colored(Word.Is, words);
                _builder.Append(' ');
                Colored(rule.Complement, words);
                label.text = _builder.ToString();
                label.userData = Texts.Sentence(rule, words);
                Show(label, true);
            }

            if (distinct.Count == 0)
            {
                _sideHeading.text = "今のルール（なし）";
            }
        }

        private void Colored(Word word, WordBook words)
        {
            _builder.Append("<color=").Append(RulePalette.Hex(RulePalette.Word(word, words))).Append('>');
            _builder.Append(words.NameOf(word)).Append("</color>");
        }

        private void SyncSelect(RuleFlow flow)
        {
            _sideHeading.text = $"問題をえらぶ　クリア {flow.ClearedCount} / {flow.Levels.Count}";
            for (int i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                bool cleared = flow.IsCleared(i);
                card.text = cleared ? $"{i + 1}\n<size=16>✓ {flow.BestMoves(i)} 手</size>" : $"{i + 1}";
                card.enableRichText = true;
                bool selected = i == flow.Cursor;
                card.style.backgroundColor = selected ? _selected : cleared ? new Color(0.25f, 0.45f, 0.30f, 1f) : _item;
                card.style.color = selected ? Color.black : Color.white;
                card.userData = selected;
            }

            var level = flow.Levels.Levels[flow.Cursor];
            _sideDetail.text = $"{Texts.LevelLabel(level)}\n\n{level.Hint}";
            _hintLabel.text = string.Empty;
            _guideLabel.text = Texts.MenuGuide;
        }

        private void Overlay(string title, string subtitle, string body, IReadOnlyList<string> items, int cursor, int disabled, string footer)
        {
            Show(_overlay, true);
            _overlayTitle.text = title;
            _overlaySubtitle.text = subtitle;
            _overlayBody.text = body;
            Show(_overlayBody, body.Length > 0);
            for (int i = 0; i < _menuItems.Count; i++)
            {
                var item = _menuItems[i];
                if (i >= items.Count)
                {
                    Show(item, false);
                    continue;
                }

                Show(item, true);
                bool selected = i == cursor;
                item.text = items[i];
                item.userData = selected;
                item.style.backgroundColor = selected ? _selected : _item;
                item.style.color = i == disabled ? _disabled : selected ? Color.black : Color.white;
            }

            _overlayFooter.text = footer;
        }

        private void Hint(string text, Color color, bool notice)
        {
            _hintLabel.text = text;
            _hintLabel.style.color = color;
            _hintLabel.style.unityFontStyleAndWeight = notice ? FontStyle.Bold : FontStyle.Normal;
            _bannerText = notice ? text : string.Empty;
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

        private static void Stretch(VisualElement e)
        {
            e.style.width = StyleKeyword.Auto;
            e.style.left = 0;
            e.style.right = 0;
        }

        private static VisualElement Box(VisualElement parent, float left, float top, float width, float height, Color color)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.left = left;
            box.style.top = top;
            box.style.width = width;
            box.style.height = height;
            box.style.backgroundColor = color;
            Round(box, 14);
            parent.Add(box);
            return box;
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
