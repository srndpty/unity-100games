using System;
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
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
    /// 実シーンの確認で、1 台目のキーボードが押したままでも、2 台目の同じキーの取消・方向・決定が効く（3E10-07）。
    /// 端末の終了・再接続・無効化と、遅れて届いた古い通知も、実際の端末の出来事で確かめる。
    /// </summary>
    public sealed class DeviceConfirmSceneTests
    {
        private MemorySaveStore _store;
        private TestKeyboard _settings;
        private EventDevices _devices;
        private OrbitGame _game;
        private FlowScreen _from;
        private string[] _items;
        private string _original;

        private OrbitFlow Flow => _game.Flow;

        private static double Now => InputState.currentTime;

        private bool Asking => Flow.InConfirm;

        private static readonly string[] _questions = { "new", "discard" };

        [SetUp]
        public void SetUp()
        {
            _store = new MemorySaveStore();
            OrbitGame.SetStoreForTests(_store);
        }

        [TearDown]
        public void TearDown()
        {
            _devices?.Dispose();
            _settings?.Dispose();
            OrbitGame.SetStoreForTests(null);
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 5;
            while (!condition() && Time.realtimeSinceStartup < deadline) { yield return null; }
        }

        private IEnumerator Ticks(int count)
        {
            var until = Flow.Tick + count;
            yield return WaitFor(() => Flow.Tick >= until);
            Assert.That(Flow.Tick, Is.GreaterThanOrEqualTo(until), "時計が進む");
            yield return null;
        }

        /// <summary>連打とみなされない間を空ける。</summary>
        private IEnumerator Quiet() => Ticks(35);

        private void Tap(FlowKey key)
        {
            var time = Flow.TimeOf(Flow.Tick) + 0.001;
            Flow.Key(time, key, true, 90);
            Flow.Key(time, key, false, 90);
            Flow.StepOneTick();
        }

        private void Click(int item) => Flow.MenuClick(_game.Manual ? Flow.TimeOf(Flow.Tick) + 0.001 : Now, item);

        private IEnumerator Load()
        {
            _settings = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("Orbit");
            _game = Object.FindAnyObjectByType<OrbitGame>();
            yield return WaitFor(() => _game.Hud != null);
            Assert.That(_game.Hud, Is.Not.Null);
            _game.Manual = true;
            _devices = new EventDevices();
        }

        private IEnumerator Live()
        {
            Flow.Start(Now);
            _game.Manual = false;
            _game.OnApplicationFocus(true);
            yield return Ticks(3);
        }

        private IEnumerator Prepare(string question, Keyboard a, Key held)
        {
            _store.Content = question == "new" ? _cleared.Value : null;
            _game.ReinitializeForCaptureOrTests(_store);
            if (question == "discard")
            {
                Tap(FlowKey.Confirm);
                Tap(FlowKey.ThrustToggle);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Flight));
            }

            yield return Live();
            if (question == "discard" || held == Key.Escape)
            {
                _devices.Keys(a, Now, Key.Escape);
                if (held != Key.Escape) { _devices.Keys(a, Now); }
                yield return Ticks(3);
                Assert.That(Flow.Screen, Is.EqualTo(question == "discard" ? FlowScreen.Paused : FlowScreen.Title));
            }
        }

        private static readonly Lazy<string> _cleared = new(() =>
        {
            var store = new MemorySaveStore();
            var flow = new OrbitFlow(new OrbitConfig(), new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (flow.Screen != FlowScreen.Result) { pilot.Step(); }
            return store.Content;
        });

        private int Item(string question) => question == "new" ? Array.IndexOf(Flow.CurrentItems, Texts.NewGame) : 3;

        /// <summary>確認の 1 つ前の画面から、1 台目が押したまま確認を開く。</summary>
        private IEnumerator Ask(string question, Keyboard a, Keyboard b, Key held = Key.None)
        {
            yield return Prepare(question, a, held);
            yield return Quiet();
            var item = Item(question);
            if (held is not (Key.None or Key.Escape or Key.Enter)) { _devices.Keys(a, Now, held); }
            yield return Ticks(3);
            if (held == Key.Enter)
            {
                for (var i = 0; i < Flow.CurrentItems.Length && Flow.Cursor != item; i++)
                {
                    _devices.Stroke(b, Now, Key.DownArrow);
                    yield return Ticks(3);
                }

                Assert.That(Flow.Cursor, Is.EqualTo(item));
            }

            _from = Flow.Screen;
            _items = Flow.CurrentItems;
            _original = _store.Content;
            if (held == Key.Enter) { _devices.Keys(a, Now, held); }
            else { Click(item); }
            yield return Quiet();
            Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, 0)));
        }

        private void AssertUntouched() => Assert.That((_store.Writes, _store.Content), Is.EqualTo((0, _original)));

        private void AssertCancelled()
        {
            AssertUntouched();
            Assert.That(Flow.Screen, Is.EqualTo(_from));
            Assert.That(Flow.CurrentItems, Is.EqualTo(_items), "守っている物と、やり直しの項目も残る");
        }

        private void AssertApproved(string question)
        {
            Assert.That(Asking, Is.EqualTo(false));
            Assert.That((Flow.Screen, _store.Writes, _store.Content), Is.EqualTo((question == "new" ? FlowScreen.Flight : FlowScreen.Title, 0, _original)));
        }

        /// <summary>2 台目（端末が戻った時はその端末）の取消・方向・決定は、続く Enter が同じ更新で届いても先に効く。</summary>
        [UnityTest]
        public IEnumerator AnotherKeyboardAnswersWhileTheFirstHolds(
            [ValueSource(nameof(_questions))] string question,
            [Values("up", "w", "escape", "enter", "approve", "removed", "disabled", "soft", "hard", "readded", "readdedLate", "enabledAgain",
                "componentOff", "lost", "lostRelease", "current", "alternate")] string path)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var key = path switch
            {
                "escape" or "readded" or "readdedLate" or "lost" or "lostRelease" => Key.Escape,
                "enter" => Key.Enter,
                "approve" => Key.DownArrow,
                "w" => Key.W,
                _ => Key.UpArrow,
            };
            // 一度照会したキーは、再追加の後に実値が戻っても isPressed が残ることがある。
            if (path is "readded" or "lost") { _ = a[key].wasPressedThisFrame; }
            yield return Ask(question, a, b, key);
            var answers = b;
            switch (path)
            {
                case "removed": InputSystem.RemoveDevice(a); break;
                case "disabled": InputSystem.DisableDevice(a); break;
                case "soft": InputSystem.ResetDevice(a); break;
                case "hard": InputSystem.ResetDevice(a, true); break;
                case "readded":
                    InputSystem.RemoveDevice(a);
                    InputSystem.AddDevice(a);
                    Assert.That(a[key].ReadValue(), Is.Zero);
                    answers = a;
                    break;
                case "enabledAgain":
                    InputSystem.DisableDevice(a);
                    InputSystem.EnableDevice(a);
                    answers = a;
                    break;
                case "componentOff":
                    _game.enabled = false;
                    _devices.Keys(a, Now);
                    yield return null;
                    _game.enabled = true;
                    yield return Ticks(3);
                    answers = a;
                    break;
                case "lost" or "lostRelease":
                    _game.OnApplicationFocus(false);
                    if (path == "lostRelease") { _devices.Keys(a, Now); }
                    else
                    {
                        InputSystem.RemoveDevice(a);
                        InputSystem.AddDevice(a);
                    }

                    yield return null;
                    _game.OnApplicationFocus(true);
                    yield return Ticks(3);
                    answers = a;
                    break;
            }

            if (path == "enter")
            {
                // 「やめる」のまま決める。
                _devices.Stroke(b, Now, Key.Enter);
                yield return Ticks(4);
                AssertCancelled();
                yield break;
            }

            _devices.Stroke(b, Now, Key.DownArrow);
            yield return Ticks(4);
            Assert.That(Flow.Cursor, Is.EqualTo(1), "2 台目の選び直し");
            if (path == "alternate")
            {
                // 1 台目が離して押し直す → 2 台目が戻す → 1 台目が離す → 2 台目が「やめる」へ。
                _devices.Keys(a, Now);
                _devices.Keys(a, Now, Key.UpArrow);
                yield return Ticks(3);
                Assert.That(Flow.Cursor, Is.Zero);
                _devices.Stroke(b, Now, Key.DownArrow);
                yield return Ticks(3);
                _devices.Keys(a, Now);
                yield return Ticks(3);
                Assert.That(Flow.Cursor, Is.EqualTo(1));
            }

            if (path == "current")
            {
                _devices.Keys(a, Now, Key.UpArrow, Key.Z);
                InputSystem.Update();
                Assert.That(Keyboard.current, Is.SameAs(a));
            }

            var pressedAt = Now;
            if (path == "readdedLate")
            {
                // 外す直前の時刻の押下が、つなぎ直した後に届く。前の接続の解放は、新しい接続の押下を消さない。
                yield return null;
                InputSystem.RemoveDevice(a);
                InputSystem.AddDevice(a);
                answers = a;
            }

            if (path != "approve") { _devices.Stroke(answers, pressedAt, key); }
            _devices.Stroke(b, Now, Key.Enter);
            InputSystem.Update();
            yield return Ticks(4);
            if (path == "approve") { AssertApproved(question); }
            else { AssertCancelled(); }
        }

        /// <summary>
        /// 端末の最終更新より古い通知：取消は当て、方向は曖昧さだけを残して「やめる」へ戻し、決定は捨てる。同じ時刻の方向は今の押下。
        /// 古い解放は今の保持を解かない。選び直した後の決定は 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator LateNotices(
            [ValueSource(nameof(_questions))] string question,
            [Values("up", "w", "escape", "enter", "equal", "release", "fresh", "reversed")] string path)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var c = _devices.AddKeyboard();
            yield return Ask(question, a, b);
            _devices.Stroke(b, Now, Key.DownArrow);
            yield return Ticks(4);
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            var at = Now;
            yield return null;
            var middle = Now;
            yield return null;
            var last = Now;
            yield return null;
            var now = Now;
            Assert.That(at < middle && middle < last && last < now, Is.True);
            if (path == "release")
            {
                _devices.Keys(a, middle, Key.UpArrow);
                _devices.Keys(a, now, Key.UpArrow, Key.Z);
                _devices.Keys(a, last);
                _devices.Keys(a, now, Key.UpArrow);
                InputSystem.Update();
                yield return Ticks(4);
                Assert.That(Flow.Cursor, Is.Zero, "保持したままの重複は動かさない");
                var until = Flow.Tick + 60;
                yield return WaitFor(() => Flow.Cursor != 0 || Flow.Tick >= until);
                Assert.That(Flow.Cursor, Is.EqualTo(1), "古い解放の後も、押したままなら続けて動く");
                AssertUntouched();
                yield break;
            }

            _devices.Keys(a, now, Key.Z);
            _devices.Keys(c, now, Key.Z);
            if (path == "reversed")
            {
                // 新しい方向が先に届き、決定の時刻はその間。
                _devices.Keys(c, last, Key.W);
                _devices.Stroke(b, middle, Key.Enter);
                _devices.Keys(a, at, Key.UpArrow);
            }
            else
            {
                _devices.Keys(a, path == "equal" ? now : at, path switch { "w" => Key.W, "escape" => Key.Escape, "enter" => Key.Enter, _ => Key.UpArrow });
            }

            InputSystem.Update();
            yield return Ticks(4);
            if (path == "escape")
            {
                AssertCancelled();
                yield break;
            }

            if (path != "reversed") { Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, path == "equal" ? 0 : 1))); }
            if (path == "enter")
            {
                AssertUntouched();
                yield break;
            }

            if (path == "fresh")
            {
                _devices.Stroke(b, Now, Key.UpArrow);
                yield return Ticks(3);
                _devices.Stroke(b, Now, Key.DownArrow);
                yield return Ticks(3);
            }

            if (path != "reversed") { _devices.Stroke(b, Now, Key.Enter); }
            yield return Ticks(4);
            if (path == "fresh") { AssertApproved(question); }
            else if (path == "equal") { AssertCancelled(); }
            else
            {
                AssertUntouched();
                Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, 0)), "選び直すまで承認しない");
            }
        }

        /// <summary>
        /// 遅れて届いた決定：「やめる」を選んでいる間に押したなら取消、「はい」の間なら何もしない。何を選んでいたか分からなければ、
        /// 続くクリックも決定も止めて選び直しを求める。捨てるだけだと、取消の後の承認が成り立つ（3E10-11）。
        /// </summary>
        [UnityTest]
        public IEnumerator LateDecisions(
            [ValueSource(nameof(_questions))] string question,
            [Values("keys", "pad", "same", "click", "doubtClick", "yesClick", "reversed", "held", "pressedBefore")] string path)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask(question, a, b, path == "held" ? Key.Enter : Key.None);
            if (path is "yesClick" or "held")
            {
                _devices.Stroke(b, Now, Key.DownArrow);
                yield return Ticks(4);
            }

            var yes = _game.Hud.Items.Query<Button>().ToList()[1];
            if (path == "pressedBefore")
            {
                PointerEvents.Down(yes);
                yield return null;
            }

            var at = Now;
            yield return null;
            var later = Now;
            yield return null;
            if (path == "reversed")
            {
                // 後から押した「下」が先に効く。
                _devices.Stroke(b, Now, Key.DownArrow);
                yield return Ticks(4);
                Assert.That(Flow.Cursor, Is.EqualTo(1));
            }

            _devices.Keys(a, Now, path == "held" ? new[] { Key.Enter, Key.Z } : new[] { Key.Z });
            if (path == "doubtClick") { _devices.Keys(a, at, Key.UpArrow); }
            _devices.Keys(a, path == "doubtClick" ? later : at, path == "pad" ? Key.NumpadEnter : Key.Enter);
            switch (path)
            {
                case "click" or "doubtClick" or "yesClick" or "reversed":
                    InputSystem.Update();
                    PointerEvents.Click(_game.Hud.Items.Query<Button>().ToList()[1]);
                    break;
                case "pressedBefore":
                    InputSystem.Update();
                    yield return null;
                    PointerEvents.Up(yes);
                    break;
                case "same":
                    _devices.Stroke(b, Now, Key.DownArrow);
                    _devices.Stroke(b, Now, Key.Enter);
                    break;
                case "held":
                    // 押したままの保持が、古い時刻でも新しい時刻でも重ねて届く。
                    _devices.Keys(a, Now, Key.Enter);
                    break;
            }

            InputSystem.Update();
            yield return Ticks(4);
            if (path == "yesClick")
            {
                AssertApproved(question);
                yield break;
            }

            if (path is not ("doubtClick" or "reversed" or "held"))
            {
                AssertCancelled();
                yield break;
            }

            AssertUntouched();
            Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, path == "held" ? 1 : 0)));
            if (path != "held")
            {
                _devices.Stroke(b, Now, Key.DownArrow);
                yield return Ticks(4);
            }

            _devices.Stroke(b, Now, Key.Enter);
            yield return Ticks(4);
            AssertApproved(question);
        }

        /// <summary>
        /// 確認中に部品を無効にしたら、フォーカスを失った時と同じに「やめる」へ戻し、無効の間に離したキーを忘れる。
        /// </summary>
        [UnityTest]
        public IEnumerator DisablingReturnsTheChoiceToNo(
            [ValueSource(nameof(_questions))] string question,
            [Values("chosen", "held", "undrawn")] string path)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask(question, a, b);
            _devices.Keys(a, Now, Key.DownArrow);
            if (path != "held") { _devices.Keys(a, Now); }
            yield return Ticks(4);
            Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, 1)));
            _game.enabled = false;
            _devices.Keys(a, Now);
            yield return null;
            _game.enabled = true;
            if (path == "undrawn")
            {
                // 戻した「やめる」を描く前の方向では選ばせない。
                _devices.Stroke(b, Now, Key.DownArrow);
                InputSystem.Update();
            }

            yield return Ticks(3);
            var moved = false;
            var until = Flow.Tick + 60;
            yield return WaitFor(() => { moved |= Flow.Cursor != 0; return Flow.Tick >= until; });
            Assert.That((Asking, moved), Is.EqualTo((true, false)), "選択を戻し、離したキーでは動かない");
            _devices.Stroke(b, Now, Key.Enter);
            yield return Ticks(4);
            AssertCancelled();
        }

        /// <summary>押したまま離れた端末は選択を動かし続けない。もう 1 台で押している分（other）は残り、戻った端末の押下は効く。</summary>
        [UnityTest]
        public IEnumerator AKeyboardThatLeavesReleasesItsKeys([Values("removed", "disabled", "reset")] string how, [Values] bool other)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask(_questions[0], a, b);
            _devices.Keys(a, Now, Key.DownArrow);
            if (other) { _devices.Keys(b, Now, Key.DownArrow); }
            yield return Ticks(3);
            var cursor = Flow.Cursor;
            yield return WaitFor(() => Flow.Cursor != cursor);
            Assert.That(Flow.Cursor, Is.Not.EqualTo(cursor), "押したままのリピート");
            Leave(a, how);
            yield return Ticks(3);
            cursor = Flow.Cursor;
            var moved = false;
            var until = Flow.Tick + 60;
            yield return WaitFor(() => { moved |= Flow.Cursor != cursor; return Flow.Tick >= until; });
            Assert.That(moved, Is.EqualTo(other));
            _devices.Keys(b, Now);
            yield return Ticks(3);
            if (how == "removed") { InputSystem.AddDevice(a); }
            if (how == "disabled") { InputSystem.EnableDevice(a); }
            cursor = Flow.Cursor;
            _devices.Stroke(a, Now, Key.DownArrow);
            yield return Ticks(3);
            Assert.That(Flow.Cursor, Is.EqualTo(1 - cursor), "戻った端末で動く");
            AssertUntouched();
        }

        private static void Leave(Keyboard keyboard, string how)
        {
            switch (how)
            {
                case "removed": InputSystem.RemoveDevice(keyboard); break;
                case "disabled": InputSystem.DisableDevice(keyboard); break;
                default: InputSystem.ResetDevice(keyboard, true); break;
            }
        }

        /// <summary>飛行中も、押したまま離れた端末のキーは推力を変え続けない。もう 1 台の保持は残る。</summary>
        [UnityTest]
        public IEnumerator AKeyboardThatLeavesStopsTheThrottle([Values("removed", "disabled", "reset")] string how, [Values] bool other)
        {
            yield return Load();
            _game.ReinitializeForCaptureOrTests(_store);
            Tap(FlowKey.Confirm);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Flight));
            yield return Live();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var start = Flow.ThrottlePermille;
            _devices.Keys(a, Now, Key.LeftCtrl);
            if (other) { _devices.Keys(b, Now, Key.LeftCtrl); }
            yield return Ticks(4);
            var held = Flow.ThrottlePermille;
            Assert.That(held, Is.LessThan(start).And.GreaterThan(300), "押している間は下がる");
            Leave(a, how);
            yield return null;
            yield return null;
            held = Flow.ThrottlePermille;
            yield return Ticks(6);
            Assert.That(Flow.ThrottlePermille, other ? Is.LessThan(held) : Is.EqualTo(held));
        }

        /// <summary>
        /// 同じフォーカスの状態が重ねて通知されても、受け取った取消・承認のクリックを捨てない（3E10-10）。捨てると、続く決定が承認になる。
        /// 本当に失って戻った時は、前のクリックを捨てて選び直しを求める。
        /// </summary>
        [UnityTest]
        public IEnumerator RepeatedFocusNoticesKeepAcceptedInput(
            [ValueSource(nameof(_questions))] string question,
            [Values("cancelClick", "approveClick", "escapeAtOnce", "lostAndReturned", "repeatedLoss")] string path)
        {
            yield return Load();
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask(question, a, b);
            _devices.Stroke(b, Now, Key.DownArrow);
            yield return Ticks(4);
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            var buttons = _game.Hud.Items.Query<Button>().ToList();
            if (path != "escapeAtOnce") { PointerEvents.Click(buttons[path == "approveClick" ? 1 : 0]); }
            if (path is "lostAndReturned" or "repeatedLoss")
            {
                _game.OnApplicationFocus(false);
                if (path == "repeatedLoss") { _game.OnApplicationFocus(false); }
                _game.OnApplicationFocus(true);
            }

            _game.OnApplicationFocus(true);
            if (path == "escapeAtOnce")
            {
                _devices.Stroke(b, Now, Key.Escape);
                InputSystem.Update();
            }

            yield return Ticks(4);
            if (path == "approveClick")
            {
                AssertApproved(question);
                yield break;
            }

            if (path is "lostAndReturned" or "repeatedLoss")
            {
                Assert.That((Asking, Flow.Cursor), Is.EqualTo((true, 0)));
                _devices.Stroke(b, Now, Key.Enter);
                yield return Ticks(4);
            }

            AssertCancelled();
        }

        /// <summary>
        /// 遊んでいる間に遅れて届いた保持の通知は、何度届いても操作にしない（短押しとして通すと、同じ操作を繰り返す）。
        /// 新しい押下は 1 回だけ効き、停止だけは古くても通す。
        /// </summary>
        [UnityTest]
        public IEnumerator LateNoticesDoNotRepeatActionsInPlay([Values("action", "back")] string path)
        {
            yield return Load();
            _game.ReinitializeForCaptureOrTests(_store);
            Tap(FlowKey.Confirm);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Flight));
            yield return Live();
            yield return Quiet();
            var a = _devices.AddKeyboard();
            var at = Now;
            yield return null;
            _devices.Keys(a, Now, Key.Z);
            var before = Flow.ShowPrediction;
            for (var count = 0; count < (path == "back" ? 1 : 3); count++)
            {
                _devices.Keys(a, at, path == "back" ? Key.Escape : Key.P);
                yield return Ticks(2);
                Assert.That((Flow.Screen, Flow.ShowPrediction), Is.EqualTo((path == "back" ? FlowScreen.Paused : FlowScreen.Flight, before)));
            }

            if (path == "back") { yield break; }
            _devices.Stroke(a, Now, Key.P);
            yield return Ticks(3);
            Assert.That(Flow.ShowPrediction, Is.Not.EqualTo(before), "新しい押下は 1 回だけ効く");
        }
    }
}
