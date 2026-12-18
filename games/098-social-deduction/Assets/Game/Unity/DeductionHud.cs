using System;
using Game.App;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。役職・タスク・ログとメニュー。</summary>
    internal sealed class DeductionHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _status;
        private readonly Label _task;
        private readonly Label _log;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public DeductionHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _status = root.Q<Label>("status");
            _task = root.Q<Label>("task");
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

        public void Show(DeductionFlow flow)
        {
            var view = flow.View;
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.Notice,
                (int)view.Phase,
                view.PhaseTicksLeft / 60,
                view.TasksDoneTotal,
                view.Log.Count,
                view.KillCooldownLeft / 60,
                flow.CrewWins,
                flow.ImpostorWins);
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
                _status.text = Texts.StatusLine(view);
                _task.text = Texts.MyTaskLine(view);
                var start = Math.Max(0, view.Log.Count - 4);
                _log.text = string.Join("\n", view.Log.GetRange(start, view.Log.Count - start));
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(view, flow.CrewWins, flow.ImpostorWins)),
                FlowScreen.Paused => "一時停止中",
                _ => $"通算 クルー{flow.CrewWins}勝／妨害者{flow.ImpostorWins}勝",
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
