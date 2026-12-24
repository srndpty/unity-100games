using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。課題・予算・部品パレットとメニュー。</summary>
    internal sealed class ContraptionHud
    {
        private readonly VisualElement _palette;
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _challenge;
        private readonly Label _notice;
        private readonly Label _keys;
        private readonly List<Label> _slots = new();
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Label _saveMessage;
        private readonly Label _menuSaveMessage;
        private string _shownKey = string.Empty;

        public ContraptionHud(VisualElement root)
        {
            _play = root.Q("play");
            _menu = root.Q("menu");
            _challenge = root.Q<Label>("challenge");
            _notice = root.Q<Label>("notice");
            _keys = root.Q<Label>("keys");
            _palette = root.Q("palette");
            for (var i = 1; i <= Parts.KindCount; i++)
            {
                var slot = new Label($"{i} {Parts.Name((Part)i)}");
                slot.AddToClassList("slot");
                _palette.Add(slot);
                _slots.Add(slot);
            }

            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            _saveMessage = root.Q<Label>("save-message");
            _menuSaveMessage = root.Q<Label>("menu-save-message");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        /// <summary>メニューの項目の置き場。テスト用。</summary>
        internal VisualElement Items => _items;

        /// <summary>
        /// 画面座標（左下が原点）の下にあるパレットの部品。なければ <see cref="Part.Empty"/>。
        /// UI Toolkit のイベントではなく位置で照合するので、クリックはセルと同じ入力の列を通る（046）。
        /// </summary>
        public Part PartAt(Vector2 screen)
        {
            var panel = _palette.panel;
            if (panel == null || _palette.resolvedStyle.display == DisplayStyle.None ||
                _play.resolvedStyle.display == DisplayStyle.None)
            {
                return Part.Empty;
            }

            var point = RuntimePanelUtils.ScreenToPanel(
                panel, new Vector2(screen.x, Screen.height - screen.y));
            for (var i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].worldBound.Contains(point))
                {
                    return (Part)(i + 1);
                }
            }

            return Part.Empty;
        }

        /// <summary>
        /// 画面座標（左下が原点）の下にあるメニューの項目の番号。なければ -1。
        /// ボタンの clicked（離したとき）ではなく押下の位置で読むので、メニューのクリックもセル・パレットと
        /// 同じ入力の受付（フォーカス復帰直後は捨てる）を通る。
        /// </summary>
        public int MenuItemAt(Vector2 screen)
        {
            var panel = _items.panel;
            if (panel == null || _menu.style.display.value == DisplayStyle.None)
            {
                return -1;
            }

            var point = RuntimePanelUtils.ScreenToPanel(
                panel, new Vector2(screen.x, Screen.height - screen.y));
            for (var i = 0; i < _items.childCount; i++)
            {
                if (_items[i].worldBound.Contains(point))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>パレットの部品の札の中心（画面座標、左下が原点）。テスト用。</summary>
        internal Vector2 ScreenCenterOf(Part part) => ScreenCenter(_slots[(int)part - 1]);

        /// <summary>メニューの項目の中心（画面座標、左下が原点）。テスト用。</summary>
        internal Vector2 ScreenCenterOfItem(int index) => ScreenCenter(_items[index]);

        private static Vector2 ScreenCenter(VisualElement element)
        {
            var center = element.worldBound.center;
            var scale = Screen.height / element.panel.visualTree.worldBound.height;
            return new Vector2(center.x * scale, Screen.height - (center.y * scale));
        }

        public void Show(ContraptionFlow flow)
        {
            var saveMessage = Texts.WithClears(flow.SaveMessage, flow.UnsavedClears);
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.ScreenVersion,
                saveMessage,
                flow.Notice,
                flow.Challenge,
                flow.Selected,
                flow.Machine.TotalCost(),
                flow.Machine.PartCount(),
                flow.IsCleared(flow.Challenge),
                flow.Screen == FlowScreen.Run && flow.Simulation != null
                    ? Texts.RemainingMeters(flow.Simulation)
                    : -1);
            if (key == _shownKey)
            {
                return;
            }

            _shownKey = key;
            var playing = flow.Screen is FlowScreen.Edit or FlowScreen.Run;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _challenge.text = Texts.ChallengeLine(
                    flow.Challenge, flow.Machine, flow.IsCleared(flow.Challenge));
                if (flow.Screen == FlowScreen.Run && flow.Simulation != null)
                {
                    _challenge.text += "　" + Texts.RunLine(flow.Simulation);
                }
                _notice.text = flow.Notice ?? string.Empty;
                SetOrHide(_saveMessage, saveMessage);
                _keys.text = flow.Screen == FlowScreen.Edit ? Texts.EditGuide : Texts.RunGuide;
                // 部品の選択は編集の操作なので、実行中は隠す。
                _palette.style.display =
                    flow.Screen == FlowScreen.Edit ? DisplayStyle.Flex : DisplayStyle.None;
                for (var i = 0; i < _slots.Count; i++)
                {
                    _slots[i].EnableInClassList("selected", (int)flow.Selected == i + 1);
                }

                return;
            }

            _title.text = flow.Screen == FlowScreen.Confirm ? Texts.ConfirmTitle(flow.Confirming) : Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => string.Join("\n", Texts.ResultLines(flow.TotalRunTicks)),
                FlowScreen.Paused => "一時停止中",
                FlowScreen.Confirm => flow.ConfirmMessage,
                _ => string.Empty,
            };
            _menuNotice.text = flow.Notice ?? string.Empty;
            SetOrHide(_menuSaveMessage, flow.Screen == FlowScreen.Confirm ? string.Empty : saveMessage);
            _items.Clear();
            var items = flow.CurrentItems;
            for (var i = 0; i < items.Length; i++)
            {
                // クリックは ContraptionGame が押下の位置で読む（MenuItemAt）。ボタンには処理を持たせない。
                var button = new Button { text = items[i], focusable = false };
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                _items.Add(button);
            }
        }

        private static void SetOrHide(Label label, string text)
        {
            label.text = text;
            label.style.display = text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
