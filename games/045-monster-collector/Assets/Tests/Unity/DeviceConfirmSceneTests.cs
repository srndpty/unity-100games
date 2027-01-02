#nullable enable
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
        private MemorySaveStore _other = null!;
        private KeeperGame _game = null!;
        private FlowScreen _from;
        private int _writes;

        private KeeperFlow Flow => _game.Flow;

        private int Cursor => Flow.Cursor;

        private bool Asking => Flow.Screen is FlowScreen.RecordConfirm or FlowScreen.SaveOverwriteConfirm;

        private static double Now => InputState.currentTime;

        [SetUp]
        public void SetUp()
        {
            _store = new MemorySaveStore { Content = Broken };
            _other = new MemorySaveStore();
            _settings = new TestKeyboard();
            _devices = new EventDevices();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            _devices.Dispose();
            _settings.Dispose();
            KeeperGame.SetStoresForTests(null, null);
        }

        private IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Thornwild");
            yield return null;
            _game = Object.FindAnyObjectByType<KeeperGame>();
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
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
            if (question == "record") { KeeperGame.SetStoresForTests(_other, _store); }
            else { KeeperGame.SetStoresForTests(_store, _other); }
            yield return Load();
            if (held == Key.Escape) { _devices.Keys(a, Now, held); }
            yield return Settle();
            if (question == "save")
            {
                // はじめから → 最初の 1 匹 → 回復所のメニュー
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
                for (var i = 0; i < 5 && Flow.Items[Flow.Cursor].Label != "はじめから"; i++) { yield return Tap(b, Key.DownArrow); }
                yield return Quiet();
                yield return Tap(b, Key.Enter);
                yield return Quiet();
                yield return Tap(b, Key.Enter);
                yield return Read(b);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Field));
                Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
                yield return Tap(b, Key.Enter);
                yield return Read(b);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            }
            else { yield return Tap(b, Key.DownArrow); }

            yield return Quiet();
        }

        private IEnumerator Read(Keyboard b)
        {
            for (var i = 0; i < 20 && Flow.InDialogue; i++)
            {
                yield return Quiet();
                yield return Tap(b, Key.Enter);
            }

            Assert.That(Flow.InDialogue, Is.False);
        }

        private IEnumerator Quiet()
        {
            Flow.StepTicks(40);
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
            [Values("record", "save")] string question,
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
            [Values("record", "save")] string question, [Values("escape", "direction", "decision", "pad", "yes", "older", "before", "release")] string path)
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
        public IEnumerator DisablingReturnsTheChoiceToNo([Values("record", "save")] string question, [Values("chosen", "held", "undrawn")] string path)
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
            yield return Open("record", a, b, Key.None);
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
            [Values("record", "save")] string question, [Values("sameUpdate", "reversed", "delivered", "decision", "fresh")] string path)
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

        /// <summary>押したままの決定は 1 回だけ効く。同じ状態の再通知・別の端末の終了・古い解放の後でも、もう一度は効かない。離して押し直せば効く。</summary>
        [UnityTest]
        public IEnumerator AHeldKeyActsOnce([Values("repeated", "otherRemoved", "oldRelease")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var old = Now;
            yield return Ask("record", a, b, Key.Enter);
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
            yield return Open("record", a, b, Key.None);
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
            yield return Open("save", a, b, Key.None);
            yield return Tap(b, Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Field));
            _devices.Keys(a, Now, Key.LeftArrow);
            _devices.Stroke(b, Now, Key.LeftArrow);
            yield return Settle();
            Assert.That(Flow.HeldDirection, Is.EqualTo(Direction.Left), "1 台目の保持が残る");
            _devices.Keys(a, Now);
            yield return Settle();
            Assert.That(Flow.HeldDirection, Is.Null, "全て離すと止まる");
        }

        /// <summary>歩行の保持は、押している端末が終わった時だけ終わる。別の端末の終了や古い解放では止まらず、無効の間の押下では始まらない。</summary>
        [UnityTest]
        public IEnumerator WalkingFollowsOnlyItsOwnKeyboard([Values("removed", "otherRemoved", "oldRelease", "whileDisabled")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            yield return Open("save", a, b, Key.None);
            yield return Tap(b, Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Field));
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
                Assert.That(Flow.HeldDirection, Is.Null);
                yield break;
            }

            _devices.Keys(a, Now, Key.LeftArrow);
            yield return Settle();
            Assert.That(Flow.HeldDirection, Is.EqualTo(Direction.Left));
            if (path == "removed")
            {
                InputSystem.RemoveDevice(a);
                yield return Settle();
                Assert.That(Flow.HeldDirection, Is.Null);
                yield break;
            }

            if (path == "otherRemoved") { InputSystem.RemoveDevice(b); }
            else { _devices.Keys(a, old); }
            yield return Settle();
            Assert.That(Flow.HeldDirection, Is.EqualTo(Direction.Left));
            _devices.Keys(a, Now);
            yield return Settle();
            Assert.That(Flow.HeldDirection, Is.Null);
        }
    }
}
