using System;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。仕掛け状態・ログとメニュー。</summary>
    internal sealed class ShrineHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _status;
        private readonly Label _log;
        private readonly Label _target;
        private readonly Label[] _tools;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public ShrineHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _status = root.Q<Label>("status");
            _log = root.Q<Label>("log");
            _target = root.Q<Label>("target");
            _tools = new[] { root.Q<Label>("fire"), root.Q<Label>("water"), root.Q<Label>("wind"), root.Q<Label>("electric") };
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(ShrineFlow flow, int target)
        {
            var status = Texts.Objective(flow.Session, flow.Route);
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.Notice,
                status,
                target,
                flow.Selected,
                flow.Route,
                flow.LastEffectFeedback,
                flow.Clears,
                flow.Solutions);
            if (key == _shownKey)
            {
                return;
            }

            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _status.text = status;
                _target.text = target < 0 ? "〈 E 〉空撃ち ／ Tab で対象" :
                    $"{flow.Session.World.Get(target).Name}　 〈 E 〉";
                _target.EnableInClassList("actionable", target >= 0);
                for (var i = 0; i < _tools.Length; i++)
                {
                    _tools[i].EnableInClassList("selected", i == (int)flow.Selected);
                }
                _log.text = flow.LastEffectFeedback;
                _log.style.display = string.IsNullOrEmpty(flow.LastEffectFeedback) ? DisplayStyle.None : DisplayStyle.Flex;
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(flow.Clears, flow.Solutions, flow.Route == CrossingRoute.FloatingPlank)),
                FlowScreen.Paused => "一時停止中",
                _ => flow.Clears > 0
                    ? $"通算{flow.Clears}回クリア／解法{flow.Solutions}種"
                    : "素材の作用で祭壇を目指せ。",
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
