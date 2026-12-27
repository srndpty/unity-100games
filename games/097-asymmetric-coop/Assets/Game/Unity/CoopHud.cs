using System;
using Game.App;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。役割別の手がかりとメニュー。</summary>
    internal sealed class CoopHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _status;
        private readonly Label _hint;
        private readonly Label _partner;
        private readonly Label _message;
        private readonly Label _notice;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private string _shownKey = string.Empty;
        private CoopFlow _shownFlow;

        /// <param name="root">画面のルート要素。</param>
        /// <param name="clickItem">ボタンを描いた時のメニューの版と、項目の番号を渡す。</param>
        public CoopHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            Root = root;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _status = root.Q<Label>("status");
            _hint = root.Q<Label>("hint");
            _partner = root.Q<Label>("partner");
            _message = root.Q<Label>("message");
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

        public void Show(CoopFlow flow)
        {
            var view = flow.View;
            var hint = Texts.HintLine(view);
            var partnerHint = flow.PartnerHint;
            var key = string.Join(
                "|",
                flow.Screen,
                flow.UsesUdp,
                flow.Cursor,
                flow.Notice,
                view.Puzzle,
                view.Won,
                hint,
                partnerHint,
                view.RemainingTicks / 60,
                view.Message,
                view.SymbolProgress,
                string.Join("-", view.DialCurrent),
                view.MyConfirm,
                view.PartnerConfirm,
                view.MySwitchProgress,
                view.PartnerSwitchProgress,
                view.PartnerConnected,
                flow.Clears,
                flow.MenuVersion);
            if (key == _shownKey && flow == _shownFlow)
            {
                return;
            }

            _shownFlow = flow;
            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                _status.text = Texts.RoleName(flow.MyRole) + "　" + Texts.StatusLine(view);
                _hint.text = hint;
                _partner.text = partnerHint;
                _partner.style.display = partnerHint.Length > 0
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
                _message.text = view.Message;
                _notice.text = flow.Notice ?? string.Empty;
                return;
            }

            var remake = flow.Screen == FlowScreen.RemakeConfirm;
            _menu.EnableInClassList("save-menu", flow.ShowsSaveItems || remake);
            _menu.EnableInClassList("remake", remake);
            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(view.Won, flow.Clears)),
                FlowScreen.RemakeConfirm => flow.RemakeBody,
                FlowScreen.Paused => flow.UsesUdp ? "オンライン中は時間が進みます" : "一時停止中",
                _ => $"通算クリア {flow.Clears}回",
            };
            _menuNotice.text = flow.Notice ?? string.Empty;
            _items.Clear();
            var items = flow.CurrentItems;
            var version = flow.MenuVersion;
            for (var i = 0; i < items.Length; i++)
            {
                var index = i;
                var button = new Button { text = items[i] };
                void Click() => _clickItem(version, index);
                if (flow.Screen == FlowScreen.RemakeConfirm) { _connectAnswer(button, Click); }
                else { button.clicked += Click; }
                button.AddToClassList("item");
                button.AddToClassList("item-" + i);
                button.EnableInClassList("cursor", i == flow.Cursor);
                button.EnableInClassList("done", flow.IsDone(i));
                _items.Add(button);
            }
        }
    }
}
