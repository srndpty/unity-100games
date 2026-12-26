using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity.Tests
{
    /// <summary>接続中のボタンの中央へ UI Toolkit の左押下・解放を直接送る。フレームは進めない。</summary>
    public static class PointerEvents
    {
        public static void Down(Button button)
        {
            using var down = PointerDownEvent.GetPooled(MouseEvent(button, EventType.MouseDown));
            down.target = button;
            button.SendEvent(down);
        }

        public static void Up(Button button)
        {
            using var up = PointerUpEvent.GetPooled(MouseEvent(button, EventType.MouseUp));
            up.target = button;
            button.SendEvent(up);
        }

        public static void Click(Button button)
        {
            Down(button);
            Up(button);
        }

        private static Event MouseEvent(Button button, EventType type)
        {
            if (button == null) { throw new ArgumentNullException(nameof(button)); }
            if (button.panel == null) { throw new InvalidOperationException("ボタンがパネルに接続されていません。"); }
            return new Event { type = type, mousePosition = button.worldBound.center, button = 0 };
        }
    }
}
