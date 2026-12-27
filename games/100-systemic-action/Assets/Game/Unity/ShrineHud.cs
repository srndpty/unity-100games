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
        private readonly Action<int, int> _clickItem;
        private readonly Action<Button, Action> _connectAnswer;
        private string _shownKey = string.Empty;
        private int _shownVersion;
        private ShrineFlow _shownFlow;

        /// <param name="clickItem">項目を描いた時の <see cref="ShrineFlow.MenuVersion"/> と、項目の番号。</param>
        public ShrineHud(VisualElement root, Action<int, int> clickItem, Action<Button, Action> connectAnswer)
        {
            _clickItem = clickItem;
            _connectAnswer = connectAnswer;
            Root = root;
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

        internal VisualElement Root { get; }

        public void Show(ShrineFlow flow, int target)
        {
            var status = Texts.Objective(flow.Session, flow.Route);
            var key = string.Join(
                "|",
                flow.Screen,
                flow.MenuVersion,
                flow.Cursor,
                status,
                target,
                flow.Selected,
                flow.Route,
                flow.LastEffectFeedback);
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
                    "\n", Texts.ResultLines(
                        flow.Clears, flow.Solutions, flow.Route == CrossingRoute.FloatingPlank,
                        flow.IsProtected, flow.HasUnsaved)),
                FlowScreen.Paused => "一時停止中",
                FlowScreen.RemakeConfirm => Texts.RemakeQuestion(flow.Clears, flow.Solutions),
                _ => flow.Clears > 0
                    ? Texts.RecordLine(flow.Clears, flow.Solutions, flow.IsProtected)
                    : "素材の作用で祭壇を目指せ。",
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
