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
    /// <summary>セーブの確認画面を、実際のシーンの UI のイベントとキーで操作する。保存先はメモリだけを使う。</summary>
    public sealed class SaveConfirmSceneTests
    {
        private const string Broken = "こわれたセーブ\n";

        private EventDevices? _events;
        private TestKeyboard? _keyboard;
        private MemorySaveStore _store = new();
        private AutomationGame _game = null!;

        private VisualElement Root => _game.Hud!.Root;
        private AutomationFlow Flow => _game.Flow;

        [TearDown]
        public void TearDown()
        {
            _unsubscribe?.Invoke();
            _unsubscribe = null;
            _events?.Dispose();
            AutomationGame.UseStoreForTests(null);
            _keyboard?.Dispose();
            _keyboard = null;
        }

        private IEnumerator Load(MemorySaveStore store)
        {
            _store = store;
            AutomationGame.UseStoreForTests(store);
            yield return SceneManager.LoadSceneAsync("Automation", LoadSceneMode.Single);
            _game = Object.FindAnyObjectByType<AutomationGame>();
            for (var i = 0; i < 120 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null);
            _keyboard = new TestKeyboard();
            yield return null;
        }

        private string OtherSave()
        {
            var progress = new AutomationProgress();
            progress.Entries[0].SetDraft(0, "# 別");
            return progress.Serialize(Flow.Rules);
        }

        private Button Find(string name) => Root.Q<Button>(name);

        /// <summary>キーボード・パッドの決定。UI Toolkit が決定キーで送るものと同じイベントを、選んでいる要素へ送る。</summary>
        private void Submit()
        {
            var focused = (VisualElement?)Root.focusController.focusedElement;
            Assert.That(focused, Is.Not.Null, "選んでいるボタンがある");
            PointerEvents.Submit(focused!);
        }

        private void Click(string name)
        {
            var position = Find(name).worldBound.center;
            var target = Root.panel.Pick(position);
            Assert.That(target, Is.Not.Null, name);
            Assert.That(target as Button ?? target.GetFirstAncestorOfType<Button>(), Is.SameAs(Find(name)), name + " が押せる場所にある");
            PointerEvents.Down(target!, position);
            PointerEvents.Up(target!, position);
        }

        private IEnumerator WaitUntilDecidable()
        {
            var limit = Time.realtimeSinceStartupAsDouble + 20;
            while (!Flow.CanDecideSave && Time.realtimeSinceStartupAsDouble < limit) { yield return null; }
            Assert.That(Flow.CanDecideSave, Is.True, "待ちが終わる");
            yield return null;
        }

        private void AssertVisibleInside(params string[] names)
        {
            var screen = Root.worldBound;
            foreach (var name in names)
            {
                var bound = Find(name).worldBound;
                Assert.That(bound.height, Is.GreaterThan(20), name);
                Assert.That(bound.width, Is.GreaterThan(60), name);
                Assert.That(bound.yMax, Is.LessThanOrEqualTo(screen.yMax), name);
                Assert.That(bound.xMin, Is.GreaterThanOrEqualTo(screen.xMin), name);
                Assert.That(bound.xMax, Is.LessThanOrEqualTo(screen.xMax), name);
            }
        }

        [UnityTest]
        public IEnumerator PressingDecideRepeatedly_OnlyOpensAndCancels()
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            AssertVisibleInside("save-reset", "save-reload");
            Find("save-reset").Focus();
            for (var i = 0; i < 6; i++)
            {
                Submit();
                Assert.That(_store.Content, Is.EqualTo(Broken));
                if (Flow.Screen == ScreenId.SaveConfirm)
                {
                    Assert.That(Root.focusController.focusedElement, Is.SameAs(Find("save-cancel")), "既定はやめる");
                }
                else { Find("save-reset").Focus(); }
                yield return null;
            }

            Assert.That(_store.Writes, Is.Zero);
        }

        [UnityTest]
        public IEnumerator EscapeCancels_AndTheWaitThenAllowsTheDecision()
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.SaveConfirm));
            yield return null;
            AssertVisibleInside("save-cancel", "save-replace");
            Assert.That(Find("save-use-found").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(Find("save-replace").enabledInHierarchy, Is.False);
            Click("save-replace");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.SaveConfirm), "開いてすぐのクリックは効かない");

            yield return _keyboard!.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(_store.Content, Is.EqualTo(Broken));

            Click("save-reset");
            yield return WaitUntilDecidable();
            Assert.That(Find("save-replace").enabledInHierarchy, Is.True, "待ちが終わったことが描かれる");
            Click("save-replace");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(_store.Writes, Is.EqualTo(1));
            Assert.That(_store.Content, Is.Not.EqualTo(Broken));
            yield return null;
            Assert.That(Flow.CanStart, Is.True);
            Assert.That(Find("save-reset").worldBound.height > 0 && Find("save-reset").resolvedStyle.display == DisplayStyle.Flex && Find("save-reset").parent.resolvedStyle.display == DisplayStyle.Flex, Is.False, "復旧の行は消える");
        }

        [UnityTest]
        public IEnumerator LosingFocus_ClosesTheConfirmation()
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            yield return WaitUntilDecidable();
            _game.NotifyFocusForTest(false);
            _game.NotifyFocusForTest(true);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(_store.Writes, Is.Zero);
        }

        [UnityTest]
        public IEnumerator AnotherSaveFoundWhilePlaying_IsChosenOnTheConfirmation()
        {
            yield return Load(new MemorySaveStore());
            Assert.That(_game.Dispatch(AutomationIntent.OpenSelect()) && _game.Dispatch(AutomationIntent.OpenPuzzle(0)) && _game.Dispatch(AutomationIntent.EditSource(0, "# 今")), Is.True);
            yield return null;
            var other = OtherSave();
            _store.Content = other;
            Assert.That(_game.Dispatch(AutomationIntent.BackToSelect()), Is.False);
            Assert.That(_store.Content, Is.EqualTo(other));
            Assert.That(_game.Dispatch(AutomationIntent.RetrySave()), Is.True);
            yield return null;
            AssertVisibleInside("save-cancel", "save-use-found", "save-replace");
            Assert.That(Root.focusController.focusedElement, Is.SameAs(Find("save-cancel")));
            yield return WaitUntilDecidable();
            Click("save-use-found");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(_store.Content, Is.EqualTo(other));
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(Flow.Progress.Entries[0].DraftSources[0], Is.EqualTo("# 別"));
        }

        /// <summary>OS の長い理由（パス入り）でも、復旧のボタンと確認のボタンが画面の中に残る。</summary>
        [UnityTest]
        public IEnumerator ALongReason_KeepsTheButtonsOnTheScreen()
        {
            var reason = string.Concat(Enumerable.Repeat("C:\\Users\\とても長い名前のフォルダ\\", 40));
            yield return Load(new MemorySaveStore { ReadFailure = reason });
            yield return null;
            AssertVisibleInside("save-reset", "save-reload");
            _store.ReadFailure = null;
            Click("save-reset");
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.SaveConfirm), "読めなかった後に消えたセーブ");
            AssertVisibleInside("save-cancel", "save-replace");
        }

        [UnityTest]
        public IEnumerator TheRealStore_HasTheSizeLimit()
        {
            // 作るだけで、読み書きはしない
            var field = typeof(FileSaveStore).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Single(x => x.Name.IndexOf("max", System.StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.That(System.Convert.ToInt64(field.GetValue(AutomationGame.CreateStore(isolated: false))), Is.EqualTo((long)AutomationProgress.MaxFileBytes));
            yield return null;
        }

        [UnityTest]
        public IEnumerator LateConfirmation([Values(true, false)] bool duringWait, [Values(0, 1, 2)] int gap)
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            var old = InputState.currentTime;
            Click("save-reset");
            if (duringWait)
            {
                yield return null;
                Assert.That(Flow.CanDecideSave, Is.False);
                old = InputState.currentTime;
            }

            yield return WaitUntilDecidable();
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            events.Click(mouse, Vector2.zero, old);
            yield return null;
            for (var i = 0; i < gap; i++) { yield return null; }
            Click("save-replace");
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(_store.Content, Is.EqualTo(Broken));
            yield return null;
            Click("save-replace");
            Assert.That(_store.Writes, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PreviousAnswerCannotReplaceAfterReopening()
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            yield return WaitUntilDecidable();
            var button = Find("save-replace");
            var position = button.worldBound.center;
            PointerEvents.Down(button, position);
            yield return _keyboard!.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            // 古い押下がポインターを捕捉中なので、再入場には別の入力を使う。
            Find("save-reset").Focus();
            Submit();
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.SaveConfirm));
            yield return WaitUntilDecidable();
            PointerEvents.Up(button, position);
            Assert.That(_store.Writes, Is.Zero);
            Assert.That(_store.Content, Is.EqualTo(Broken));
            Click("save-replace");
            Assert.That(_store.Writes, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ReviewFound([Values(0, 1, 2)] int gap)
        {
            yield return Load(new MemorySaveStore());
            Assert.That(_game.Dispatch(AutomationIntent.OpenSelect()) && _game.Dispatch(AutomationIntent.OpenPuzzle(0)) && _game.Dispatch(AutomationIntent.EditSource(0, "# 今")), Is.True);
            yield return null;
            var old = InputState.currentTime;
            var other = OtherSave();
            _store.Content = other;
            Assert.That(_game.Dispatch(AutomationIntent.BackToSelect()), Is.False);
            Assert.That(_store.Content, Is.EqualTo(other));
            Assert.That(_game.Dispatch(AutomationIntent.RetrySave()), Is.True);
            yield return null;
            AssertVisibleInside("save-cancel", "save-use-found", "save-replace");
            Assert.That(Root.focusController.focusedElement, Is.SameAs(Find("save-cancel")));
            yield return WaitUntilDecidable();
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            events.Click(mouse, Vector2.zero, old);
            yield return null;
            for (var i = 0; i < gap; i++) { yield return null; }
            Click("save-use-found");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.SaveConfirm));
            Click("save-use-found");
            Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(_store.Content, Is.EqualTo(other));
            Assert.That(_store.Writes, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ReviewSubmit([Values(Key.Enter, Key.NumpadEnter, Key.Space)] Key key)
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            yield return WaitUntilDecidable();
            Find("save-replace").Focus();
            _keyboard!.Hold(key);
            yield return null;
            yield return null;
            if (Flow.Screen == ScreenId.SaveConfirm) { Submit(); }
            Assert.That(_store.Writes, Is.EqualTo(1));
            _keyboard.Hold();
        }

        private System.Action? _unsubscribe;

        [UnityTest]
        public IEnumerator ControlProbeAnswer([Values("old", "hold", "focus", "escape", "valid")] string path)
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            yield return null;
            Assert.That(Flow.CanDecideSave, Is.False);
            var old = InputState.currentTime;
            var button = Find("save-replace");
            var point = button.worldBound.center;
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            var downs = 0;
            var ups = 0;
            var clicks = 0;
            var presses = 0;
            void Down(PointerDownEvent e) => downs++;
            void Up(PointerUpEvent e) => ups++;
            void Clicked() => clicks++;
            void Observe(InputEventPtr e, InputDevice device)
            {
                if (device == mouse && mouse.leftButton.ReadValueFromEvent(e, out var value) && value >= 0.5f)
                {
                    presses++;
                }
            }

            _unsubscribe = () =>
            {
                InputSystem.onEvent -= Observe;
                button.UnregisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
                button.UnregisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
                button.clicked -= Clicked;
            };
            InputSystem.onEvent += Observe;
            button.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
            button.clicked += Clicked;
            try
            {
                if (path == "hold")
                {
                    events.Left(mouse, Vector2.zero, true, old);
                    yield return null;
                }

                yield return WaitUntilDecidable();
                if (path == "old")
                {
                    events.Click(mouse, Vector2.zero, old);
                    yield return null;
                }

                if (path is "hold" or "old") { Assert.That(presses, Is.EqualTo(1)); }
                PointerEvents.Down(button, point);
                if (path == "hold")
                {
                    events.Left(mouse, Vector2.zero, false);
                    yield return null;
                }
                else if (path == "focus")
                {
                    _game.NotifyFocusForTest(false);
                    _game.NotifyFocusForTest(true);
                    yield return null;
                }
                else if (path == "escape") { yield return _keyboard!.Tap(Key.Escape); }

                PointerEvents.Up(button, point);
                Assert.That((downs, ups), Is.EqualTo((1, 1)));
                if (path is "escape" or "focus")
                {
                    Assert.That(Flow.Screen, Is.EqualTo(ScreenId.Title));
                    Assert.That(_store.Writes, Is.Zero);
                    yield break;
                }

                Assert.That(clicks, Is.EqualTo(1));
                if (path != "valid")
                {
                    Assert.That(_store.Writes, Is.Zero);
                    Assert.That(_store.Content, Is.EqualTo(Broken));
                    Click("save-replace");
                    Assert.That(clicks, Is.EqualTo(2));
                }

                Assert.That(_store.Writes, Is.EqualTo(1));
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }

        [UnityTest]
        public IEnumerator ControlProbeSubmit()
        {
            yield return Load(new MemorySaveStore { Content = Broken });
            Click("save-reset");
            yield return WaitUntilDecidable();
            var button = Find("save-replace");
            button.Focus();
            var submits = 0;
            void Observe(NavigationSubmitEvent e) => submits++;
            _unsubscribe = () => button.UnregisterCallback<NavigationSubmitEvent>(Observe, TrickleDown.TrickleDown);
            button.RegisterCallback<NavigationSubmitEvent>(Observe, TrickleDown.TrickleDown);
            try
            {
                PointerEvents.Submit(button);
                Assert.That(submits, Is.EqualTo(1));
                Assert.That(_store.Writes, Is.Zero);
                _keyboard!.Hold(Key.NumpadEnter);
                yield return null;
                if (Flow.Screen == ScreenId.SaveConfirm) { PointerEvents.Submit(button); }
                Assert.That(submits, Is.GreaterThan(1));
                Assert.That(_store.Writes, Is.EqualTo(1));
                _keyboard.Hold();
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }
    }
}
