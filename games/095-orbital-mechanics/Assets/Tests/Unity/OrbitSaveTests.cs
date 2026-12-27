using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>実シーンでの保存：保存先の隔離、読めないセーブの保護、確認の画面の配置と入力。</summary>
    public sealed class OrbitSaveTests
    {
        private const string Locked = "別のプログラムが使用中です。";

        private string _folder;

        private string SavePath => Path.Combine(_folder, "orbital-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g095-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            OrbitGame.SetStoreForTests(new MemorySaveStore());
        }

        [TearDown]
        public void TearDown()
        {
            OrbitGame.SetStoreForTests(null);
            Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void PlayerSaveStaysWhereItWasAndTestsNeverUseIt()
        {
            Assert.That(OrbitGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var store = (FileSaveStore)OrbitGame.CreateStore(isolated: false);
            Assert.That(store.FilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(Application.persistentDataPath, "orbital-save.txt"))));
        }

        [UnityTest]
        public IEnumerator FirstReadAlreadyUsesTheTestStore()
        {
            var store = new MemorySaveStore { ReadFailure = Locked };
            OrbitGame.SetStoreForTests(store);
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            Assert.That(game.Store, Is.SameAs(store));
            Assert.That(game.Flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
        }

        [UnityTest]
        public IEnumerator ForgottenOverrideStillAvoidsTheFileInBatchMode()
        {
            if (!Application.isBatchMode)
            {
                Assert.Ignore("エディタの画面では、差し替えを忘れると実ファイルになるので試さない");
            }

            OrbitGame.SetStoreForTests(null);
            yield return Load();
            Assert.That(Object.FindAnyObjectByType<OrbitGame>().FirstStore, Is.TypeOf<MemorySaveStore>());
        }

        /// <summary>実ファイルをロックしたまま始めて達成し、解けた後に、確かめてから上書きする。操作は実際のキーで行う。</summary>
        [UnityTest]
        public IEnumerator LockedFileIsProtectedFromTheRealKeyboard()
        {
            File.WriteAllText(SavePath, ClearedSave());
            var before = File.ReadAllBytes(SavePath);
            var store = new FileSaveStore(SavePath, SaveCodec.MaxFileBytes);
            OrbitGame.SetStoreForTests(store);
            using var keyboard = new TestKeyboard();
            OrbitGame game;
            OrbitFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                yield return Load();
                game = Object.FindAnyObjectByType<OrbitGame>();
                flow = game.Flow;
                game.Manual = true;
                Assert.That(flow.CurrentItems[0], Is.EqualTo("セーブを読み直す"));
                Assert.That(Text(game, "menu-notice").Contains("読めません", StringComparison.Ordinal), Is.True);
                var pilot = new Pilot(flow);
                while (flow.Screen != FlowScreen.Victory || !flow.Lap.Complete)
                {
                    pilot.Step();
                }

                game.Render();
                Assert.That(Text(game, "lap-title"), Is.EqualTo("MISSION CLEAR"));
                Assert.That(Text(game, "lap-notice").Contains("保留", StringComparison.Ordinal), Is.True, "達成と保留の両方を知らせる");
                yield return Live(game);
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Screen == FlowScreen.Flight);
            }

            Assert.That(Text(game, "notice").Contains("未保存の達成 1 件", StringComparison.Ordinal), Is.True);
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            keyboard.Hold(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.OverwriteConfirm);
            for (var i = 0; i < 20; i++)
            {
                yield return null;
            }

            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.OverwriteConfirm, 0)), "押したままでは進まない");
            keyboard.Hold();
            yield return null;
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            yield return keyboard.Tap(Key.RightArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That((flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((false, 0)), flow.Notice);
            Assert.That(File.ReadAllBytes(SavePath), Is.Not.EqualTo(before));
        }

        /// <summary>確認を開いた所・決めた所を続けて押しても、上書き・破棄・別の項目に当たらない（長い案内が出ていても）。</summary>
        [UnityTest]
        public IEnumerator RepeatedClicksNeverHitAnotherDecision()
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var store = new MemorySaveStore { Content = "garbage" };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            var pilot = new Pilot(flow);
            while (flow.Screen != FlowScreen.Victory || !flow.Lap.Complete)
            {
                pilot.Step();
            }

            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Back);
            foreach (var item in new[] { 1, 2, 3 })
            {
                yield return Settle(game);
                var opener = Rect(game, item);
                Choose(game, item);
                yield return Settle(game);
                Assert.That(flow.Screen, Is.EqualTo(item == 3 ? FlowScreen.DiscardConfirm : FlowScreen.OverwriteConfirm));
                var yes = Rect(game, 1);
                Assert.That(Text(game, "menu-guide"), Is.EqualTo(Texts.ConfirmGuide));
                Assert.That(yes.width > 100 && yes.height > 20, Is.True, yes.ToString());
                Assert.That(yes.Overlaps(opener), Is.False, $"{item}: 開いた項目 {opener} と {yes}");
                Assert.That(Rect(game, 0).Overlaps(yes), Is.False);
                var card = game.Hud.Items.parent.worldBound;
                Assert.That(yes.xMax, Is.LessThanOrEqualTo(card.xMax), "札からはみ出さない");
                if (item == 1)
                {
                    // 書けずに一時停止へ戻った所に、別の項目がない
                    store.WriteFailure = new string('長', 400);
                    Choose(game, 1);
                    yield return Settle(game);
                    Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, true)));
                    for (var i = 0; i < 4; i++)
                    {
                        Assert.That(Rect(game, i).Overlaps(yes), Is.False, $"決めた所 {yes} と {i}: {Rect(game, i)}");
                    }

                    AssertOnScreen(game);
                    store.WriteFailure = null;
                    continue;
                }

                Tap(game, FlowKey.Back);
            }
        }

        [UnityTest]
        public IEnumerator RetryingOnTheResultKeepsTheOtherItemsAway()
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var store = new MemorySaveStore { WriteFailure = new string('長', 400) };
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            while (game.Flow.Screen != FlowScreen.Result)
            {
                pilot.Step();
            }

            yield return Settle(game);
            AssertOnScreen(game);
            var retry = Rect(game, 0);
            store.WriteFailure = null;
            Choose(game, 0);
            yield return Settle(game);
            Assert.That(game.Flow.CurrentItems[0], Is.EqualTo("保存しました"));
            AssertOnScreen(game);
            Assert.That(Rect(game, 0).Contains(retry.center), Is.True);
            Assert.That(Rect(game, 1).Overlaps(retry), Is.False, $"{retry} と {Rect(game, 1)}");
            Assert.That(Rect(game, 2).Overlaps(retry), Is.False);
            Assert.That(Text(game, "menu-notice").Contains("長長", StringComparison.Ordinal), Is.False);
        }

        /// <summary>読み直しに成功した所を、別のフレームで続けてクリックしても始まらない（理由の長さで行の位置が変わっても）。</summary>
        [UnityTest]
        public IEnumerator ClickingTheSamePlaceAfterARereadDoesNotStart()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var content = ClearedSave();
            foreach (var reason in new[] { Locked, new string('長', 400), null })
            {
                foreach (var height in new[] { 0.05f, 0.5f, 0.95f })
                {
                    // 理由が null なら、読めない代わりに壊れている
                    var store = new MemorySaveStore { Content = reason == null ? "garbage" : content, ReadFailure = reason };
                    game.ReinitializeForCaptureOrTests(store);
                    yield return Live(game);
                    yield return null;
                    var flow = game.Flow;
                    var reread = Rect(game, 0);
                    AssertOnScreen(game);
                    var place = new Vector2(reread.center.x, Mathf.Lerp(reread.yMin, reread.yMax, height));
                    store.ReadFailure = null;
                    store.Content = content;
                    ClickAt(game, place);
                    yield return WaitFor(() => flow.HasSave);
                    Assert.That((flow.Screen, flow.HasSave), Is.EqualTo((FlowScreen.Title, true)));
                    for (var i = 0; i < 5; i++)
                    {
                        yield return null;
                        yield return null;
                        ClickAt(game, place);
                    }

                    yield return null;
                    yield return null;
                    Assert.That((flow.Screen, flow.FoundSave, store.Content), Is.EqualTo((FlowScreen.Title, true, content)), $"{reason} {height}");
                    Assert.That(Rect(game, 0).Contains(place), Is.True, $"{place} / {Rect(game, 0)}");
                    AssertOnScreen(game);
                    Click(game, Array.IndexOf(flow.CurrentItems, Texts.Continue));
                    yield return WaitFor(() => flow.Screen == FlowScreen.Result);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
                }
            }
        }

        [UnityTest]
        public IEnumerator EnterAfterARereadDoesNotStart()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var store = new MemorySaveStore { Content = ClearedSave(), ReadFailure = Locked };
            game.ReinitializeForCaptureOrTests(store);
            yield return Live(game);
            var flow = game.Flow;
            store.ReadFailure = null;
            keyboard.Hold(Key.Enter);
            yield return WaitFor(() => flow.HasSave);
            for (var i = 0; i < 20; i++)
            {
                yield return null;
            }

            Assert.That((flow.Screen, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true)), "押したまま");
            keyboard.Hold();
            yield return null;
            for (var i = 0; i < 5; i++)
            {
                var tick = flow.Tick;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Tick > tick + 1);
            }

            Assert.That((flow.Screen, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true)), "押し直し");
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Result);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>実際のボタンのイベントで、確認を開き、破棄してタイトルへ戻る。</summary>
        [UnityTest]
        public IEnumerator RealButtonsOpenTheQuestionAndDiscard()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.ThrustToggle);
            Tap(game, FlowKey.Back);
            yield return Live(game);
            Click(game, 3);
            yield return WaitFor(() => flow.Screen == FlowScreen.DiscardConfirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            yield return null;
            Click(game, 0);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return null;
            Click(game, 3);
            yield return WaitFor(() => flow.Screen == FlowScreen.DiscardConfirm);
            yield return null;
            Click(game, 1);
            yield return WaitFor(() => flow.Screen == FlowScreen.Title);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Title, default(string))));
        }

        /// <summary>
        /// 読めているセーブは、実際のキーの長押し・連打では失わず、確かめて始めても最初の保存まで残る（一時フォルダの実ファイル）。
        /// </summary>
        [UnityTest]
        public IEnumerator KnownFileIsKeptUntilTheFirstSaveAfterAYes()
        {
            File.WriteAllText(SavePath, ClearedSave());
            var before = File.ReadAllBytes(SavePath);
            OrbitGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var flow = game.Flow;
            Assert.That((flow.CurrentItems[flow.Cursor], Buttons(game)[1].text.Contains(Texts.NewGame, StringComparison.Ordinal)), Is.EqualTo((Texts.Continue, true)));
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            keyboard.Hold(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.NewGameConfirm);
            for (var i = 0; i < 20; i++)
            {
                yield return null;
            }

            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.NewGameConfirm, 0)), "押したままでは答えない");
            Assert.That(Text(game, "menu-guide"), Is.EqualTo(Texts.ConfirmGuide));
            keyboard.Hold();
            yield return null;
            for (var i = 0; i < 6; i++)
            {
                var tick = flow.Tick;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Tick > tick + 1);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm).Or.EqualTo(FlowScreen.Title), "連打では始まらない");
            }

            if (flow.Screen == FlowScreen.Title)
            {
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Screen == FlowScreen.NewGameConfirm);
            }

            yield return keyboard.Tap(Key.RightArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Flight);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before), "始めただけでは書かない");
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Notice == "保存しました。");
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, false)));
            Assert.That(File.ReadAllBytes(SavePath), Is.Not.EqualTo(before));
        }

        /// <summary>タイトル・結果のどちらから開いても、確認の項目は開いた所と重ならず、同じ所のクリックを続けても始まらない。</summary>
        [UnityTest]
        public IEnumerator RepeatedClicksNeverStartOverAKnownSave([Values(false, true)] bool fromResult)
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var content = ClearedSave();
            var store = new MemorySaveStore { Content = content };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            if (fromResult) { Tap(game, FlowKey.Confirm); }
            var from = fromResult ? FlowScreen.Result : FlowScreen.Title;
            Assert.That(flow.Screen, Is.EqualTo(from));
            yield return Settle(game);
            yield return Live(game);
            var item = Array.IndexOf(flow.CurrentItems, fromResult ? "もう一度" : Texts.NewGame);
            var opener = Rect(game, item);
            Click(game, item);
            yield return WaitFor(() => flow.Screen == FlowScreen.NewGameConfirm);
            yield return null;
            yield return null;
            var yes = Rect(game, 1);
            Assert.That(yes.width > 100 && yes.height > 20, Is.True, yes.ToString());
            Assert.That(yes.Overlaps(opener), Is.False, $"{opener} と {yes}");
            Assert.That(yes.xMax, Is.LessThanOrEqualTo(game.Hud.Items.parent.worldBound.xMax));
            Assert.That(Text(game, "body").Contains("全ミッション達成", StringComparison.Ordinal), Is.True);
            AssertOnScreen(game);
            for (var i = 0; i < 8; i++)
            {
                ClickAt(game, opener.center);
                yield return null;
                yield return null;
                Assert.That(flow.Screen, Is.EqualTo(from).Or.EqualTo(FlowScreen.NewGameConfirm));
            }

            Assert.That(store.Content, Is.EqualTo(content));
            if (flow.Screen == from)
            {
                Click(game, Array.IndexOf(flow.CurrentItems, fromResult ? "もう一度" : Texts.NewGame));
                yield return WaitFor(() => flow.Screen == FlowScreen.NewGameConfirm);
                yield return null;
            }

            // 確かめている間に読めなくなった：長い理由でも画面に収まり、決めた所を続けて押しても始まらない
            store.ReadFailure = new string('長', 400);
            Click(game, 1);
            yield return WaitFor(() => flow.Screen == from);
            yield return null;
            yield return null;
            AssertOnScreen(game);
            Assert.That(Text(game, "menu-notice").StartsWith("始めていません。", StringComparison.Ordinal), Is.True);
            store.ReadFailure = null;
            ClickAt(game, yes.center);
            yield return null;
            yield return null;
            Assert.That((flow.Screen == FlowScreen.Flight, store.Content), Is.EqualTo((false, content)));
        }

        private static string ClearedSave()
        {
            var store = new MemorySaveStore();
            var flow = new OrbitFlow(new OrbitConfig(), new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (flow.Screen != FlowScreen.Result)
            {
                pilot.Step();
            }

            return store.Content;
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Orbit");
            var game = Object.FindAnyObjectByType<OrbitGame>();
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null);
        }

        /// <summary>台本の時計から実時間の入力に戻す。</summary>
        private static IEnumerator Live(OrbitGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
        }

        private static IEnumerator Settle(OrbitGame game)
        {
            game.Render();
            yield return null;
            yield return null;
        }

        private static void Tap(OrbitGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static void Choose(OrbitGame game, int item)
        {
            game.Flow.MenuClick(game.Flow.TimeOf(game.Flow.Tick) + 0.001, item);
            game.Flow.StepOneTick();
        }

        private static List<Button> Buttons(OrbitGame game) => game.Hud.Items.Query<Button>().ToList();

        private static Rect Rect(OrbitGame game, int item) => Buttons(game)[item].worldBound;

        private static void AssertOnScreen(OrbitGame game)
        {
            var screen = game.Hud.Items.panel.visualTree.worldBound;
            foreach (var button in Buttons(game))
            {
                var bound = button.worldBound;
                Assert.That(bound.yMin >= screen.yMin && bound.yMax <= screen.yMax && bound.height > 20, Is.True, $"{button.text} {bound} / {screen}");
            }
        }

        private static string Text(OrbitGame game, string name) => game.Hud.Items.panel.visualTree.Q<Label>(name).text;

        private static void Click(OrbitGame game, int item)
        {
            var button = Buttons(game)[item];
            Send(button, button.worldBound.center);
        }

        /// <summary>その場所に今あるボタンを押す（無ければ何もしない）。</summary>
        private static void ClickAt(OrbitGame game, Vector2 place)
        {
            var button = Buttons(game).Find(b => b.worldBound.Contains(place));
            if (button != null)
            {
                Send(button, place);
            }
        }

        private static void Send(Button button, Vector2 place)
        {
            var pointer = new Event { type = EventType.MouseDown, mousePosition = place, button = 0 };
            using (var down = PointerDownEvent.GetPooled(pointer))
            {
                button.SendEvent(down);
            }

            pointer.type = EventType.MouseUp;
            using var up = PointerUpEvent.GetPooled(pointer);
            button.SendEvent(up);
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 5;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator DelayedKeysCannotStartOver()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var content = ClearedSave();
            var store = new MemorySaveStore { Content = content };
            game.ReinitializeForCaptureOrTests(store);
            yield return Settle(game);
            yield return Live(game);
            var flow = game.Flow;
            var before = InputState.currentTime;
            yield return null;
            Click(game, Array.IndexOf(flow.CurrentItems, Texts.NewGame));
            yield return WaitFor(() => flow.Screen == FlowScreen.NewGameConfirm);
            yield return new WaitForSecondsRealtime(0.7f);
            keyboard.HoldAt(before, Key.DownArrow, Key.Enter);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(content));
            keyboard.HoldAt(InputState.currentTime);
            yield return null;
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Flight);
        }

        [UnityTest]
        public IEnumerator ApprovalNeedsItsOwnPress([Values("submit", "cancel", "focus", "late", "mixed", "other", "again", "normal")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<OrbitGame>();
            var store = new MemorySaveStore { Content = ClearedSave() };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            var old = InputState.currentTime;
            Choose(game, Array.IndexOf(flow.CurrentItems, Texts.NewGame));
            yield return Settle(game);
            yield return Live(game);
            var yes = Buttons(game)[1];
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
                        game.OnApplicationFocus(false);
                        game.OnApplicationFocus(true);
                        yield return null;
                        yield return null;
                        yield return null;
                    }

                    if (path == "other")
                    {
                        var no = Buttons(game)[0];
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
                    Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.NewGameConfirm));
                }
                else
                {
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
                    Assert.That(store.Content, Is.EqualTo(original));
                    Assert.That(store.Writes, Is.Zero);
                }
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }
    }
}
