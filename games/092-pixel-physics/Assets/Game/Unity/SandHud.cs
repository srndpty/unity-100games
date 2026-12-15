using System;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。Flow の画面と Run の状態をそのまま写す。メニューの項目はクリックでも選べる。</summary>
    internal sealed class SandHud
    {
        private readonly VisualElement _play;
        private readonly VisualElement _menu;
        private readonly Label _goals;
        private readonly Label _notice;
        private readonly VisualElement _palette;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly VisualElement _items;
        private readonly Label _menuNotice;
        private readonly Action<int> _clickItem;
        private readonly VisualElement[] _slots = new VisualElement[Materials.KindCount];
        private string _shownKey = string.Empty;

        public SandHud(VisualElement root, Action<int> clickItem)
        {
            _clickItem = clickItem;
            _play = root.Q("play");
            _menu = root.Q("menu");
            _goals = root.Q<Label>("goals");
            _notice = root.Q<Label>("notice");
            _palette = root.Q("palette");
            root.Q<Label>("keys").text = Texts.PlayGuide;
            _title = root.Q<Label>("title");
            _subtitle = root.Q<Label>("subtitle");
            _body = root.Q<Label>("body");
            _items = root.Q("items");
            _menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
            for (var kind = 1; kind <= Materials.KindCount; kind++)
            {
                var slot = new VisualElement();
                slot.AddToClassList("slot");
                slot.style.backgroundColor = MaterialColors.Swatch((Material)kind);
                var label = new Label($"{kind} {Texts.MaterialName((Material)kind)}");
                label.AddToClassList("slot-label");
                slot.Add(label);
                _palette.Add(slot);
                _slots[kind - 1] = slot;
            }
        }

        public Label Title => _title;

        public VisualElement Items => _items;

        /// <summary>遊ぶ画面の目標の表示（テスト用）。</summary>
        public string GoalsText => _goals.text;

        public void Show(SandFlow flow)
        {
            var run = flow.Run;
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.HasSave,
                flow.Notice,
                flow.Selected,
                flow.BrushRadius,
                flow.TimeFrozen,
                run?.World.Seed,
                run?.GoalTick,
                run?.Goal.WaterPooled,
                run?.Goal.WoodBurned,
                run?.Goal.SandPiled);
            if (key == _shownKey)
            {
                return;
            }

            _shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            _play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            _menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing && run != null)
            {
                _goals.text = string.Join("\n", Texts.GoalLines(run.Goal, flow.Config)) +
                    $"\nブラシ径 {flow.BrushRadius * 2 + 1}" + (flow.TimeFrozen ? "　時間停止中" : string.Empty);
                _notice.text = flow.Notice ?? string.Empty;
                for (var kind = 1; kind <= Materials.KindCount; kind++)
                {
                    _slots[kind - 1].EnableInClassList("selected", flow.Selected == (Material)kind);
                }

                return;
            }

            _title.text = Texts.Title;
            _subtitle.text = Texts.Subtitle;
            _body.text = flow.Screen switch
            {
                FlowScreen.HowTo => Texts.HowToBody(flow.Config),
                FlowScreen.Result when run != null => string.Join("\n", Texts.ResultLines(run)),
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
