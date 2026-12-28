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
        private readonly Label saveMessage;
        private readonly Label menuSaveMessage;
        private readonly Action<int, int> clickItem;
        private readonly Action<Button, int, int> connectAnswer;
        private readonly VisualElement[] slots = new VisualElement[BlockTiles.KindCount];
        private string shownKey = string.Empty;

        public VoxelHud(VisualElement root, Action<int, int> clickItem, Action<Button, int, int> connectAnswer)
        {
            this.clickItem = clickItem;
            this.connectAnswer = connectAnswer;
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
            saveMessage = root.Q<Label>("save-message");
            menuSaveMessage = root.Q<Label>("menu-save-message");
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
                flow.ScreenVersion,
                flow.SaveFailed,
                flow.SaveMessage,
                NoticeOf(flow),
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
                SetOrHide(notice, NoticeOf(flow));
                SetOrHide(saveMessage, flow.SaveMessage);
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
            switch (flow.Screen)
            {
                case FlowScreen.HowTo:
                    title.text = "あそびかた";
                    subtitle.text = Texts.Title;
                    body.text = string.Join("\n\n", Texts.HowTo) + "\n\n" + Texts.KeyGuide;
                    break;
                case FlowScreen.Paused:
                    title.text = "一時停止";
                    subtitle.text = Texts.Title;
                    body.text = flow.Run != null ? string.Join("\n", Texts.GoalLines(flow.Run)) : string.Empty;
                    break;
                case FlowScreen.Result:
                    title.text = Texts.GoalAchieved;
                    subtitle.text = Texts.Title;
                    body.text = flow.Run != null ? string.Join("\n", Texts.ResultLines(flow.Run)) : string.Empty;
                    break;
                case FlowScreen.Confirm:
                    title.text = Texts.ConfirmTitle(flow.Confirming);
                    subtitle.text = Texts.Title;
                    body.text = flow.ConfirmMessage;
                    break;
                default:
                    title.text = Texts.Title;
                    subtitle.text = Texts.Subtitle;
                    body.text = Texts.KeyGuide;
                    break;
            }

            // 確認の見出しは長く、保存の知らせが出ている間は行も増えるので、低い画面でも収まる大きさにする。
            items.parent.EnableInClassList("compact", flow.Screen == FlowScreen.Confirm || flow.SaveMessage.Length > 0);
            var menuItems = flow.Items;
            var version = flow.ScreenVersion;
            items.Clear();
            for (var i = 0; i < menuItems.Count; i++)
            {
                var index = i;
                var button = new Button { text = menuItems[i], focusable = false };
                if (flow.Screen == FlowScreen.Confirm) { connectAnswer(button, version, index); }
                else { button.clicked += () => clickItem(version, index); }
                button.AddToClassList("item");
                button.EnableInClassList("cursor", i == flow.Cursor);
                items.Add(button);
            }

            SetOrHide(menuSaveMessage, flow.Screen == FlowScreen.Confirm ? string.Empty : flow.SaveMessage);
            SetOrHide(menuNotice, NoticeOf(flow));
        }

        /// <summary>期限のある案内。保存の知らせと同じ文なら、2 か所に出さない。</summary>
        private static string NoticeOf(VoxelFlow flow) =>
            flow.NoticeShown && flow.Notice != flow.SaveMessage ? flow.Notice : string.Empty;

        private static void SetOrHide(Label label, string text)
        {
            label.text = text;
            label.style.display = text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
