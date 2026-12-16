using System;
using Game.App;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。ミッション・軌道要素とメニュー。</summary>
    internal sealed class OrbitHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _mission;
        private readonly Label _elements;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public OrbitHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _mission = root.Q<Label>("mission");
            _elements = root.Q<Label>("elements");
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.FlightGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(OrbitFlow flow)
        {
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.HasSave,
                flow.Notice,
                flow.Mission,
                flow.Warp,
                flow.ThrottlePermille / 50,
                flow.ThrustOn,
                flow.HoldCount / 30,
                (int)flow.Ship.Altitude);
            if (key == _shownKey)
            {
                return;
            }

            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Flight;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _mission.text = Texts.MissionLine(flow.Mission, flow.IsCleared(flow.Mission)) +
                    (flow.HoldCount > 0 ? $"　維持 {flow.HoldCount * 100 / OrbitFlow.HoldTicks}%" : string.Empty);
                _elements.text = Texts.ElementsLine(flow.Ship) +
                    $"　スロットル {flow.ThrottlePermille / 10}%{(flow.ThrustOn ? "　噴射中" : string.Empty)}　{flow.Warp}x";
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => string.Join("\n", Texts.ResultLines(flow.TotalFlightTicks)),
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
