using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD。Flow の画面と Run の状態をそのまま写す。メニューの項目はクリックでも選べる。</summary>
    internal sealed class VoxelHud
    {
        private readonly VisualElement play;
        private readonly VisualElement menu;
        private readonly Label goals;
        private readonly VisualElement reticle;
        private readonly Label notice;
        private readonly VisualElement hotbar;
        private readonly Label title;
        private readonly Label subtitle;
        private readonly Label body;
        private readonly VisualElement items;
        private readonly Label menuNotice;
        private readonly Action<int> clickItem;
        private readonly VisualElement[] slots = new VisualElement[BlockTiles.KindCount];
        private string shownKey = string.Empty;

        public VoxelHud(VisualElement root, Action<int> clickItem)
        {
            this.clickItem = clickItem;
            play = root.Q("play");
            menu = root.Q("menu");
            goals = root.Q<Label>("goals");
            reticle = root.Q("reticle");
            notice = root.Q<Label>("notice");
            hotbar = root.Q("hotbar");
            root.Q<Label>("keys").text = Texts.KeyGuide;
            title = root.Q<Label>("title");
            subtitle = root.Q<Label>("subtitle");
            body = root.Q<Label>("body");
            items = root.Q("items");
            menuNotice = root.Q<Label>("menu-notice");
            root.Q<Label>("menu-guide").text = Texts.MenuGuide;
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                var slot = new VisualElement();
                slot.AddToClassList("slot");
                var color = AtlasTexture.Swatch((BlockKind)kind);
                slot.style.backgroundColor = color;
                var label = new Label($"{kind} {Texts.BlockName((BlockKind)kind)}");
                label.AddToClassList("slot-label");
                slot.Add(label);
                hotbar.Add(slot);
                slots[kind - 1] = slot;
            }
        }

        internal Label Title => title;

        internal VisualElement Items => items;

        public void Show(VoxelFlow flow)
        {
            var run = flow.Run;
            var key = string.Join(
                "|",
                flow.Screen,
                flow.Cursor,
                flow.HasSave,
                flow.NoticeShown ? flow.Notice : string.Empty,
                run?.Selected,
                run?.MinedCount,
                run?.PlacedCount,
                run?.Goal.MinedAllKinds,
                run?.Goal.PlacedAcrossChunk,
                run != null && run.TryTarget(out _));
            if (key == shownKey)
            {
                return;
            }

            shownKey = key;
            var playing = flow.Screen == FlowScreen.Play;
            play.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing && run != null)
            {
                goals.text = string.Join("\n", Texts.GoalLines(run));
                reticle.EnableInClassList("target", run.TryTarget(out _));
                notice.text = flow.NoticeShown ? flow.Notice : string.Empty;
                notice.style.display = notice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
                {
                    slots[kind - 1].EnableInClassList("selected", run.Selected == (BlockKind)kind);
                }

                return;
            }

            ShowMenu(flow);
        }

        private void ShowMenu(VoxelFlow flow)
        {
            IReadOnlyList<string> menuItems;
            switch (flow.Screen)
            {
                case FlowScreen.HowTo:
                    title.text = "あそびかた";
                    subtitle.text = Texts.Title;
                    body.text = string.Join("\n\n", Texts.HowTo) + "\n\n" + Texts.KeyGuide;
                    menuItems = Texts.HowToItems;
                    break;
                case FlowScreen.Paused:
                    title.text = "一時停止";
                    subtitle.text = Texts.Title;
                    body.text = flow.Run != null ? string.Join("\n", Texts.GoalLines(flow.Run)) : string.Empty;
                    menuItems = Texts.PauseItems;
                    break;
                case FlowScreen.Result:
                    title.text = Texts.GoalAchieved;
                    subtitle.text = Texts.Title;
                    body.text = flow.Run != null ? string.Join("\n", Texts.ResultLines(flow.Run)) : string.Empty;
                    menuItems = Texts.ResultItems;
                    break;
                default:
                    title.text = Texts.Title;
                    subtitle.text = Texts.Subtitle;
                    body.text = Texts.KeyGuide;
                    menuItems = Texts.TitleItems(flow.HasSave);
                    break;
            }

            items.Clear();
            for (var i = 0; i < menuItems.Count; i++)
            {
                var index = i;
                var button = new Button(() => clickItem(index)) { text = menuItems[i] };
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                items.Add(button);
            }

            menuNotice.text = flow.NoticeShown ? flow.Notice : string.Empty;
            menuNotice.style.display = menuNotice.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
