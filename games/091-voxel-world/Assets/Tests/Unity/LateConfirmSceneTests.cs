using System;
using System.Collections;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの確認で、端末の最終更新より古い時刻の決定が届いた時の扱い（3E10-11・3E10-13）。
    /// 実際の端末の出来事と描画の境目で確かめる。規則の細部は App の LateConfirmTests が持つ。
    /// </summary>
    public sealed class LateConfirmSceneTests
    {
        private TestKeyboard _settings;
        private EventDevices _devices;
        private ProbeStore _store;
        private VoxelGame _game;
        private FlowScreen _from;
        private string _original;
        private Keyboard _a;
        private Keyboard _b;

        private static readonly string[] _questions = { "new", "save" };

        private VoxelFlow Flow => _game.Flow;

        private static double Now => InputState.currentTime;

        private List<Button> Buttons => _game.Hud.Items.Query<Button>().ToList();

        [TearDown]
        public void TearDown()
        {
            if (_game != null) { _game.Manual = true; }
            _devices?.Dispose();
            _settings?.Dispose();
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 5;
            while (!condition() && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.That(condition(), Is.True, "時間切れ");
        }

        private IEnumerator Ticks(long count)
        {
            var until = Flow.Tick + count;
            yield return WaitFor(() => Flow.Tick >= until);
            yield return null;
        }

        private IEnumerator Quiet() => Ticks(VoxelFlow.GuardTicks + 2);

        private IEnumerator Ask(string question)
        {
            _settings = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("Chunkfield");
            _game = Object.FindAnyObjectByType<VoxelGame>();
            yield return WaitFor(() => _game.Hud != null);
            var config = new VoxelConfig();
            _store = new ProbeStore(question == "new" ? SaveCodec.Encode(new VoxelRun(config, 7), config) : "壊れたセーブ");
            _game.ReinitializeForCaptureOrTests(_store, 42);
            Flow.Start(Now);
            _game.Manual = false;
            _game.OnApplicationFocus(true);
            _devices = new EventDevices();
            _a = _devices.AddKeyboard();
            _b = _devices.AddKeyboard();
            yield return Quiet();
            if (question == "save")
            {
                Pick(Texts.NewWorld);
                yield return Ticks(3);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
                _devices.Stroke(_a, Now, Key.Escape);
                yield return Quiet();
            }

            _from = Flow.Screen;
            Pick(question == "new" ? Texts.NewWorld : Texts.Save);
            yield return Quiet();
            Assert.That((Flow.Screen, Flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 0)));
            _original = _store.Memory.Content;
            Assert.That(_store.WriteCalls, Is.Zero);
        }

        private void Pick(string item)
        {
            var index = new List<string>(Flow.Items).IndexOf(item);
            Assert.That(index, Is.Not.Negative);
            Flow.Click(Now, Flow.ScreenVersion, index);
        }

        private IEnumerator Stroke(Key key)
        {
            _devices.Stroke(_b, Now, key);
            yield return Ticks(3);
        }

        private IEnumerator ChooseYes()
        {
            yield return Stroke(Key.DownArrow);
            Assert.That(Flow.Cursor, Is.EqualTo(1));
        }

        /// <summary>端末の最終更新を進めてから、それより前の時刻の押下を届ける。</summary>
        private void Late(double time, params Key[] keys)
        {
            _devices.Keys(_a, Now, Key.Z);
            _devices.Keys(_a, time, keys);
        }

        private void AssertAsking(int cursor)
        {
            Assert.That((Flow.Screen, Flow.Cursor), Is.EqualTo((FlowScreen.Confirm, cursor)));
            Assert.That((_store.WriteCalls, _store.DeleteCalls, _store.Memory.Content), Is.EqualTo((0, 0, _original)));
        }

        private void AssertCancelled()
        {
            Assert.That(Flow.Screen, Is.EqualTo(_from));
            Assert.That((_store.WriteCalls, _store.DeleteCalls, _store.Memory.Content), Is.EqualTo((0, 0, _original)));
            Assert.That(Flow.SaveNow(), Is.False, "確かめていないセーブは、次の自動保存でも置き換えない");
            Assert.That(_store.Memory.Content, Is.EqualTo(_original));
        }

        private void AssertApproved(string question)
        {
            Assert.That(Flow.Screen, Is.EqualTo(question == "new" ? FlowScreen.Play : FlowScreen.Paused));
            Assert.That(_store.WriteCalls, Is.EqualTo(question == "new" ? 0 : 1));
        }

        /// <summary>遅れた決定は、「やめる」なら取消、「はい」なら何もしない。続く今の操作より前に押したものとして扱う。</summary>
        [UnityTest]
        public IEnumerator ALateDecisionNeverApproves(
            [ValueSource(nameof(_questions))] string question,
            [Values(Key.Enter, Key.NumpadEnter, Key.Space)] Key key,
            [Values("keys", "click", "heldClick", "onYes", "onYesClick", "reversed", "heldNotice")] string path)
        {
            yield return Ask(question);
            if (path is "onYes" or "onYesClick") { yield return ChooseYes(); }
            var at = Now;
            yield return null;
            if (path == "heldClick") { PointerEvents.Down(Buttons[1]); }
            if (path == "heldNotice")
            {
                // 確認の前から押していた Enter ではないが、押したままの決定が古い時刻で重ねて届く。
                yield return ChooseYes();
                at = Now;
                yield return null;
            }

            yield return null;
            if (path == "reversed") { yield return ChooseYes(); }
            Late(at, key);
            if (path == "heldNotice") { _devices.Keys(_a, at, key); }
            InputSystem.Update();
            if (path is "click" or "onYesClick") { PointerEvents.Click(Buttons[1]); }
            if (path == "keys")
            {
                _devices.Stroke(_b, Now, Key.DownArrow);
                _devices.Stroke(_b, Now, Key.Enter);
            }

            if (path == "heldClick")
            {
                yield return null;
                if (Flow.Screen == FlowScreen.Confirm) { PointerEvents.Up(Buttons[1]); }
            }

            yield return Ticks(3);
            switch (path)
            {
                case "onYes":
                case "heldNotice":
                    AssertAsking(1);
                    yield return Stroke(Key.Enter);
                    AssertApproved(question);
                    break;
                case "onYesClick":
                    AssertApproved(question);
                    break;
                case "reversed":
                    AssertAsking(0);
                    yield return ChooseYes();
                    yield return Stroke(Key.Enter);
                    AssertApproved(question);
                    break;
                default:
                    AssertCancelled();
                    break;
            }
        }

        /// <summary>選択が曖昧になった画面を描き直す前の操作は、描いた後に届いても、選び直しにも承認にもならない。</summary>
        [UnityTest]
        public IEnumerator OperationsBeforeTheRedrawDoNotChoose(
            [ValueSource(nameof(_questions))] string question,
            [Values("direction", "decision")] string doubt, [Values(Key.DownArrow, Key.UpArrow, Key.Enter)] Key early, [Values] bool deliveredAfter)
        {
            yield return Ask(question);
            yield return ChooseYes();
            var first = Now;
            yield return null;
            var second = Now;
            yield return null;
            Late(first, Key.UpArrow);
            if (doubt == "decision") { _devices.Keys(_a, second, Key.Enter); }
            InputSystem.Update();
            var pressed = Now;
            if (!deliveredAfter) { _devices.Stroke(_b, pressed, early); }
            yield return Ticks(3);
            if (deliveredAfter)
            {
                _devices.Stroke(_b, pressed, early);
                yield return Ticks(3);
            }

            var cursor = doubt == "direction" && early != Key.Enter ? 1 : 0;
            AssertAsking(cursor);
            // 選択を直さずに、そのまま決定だけを押す。
            yield return Stroke(Key.Enter);
            if (cursor == 0 && Flow.Screen != FlowScreen.Confirm)
            {
                AssertCancelled();
                yield break;
            }

            AssertAsking(0);
            yield return ChooseYes();
            yield return Stroke(Key.Enter);
            AssertApproved(question);
        }

        /// <summary>曖昧になった直後に無効にして戻しても、描き直す前の操作で選ばせない。</summary>
        [UnityTest]
        public IEnumerator DisablingDoesNotClearTheDoubt([ValueSource(nameof(_questions))] string question, [Values(Key.DownArrow, Key.Enter)] Key early)
        {
            yield return Ask(question);
            yield return ChooseYes();
            var at = Now;
            yield return null;
            Late(at, Key.UpArrow);
            InputSystem.Update();
            _game.enabled = false;
            yield return null;
            _game.enabled = true;
            _devices.Stroke(_b, Now, early);
            yield return Ticks(3);
            yield return Stroke(Key.Enter);
            Assert.That((_store.WriteCalls, _store.Memory.Content), Is.EqualTo((0, _original)));
            Assert.That(Flow.Screen == FlowScreen.Confirm || Flow.Screen == _from, Is.True, "承認していない");
        }

        /// <summary>押したままの「上」のリピートで「やめる」へ動いた後に、動く前の決定が届いたら、取消とは決めずに確認を残す。</summary>
        [UnityTest]
        public IEnumerator ARepeatMakesAnOlderDecisionUnknown([ValueSource(nameof(_questions))] string question, [Values] bool click)
        {
            yield return Ask(question);
            _devices.Keys(_a, Now, Key.UpArrow);
            yield return Ticks(2);
            yield return ChooseYes();
            var at = Now;
            yield return WaitFor(() => Flow.Cursor == 0);
            _devices.Keys(_a, Now, Key.UpArrow, Key.Z);
            _devices.Keys(_a, at, Key.UpArrow, Key.Enter);
            _devices.Keys(_a, Now);
            InputSystem.Update();
            if (click) { PointerEvents.Click(Buttons[1]); }
            yield return Ticks(3);
            AssertAsking(0);
            yield return ChooseYes();
            yield return Stroke(Key.Enter);
            AssertApproved(question);
        }
    }
}
