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
        private readonly Label _match;
        private readonly Label _menuMatch;
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private RallyFlow _shownFlow;
        private int _shownVersion;

        /// <param name="clickItem">項目を描いた時の <see cref="RallyFlow.MenuVersion"/> と、項目の番号。</param>
        public RallyHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            Root = root;
            _match = root.Q<Label>("match-notice");
            _menuMatch = root.Q<Label>("menu-match");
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

        internal VisualElement Root { get; }

        public void Show(RallyFlow flow)
        {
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
                SetText(_score, Texts.ScoreLine(flow.Session.State));
                SetText(_metrics, Texts.MetricsLine(flow.Session, flow.HashMismatch));
                SetText(_notice, flow.Notice ?? string.Empty);
                SetText(_match, flow.MatchNotice ?? string.Empty);
                return;
            }

            SetText(_title, Texts.Title);
            SetText(_subtitle, Texts.Subtitle);
            SetText(_body, flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result => string.Join(
                    "\n", Texts.ResultLines(flow.Won, flow.Wins, flow.Losses, flow.IsProtected, flow.HasUnsaved)),
                FlowScreen.SyncFailed => "同期失敗",
                FlowScreen.Paused => flow.UsesUdp ? "通信対戦は進行中" : "一時停止中",
                FlowScreen.RemakeConfirm => Texts.RemakeQuestion(flow.Wins, flow.Losses),
                _ => Texts.RecordLine(flow.Wins, flow.Losses, flow.IsProtected, flow.HasUnsaved),
            });
            SetText(_menuNotice, flow.Notice ?? flow.Outcome ?? string.Empty);
            SetText(_menuMatch, flow.MatchNotice ?? string.Empty);

            // 空の欄の余白で、ふだんのメニューの位置がずれないようにする
            _menuMatch.style.display = flow.MatchNotice != null ? DisplayStyle.Flex : DisplayStyle.None;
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
                    if (flow.InConfirm) { _connectAnswer(button, Click); }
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
