#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンで、2 台のキーボードと、端末が採用しない古い通知から確認に答える（3E10-07・3E10-11）。
    /// 確かめたい処理はテストから呼ばず、端末の状態イベントだけを送る。
    /// </summary>
    public sealed class DeviceConfirmSceneTests
    {
        private const string Broken = "こわれたセーブ\n";

        private TestKeyboard _settings = null!;
        private EventDevices _devices = null!;
        private MemorySaveStore _store = null!;
        private HidamariSettings _tuning = null!;
        private HidamariGame _game = null!;
        private FlowScreen _from;
        private int _writes;

        private FarmFlow Flow => _game.Flow;

        private int Cursor => Flow.MenuCursor;

        private bool Asking => Flow.Screen == FlowScreen.Confirm;

        private static double Now => InputState.currentTime;

        [SetUp]
        public void SetUp()
        {
            _tuning = ScriptableObject.CreateInstance<HidamariSettings>();
            _store = new MemorySaveStore { Content = Broken };
            _settings = new TestKeyboard();
            _devices = new EventDevices();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            _devices.Dispose();
            _settings.Dispose();
            HidamariGame.SetOverridesForTests(null, null, null);
            Object.Destroy(_tuning);
        }

        private IEnumerator Load()
        {
            HidamariGame.SetOverridesForTests(3, _tuning, _store);
            yield return SceneManager.LoadSceneAsync("Hidamari");
            yield return null;
            _game = Object.FindAnyObjectByType<HidamariGame>();
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            yield return Settle();
        }

        private static IEnumerator Settle()
        {
            for (var i = 0; i < 4; i++) { yield return null; }
        }

        private IEnumerator Tap(Keyboard device, Key key)
        {
            _devices.Stroke(device, Now, key);
            yield return Settle();
        }

        /// <summary>端末の最終更新より古い時刻の押下。先に無関係なキーの新しい状態を送ってから届ける。</summary>
        private void Late(Keyboard device, double time, Key key)
        {
            _devices.Stroke(device, Now, Key.T);
            InputSystem.Update();
            _devices.Keys(device, time, key);
        }

        /// <summary>確認の 1 つ前の画面まで進む。Esc を押したままにするなら、そこまでの間に押す。</summary>
        private IEnumerator Open(string question, Keyboard a, Keyboard b, Key held)
        {
            _store.ReadFailure = question == "leave" ? "使用中です" : null;
            yield return Load();
            if (question == "leave")
            {
                yield return Pick(b, FarmFlow.TitleStart);
                yield return Tap(b, Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
                _store.ReadFailure = null;
                _devices.Keys(a, Now, Key.Escape);
                if (held != Key.Escape) { _devices.Keys(a, Now); }
                yield return Settle();
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                yield return Pick(b, FarmFlow.PauseLeave);
            }
            else
            {
                if (held == Key.Escape) { _devices.Keys(a, Now, held); }
                yield return Pick(b, FarmFlow.TitleStart);
            }

            yield return Quiet();
        }

        private IEnumerator Pick(Keyboard b, int item)
        {
            for (var i = 0; i < 8 && Cursor != item; i++) { yield return Tap(b, Key.DownArrow); }
            Assert.That(Cursor, Is.EqualTo(item));
        }

        private static IEnumerator Quiet()
        {
            yield return new WaitForSecondsRealtime(0.55f);
            yield return Settle();
        }

        /// <summary>1 台目が押したまま確認を開き、連打とみなされない間を空ける。「はい」を選ぶなら 2 台目で選ぶ。</summary>
        private IEnumerator Ask(string question, Keyboard a, Keyboard b, Key held = Key.None, bool yes = false)
        {
            yield return Open(question, a, b, held);
            _from = Flow.Screen;
            _writes = _store.Writes;
            if (held == Key.Enter) { _devices.Keys(a, Now, held); }
            else { _devices.Stroke(b, Now, Key.Enter); }
            yield return Settle();
            yield return Quiet();
            Assert.That((Asking, Cursor), Is.EqualTo((true, 0)), "確認は「やめる」で開く");
            if (!yes) { yield break; }
            yield return Tap(b, Key.DownArrow);
            Assert.That(Cursor, Is.EqualTo(1));
        }

        private void AssertStillAsking(int cursor)
        {
            Assert.That((Asking, Cursor), Is.EqualTo((true, cursor)));
            Assert.That((_store.Writes, _store.Content), Is.EqualTo((_writes, Broken)));
        }

        private void AssertCancelled() => Assert.That((Flow.Screen, _store.Writes, _store.Content), Is.EqualTo((_from, _writes, Broken)));

        private void AssertApproved(string question)
        {
            if (question == "leave") { Assert.That((Flow.Screen, _store.Writes, _store.Content), Is.EqualTo((FlowScreen.Title, _writes, Broken))); }
            else { Assert.That((Asking, _store.Writes, _store.Content != Broken), Is.EqualTo((false, _writes + 1, true))); }
        }

        /// <summary>1 台目が押したままでも、2 台目の同じキー・別名のキーは 1 回で効く。離れた端末の保持は残さない。</summary>
        [UnityTest]
        public IEnumerator AnotherKeyboardAnswersWhileTheFirstHolds(
            [Values("start", "leave")] string question,
            [Values("up", "w", "escape", "enter", "pad", "approve", "release", "three", "removed", "disabled", "soft", "hard", "reversed")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var held = path switch { "escape" => Key.Escape, "enter" or "pad" or "approve" => Key.Enter, _ => Key.None };
            yield return Ask(question, a, b, held);
            if (path is "enter" or "pad")
            {
                yield return Tap(b, path == "pad" ? Key.NumpadEnter : Key.Enter);
                AssertCancelled();
                yield break;
            }

            if (path == "approve")
            {
                yield return Tap(b, Key.DownArrow);
                yield return Tap(b, Key.Enter);
                AssertApproved(question);
                yield break;
            }

            if (path == "escape")
            {
                yield return Tap(b, Key.DownArrow);
                Assert.That(Cursor, Is.EqualTo(1));
                yield return Tap(b, Key.Escape);
                AssertCancelled();
                yield break;
            }

            _devices.Keys(a, Now, Key.UpArrow);
            yield return Settle();
            Assert.That(Cursor, Is.EqualTo(1));
            var c = b;
            if (path == "three")
            {
                c = _devices.AddKeyboard();
                _devices.Keys(b, Now, Key.UpArrow);
                yield return Settle();
                Assert.That(Cursor, Is.Zero, "2 台目の押下");
                yield return Tap(c, Key.DownArrow);
            }

            if (path == "release")
            {
                _devices.Keys(b, Now, Key.DownArrow);
                yield return Settle();
                _devices.Keys(a, Now);
                yield return Settle();
                _devices.Keys(b, Now, Key.DownArrow);
                yield return Settle();
                Assert.That(Cursor, Is.Zero, "1 台目の解放で、2 台目の保持を消さない");
                _devices.Keys(b, Now);
                yield return Tap(a, Key.DownArrow);
                Assert.That(Cursor, Is.EqualTo(1));
            }

            if (path == "removed") { InputSystem.RemoveDevice(a); }
            if (path == "disabled") { InputSystem.DisableDevice(a); }
            if (path is "soft" or "hard") { InputSystem.ResetDevice(a, path == "hard"); }
            yield return Settle();
            Assert.That(Cursor, Is.EqualTo(1));
            if (path is "soft" or "hard")
            {
                yield return Tap(a, Key.UpArrow);
                Assert.That(Cursor, Is.Zero, "初期化した端末は押し直せる");
                yield return Tap(a, Key.DownArrow);
            }

            if (path == "reversed")
            {
                // 同じ更新で、新しい決定が先・古い取消の方向が後に登録される。
                var early = Now;
                yield return null;
                _devices.Stroke(b, Now, Key.Enter);
                var other = _devices.AddKeyboard();
                _devices.Stroke(other, early, Key.UpArrow);
                yield return Settle();
                AssertCancelled();
                yield break;
            }

            yield return Tap(c, path == "w" ? Key.W : Key.UpArrow);
            AssertStillAsking(0);
            yield return Tap(b, Key.NumpadEnter);
            AssertCancelled();
        }

        /// <summary>
        /// 端末が採用しない古い通知。取消は当て、「やめる」での決定は取消にし、何を選んでいたか分からなければ「やめる」へ戻す。
        /// どれも承認には使わず、描き直した後に選び直した承認は 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator LateNotices(
            [Values("start", "leave")] string question, [Values("escape", "direction", "decision", "pad", "yes", "older", "before", "release")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var before = Now;
            yield return Ask(question, a, b, yes: path is "escape" or "direction" or "yes" or "release");
            var old = Now;
            yield return null;
            yield return null;
            switch (path)
            {
                case "escape":
                    Late(a, old, Key.Escape);
                    _devices.Stroke(b, Now, Key.Enter);
                    yield return Settle();
                    AssertCancelled();
                    yield break;
                case "decision":
                case "pad":
                    Late(a, old, path == "pad" ? Key.NumpadEnter : Key.Enter);
                    _devices.Stroke(b, Now, Key.DownArrow);
                    _devices.Stroke(b, Now, Key.Enter);
                    yield return Settle();
                    AssertCancelled();
                    yield break;
                case "yes":
                    Late(a, old, Key.Enter);
                    yield return Settle();
                    AssertStillAsking(1);
                    break;
                case "before":
                    Late(a, before, Key.Enter);
                    yield return Settle();
                    AssertStillAsking(0);
                    yield return Tap(b, Key.DownArrow);
                    break;
                case "release":
                    // 古い解放は、今の保持を消さない。
                    _devices.Keys(a, Now, Key.DownArrow);
                    yield return Settle();
                    AssertStillAsking(0);
                    _devices.Keys(a, old);
                    _devices.Keys(a, Now, Key.DownArrow);
                    yield return Settle();
                    AssertStillAsking(0);
                    yield return Tap(b, Key.DownArrow);
                    break;
                default:
                    if (path == "older")
                    {
                        yield return Tap(b, Key.DownArrow);
                        Late(a, old, Key.Enter);
                    }
                    else { Late(a, old, Key.UpArrow); }

                    _devices.Stroke(b, Now, Key.Enter);
                    yield return Settle();
                    AssertStillAsking(0);
                    yield return Tap(b, Key.DownArrow);
                    break;
            }

            AssertStillAsking(1);
            yield return Tap(b, Key.Enter);
            AssertApproved(question);
        }

        /// <summary>部品を無効にした間の解放・取消は届かない。押しているキーを忘れ、「やめる」へ戻し、描き直すまで受け付けない。</summary>
        [UnityTest]
        public IEnumerator DisablingReturnsTheChoiceToNo([Values("start", "leave")] string question, [Values("chosen", "held", "undrawn")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask(question, a, b, yes: true);
            if (path == "held")
            {
                _devices.Keys(a, Now, Key.DownArrow);
                yield return Settle();
                yield return Tap(b, Key.DownArrow);
                Assert.That(Cursor, Is.EqualTo(1));
            }

            _game.enabled = false;
            yield return null;
            if (path == "held") { _devices.Keys(a, Now); }
            yield return null;
            _game.enabled = true;
            if (path == "undrawn")
            {
                _devices.Stroke(b, Now, Key.DownArrow);
                _devices.Stroke(b, Now, Key.Enter);
                InputSystem.Update();
            }

            yield return Settle();
            AssertStillAsking(0);
            if (path == "held")
            {
                yield return Tap(a, Key.DownArrow);
                AssertStillAsking(1);
                yield return Tap(a, Key.UpArrow);
            }

            yield return Tap(b, Key.Enter);
            AssertCancelled();
        }

        /// <summary>確認の外では、古い通知で文字送り・決定・移動を繰り返さない。今の操作は 1 回ずつ効く。</summary>
        [UnityTest]
        public IEnumerator LateNoticesDoNotRepeatOrdinaryActions([Values(Key.DownArrow, Key.Enter, Key.Escape)] Key key)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Open("leave", a, b, Key.None);
            var (screen, cursor, writes) = (Flow.Screen, Cursor, _store.Writes);
            var old = Now;
            yield return null;
            for (var i = 0; i < 3; i++)
            {
                Late(a, old, key);
                yield return Settle();
            }

            Assert.That((Flow.Screen, Cursor, _store.Writes), Is.EqualTo((screen, cursor, writes)));
            if (key != Key.DownArrow) { yield break; }
            yield return Tap(b, key);
            Assert.That(Cursor, Is.Not.EqualTo(cursor));
        }

        /// <summary>
        /// 選択を「やめる」へ戻したのに、それを描く前に押した方向で「はい」へ動き、描いた後の決定だけで承認になっていた（3E10-13）。
        /// 描いた後の新しい方向と決定は 1 回で承認する。
        /// </summary>
        [UnityTest]
        public IEnumerator ADirectionFromBeforeTheRedrawDoesNotChooseAgain(
            [Values("start", "leave")] string question, [Values("sameUpdate", "reversed", "delivered", "decision", "fresh")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var c = _devices.AddKeyboard();
            yield return Ask(question, a, b, yes: true);
            var old = Now;
            yield return null;
            yield return null;
            if (path == "decision")
            {
                // 選び直しより古い決定が届くと、何を選んでいたか分からない。
                yield return Tap(b, Key.UpArrow);
                yield return Tap(b, Key.DownArrow);
                Assert.That(Cursor, Is.EqualTo(1));
            }

            if (path == "reversed") { _devices.Stroke(b, Now, Key.DownArrow); }
            Late(a, old, path == "decision" ? Key.Enter : Key.UpArrow);
            var before = Now;
            if (path == "delivered")
            {
                yield return Settle();
                AssertStillAsking(0);
                _devices.Stroke(c, before, Key.DownArrow);
            }
            else if (path != "reversed") { _devices.Stroke(b, Now, Key.DownArrow); }

            yield return Settle();
            AssertStillAsking(0);
            if (path == "fresh")
            {
                yield return Tap(b, Key.DownArrow);
                AssertStillAsking(1);
                yield return Tap(b, Key.Enter);
                AssertApproved(question);
                yield break;
            }

            yield return Tap(b, Key.Enter);
            AssertCancelled();
        }

        /// <summary>
        /// 確認を描き直した時刻より前の方向は当てず、ちょうど・後の方向は当てる。「同時刻」は、Input System の時計との往復で最後の桁が動きうるので、
        /// 届いた時刻で期待を決める。食い違ったときに原因を見分けられるよう、時刻を全ての桁で残す。
        /// </summary>
        [UnityTest]
        public IEnumerator TheDrawDecidesWhichDirectionsCount([Values("before", "same", "after")] string when)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Ask("start", a, b);
            _game.SendMessage("OnApplicationFocus", false);
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            yield return Settle();

            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            var drawn = (double)typeof(FarmFlow).GetField("_confirmSince", Private)!.GetValue(Flow);
            var queue = (List<Intent>)typeof(FarmFlow).GetField("_intents", Private)!.GetValue(Flow);
            var sent = drawn + when switch { "before" => -1 / 1024.0, "after" => 1 / 1024.0, _ => 0 };
            var (eventTime, inputNow, unityNow) = (double.NaN, double.NaN, double.NaN);
            void Record(InputEventPtr e, InputDevice device)
            {
                if (device == a && double.IsNaN(eventTime)) { (eventTime, inputNow, unityNow) = (e.time, InputState.currentTime, Time.realtimeSinceStartupAsDouble); }
            }

            InputSystem.onEvent += Record;
            try
            {
                _devices.Keys(a, sent, Key.DownArrow);
                InputSystem.Update();
            }
            finally { InputSystem.onEvent -= Record; }

            Assert.That(queue, Has.Count.EqualTo(1), "方向が Flow に届く");
            var registered = queue[0].Time;
            var accepts = (bool)typeof(FarmFlow).GetMethod("CanApply", Private)!.Invoke(Flow, new object[] { queue[0] });
            yield return Settle();
            FormattableString times =
                $"送信 {sent:G17} / イベント {eventTime:G17} / InputState.currentTime {inputNow:G17} / realtimeSinceStartup {unityNow:G17} / 今を超えない時刻 {Math.Min(eventTime, unityNow):G17} / 登録 {registered:G17} / 描画 {drawn:G17} / 受付 {accepts} / 選択 {Cursor}";
            var log = FormattableString.Invariant(times);
            TestContext.WriteLine(log);
            Assert.That(registered, Is.EqualTo(Math.Min(eventTime, unityNow)), log);
            Assert.That((accepts, Cursor), Is.EqualTo((registered >= drawn, registered >= drawn ? 1 : 0)), log);
            if (when != "same") { Assert.That(accepts, Is.EqualTo(when == "after"), log); }
            AssertStillAsking(Cursor);
        }

        /// <summary>押したままの決定は 1 回だけ効く。同じ状態の再通知・別の端末の終了・古い解放の後でも、もう一度は効かない。離して押し直せば効く。</summary>
        [UnityTest]
        public IEnumerator AHeldKeyActsOnce([Values("repeated", "otherRemoved", "oldRelease")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var old = Now;
            yield return Ask("leave", a, b, Key.Enter);
            if (path == "otherRemoved") { InputSystem.RemoveDevice(b); }
            if (path == "oldRelease") { _devices.Keys(a, old); }
            _devices.Keys(a, Now, Key.Enter);
            yield return Settle();
            AssertStillAsking(0);
            _devices.Keys(a, Now);
            yield return Settle();
            yield return Tap(a, Key.Enter);
            AssertCancelled();
        }

        /// <summary>部品が無効の間の押下は、有効に戻した後のふだんの画面に効かない。</summary>
        [UnityTest]
        public IEnumerator PressesWhileDisabledAreNotKept()
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Open("leave", a, b, Key.None);
            var cursor = Cursor;
            _game.enabled = false;
            yield return null;
            _devices.Stroke(a, Now, Key.DownArrow);
            yield return null;
            _game.enabled = true;
            yield return Settle();
            Assert.That(Cursor, Is.EqualTo(cursor));
            yield return Tap(a, Key.DownArrow);
            Assert.That(Cursor, Is.Not.EqualTo(cursor));
        }

        /// <summary>歩いている間に別の端末の同じ向きを離しても、残った端末の保持で歩き続ける。全て離すと止まる。</summary>
        [UnityTest]
        public IEnumerator WalkingContinuesUntilEveryKeyboardReleases()
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Open("leave", a, b, Key.None);
            yield return Tap(b, Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            _devices.Keys(a, Now, Key.LeftArrow);
            _devices.Stroke(b, Now, Key.LeftArrow);
            yield return Settle();
            Assert.That(Flow.HeldDir, Is.EqualTo((int)Dir.Left), "1 台目の保持が残る");
            _devices.Keys(a, Now);
            yield return Settle();
            Assert.That(Flow.HeldDir, Is.EqualTo(Farmer.NoDir), "全て離すと止まる");
        }

        /// <summary>歩行の保持は、押している端末が終わった時だけ終わる。別の端末の終了や古い解放では止まらず、無効の間の押下では始まらない。</summary>
        [UnityTest]
        public IEnumerator WalkingFollowsOnlyItsOwnKeyboard([Values("removed", "otherRemoved", "oldRelease", "whileDisabled")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Open("leave", a, b, Key.None);
            yield return Tap(b, Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
            var old = Now;
            yield return Settle();
            if (path == "whileDisabled")
            {
                _game.enabled = false;
                yield return null;
                _devices.Keys(a, Now, Key.LeftArrow);
                yield return null;
                _game.enabled = true;
                yield return Settle();
                Assert.That(Flow.HeldDir, Is.EqualTo(Farmer.NoDir));
                yield break;
            }

            _devices.Keys(a, Now, Key.LeftArrow);
            yield return Settle();
            Assert.That(Flow.HeldDir, Is.EqualTo((int)Dir.Left));
            if (path == "removed")
            {
                InputSystem.RemoveDevice(a);
                yield return Settle();
                Assert.That(Flow.HeldDir, Is.EqualTo(Farmer.NoDir));
                yield break;
            }

            if (path == "otherRemoved") { InputSystem.RemoveDevice(b); }
            else { _devices.Keys(a, old); }
            yield return Settle();
            Assert.That(Flow.HeldDir, Is.EqualTo((int)Dir.Left));
            _devices.Keys(a, Now);
            yield return Settle();
            Assert.That(Flow.HeldDir, Is.EqualTo(Farmer.NoDir));
        }
    }
}
