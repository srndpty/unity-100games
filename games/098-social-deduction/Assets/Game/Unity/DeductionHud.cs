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
        private readonly Label _transport;
        private readonly Label _menuTransport;
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private DeductionFlow _shownFlow;
        private int _shownVersion;

        /// <param name="clickItem">項目を描いた時の <see cref="DeductionFlow.MenuVersion"/> と、項目の番号。</param>
        public DeductionHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            Root = root;
            _transport = root.Q<Label>("transport");
            _menuTransport = root.Q<Label>("menu-transport");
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

        internal VisualElement Root { get; }

        public void Show(DeductionFlow flow)
        {
            var view = flow.View;
            var playing = flow.Screen == FlowScreen.Play;
            var menuChanged = _shownFlow != flow || _shownVersion != flow.MenuVersion;
            _shownFlow = flow;
            _shownVersion = flow.MenuVersion;
            if (menuChanged)
            {
                _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
                _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (playing)
            {
                var status = flow.WaitingForGuest ? "参加者を待っています" :
                    flow.WaitingForMatch ? "ホストの試合開始を待っています" : Texts.StatusLine(view);
                SetText(_status, status);
                SetText(_task, flow.WaitingForMatch || flow.WaitingForGuest ? string.Empty : Texts.MyTaskLine(view));
                var start = Math.Max(0, view.Log.Count - 4);
                SetText(_log, string.Join("\n", view.Log.GetRange(start, view.Log.Count - start)));
                SetText(_notice, flow.Notice ?? string.Empty);
                SetText(_transport, flow.TransportNotice ?? string.Empty);
                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            SetText(_body, flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(),
                FlowScreen.Result => string.Join(
                    "\n",
                    Texts.ResultLines(view, flow.CrewWins, flow.ImpostorWins, flow.IsProtected, flow.HasUnsaved)),
                FlowScreen.Paused => flow.UsesUdp ? "オンライン対戦は進行中" : "一時停止中",
                FlowScreen.RemakeConfirm => Texts.RemakeQuestion(flow.CrewWins, flow.ImpostorWins),
                _ => Texts.RecordLine(flow.CrewWins, flow.ImpostorWins, flow.IsProtected, flow.HasUnsaved),
            });
            SetText(_menuNotice, flow.Notice ?? flow.Outcome ?? string.Empty);
            SetText(_menuTransport, flow.TransportNotice ?? string.Empty);

            // 空の欄の余白で、ふだんのメニューの位置がずれないようにする
            _menuTransport.style.display = flow.TransportNotice != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (menuChanged)
            {
                // 項目の並びは取るたびに作られるので、変わったときだけ取る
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

        private static void SetText(Label label, string text)
        {
            if (label.text != text)
            {
                label.text = text;
            }
        }
    }
}
