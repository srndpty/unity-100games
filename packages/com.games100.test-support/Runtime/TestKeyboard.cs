using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

[assembly: InternalsVisibleTo("Games100.TestSupport.Tests")]

namespace Game.Unity.Tests
{
    /// <summary>
    /// PlayMode テスト用の仮想キーボード。プロジェクト全体の Input Actions をそのまま使えるよう、
    /// InputTestFixture（入力システムを初期化し直し、InputSystem.actions が null になる）は使わずにデバイスを追加する。
    /// バッチ実行ではゲームビューにフォーカスがなく入力が捨てられるため、使っている間だけフォーカスを無視させる。
    /// 同時に使えるのは 1 つだけ。SetUp で作り、TearDown で Dispose する。
    /// </summary>
    public sealed class TestKeyboard : IDisposable
    {
        private static TestKeyboard _active;

        /// <summary>回帰テストが AddDevice 失敗を再現するための差し替え。通常は null。</summary>
        internal static Func<Keyboard> AddDeviceForTests;

        /// <summary>回帰テストが設定復元の失敗を再現するための差し替え。通常は null。</summary>
        internal static Action RestoreSettingsForTests;

        internal Keyboard Device => _keyboard;

        private readonly Keyboard _keyboard;
        private readonly InputSettings.BackgroundBehavior _backgroundBehavior;
        private readonly InputSettings.EditorInputBehaviorInPlayMode _editorInputBehavior;
        private bool _disposed;

        public TestKeyboard()
        {
            if (_active != null)
            {
                throw new InvalidOperationException("TestKeyboard は同時に 1 つだけ使えます。");
            }

            var settings = InputSystem.settings;
            _backgroundBehavior = settings.backgroundBehavior;
            _editorInputBehavior = settings.editorInputBehaviorInPlayMode;
            _active = this;
            Keyboard[] before = null;
            Keyboard added = null;
            try
            {
                before = CopyKeyboards();
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                added = AddDeviceForTests != null ? AddDeviceForTests() : InputSystem.AddDevice<Keyboard>();
                _keyboard = added;
            }
            catch
            {
                try
                {
                    if (before != null)
                    {
                        RemoveAddedKeyboards(added, before);
                    }
                }
                finally
                {
                    ReleaseExclusiveUse();
                }

                throw;
            }
        }

        /// <summary>指定したキーだけが押されている状態にする（引数なしで全キーを離す）。</summary>
        public void Hold(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
        }

        /// <summary>指定したキーだけが押されている状態を、入力の時刻 <paramref name="time"/>（<c>Time.realtimeSinceStartupAsDouble</c> と同じ時計）で送る。</summary>
        public void HoldAt(double time, params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys), time);
        }

        /// <summary>1 フレーム押して離す。<c>yield return keyboard.Tap(Key.Enter);</c> のように使う。</summary>
        public IEnumerator Tap(Key key)
        {
            Hold(key);
            yield return null;
            Hold();
            yield return null;
        }

        /// <summary>先頭、両方、残ったキー、全解放を各 1 フレーム。途中で列挙をやめる場合は列挙子を破棄する。</summary>
        public IEnumerator Overlap(Key first, Key second, bool releaseFirst)
        {
            if (first == second) { throw new ArgumentException("異なる 2 キーを指定してください。", nameof(second)); }
            if (_disposed || !_keyboard.added) { throw new ObjectDisposedException(nameof(TestKeyboard)); }

            try
            {
                Hold(first);
                yield return null;
                if (_disposed || !_keyboard.added) { yield break; }
                Hold(first, second);
                yield return null;
                if (_disposed || !_keyboard.added) { yield break; }
                Hold(releaseFirst ? second : first);
                yield return null;
            }
            finally
            {
                if (!_disposed && _keyboard.added) { Hold(); }
            }

            yield return null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (_keyboard != null && _keyboard.added)
                {
                    InputSystem.RemoveDevice(_keyboard);
                }
            }
            finally
            {
                ReleaseExclusiveUse();
            }
        }

        /// <summary>共通テストの TearDown が、失敗したテストの残りを片付ける。</summary>
        internal static void DisposeActiveForTests()
        {
            _active?.Dispose();
        }

        private void ReleaseExclusiveUse()
        {
            try
            {
                RestoreSettings();
            }
            finally
            {
                if (_active == this)
                {
                    _active = null;
                }
            }
        }

        private void RestoreSettings()
        {
            RestoreSettingsForTests?.Invoke();
            Exception first = null;
            try
            {
                InputSystem.settings.backgroundBehavior = _backgroundBehavior;
            }
            catch (Exception ex)
            {
                first = ex;
            }

            try
            {
                InputSystem.settings.editorInputBehaviorInPlayMode = _editorInputBehavior;
            }
            catch (Exception ex)
            {
                if (first == null)
                {
                    first = ex;
                }
            }

            if (first != null)
            {
                throw first;
            }
        }

        private static void RemoveAddedKeyboards(Keyboard added, Keyboard[] before)
        {
            if (added != null && added.added)
            {
                InputSystem.RemoveDevice(added);
            }

            var extra = new List<Keyboard>();
            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard keyboard && keyboard.added && !ContainsKeyboard(before, keyboard))
                {
                    extra.Add(keyboard);
                }
            }

            foreach (var keyboard in extra)
            {
                if (keyboard.added)
                {
                    InputSystem.RemoveDevice(keyboard);
                }
            }
        }

        private static Keyboard[] CopyKeyboards()
        {
            var keyboards = new List<Keyboard>();
            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard keyboard)
                {
                    keyboards.Add(keyboard);
                }
            }

            return keyboards.ToArray();
        }

        private static bool ContainsKeyboard(Keyboard[] keyboards, Keyboard target)
        {
            foreach (var keyboard in keyboards)
            {
                if (keyboard == target)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
