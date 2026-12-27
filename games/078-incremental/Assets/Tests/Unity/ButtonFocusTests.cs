#nullable enable
using System.Collections;
using System.Linq;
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

namespace Game.Unity.Tests
{
    /// <summary>
    /// クリックで押したボタンにキーボードのフォーカスが残り、Enter が生産と一緒にそのボタンも押す不具合（I03）の回帰テスト。
    /// UI Toolkit に直接イベントを送るもの（バッチ実行でも流れる）と、仮想のマウス・キーボードから Input System に入れるもの
    /// （<c>Input…</c>。画面付きのエディタだけ。バッチ実行には UI のクリックも Enter も届かない）を分ける。流し方は README。
    /// </summary>
    public sealed class ButtonFocusTests
    {
        private const int Presses = 5;
        private const string NeedsScreen = "画面付きのエディタで流す（README の「画面付きの検証」）。";

        private TestKeyboard _keyboard = null!;
        private Mouse _mouse = null!;
        private MemorySaveStore _store = null!;
        private FakeClock _clock = null!;
        private WorkshopGame _game = null!;
        private float _volume;

        private IncrementalGame State => _game.Flow.Game!;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _volume = AudioListener.volume;
            AudioListener.volume = 0f;
            _keyboard = new TestKeyboard();
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();

            // 画面付きで流しても本物のセーブを読まないよう、シーンより先に決める
            _store = new MemorySaveStore();
            _clock = new FakeClock(1_700_000_000);
            WorkshopGame.SetOverridesForTests(null, _store, _clock);
            yield return Load();
        }

        [TearDown]
        public void TearDown()
        {
            WorkshopGame.SetOverridesForTests(null, null, null);
            InputSystem.RemoveDevice(_mouse);
            _keyboard.Dispose();
            AudioListener.volume = _volume;
        }

        /// <summary>構造：全てのボタンがフォーカスを受けない。どの画面を描いた後も、HUD を作り直した後も同じ。</summary>
        [UnityTest]
        public IEnumerator NoButtonTakesKeyboardFocus()
        {
            yield return StartWith(60);
            CheckButtons("プレイ中");
            Assert.That(_game.Dispatch(Intent.BuyFacility(0)), Is.True);
            Assert.That(_game.Dispatch(Intent.Pause()), Is.True);
            yield return null;
            CheckButtons("購入の後の一時停止");
            yield return Load();
            CheckButtons("読み込み直し");
        }

        /// <summary>
        /// UI Toolkit に直接：フォーカスを与えようとしても受けず、決定のイベント（Enter を UI Toolkit が変換したもの）は何も買わない。
        /// </summary>
        [UnityTest]
        public IEnumerator SubmitEventAfterFocusingBuysNothing([Values(true, false)] bool upgrade)
        {
            yield return StartWith(200);
            var button = upgrade ? UpgradeButton(0) : FacilityButton(0);
            button.Focus();
            yield return null;
            var focused = button.panel.focusController.focusedElement as VisualElement;
            var target = focused ?? _game.Hud!.Root;
            using (var submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = target;
                target.SendEvent(submit);
            }

            yield return null;
            Assert.That((State.OwnedCount(0), State.TotalUpgradesPurchased()), Is.EqualTo((0, 0)));
            Assert.That(focused, Is.Not.SameAs(button));
        }

        /// <summary>I03 の再現手順：残高 60・価格 15。クリックで 1 つ買った後の 5 回は生産だけ。次のクリックで 2 つ目を買える。</summary>
        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator InputKeysAfterBuyingAFacilityOnlyProduce([Values(Key.Enter, Key.NumpadEnter, Key.Space)] Key key)
        {
            RequireScreen();
            yield return StartWith(60);
            yield return Click(FacilityButton(0));
            Log("購入の後");
            Assert.That(State.OwnedCount(0), Is.EqualTo(1), "クリック 1 回で 1 つ");
            var (clicks, produced) = (State.TotalClicks, State.TotalProduced);
            yield return Press(key);
            Log($"{key} × {Presses}");
            Assert.That(State.OwnedCount(0), Is.EqualTo(1), "キーでは買わない");
            Assert.That(State.TotalClicks - clicks, Is.EqualTo(Presses), "押した回数だけ生産する");
            Assert.That(State.TotalProduced - produced, Is.GreaterThanOrEqualTo(Presses * 1m));

            yield return Click(FacilityButton(0));
            Assert.That(State.OwnedCount(0), Is.EqualTo(2), "次のクリックでは買える");
            yield return Press(key);
            Assert.That(State.OwnedCount(0), Is.EqualTo(2));
            Assert.That(State.TotalClicks - clicks, Is.EqualTo(2 * Presses));
        }

