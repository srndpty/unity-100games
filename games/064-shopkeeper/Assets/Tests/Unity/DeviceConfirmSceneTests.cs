#nullable enable
using System.Collections;
using Game.App;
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
        private KoganeSettings _tuning = null!;
        private KoganeGame _game = null!;
        private FlowScreen _from;
        private int _writes;

        private ShopFlow Flow => _game.Flow;

        private int Cursor => Flow.MenuCursor;

        private bool Asking => Flow.Screen == FlowScreen.Confirm;

        private static double Now => InputState.currentTime;

        [SetUp]
        public void SetUp()
        {
            _tuning = ScriptableObject.CreateInstance<KoganeSettings>();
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
            KoganeGame.SetOverridesForTests(null, null, null);
            Object.Destroy(_tuning);
        }

        private IEnumerator Load()
        {
            KoganeGame.SetOverridesForTests(5, _tuning, _store);
            yield return SceneManager.LoadSceneAsync("Kogane");
            yield return null;
            _game = Object.FindAnyObjectByType<KoganeGame>();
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
                yield return Pick(b, ShopFlow.TitleStart);
                yield return Tap(b, Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
                _store.ReadFailure = null;
                _devices.Keys(a, Now, Key.Escape);
                if (held != Key.Escape) { _devices.Keys(a, Now); }
                yield return Settle();
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                yield return Pick(b, ShopFlow.PauseTitle);
            }
            else
            {
                if (held == Key.Escape) { _devices.Keys(a, Now, held); }
                yield return Pick(b, ShopFlow.TitleStart);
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

        private Vector2 Item(int item) => _game.ScreenOfPanel(_game.Hud!.MenuRowBounds(FlowScreen.Confirm, item).center)!.Value;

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
            [Values("start", "leave")] string question, [Values("escape", "direction", "decision", "pad", "yes", "older", "before", "release", "click", "doubtClick")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var before = Now;
            yield return Ask(question, a, b, yes: path is "escape" or "direction" or "yes" or "release" or "doubtClick");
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
                case "click":
                case "doubtClick":
                    Late(a, old, path == "click" ? Key.Enter : Key.UpArrow);
                    _devices.Click(_devices.AddMouse(), Item(ShopFlow.ConfirmYes), Now);
                    yield return Settle();
                    if (path == "click")
                    {
                        AssertCancelled();
                        yield break;
                    }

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

        private Vector2 Target(string place) => place switch
        {
            "title" => _game.ScreenOfPanel(_game.Hud!.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleStart).center)!.Value,
            "shop" => _game.ScreenOfPanel(_game.Hud!.ButtonBounds(PickTarget.Buy, 0).center)!.Value,
            _ => Item(ShopFlow.ConfirmYes),
        };

        private (FlowScreen Screen, uint Shop, int Writes, string? Save) State() => (Flow.Screen, Flow.Run?.StateHash() ?? 0, _store.Writes, _store.Content);

        /// <summary>部品が無効の間のクリックは、有効に戻した後に効かない。無効の間の解放・前からの保持・同じフレームの切り替えの後でも、正規のクリックは 1 回で効く（3E10-14）。</summary>
        [UnityTest]
        public IEnumerator ClicksWhileDisabledAreNotKept(
            [Values("title", "shop", "confirm")] string place, [Values("click", "pressOnly", "heldBefore", "sameFrame")] string path)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var mouse = _devices.AddMouse();
            if (place == "confirm") { yield return Ask("start", a, b); }
            else { yield return Open("start", a, b, Key.None); }
            if (place == "shop")
            {
                // 守るセーブがなければ、確認を挟まずに店が始まる。
                _store.Content = null;
                _game.Reinitialize(5, _store);
                yield return Settle();
                yield return Tap(b, Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
                yield return Quiet();
            }

            var target = Target(place);
            var empty = new Vector2(3, 3);
            var before = State();
            if (path == "heldBefore")
            {
                _devices.Left(mouse, empty, true, Now);
                yield return Settle();
            }

            _game.enabled = false;
            if (path == "sameFrame") { _game.enabled = true; }
            yield return null;
            if (path is "click" or "pressOnly") { _devices.Left(mouse, target, true, Now); }
            if (path is "click" or "heldBefore") { _devices.Left(mouse, target, false, Now); }
            yield return null;
            _game.enabled = true;
            if (path == "pressOnly") { _devices.Left(mouse, target, false, Now); }
            yield return Settle();
            Assert.That(State(), Is.EqualTo(before), "無効の間のクリックを当てない");

            _devices.Click(mouse, target, Now);
            yield return Settle();
            Assert.That(State(), Is.Not.EqualTo(before), "有効に戻した後のクリックは効く");
            if (place == "confirm") { AssertApproved("start"); }
        }

        /// <summary>
        /// 押下は、届いた時のマウスの位置ではなく、押した位置の項目に効く。同じ更新で押したまま動かすと、Input System が押下と移動を
        /// 1 つにまとめ、「やめる」で押したクリックが「はい」になっていた（3E10-12）。
        /// </summary>
        [UnityTest]
        public IEnumerator APressCountsWhereItHappened(
            [Values("start", "leave")] string question, [Values("noToYes", "yesToNo", "outToYes", "yesToOut", "manyMoves", "yes")] string path, [Values] bool sameUpdate)
        {
            var a = _devices.AddKeyboard();
            var b = _devices.AddKeyboard();
            var mouse = _devices.AddMouse();
            yield return Ask(question, a, b);
            var (no, yes, outside) = (Item(ShopFlow.ConfirmNo), Item(ShopFlow.ConfirmYes), new Vector2(3f, 3f));
            var from = path switch { "noToYes" or "manyMoves" => no, "outToYes" => outside, _ => yes };
            var to = path switch { "yesToNo" => no, "yesToOut" => outside, _ => yes };
            _devices.Left(mouse, from, true, Now);
            if (!sameUpdate) { yield return Settle(); }
            for (var i = 1; path == "manyMoves" && i < 8; i++) { _devices.Left(mouse, Vector2.Lerp(from, to, i / 8f), true, Now); }
            _devices.Left(mouse, to, true, Now);
            _devices.Left(mouse, to, false, Now);
            yield return Settle();
            if (path == "outToYes")
            {
                AssertStillAsking(0);
                _devices.Click(mouse, yes, Now);
                yield return Settle();
                AssertApproved(question);
            }
            else if (path is "noToYes" or "manyMoves") { AssertCancelled(); }
            else { AssertApproved(question); }
        }

        /// <summary>確認の間だけ変える入力の設定は、答える・フォーカスを失う・無効にする・消す、のどれでも元に戻る。元から変わっていれば触らない。</summary>
        [UnityTest]
        public IEnumerator TheInputSettingReturnsAfterTheQuestion([Values("answer", "focus", "disable", "destroy", "reinitialize")] string how, [Values] bool initial)
        {
            var settings = InputSystem.settings;
            var saved = settings.disableRedundantEventsMerging;
            try
            {
                var a = _devices.AddKeyboard();
                var b = _devices.AddKeyboard();
                yield return Open("start", a, b, Key.None);
                settings.disableRedundantEventsMerging = initial;
                yield return Tap(b, Key.Enter);
                Assert.That((Asking, settings.disableRedundantEventsMerging), Is.EqualTo((true, true)), "確認の間");
                yield return Quiet();
                switch (how)
                {
                    case "answer": yield return Tap(b, Key.Escape); break;
                    case "focus": _game.SendMessage("OnApplicationFocus", false); break;
                    case "disable": _game.enabled = false; break;
                    case "destroy": Object.Destroy(_game); break;
                    default: _game.Reinitialize(5, _store); break;
                }

                yield return null;
                yield return null;
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));
                if (how is not ("focus" or "disable")) { yield break; }
                if (how == "focus") { _game.SendMessage("OnApplicationFocus", true); }
                else { _game.enabled = true; }
                Assert.That((Asking, settings.disableRedundantEventsMerging), Is.EqualTo((true, true)), "戻ると確認の続き");
            }
            finally
            {
                if (_game != null) { _game.enabled = false; }
                settings.disableRedundantEventsMerging = saved;
            }
        }

        /// <summary>確認が 2 つあるときは、最後の 1 つが終わるまで戻さない。ほかの部品が先に戻したら、その間のクリックは受け付けない。</summary>
        [UnityTest]
        public IEnumerator TheInputSettingIsSharedByEveryQuestion()
        {
            var settings = InputSystem.settings;
            var saved = settings.disableRedundantEventsMerging;
            GameObject? other = null;
            try
            {
                settings.disableRedundantEventsMerging = false;
                var a = _devices.AddKeyboard();
                var b = _devices.AddKeyboard();
                yield return Ask("start", a, b);
                other = Object.Instantiate(_game.gameObject);
                yield return Settle();
                var second = other.GetComponent<KoganeGame>();
                second.Flow.Enqueue(Intent.Press(InputKey.Confirm));
                yield return Settle();
                Assert.That(second.Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                second.enabled = false;
                Assert.That(settings.disableRedundantEventsMerging, Is.True, "まだ 1 つ残っている");
                second.enabled = true;
                _game.enabled = false;
                Assert.That(settings.disableRedundantEventsMerging, Is.True, "まだ 1 つ残っている");
                second.enabled = false;
                Assert.That(settings.disableRedundantEventsMerging, Is.False);

                _game.enabled = true;
                yield return Settle();
                settings.disableRedundantEventsMerging = false;
                var mouse = _devices.AddMouse();
                _devices.Click(mouse, Item(ShopFlow.ConfirmYes), Now);
                yield return Settle();
                AssertStillAsking(0);
                settings.disableRedundantEventsMerging = true;
                _devices.Click(mouse, Item(ShopFlow.ConfirmYes), Now);
                yield return Settle();
                AssertApproved("start");
            }
            finally
            {
                if (other != null) { Object.Destroy(other); }
                _game.enabled = false;
                settings.disableRedundantEventsMerging = saved;
            }
        }
    }
}
