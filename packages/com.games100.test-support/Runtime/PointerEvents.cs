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

        // 座標指定は、取り外された旧要素や Pick した子要素への直接配送も許す。
        public static void Down(VisualElement target, Vector2 position)
        {
            using var e = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, mousePosition = position, button = 0 });
            target.SendEvent(e);
        }

        public static void Up(VisualElement target, Vector2 position)
        {
            using var e = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, mousePosition = position, button = 0 });
            target.SendEvent(e);
        }

        public static void Cancel(VisualElement target)
        {
            using var e = PointerCancelEvent.GetPooled();
            target.SendEvent(e);
        }

        public static void CaptureOut(VisualElement target, VisualElement next)
        {
            using var e = PointerCaptureOutEvent.GetPooled(target, next, PointerId.mousePointerId);
            target.SendEvent(e);
        }

        public static void Submit(VisualElement target)
        {
            using var e = NavigationSubmitEvent.GetPooled();
            e.target = target;
            target.SendEvent(e);
        }

        private static Event MouseEvent(Button button, EventType type)
        {
            if (button == null) { throw new ArgumentNullException(nameof(button)); }
            if (button.panel == null) { throw new InvalidOperationException("ボタンがパネルに接続されていません。"); }
            return new Event { type = type, mousePosition = button.worldBound.center, button = 0 };
        }
    }
}