        /// <summary>強化も同じ。買った強化のボタンが描き直された後の Enter は、購入の失敗の案内を出さず生産だけする。</summary>
        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator InputEnterAfterBuyingAnUpgradeOnlyProduces()
        {
            RequireScreen();
            yield return StartWith(60);
            yield return Click(UpgradeButton(0));
            Assert.That(State.IsUpgradePurchased(0), Is.True);
            var clicks = State.TotalClicks;
            yield return Press(Key.Enter);
            Log("強化の後の Enter");
            Assert.That(State.TotalClicks - clicks, Is.EqualTo(Presses));
            Assert.That(State.TotalUpgradesPurchased(), Is.EqualTo(1));
            Assert.That(_game.Hud!.StatusText, Does.Not.Contain("購入済み"));
        }

        /// <summary>買えない時に押したボタンは、Enter の生産で買えるようになっても勝手に買わない。クリックなら買える。</summary>
        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator InputEnterDoesNotBuyOnceItBecomesAffordable()
        {
            RequireScreen();
            yield return StartWith(12);
            yield return Click(FacilityButton(0));
            Assert.That(State.OwnedCount(0), Is.Zero);
            yield return Press(Key.Enter);
            Log("買えるようになった");
            Assert.That((State.OwnedCount(0), State.Balance), Is.EqualTo((0, 17m)));
            yield return Click(FacilityButton(0));
            Assert.That(State.OwnedCount(0), Is.EqualTo(1));
            Assert.That(State.Balance, Is.InRange(2m, 14m));
        }

        /// <summary>フォーカスの喪失と復帰の後も同じ。喪失での自動保存は変わらない。</summary>
        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator InputEnterOnlyProducesAfterTheWindowRegainsFocus()
        {
            RequireScreen();
            yield return StartWith(60);
            yield return Click(FacilityButton(0));
            var writes = _store.Writes;
            _game.NotifyFocusForTest(false);
            Assert.That(_store.Writes, Is.EqualTo(writes + 1), "喪失で自動保存する");
            yield return null;
            _game.NotifyFocusForTest(true);
            for (var i = 0; i < 4; i++) { yield return null; }
            var clicks = State.TotalClicks;
            yield return Press(Key.Enter);
            Assert.That((State.OwnedCount(0), State.TotalClicks - clicks), Is.EqualTo((1, (long)Presses)));
            yield return Click(FacilityButton(0));
            Assert.That(State.OwnedCount(0), Is.EqualTo(2));
        }

