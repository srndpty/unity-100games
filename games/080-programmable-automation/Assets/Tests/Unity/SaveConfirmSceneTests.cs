#nullable enable
using System.Collections;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Unity.Tests
{
    /// <summary>セーブの確認画面を、実際のシーンの UI のイベントとキーで操作する。保存先はメモリだけを使う。</summary>
    public sealed class SaveConfirmSceneTests
    {
        private const string Broken = "こわれたセーブ\n";

        private TestKeyboard? _keyboard;
        private MemorySaveStore _store = new();
        private AutomationGame _game = null!;

        private VisualElement Root => _game.Hud!.Root;
        private AutomationFlow Flow => _game.Flow;

        [TearDown]
        public void TearDown()
        {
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
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = focused;
            focused!.SendEvent(submit);
        }

        private void Click(string name)
        {
            var position = Find(name).worldBound.center;
            var target = Root.panel.Pick(position);
            Assert.That(target, Is.Not.Null, name);
            Assert.That(target as Button ?? target.GetFirstAncestorOfType<Button>(), Is.SameAs(Find(name)), name + " が押せる場所にある");
            var pointer = new Event { type = EventType.MouseDown, mousePosition = position, button = 0 };
            using (var down = PointerDownEvent.GetPooled(pointer)) { target.SendEvent(down); }
            pointer.type = EventType.MouseUp;
            using (var up = PointerUpEvent.GetPooled(pointer)) { target.SendEvent(up); }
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
    }
}
