using System;
using Game.App;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。スコア・ロールバック計測とメニュー。</summary>
    internal sealed class RallyHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _score;
        private readonly Label _metrics;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private string _shownKey = string.Empty;

        public RallyHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _score = root.Q<Label>("score");
            _metrics = root.Q<Label>("metrics");
            _notice = root.Q<Label>("notice");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
        }

        public void Show(RallyFlow flow)
        {
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.Notice,
                flow.Session.State.LeftScore,
                flow.Session.State.RightScore,
                flow.Screen == FlowScreen.Play ? flow.Session.CurrentTick : 0,
                flow.Session.RollbackCount,
                flow.HashMismatch,
                flow.Wins,
                flow.Losses);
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
                _score.text = Texts.ScoreLine(flow.Session.State);
                _metrics.text = Texts.MetricsLine(flow.Session, flow.HashMismatch);
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(flow.Won, flow.Wins, flow.Losses)),
                FlowScreen.SyncFailed => "同期失敗",
                FlowScreen.Paused => flow.UsesUdp ? "通信対戦は進行中" : "一時停止中",
                _ => $"通算 {flow.Wins}勝 {flow.Losses}敗",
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
