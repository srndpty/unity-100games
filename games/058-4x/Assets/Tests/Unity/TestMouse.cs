using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Unity.Tests
{
    /// <summary>
    /// PlayMode テスト用の仮想マウス（046）。位置とボタンを状態イベントで送るので、ゲームは実際のマウスと同じアクションの経路で読む。
    /// フォーカスを無視させる設定は <see cref="TestKeyboard"/> が持つので、一緒に使う。SetUp で作り、TearDown で Dispose する。
    /// </summary>
    public sealed class TestMouse : IDisposable
    {
        private readonly Mouse _mouse;

        public TestMouse()
        {
            _mouse = InputSystem.AddDevice<Mouse>();
        }

        public void Move(Vector2 screen) => InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });

        /// <summary>1 フレーム押して離す。<c>yield return mouse.Click(p);</c> のように使う。</summary>
        public IEnumerator Click(Vector2 screen, bool right = false)
        {
            var button = right ? MouseButton.Right : MouseButton.Left;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(button, true));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(button, false));
            yield return null;
        }

        public void Dispose() => InputSystem.RemoveDevice(_mouse);
    }
}
