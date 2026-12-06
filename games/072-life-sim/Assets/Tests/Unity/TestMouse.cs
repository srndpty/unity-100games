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
        private bool _left;
        private bool _right;

        public TestMouse()
        {
            _mouse = InputSystem.AddDevice<Mouse>();
        }

        /// <summary>位置だけを動かす（左ボタンは今の状態のまま）。</summary>
        public IEnumerator Move(Vector2 screen)
        {
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, _left));
            yield return null;
        }

        /// <summary>左ボタンを押す（離すまで押したまま。ドラッグの始め）。</summary>
        public IEnumerator Down(Vector2 screen)
        {
            _left = true;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true));
            yield return null;
        }

        /// <summary>左ボタンを押す状態イベントを積むだけ（フレームを進めない。同じフレームに別の入力を重ねる）。</summary>
        public void QueueDown(Vector2 screen)
        {
            _left = true;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true));
        }

        public IEnumerator Up(Vector2 screen)
        {
            _left = false;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, false));
            yield return null;
        }

        /// <summary>1 フレーム押して離す。<c>yield return mouse.Click(p);</c> のように使う。右ボタンは左ボタンを押したまま押せる。</summary>
        public IEnumerator Click(Vector2 screen, bool right = false)
        {
            var button = right ? MouseButton.Right : MouseButton.Left;
            var down = new MouseState { position = screen }.WithButton(button, true);
            if (right) { down = down.WithButton(MouseButton.Left, _left); }
            InputSystem.QueueStateEvent(_mouse, down);
            yield return null;
            var up = new MouseState { position = screen }.WithButton(button, false);
            if (right) { up = up.WithButton(MouseButton.Left, _left); }
            InputSystem.QueueStateEvent(_mouse, up);
            yield return null;
        }

        /// <summary>ボタン <paramref name="button"/> を押す（離すまで押したまま。右ボタンのドラッグ用、067）。</summary>
        public IEnumerator Down(Vector2 screen, MouseButton button)
        {
            Set(button, true);
            InputSystem.QueueStateEvent(_mouse, State(screen));
            yield return null;
        }

        public IEnumerator Up(Vector2 screen, MouseButton button)
        {
            Set(button, false);
            InputSystem.QueueStateEvent(_mouse, State(screen));
            yield return null;
        }

        /// <summary>ボタンを押す・離すを、フレームを進めずに積む（同じフレームに届く押下と解放の順序のテスト用）。</summary>
        public void Queue(Vector2 screen, MouseButton button, bool down)
        {
            Set(button, down);
            InputSystem.QueueStateEvent(_mouse, State(screen));
        }

        /// <summary>今のボタンの状態のまま位置だけを動かす（右ボタンのドラッグ中も保つ）。</summary>
        public IEnumerator MoveKeeping(Vector2 screen)
        {
            InputSystem.QueueStateEvent(_mouse, State(screen));
            yield return null;
        }

        /// <summary>ホイールを 1 段回す（正で上）。位置とボタンは今のまま。</summary>
        public IEnumerator Scroll(Vector2 screen, float y)
        {
            var state = State(screen);
            state.scroll = new Vector2(0f, y);
            InputSystem.QueueStateEvent(_mouse, state);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, State(screen));
            yield return null;
        }

        private void Set(MouseButton button, bool down)
        {
            if (button == MouseButton.Right) { _right = down; }
            else { _left = down; }
        }

        private MouseState State(Vector2 screen) => new MouseState { position = screen }.WithButton(MouseButton.Left, _left).WithButton(MouseButton.Right, _right);

        public void Dispose() => InputSystem.RemoveDevice(_mouse);
    }
}
