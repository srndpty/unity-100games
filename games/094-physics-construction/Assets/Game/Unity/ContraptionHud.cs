using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。課題・予算・部品パレットとメニュー。</summary>
    internal sealed class ContraptionHud
    {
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
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public ContraptionHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _challenge = root.Q<Label>("challenge");
            _notice = root.Q<Label>("notice");
            _keys = root.Q<Label>("keys");
            var palette = root.Q("palette");
            for (var i = 1; i <= Parts.KindCount; i++)
            {
                var slot = new Label($"{i} {Parts.Name((Part)i)}");
                slot.AddToClassList("slot");
                palette.Add(slot);
                _slots.Add(slot);
            }

            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(ContraptionFlow flow)
        {
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.HasSave,
                flow.Notice,
                flow.Challenge,
                flow.Selected,
                flow.Machine.TotalCost(),
                flow.Machine.PartCount(),
                flow.IsCleared(flow.Challenge));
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
                _notice.text = flow.Notice ?? string.Empty;
                _keys.text = flow.Screen == FlowScreen.Edit ? Texts.EditGuide : Texts.RunGuide;
                for (var i = 0; i < _slots.Count; i++)
                {
                    _slots[i].EnableInClassList("selected", (int)flow.Selected == i + 1);
                }

                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => string.Join("\n", Texts.ResultLines(flow.TotalRunTicks)),
                FlowScreen.Paused => "一時停止中",
                _ => string.Empty,
            };
            _menuNotice.text = flow.Notice ?? string.Empty;
            _items.Clear();
            var items = flow.CurrentItems;
            for (var i = 0; i < items.Length; i++)
            {
                var index = i;
                var button = new Button(() => _clickItem(index)) { text = items[i] };
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                _items.Add(button);
            }
        }
    }
}
