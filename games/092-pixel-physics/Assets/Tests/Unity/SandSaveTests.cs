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
    public sealed class SandSaveTests
    {
        private EventDevices _devices;
        private Action _unsubscribe;

        private const string Locked = "別のプログラムが使用中です。";

        private string _folder;

        private string SavePath => Path.Combine(_folder, "sandlab-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g092-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            SandGame.SetStoreForTests(new MemorySaveStore());
        }

        [TearDown]
        public void TearDown()
        {
            _unsubscribe?.Invoke();
            _unsubscribe = null;
            _devices?.Dispose();
            SandGame.SetStoreForTests(null);
            Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void PlayerSaveStaysWhereItWasAndTestsNeverUseIt()
        {
            Assert.That(SandGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var store = (FileSaveStore)SandGame.CreateStore(isolated: false);
            Assert.That(store.FilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(Application.persistentDataPath, "sandlab-save.txt"))));
        }

        [UnityTest]
        public IEnumerator FirstReadAlreadyUsesTheTestStore()
        {
            var store = new MemorySaveStore { ReadFailure = Locked };
            SandGame.SetStoreForTests(store);
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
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

            SandGame.SetStoreForTests(null);
            yield return Load();
            Assert.That(Object.FindAnyObjectByType<SandGame>().FirstStore, Is.TypeOf<MemorySaveStore>());
        }

        /// <summary>実ファイルをロックしたまま始め、解けた後に、確かめてから上書きする。操作は実際のキーで行う。</summary>
        [UnityTest]
        public IEnumerator LockedFileIsProtectedFromTheRealKeyboard()
        {
            File.WriteAllText(SavePath, World(7));
            var before = File.ReadAllBytes(SavePath);
            SandGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            SandFlow flow;
            SandGame game;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                yield return Load();
                game = Object.FindAnyObjectByType<SandGame>();
                flow = game.Flow;
                yield return Live(game);
                Assert.That(flow.CurrentItems[0], Is.EqualTo(Texts.Reread));
                Assert.That(Text(game, "menu-save-message").Contains("読めません", StringComparison.Ordinal), Is.True);
                yield return keyboard.Tap(Key.DownArrow);
                yield return WaitFor(() => flow.Cursor == 1);
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Screen == FlowScreen.Play);
            }

            yield return null;
            Assert.That(Text(game, "save-message").Contains("保留", StringComparison.Ordinal), Is.True);
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            keyboard.Hold(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 0)), "押したままでは進まない");
            keyboard.Hold();
            yield return null;
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That((flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((false, false)), flow.SaveMessage);
            Assert.That(File.ReadAllBytes(SavePath), Is.Not.EqualTo(before));
        }

        /// <summary>
        /// 実ファイルのセーブを失うと確かめて始めた後に、ファイルが別のセーブへ入れ替わった。自動保存は書かず、案内を出す。
        /// 実際のキーで保存を選ぶと、入れ替わったセーブについて確かめ直す。
        /// </summary>
        [UnityTest]
        public IEnumerator ConsentToStartOverCoversOnlyTheConfirmedFile()
        {
            File.WriteAllText(SavePath, World(7));
            SandGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var flow = game.Flow;
            yield return Live(game);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Play);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Play, false)));

            File.WriteAllText(SavePath, World(8));
            var other = File.ReadAllBytes(SavePath);
            yield return Quiet(flow);
            Assert.That(flow.SaveNow(), Is.False);
            yield return null;
            Assert.That(Text(game, "save-message").Contains("既存のセーブを残しています", StringComparison.Ordinal), Is.True, Text(game, "save-message"));
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            yield return null;
            yield return null;
            AssertOnScreen(game);
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(other), "やめたら 1 バイトも変わらない");

            yield return Quiet(flow);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That(flow.SaveFailed, Is.False, flow.SaveMessage);
            Assert.That(File.ReadAllBytes(SavePath), Is.Not.EqualTo(other));
        }

        /// <summary>実際のボタンの連打で、確認を開いた所の下にある「はい」にも、閉じた後の項目にも当たらない。キーを混ぜても同じ。</summary>
        [UnityTest]
        public IEnumerator RepeatedClicksNeverAnswerTheQuestion()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var content = World(7);
            var store = new MemorySaveStore { Content = content };
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            Click(game, 1);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return null;
            yield return null;
            var yes = Buttons(game)[1].worldBound.center;
            for (var i = 0; i < 12; i++)
            {
                ClickAt(game, yes);
                yield return null;
                yield return i % 3 == 2 ? keyboard.Tap(Key.Enter) : null;
            }

            Assert.That((flow.Screen, flow.Run, store.Content), Is.EqualTo((FlowScreen.Confirm, default(SandRun), content)));
            yield return Quiet(flow);
            ClickAt(game, yes);
            yield return WaitFor(() => flow.Screen == FlowScreen.Play);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Play, content)));
        }

        /// <summary>読み直しに成功した所を続けてクリックしても始まらず、間を空ければ始まる。</summary>
        [UnityTest]
        public IEnumerator ClickingTheSamePlaceAfterARereadDoesNotStart()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            foreach (var reason in new[] { Locked, new string('長', 400) })
            {
                var store = new MemorySaveStore { Content = World(7), ReadFailure = reason };
                game.ReinitializeForCaptureOrTests(store, 42);
                yield return Live(game);
                yield return null;
                var flow = game.Flow;
                AssertOnScreen(game);
                var place = Buttons(game)[0].worldBound.center;
                store.ReadFailure = null;
                ClickAt(game, place);
                yield return WaitFor(() => flow.HasSave);
                for (var i = 0; i < 10; i++)
                {
                    yield return null;
                    ClickAt(game, place);
                }

                yield return null;
                yield return null;
                Assert.That((flow.Screen, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true)), reason);
                AssertOnScreen(game);
                yield return Quiet(flow);
                Click(game, 0);
                yield return WaitFor(() => flow.Screen == FlowScreen.Play);
                Assert.That(flow.Run.World.Seed, Is.EqualTo(7));
            }
        }

        /// <summary>前の並びのボタンを押している間に画面が替わっても、離した時に次の画面の項目に当たらない。</summary>
        [UnityTest]
        public IEnumerator ReleaseAfterTheScreenChangedDoesNothing()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            var old = Buttons(game)[1];
            var place = old.worldBound.center;
            PointerEvents.Down(old, place);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            PointerEvents.Up(old, place);
            var now = Buttons(game).Find(b => b.worldBound.Contains(place));
            if (now != null) { PointerEvents.Up(now, place); }
            yield return Quiet(flow);
            Assert.That((flow.Screen, flow.Run), Is.EqualTo((FlowScreen.Confirm, default(SandRun))));
        }

        /// <summary>実際のマウスを押したまま確認を閉じて遊びに戻っても塗らず、押し直せば塗れる。</summary>
        [UnityTest]
        public IEnumerator HeldMouseDoesNotPaintAfterTheQuestion()
        {
            using var keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = World(7) }, 42);
            yield return Live(game);
            var flow = game.Flow;
            var place = new Vector2(Screen.width * 0.4f, Screen.height * 0.9f);
            Click(game, 1);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            devices.Left(mouse, place, true);
            yield return null;
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Play);
            yield return Quiet(flow);
            Assert.That((flow.Screen, flow.Run!.World.EditedCells), Is.EqualTo((FlowScreen.Play, 0L)));
            devices.Left(mouse, place, false);
            yield return null;
            devices.Left(mouse, place, true);
            yield return WaitFor(() => flow.Run.World.EditedCells > 0);
            Assert.That(flow.Run.World.EditedCells, Is.GreaterThan(0));
        }

        /// <summary>理由が長く、項目が最も多いときも、全ての画面の項目が画面に収まる。</summary>
        [UnityTest]
        public IEnumerator EveryMenuFitsWithLongReasons()
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var reason = new string('長', 400);
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store, game.Settings.FirstSeed);
            var flow = game.Flow;
            store.WriteFailure = reason;
            Finish(game);
            yield return Settle(game);
            Assert.That((flow.Screen, flow.CurrentItems.Length), Is.EqualTo((FlowScreen.Result, 5)));
            AssertOnScreen(game);
            yield return Choose(game, 4);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Leave));
            Assert.That(flow.ConfirmMessage.Contains("\n失う目標の達成：水をためる・木を燃やす・砂山を積む\n", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            AssertOnScreen(game);
            AssertAllText(game, flow.ConfirmMessage);
            yield return Choose(game, 0);
            yield return Choose(game, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(OnScreen(game, game.Hud.Items.panel.visualTree.Q<Label>("save-message").worldBound), Is.True);
            Tap(game, FlowKey.Back);
            yield return Settle(game);
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(4));
            AssertOnScreen(game);

            // 読めない・壊れたセーブのあるタイトルと、上書きの確認
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = "garbage" }, 42);
            yield return Settle(game);
            AssertOnScreen(game);
            yield return Choose(game, 2);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            AssertOnScreen(game);
            yield return Choose(game, 0);
            yield return Choose(game, 1);
            Tap(game, FlowKey.Back);
            yield return Choose(game, 1);
            Assert.That(game.Flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            AssertOnScreen(game);
        }

        /// <summary>操縦役で結果の画面まで通す。</summary>
        private static void Finish(SandGame game)
        {
            var pilot = new Pilot(game.Flow);
            while (game.Flow.Screen != FlowScreen.Result && !pilot.Done)
            {
                pilot.Step();
            }
        }

        private static string World(int seed)
        {
            var config = new SandConfig();
            return SaveCodec.Encode(new SandRun(config, seed), config);
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Sandlab");
            var game = Object.FindAnyObjectByType<SandGame>();
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null);
        }

        /// <summary>台本の時計から実時間の入力に戻す。</summary>
        private static IEnumerator Live(SandGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
        }

        private static IEnumerator Settle(SandGame game)
        {
            game.Render();
            yield return null;
            yield return null;
        }

        /// <summary>連打とみなされない間を空ける（実時間）。</summary>
        private static IEnumerator Quiet(SandFlow flow)
        {
            var until = flow.Tick + SandFlow.GuardTicks + 2;
            yield return WaitFor(() => flow.Tick > until);
            Assert.That(flow.Tick, Is.GreaterThan(until));
        }

        private static void Tap(SandGame game, FlowKey key)
        {
            var time = game.Flow.TimeOf(game.Flow.Tick) + 0.001;
            game.Flow.Key(time, key, true);
            game.Flow.Key(time, key, false);
            game.Flow.StepOneTick();
        }

        private static IEnumerator Choose(SandGame game, int item)
        {
            var flow = game.Flow;
            for (var i = 0; i <= SandFlow.GuardTicks; i++) { flow.StepOneTick(); }
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, item);
            flow.StepOneTick();
            for (var i = 0; i <= SandFlow.GuardTicks; i++) { flow.StepOneTick(); }
            yield return Settle(game);
        }

        private static List<Button> Buttons(SandGame game) => game.Hud.Items.Query<Button>().ToList();

        private static string Text(SandGame game, string name) => game.Hud.Items.panel.visualTree.Q<Label>(name).text;

        private static bool OnScreen(SandGame game, Rect bound)
        {
            var screen = game.Hud.Items.panel.visualTree.worldBound;
            return bound.height > 10 && bound.xMin >= screen.xMin && bound.xMax <= screen.xMax &&
                bound.yMin >= screen.yMin && bound.yMax <= screen.yMax;
        }

        private static void AssertOnScreen(SandGame game)
        {
            // バッチ実行の画面は 4:3 で縦に長いので、基準の 16:9（1280 × 720）の高さにも収まることを見る
            var card = game.Hud.Items.parent.worldBound;
            Assert.That(OnScreen(game, card), Is.True, $"{game.Flow.Screen} 札 {card}");
            Assert.That(card.height, Is.LessThanOrEqualTo(720f), $"{game.Flow.Screen} 16:9 の高さに収まる");
            var bottom = float.MinValue;
            foreach (var button in Buttons(game))
            {
                var bound = button.worldBound;
                Assert.That(bound.height, Is.GreaterThan(24f), $"{button.text} {bound}");
                Assert.That(bound.yMin >= bottom && bound.yMax <= card.yMax && bound.xMax <= card.xMax, Is.True, $"{button.text} {bound} / {card}");
                bottom = bound.yMax;
            }
        }

        /// <summary>本文の全ての行が、折り返しも含めて枠の中に描かれている。</summary>
        private static void AssertAllText(SandGame game, string text)
        {
            var label = game.Hud.Items.panel.visualTree.Query<Label>().ToList().Find(x => x.text.Contains(text, StringComparison.Ordinal));
            Assert.That(label, Is.Not.Null, text);
            var need = label.MeasureTextSize(label.text, label.contentRect.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
            Assert.That(label.contentRect.height + 1, Is.GreaterThanOrEqualTo(need.y), $"{label.contentRect} {need}");
            Assert.That(need.x, Is.LessThanOrEqualTo(label.contentRect.width + 1), $"{label.contentRect} {need}");
        }

        private static void Click(SandGame game, int item) => ClickAt(game, Buttons(game)[item].worldBound.center);

        /// <summary>その場所に今あるボタンを押す（無ければ何もしない）。</summary>
        private static void ClickAt(SandGame game, Vector2 place)
        {
            var button = Buttons(game).Find(b => b.worldBound.Contains(place));
            if (button == null) { return; }
            PointerEvents.Down(button, place);
            PointerEvents.Up(button, place);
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
        public IEnumerator BoundaryKeyboard([Values("before", "focus", "valid", "decision")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            var original = store.Content;
            var before = InputState.currentTime;
            yield return null;
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            yield return Choose(game, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Live(game);
            yield return Quiet(flow);

            game.OnApplicationFocus(false);
            var old = InputState.currentTime;
            yield return null;
            game.OnApplicationFocus(true);
            yield return Settle(game);
            yield return null;
            using var devices = _devices = new EventDevices();
            var direction = devices.AddKeyboard();
            var answer = devices.AddKeyboard();
            var at = path == "focus" ? old : path == "before" ? before : InputState.currentTime;
            devices.Stroke(direction, at, Key.DownArrow);
            yield return Quiet(flow);
            var decision = path == "decision" ? old : InputState.currentTime;
            devices.Stroke(answer, decision, Key.Enter);
            yield return Quiet(flow);
            Assert.That(flow.Screen, Is.EqualTo(path == "valid" ? FlowScreen.Play :
                path == "decision" ? FlowScreen.Confirm : FlowScreen.Title));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [UnityTest]
        public IEnumerator BoundaryPointer([Values("late", "mixed", "cancel", "capture", "other", "focus",
            "disable", "disabled", "submit", "reopen", "guard", "valid", "duplicate")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            var original = store.Content;
            var before = InputState.currentTime;
            yield return null;
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            if (path == "guard")
            {
                flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
                flow.StepOneTick();
                yield return Settle(game);
            }
            else { yield return Choose(game, 1); }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Live(game);
            if (path != "guard") { yield return Quiet(flow); }

            var yes = Buttons(game)[1];
            var point = yes.worldBound.center;
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            if (path is "late" or "mixed")
            {
                devices.Click(mouse, Vector2.zero, before);
                if (path == "mixed")
                {
                    devices.Click(mouse, Vector2.zero);
                }

                yield return null;
            }

            if (path == "submit")
            {
                PointerEvents.Submit(yes);
            }
            else
            {
                if (path == "disabled") { game.enabled = false; }
                PointerEvents.Down(yes, point);
                switch (path)
                {
                    case "guard":
                        yield return Quiet(flow);
                        break;
                    case "cancel":
                        PointerEvents.Cancel(yes);
                        break;
                    case "capture":
                        PointerEvents.CaptureOut(yes, Buttons(game)[0]);
                        break;
                    case "other":
                        var no = Buttons(game)[0];
                        PointerEvents.Down(no, no.worldBound.center);
                        break;
                    case "focus":
                        game.OnApplicationFocus(false);
                        game.OnApplicationFocus(true);
                        yield return Settle(game);
                        yield return null;
                        break;
                    case "disable":
                        game.enabled = false;
                        game.enabled = true;
                        break;
                    case "duplicate":
                        game.OnApplicationFocus(true);
                        break;
                    case "reopen":
                        Tap(game, FlowKey.Back);
                        yield return Choose(game, 1);
                        break;
                }

                PointerEvents.Up(yes, point);
                game.enabled = true;
            }

            yield return Quiet(flow);
            var accepted = path is "valid" or "duplicate";
            Assert.That(flow.Screen, Is.EqualTo(accepted ? FlowScreen.Play : FlowScreen.Confirm));
            Assert.That(store.Content, Is.EqualTo(original));
            Assert.That(store.Writes, Is.Zero);
            if (path is "late" or "disable" or "disabled")
            {
                Click(game, 1);
                yield return Quiet(flow);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            }
        }

        [UnityTest]
        public IEnumerator BoundaryBeforeFirstDraw()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            var at = InputState.currentTime;
            flow.Start(at);
            yield return null;
            yield return Settle(game);
            game.Manual = false;
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var direction = devices.AddKeyboard();
            devices.Stroke(direction, at, Key.DownArrow);
            yield return Quiet(flow);
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.Writes, Is.Zero);
            yield return keys.Tap(Key.DownArrow);
            yield return Quiet(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DeliveryControlPointer([Values] bool delayed)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
            flow.StepOneTick();
            yield return Settle(game);
            yield return Live(game);
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            var at = InputState.currentTime;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(at, Is.LessThan(flow.TimeOf(SandFlow.GuardTicks - 1)));
            var original = store.Content;
            var yes = Buttons(game)[1];
            var center = yes.worldBound.center;
            var downs = 0;
            var clicks = 0;
            void Down(PointerDownEvent e) => downs++;
            void Clicked() => clicks++;
            _unsubscribe = () =>
            {
                yes.clicked -= Clicked;
                yes.UnregisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            };
            yes.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            yes.clicked += Clicked;
            try
            {
                if (delayed)
                {
                    yield return Quiet(flow);
                    // 仮想 Mouse の古い押下を観測させ、UI の配送は明示する。
                    devices.Click(mouse, Vector2.zero, at);
                    yield return null;
                }

                PointerEvents.Down(yes, center + Vector2.left);
                if (!delayed) { yield return Quiet(flow); }
                PointerEvents.Up(yes, center + Vector2.right);
                yield return Quiet(flow);
                Assert.That((downs, clicks), Is.EqualTo((1, 1)));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                Assert.That((store.Content, store.Writes), Is.EqualTo((original, 0)));
                PointerEvents.Click(yes);
                yield return WaitFor(() => flow.Screen == FlowScreen.Play);
                Assert.That((downs, clicks), Is.EqualTo((2, 2)));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }

        [UnityTest]
        public IEnumerator DeliveryControlBrush()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Choose(game, 1);
            yield return Live(game);
            var flow = game.Flow;
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            var place = new Vector2(Screen.width * 0.4f, Screen.height * 0.9f);
            Click(game, 1);
            yield return WaitFor(() => flow.Screen == FlowScreen.Play);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            devices.Left(mouse, place, true);
            yield return Quiet(flow);
            Assert.That(mouse.leftButton.isPressed, Is.True);
            Assert.That(flow.Run!.World.EditedCells, Is.Zero);
            devices.Left(mouse, place, false);
            devices.Left(mouse, place, true);
            yield return WaitFor(() => flow.Run.World.EditedCells > 0);
            Assert.That(flow.Run.World.EditedCells, Is.Positive);
            devices.Left(mouse, place, false);
            yield return null;
            Assert.That(mouse.leftButton.isPressed, Is.False);
        }

        [UnityTest]
        public IEnumerator AnswerCompletionOrder([Values("manual", "automatic", "split", "valid", "guard")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = World(7) };
            var original = store.Content;
            yield return null;
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            if (path == "guard")
            {
                flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
                flow.StepOneTick();
                yield return Settle(game);
            }
            else { yield return Choose(game, 1); }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Live(game);
            if (path != "guard") { yield return Quiet(flow); }

            var yes = Buttons(game)[1];
            var point = yes.worldBound.center;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            var downs = 0;
            var ups = 0;
            var clicks = 0;
            var presses = 0;
            var releases = 0;
            void Down(PointerDownEvent e) => downs++;
            void Up(PointerUpEvent e) => ups++;
            void Clicked() => clicks++;
            void Observe(InputEventPtr e, InputDevice device)
            {
                if (device != keyboard || !keyboard.escapeKey.ReadValueFromEvent(e, out var value)) { return; }
                if (value >= .5f) { presses++; }
                else { releases++; }
            }

            void Release()
            {
                if (presses == 0) { return; }
                InputSystem.onAfterUpdate -= Release;
                PointerEvents.Up(yes, point);
            }

            _unsubscribe = () =>
            {
                InputSystem.onAfterUpdate -= Release;
                InputSystem.onEvent -= Observe;
                yes.UnregisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
                yes.UnregisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
                yes.clicked -= Clicked;
            };
            try
            {
                yes.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
                yes.RegisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
                yes.clicked += Clicked;
                InputSystem.onEvent += Observe;
                PointerEvents.Down(yes, point);
                yield return null;
                var cancel = path is "manual" or "automatic" or "split";
                if (cancel)
                {
                    events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                    if (path == "automatic") { InputSystem.onAfterUpdate += Release; }
                    else
                    {
                        InputSystem.Update();
                        if (path == "split") { yield return Quiet(flow); }
                        Release();
                    }
                }
                else
                {
                    if (path == "guard") { yield return Quiet(flow); }
                    PointerEvents.Up(yes, point);
                }

                yield return Quiet(flow);
                Assert.That(downs, Is.EqualTo(1));
                Assert.That(presses, Is.EqualTo(cancel ? 1 : 0));
                Assert.That(releases, Is.EqualTo(presses));
                // 取消の描画後には旧ボタンがパネルから外れ、Up 自体が届かない。
                Assert.That(ups, Is.EqualTo(path == "split" ? 0 : 1));
                Assert.That(clicks, Is.EqualTo(ups));
                Assert.That(flow.Screen, Is.EqualTo(cancel ? FlowScreen.Title :
                    path == "guard" ? FlowScreen.Confirm : FlowScreen.Play));
                Assert.That(store.Content, Is.EqualTo(original));
                Assert.That(store.Writes, Is.Zero);
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }
    }
}
