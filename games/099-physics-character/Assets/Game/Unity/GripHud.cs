using System;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。区間・タイムとメニュー。</summary>
    internal sealed class GripHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _status;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private string _shownKey = string.Empty;
        private int _shownVersion;
        private GripFlow _shownFlow;

        /// <param name="clickItem">項目を描いた時の <see cref="GripFlow.MenuVersion"/> と、項目の番号。</param>
        public GripHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            Root = root;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _status = root.Q<Label>("status");
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        internal VisualElement Root { get; }

        public void Show(GripFlow flow)
        {
            var key = string.Join(
                "|",
                flow.Screen,
                flow.MenuVersion,
                flow.Cursor,
                flow.Session.Section,
                flow.Session.ElapsedTicks / 6,
                flow.Session.DoorOpen,
                flow.Session.StateOf(Hand.Left),
                flow.Session.StateOf(Hand.Right));
            if (key == _shownKey && flow == _shownFlow)
            {
                return;
            }

            var menuChanged = _shownFlow != flow || _shownVersion != flow.MenuVersion;
            _shownFlow = flow;
            _shownVersion = flow.MenuVersion;
            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _status.text = Texts.StatusLine(flow.Session);
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n",
                    Texts.ResultLines(
                        flow.Session.ElapsedTicks, flow.BestTicks, flow.Clears,
                        flow.IsProtected, flow.HasUnsaved)),
                FlowScreen.Paused => "一時停止中",
                FlowScreen.RemakeConfirm => Texts.RemakeQuestion(flow.BestTicks, flow.Clears),
                _ => flow.BestTicks > 0
                    ? Texts.RecordLine(flow.BestTicks, flow.Clears, flow.IsProtected)
                    : "両手で掴んで、運んで、登れ。",
            };
            _menuNotice.text = flow.Notice ?? flow.Outcome ?? string.Empty;
            if (menuChanged)
            {
                var items = flow.CurrentItems;
                _items.Clear();
                var version = flow.MenuVersion;
                for (var i = 0; i < items.Length; i++)
                {
                    var index = i;
                    var button = new Button { text = items[i] };
                    void Click() => _clickItem(version, index);
                    if (flow.Screen == FlowScreen.RemakeConfirm) { _connectAnswer(button, Click); }
                    else { button.clicked += Click; }
                    button.AddToClassList("item");
                    _items.Add(button);
                }
            }

            for (var i = 0; i < _items.childCount; i++)
            {
                _items[i].EnableInClassList("cursor", i == flow.Cursor);
            }
        }
    }
}
