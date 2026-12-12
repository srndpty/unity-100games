using System;
using Game.App;
using UnityEngine.UIElements;

namespace Game.Unity
{
    internal sealed class PortalHud
    {
        private readonly VisualElement course;
        private readonly VisualElement menu;
        private readonly Label room;
        private readonly Label hint;
        private readonly Label blue;
        private readonly Label orange;
        private readonly Label status;
        private readonly Label title;
        private readonly Label description;
        private readonly Button button;
        private readonly Button returnToTitle;

        public PortalHud(VisualElement root, Action activate, Action goToTitle)
        {
            course = root.Q("course");
            menu = root.Q("menu");
            room = root.Q<Label>("room");
            hint = root.Q<Label>("hint");
            blue = root.Q<Label>("blue");
            orange = root.Q<Label>("orange");
            status = root.Q<Label>("status");
            title = root.Q<Label>("title");
            description = root.Q<Label>("description");
            button = root.Q<Button>("continue");
            button.clicked += activate;
            returnToTitle = root.Q<Button>("return-to-title");
            returnToTitle.clicked += goToTitle;
        }

        public void Show(PortalScreen screen, int index, PortalRoom chamber,
            bool first, bool second, bool gate, string feedback)
        {
            var playing = screen == PortalScreen.Playing;
            course.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            if (playing)
            {
                room.text = $"{index + 1:00} / 05  {chamber.RoomName}";
                hint.text = chamber.Hint;
                blue.text = first ? "青  設置済" : "青  未設置";
                orange.text = second ? "橙  設置済" : "橙  未設置";
                status.text = feedback.Length != 0 ? feedback : chamber.Pad ? (gate ? "扉が開いています" : "箱を受け皿へ") : "";
                return;
            }

            var transition = screen is PortalScreen.RoomIntro or PortalScreen.RoomClear;
            button.style.display = transition ? DisplayStyle.None : DisplayStyle.Flex;
            returnToTitle.style.display = screen is PortalScreen.Paused or PortalScreen.Result
                ? DisplayStyle.Flex
                : DisplayStyle.None;
            switch (screen)
            {
                case PortalScreen.RoomIntro:
                    title.text = $"{index + 1:00} / 05  {chamber.RoomName}";
                    description.text = chamber.Hint;
                    break;
                case PortalScreen.RoomClear:
                    title.text = $"区画 {index + 1:00} クリア";
                    description.text = $"{index + 1} / 5  突破";
                    break;
                case PortalScreen.Title:
                    title.text = "GATE RELAY";
                    description.text = "白い面に青と橙の開口を作り、5つの区画を突破する。\n\nWASD  移動    マウス  視点    Space  ジャンプ\n左クリック  青    右クリック  橙\nE  箱を持つ／放す    R  やり直し    Esc  停止";
                    button.text = "開始  [Enter]";
                    break;
                case PortalScreen.Paused:
                    title.text = "一時停止";
                    description.text = chamber.RoomName;
                    button.text = "再開  [Enter]";
                    break;
                case PortalScreen.Result:
                    title.text = "全区画を突破";
                    description.text = "5 / 5  クリア";
                    button.text = "再挑戦  [Enter]";
                    break;
            }
        }
    }
}
