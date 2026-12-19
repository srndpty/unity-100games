using System;
using Game.App;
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
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(ShrineFlow flow)
        {
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.Notice,
                (int)flow.Selected,
                flow.Session.World.Log.Count,
                flow.Session.CanReachAltar,
                flow.Clears);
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
                _status.text = Texts.StatusLine(flow.Session, flow.Selected);
                var log = flow.Session.World.Log;
                var start = Math.Max(0, log.Count - 3);
                var lines = new string[log.Count - start];
                for (var i = start; i < log.Count; i++)
                {
                    lines[i - start] = log[i];
                }

                _log.text = string.Join("\n", lines);
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(flow.Clears, flow.Solutions)),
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