        /// <summary>一時停止のボタンで止めて再開しても、Enter は生産だけ。止まっている間の Enter は何もしない。</summary>
        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator InputEnterDoesNotPressTheButtonsOfThePauseScreen()
        {
            RequireScreen();
            yield return StartWith(60);
            yield return Click(Buttons().First(b => b.text == "一時停止 (Esc)"));
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Paused));
            var (writes, clicks) = (_store.Writes, State.TotalClicks);
            yield return Click(_game.Hud!.PauseSaveButton);
            Assert.That(_store.Writes, Is.EqualTo(++writes), "クリックでは保存できる");
            yield return Press(Key.Enter);
            Assert.That((_game.Flow.Screen, _store.Writes, State.TotalClicks), Is.EqualTo((ScreenState.Paused, writes, clicks)));
            yield return Click(_game.Hud.ResumeButton);
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Playing));
            yield return Press(Key.Enter);
            Assert.That((_game.Flow.Screen, State.TotalClicks - clicks), Is.EqualTo((ScreenState.Playing, (long)Presses)));
        }

        private static void RequireScreen()
        {
            if (Application.isBatchMode) { Assert.Fail(NeedsScreen); }
        }

        private void Log(string when) => Debug.Log(
            $"I03 {when}: 施設 {State.OwnedCount(0)} 強化 {State.TotalUpgradesPurchased()} 残高 {State.Balance} 手動 {State.TotalClicks} 累計 {State.TotalProduced} 案内「{_game.Hud!.StatusText}」");

        private IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Workshop", LoadSceneMode.Single);
            yield return null;
            _game = Object.FindAnyObjectByType<WorkshopGame>()!;
            Assert.That(_game.FirstStore, Is.SameAs(_store), "本物のセーブに触れない");
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null);
            yield return null;
        }

        /// <summary>新しい工房を始め、手動生産で <paramref name="balance"/> まで貯める。</summary>
        private IEnumerator StartWith(int balance)
        {
            Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
            for (var i = 0; i < balance; i++) { Assert.That(_game.Dispatch(Intent.ClickProduce()), Is.True); }
            yield return null;
            yield return null;
            Assert.That(State.Balance, Is.EqualTo((decimal)balance));
        }

        private IEnumerator Press(Key key)
        {
            for (var i = 0; i < Presses; i++)
            {
                yield return _keyboard.Tap(key);
                yield return null;
            }
        }

        private IEnumerator Click(Button button)
        {
            var at = ScreenPointIn(button);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return null;
            yield return null;
        }

        /// <summary>ボタンの内側に入る画面の座標（左下が原点）。</summary>
        private static Vector2 ScreenPointIn(Button button)
        {
            var inner = button.worldBound;
            inner = new Rect(inner.x + (inner.width * 0.3f), inner.y + (inner.height * 0.3f), inner.width * 0.4f, inner.height * 0.4f);
            for (var y = 2; y < Screen.height; y += 3)
            {
                for (var x = 2; x < Screen.width; x += 3)
                {
                    if (inner.Contains(RuntimePanelUtils.ScreenToPanel(button.panel, new Vector2(x, Screen.height - y)))) { return new Vector2(x, y); }
                }
            }

            Assert.Fail($"ボタンの上の座標が見つからない（{button.worldBound}）");
            return default;
        }

        private Button[] Buttons() => _game.Hud!.Root.Query<Button>().ToList().ToArray();

        private Button FacilityButton(int index) => ButtonShowing(State.Rules.FacilityAt(index).Name);

        private Button UpgradeButton(int index) => ButtonShowing(State.Rules.UpgradeAt(index).Name);

        private Button ButtonShowing(string name) =>
            Buttons().Single(b => b.childCount == 2 && b.Query<Label>().ToList()[0].text.Contains(name, System.StringComparison.Ordinal));

        private void CheckButtons(string when)
        {
            var buttons = Buttons();
            Assert.That(buttons, Has.Length.GreaterThanOrEqualTo(IncrementalConfig.FacilityCount + IncrementalConfig.UpgradeCount + 10), when);
            foreach (var b in buttons) { Assert.That(b.focusable, Is.False, $"{when}：{b.text}{string.Join(" ", b.Query<Label>().ToList().Select(l => l.text))}"); }
        }

        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator DelayedAnswer([Values(Key.Y, Key.Enter, Key.Space, Key.Escape)] Key key)
        {
            _store.Content = "broken";
            yield return Load();
            yield return new WaitForSecondsRealtime(1.2f);
            var before = InputState.currentTime;
            yield return null;
            Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
            yield return new WaitForSecondsRealtime(1.3f);
            Assert.That(_game.Flow.IsInputReady, Is.True);
            _keyboard.HoldAt(before, key);
            yield return null;
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(_store.Content, Is.EqualTo("broken"));
            _keyboard.HoldAt(InputState.currentTime);
            yield return null;
            yield return _keyboard.Tap(key);
            Assert.That(_game.Flow.Screen, Is.EqualTo(key == Key.Y ? ScreenState.Playing : ScreenState.Title));
            Assert.That(_store.Writes, Is.EqualTo(key == Key.Y ? 1 : 0));
        }

        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator DelayedMouseCannotApproveNewWorkshop()
        {
            _store.Content = "broken";
            yield return Load();
            yield return new WaitForSecondsRealtime(1.2f);
            var before = InputState.currentTime;
            yield return Click(Buttons().First(b => b.text == "さいしょから（作り直し）"));
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            yield return new WaitForSecondsRealtime(1.3f);
            var yes = Buttons().First(b => b.text == "上書きする (Y)");
            var state = new MouseState { position = ScreenPointIn(yes) };
            InputSystem.QueueStateEvent(_mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left), before);
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_mouse, state);
            yield return null;
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(_store.Content, Is.EqualTo("broken"));
            yield return Click(yes);
            Assert.That(_store.Writes, Is.EqualTo(1));
        }

        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator PreviousQuestionOrFocusCannotApprove()
        {
            _store.Content = "broken";
            yield return Load();
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
            yield return new WaitForSecondsRealtime(1.1f);
            var previous = InputState.currentTime;
            Assert.That(_game.Dispatch(Intent.ConfirmNo()), Is.True);
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
            yield return new WaitForSecondsRealtime(1.1f);
            _keyboard.HoldAt(previous, Key.Y);
            yield return null;
            Assert.That(_game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            _keyboard.HoldAt(InputState.currentTime);
            yield return null;
            _game.NotifyFocusForTest(false);
            var lost = InputState.currentTime;
            yield return null;
            _game.NotifyFocusForTest(true);
            yield return null;
            _keyboard.HoldAt(lost, Key.Y);
            yield return null;
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(_store.Content, Is.EqualTo("broken"));
            _keyboard.HoldAt(InputState.currentTime);
            yield return null;
            yield return _keyboard.Tap(Key.Y);
            Assert.That(_store.Writes, Is.EqualTo(1));
        }

        [UnityTest, Explicit(NeedsScreen)]
        public IEnumerator ApprovalNeedsItsOwnPress([Values("submit", "cancel", "focus", "late", "mixed", "reopen", "other", "again", "normal")] string path)
        {
            _store.Content = "broken";
            yield return Load();
            var store = _store;
            var flow = _game.Flow;
            var old = InputState.currentTime;
            yield return null;
            Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
            var yes = Buttons().First(b => b.text == "上書きする (Y)");
            yield return new WaitForSecondsRealtime(1.1f);
            var original = store.Content;
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                if (path is "late" or "mixed")
                {
                    var state = new MouseState();
                    var down = new MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
                    InputSystem.QueueStateEvent(mouse, down, old);
                    InputSystem.QueueStateEvent(mouse, state, old);
                    if (path == "mixed")
                    {
                        InputSystem.QueueStateEvent(mouse, down);
                        InputSystem.QueueStateEvent(mouse, state);
                    }

                    yield return null;
                }

                var pointer = new Event { type = EventType.MouseDown, mousePosition = yes.worldBound.center, button = 0 };
                if (path == "submit")
                {
                    using var submit = NavigationSubmitEvent.GetPooled();
                    yes.SendEvent(submit);
                }
                else
                {
                    using (var press = PointerDownEvent.GetPooled(pointer)) { yes.SendEvent(press); }
                    if (path == "cancel")
                    {
                        using var cancel = PointerCancelEvent.GetPooled();
                        yes.SendEvent(cancel);
                    }

                    if (path == "focus")
                    {
                        _game.NotifyFocusForTest(false);
                        _game.NotifyFocusForTest(true);
                        yield return null;
                        yield return null;
                        yield return null;
                    }

                    if (path == "reopen")
                    {
                        Assert.That(_game.Dispatch(Intent.ConfirmNo()), Is.True);
                        yield return new WaitForSecondsRealtime(1.1f);
                        Assert.That(_game.Dispatch(Intent.StartNew()), Is.True);
                        yield return new WaitForSecondsRealtime(1.1f);
                    }

                    if (path == "other")
                    {
                        var no = Buttons().First(b => b.text == "やめる (Space / Enter / Esc)");
                        var second = new Event { type = EventType.MouseDown, mousePosition = no.worldBound.center, button = 0 };
                        using var another = PointerDownEvent.GetPooled(second);
                        no.SendEvent(another);
                    }

                    pointer.type = EventType.MouseUp;
                    using var release = PointerUpEvent.GetPooled(pointer);
                    yes.SendEvent(release);
                    if (path == "again")
                    {
                        using var submit = NavigationSubmitEvent.GetPooled();
                        yes.SendEvent(submit);
                    }
                }

                yield return new WaitForSecondsRealtime(0.15f);
                if (path is "normal" or "again")
                {
                    Assert.That(flow.Screen, Is.Not.EqualTo(ScreenState.Confirm));
                }
                else
                {
                    Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm));
                    Assert.That(store.Content, Is.EqualTo(original));
                    Assert.That(store.Writes, Is.Zero);
                }
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }
    }
}
