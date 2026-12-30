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
        private PointerTrace _pointer;
        private KeyTrace _escape;
        private AfterInputUpdate _release;

        private void StopObserving()
        {
            _release?.Dispose();
            _escape?.Dispose();
            _pointer?.Dispose();
            _release = null;
            _escape = null;
            _pointer = null;
        }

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
            StopObserving();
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
            try
            {
                _pointer = new PointerTrace(yes);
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
                Assert.That((_pointer.Downs, _pointer.Clicks), Is.EqualTo((1, 1)));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                Assert.That((store.Content, store.Writes), Is.EqualTo((original, 0)));
                PointerEvents.Click(yes);
                yield return WaitFor(() => flow.Screen == FlowScreen.Play);
                Assert.That((_pointer.Downs, _pointer.Clicks), Is.EqualTo((2, 2)));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            }
            finally
            {
                StopObserving();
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
            try
            {
                _pointer = new PointerTrace(yes);
                _escape = new KeyTrace(Key.Escape, keyboard);
                PointerEvents.Down(yes, point);
                yield return null;
                var cancel = path is "manual" or "automatic" or "split";
                if (cancel)
                {
                    events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                    if (path == "automatic")
                    {
                        _release = new AfterInputUpdate(() => _escape.Presses != 0, () => PointerEvents.Up(yes, point));
                    }
                    else
                    {
                        InputSystem.Update();
                        if (path == "split") { yield return Quiet(flow); }
                        if (_escape.Presses != 0) { PointerEvents.Up(yes, point); }
                    }
                }
                else
                {
                    if (path == "guard") { yield return Quiet(flow); }
                    PointerEvents.Up(yes, point);
                }

                yield return Quiet(flow);
                Assert.That(_pointer.Downs, Is.EqualTo(1));
                Assert.That(_escape.Presses, Is.EqualTo(cancel ? 1 : 0));
                Assert.That(_escape.Releases, Is.EqualTo(_escape.Presses));
                // 取消の描画後には旧ボタンがパネルから外れ、Up 自体が届かない。
                Assert.That(_pointer.Ups, Is.EqualTo(path == "split" ? 0 : 1));
                Assert.That(_pointer.Clicks, Is.EqualTo(_pointer.Ups));
                Assert.That(flow.Screen, Is.EqualTo(cancel ? FlowScreen.Title :
                    path == "guard" ? FlowScreen.Confirm : FlowScreen.Play));
                Assert.That(store.Content, Is.EqualTo(original));
                Assert.That(store.Writes, Is.Zero);
            }
            finally
            {
                StopObserving();
            }
        }

        private static string EditedWorld()
        {
            var config = new SandConfig();
            var run = new SandRun(config, 7);
            for (var y = 5; y < 120 && run.World.EditedCells == 0; y++)
            {
                run.Paint(64, y, 3, Game.Core.Material.Water);
            }

            Assert.That(run.World.EditedCells, Is.EqualTo(29));
            return SaveCodec.Encode(run, config);
        }

        private static IEnumerator AdvanceInput(SandFlow flow)
        {
            var start = flow.Tick;
            yield return WaitFor(() => flow.Tick >= start + 4);
            Assert.That(flow.Tick, Is.GreaterThanOrEqualTo(start + 4));
        }

        [UnityTest]
        public IEnumerator CancelOnKeyboard(
            [Values("click", "autoB", "direction", "bKey", "releaseA", "openEnter", "guardHold",
                "reset", "hard", "reenabled", "reconnect", "neutral", "held", "clean", "missUp",
                "remove", "dropAfter", "recycle", "enableLost", "fresh", "alternate", "pendingClick",
                "pendingEnter", "replacement")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var direction = path is "direction" or "alternate";
            var key = direction ? Key.UpArrow : Key.Escape;
            var inGuard = path is "guardHold" or "enableLost" or "recycle";
            if (path == "openEnter")
            {
                events.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return AdvanceInput(flow);
                Assert.That(flow.Cursor, Is.EqualTo(1));
                events.Keys(a, InputState.currentTime, Key.Enter);
            }
            else
            {
                if (!inGuard && path is not ("fresh" or "pendingClick" or "pendingEnter") && path != "dropAfter")
                {
                    events.Keys(a, InputState.currentTime, key);
                    yield return AdvanceInput(flow);
                }

                if (path == "dropAfter")
                {
                    events.Keys(a, InputState.currentTime, key);
                    InputSystem.Update();
                    InputSystem.RemoveDevice(a);
                }

                PointerEvents.Click(Buttons(game)[1]);
            }

            yield return AdvanceInput(flow);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld));
            if (inGuard)
            {
                events.Keys(a, InputState.currentTime, key);
                yield return AdvanceInput(flow);
            }

            yield return Quiet(flow);
            var yes = Buttons(game)[1];
            if (path is "openEnter" or "bKey" or "direction" or "alternate" or "pendingClick" or "pendingEnter")
            {
                if (path != "openEnter")
                {
                    events.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                }

                if (path is "pendingClick" or "pendingEnter")
                {
                    if (path == "pendingClick") { PointerEvents.Click(Buttons(game)[1]); }
                    else
                    {
                        events.Stroke(b, InputState.currentTime, Key.Enter);
                        InputSystem.Update();
                    }

                    game.enabled = false;
                    game.enabled = true;
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                    events.Stroke(b, InputState.currentTime, Key.Escape);
                }
                else
                {
                    if (direction)
                    {
                        events.Stroke(b, InputState.currentTime, path == "alternate" ? Key.W : Key.UpArrow);
                        yield return AdvanceInput(flow);
                        Assert.That(flow.Cursor, Is.Zero);
                    }

                    if (path == "bKey")
                    {
                        events.Stroke(b, InputState.currentTime, Key.Escape);
                        InputSystem.Update();
                    }

                    events.Stroke(b, InputState.currentTime, Key.Enter);
                }
            }
            else
            {
                var cancel = b;
                if (path is "releaseA" or "clean")
                {
                    events.Keys(a, InputState.currentTime);
                    yield return AdvanceInput(flow);
                }

                if (path is "reset" or "hard" or "reenabled" or "missUp")
                {
                    cancel = a;
                    if (path == "reenabled")
                    {
                        InputSystem.DisableDevice(a);
                        InputSystem.EnableDevice(a);
                    }
                    else if (path != "missUp") { InputSystem.ResetDevice(a, path == "hard"); }
                }

                if (path is "enableLost" or "missUp")
                {
                    game.enabled = false;
                    events.Keys(a, InputState.currentTime);
                    InputSystem.Update();
                    game.enabled = true;
                }

                if (path is "remove" or "recycle" or "replacement" or "reconnect" or "neutral" or "held" or "clean")
                {
                    InputSystem.RemoveDevice(a);
                    if (path == "recycle")
                    {
                        for (var i = 0; i < 3; i++) { InputSystem.RemoveDevice(events.AddKeyboard()); }
                    }

                    if (path is "recycle" or "replacement") { cancel = events.AddKeyboard(); }
                    else if (path != "remove")
                    {
                        InputSystem.AddDevice(a);
                        cancel = a;
                        var count = path == "held" ? 2 : path == "neutral" ? 1 : 0;
                        for (var i = 0; i < count; i++)
                        {
                            events.Keys(a, InputState.currentTime);
                            yield return AdvanceInput(flow);
                        }
                    }
                }

                yield return AdvanceInput(flow);
                using var pointer = _pointer = new PointerTrace(yes);
                using var trace = _escape = new KeyTrace(Key.Escape, cancel);
                PointerEvents.Down(yes);
                yield return null;
                Assert.That(cancel.escapeKey.ReadValue(), Is.Zero);
                if (path == "held") { events.Keys(cancel, InputState.currentTime, Key.Escape); }
                else { events.Stroke(cancel, InputState.currentTime, Key.Escape); }
                if (path == "autoB")
                {
                    _release = new AfterInputUpdate(() => trace.Presses > 0, () => PointerEvents.Up(yes));
                    yield return AdvanceInput(flow);
                }
                else
                {
                    InputSystem.Update();
                    PointerEvents.Up(yes);
                }

                Assert.That((trace.Presses, pointer.Downs, pointer.Ups, pointer.Clicks), Is.EqualTo((1, 1, 1, 1)));
                StopObserving();
            }

            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
            Assert.That(SaveCodec.TryDecode(store.Content, new SandConfig(), out var saved, out var error), Is.True, error);
            Assert.That((saved.World.Seed, saved.World.EditedCells), Is.EqualTo((7, 29L)));
        }

        [UnityTest]
        public IEnumerator KeyboardRepeat([Values("pair", "releaseB", "removeA", "duplicate")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = EditedWorld() }, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = path == "duplicate" ? a : events.AddKeyboard();
            var at = InputState.currentTime;
            flow.Start(at);
            events.Keys(a, at, Key.DownArrow);
            events.Keys(b, at, Key.DownArrow);
            InputSystem.Update();
            if (path == "removeA") { InputSystem.RemoveDevice(a); }
            else
            {
                events.Keys(path == "releaseB" ? b : a, at);
                InputSystem.Update();
            }

            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(path == "duplicate" ? 1 : 2));
            for (var i = 1; i < game.Settings.Flow.RepeatDelayTicks; i++) { flow.StepOneTick(); }
            var expected = path == "duplicate" ? 1 : path == "releaseB" ? 2 : 3 % flow.CurrentItems.Length;
            Assert.That(flow.Cursor, Is.EqualTo(expected));
        }

        [UnityTest]
        public IEnumerator ResetBeforeApplyingPress([Values] bool pressAgain)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = EditedWorld() }, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            // 入力時計より先の押下を同じ更新で受け取り、適用前に端末をリセットする。
            var at = InputState.currentTime + 1;
            flow.Start(at);
            events.Keys(keyboard, at, Key.DownArrow);
            InputSystem.Update();
            Assert.That(keyboard.downArrowKey.ReadValue(), Is.EqualTo(1f));
            InputSystem.ResetDevice(keyboard);
            if (pressAgain)
            {
                events.Stroke(keyboard, at, Key.DownArrow);
                InputSystem.Update();
            }

            for (var i = 0; i < game.Settings.Flow.RepeatDelayTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(pressAgain ? 2 : 1));
        }

        [UnityTest]
        public IEnumerator LastOwnerLeaves([Values("remove", "reset", "hard", "disable", "component")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = EditedWorld() }, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var at = InputState.currentTime;
            flow.Start(at);
            events.Keys(a, at, Key.DownArrow);
            InputSystem.Update();
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));

            switch (path)
            {
                case "remove": InputSystem.RemoveDevice(a); break;
                case "reset": InputSystem.ResetDevice(a); break;
                case "hard": InputSystem.ResetDevice(a, true); break;
                case "disable": InputSystem.DisableDevice(a); break;
                case "component":
                    game.enabled = false;
                    game.enabled = true;
                    break;
            }

            for (var i = 0; i < game.Settings.Flow.RepeatDelayTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1), "離れた端末のリピート");
            var next = InputState.currentTime;
            events.Stroke(b, next, Key.DownArrow);
            InputSystem.Update();
            do { flow.StepOneTick(); } while (flow.TimeOf(flow.Tick) < next);
            Assert.That(flow.Cursor, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator DeliveryAfterEnable(
            [Values("before", "during", "mouse", "escape", "direction", "fresh", "reopen", "inactive")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return Quiet(flow);
            events.Stroke(keyboard, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var version = flow.ScreenVersion;
            var before = InputState.currentTime;
            yield return null;
            if (path == "inactive") { game.gameObject.SetActive(false); }
            else { game.enabled = false; }
            yield return null;
            var during = InputState.currentTime;
            yield return null;
            if (path == "inactive") { game.gameObject.SetActive(true); }
            else { game.enabled = true; }
            yield return null;
            Assert.That(flow.ScreenVersion, Is.EqualTo(version));
            if (path == "reopen")
            {
                events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                yield return Quiet(flow);
                PointerEvents.Click(Buttons(game)[1]);
                yield return Quiet(flow);
                events.Stroke(keyboard, InputState.currentTime, Key.DownArrow);
                yield return AdvanceInput(flow);
            }

            var at = path == "before" ? before : path == "fresh" ? InputState.currentTime : during;
            if (path == "mouse")
            {
                var yes = Buttons(game)[1];
                using var pointer = _pointer = new PointerTrace(yes);
                events.Left(events.AddMouse(), Vector2.one, true, at);
                InputSystem.Update();
                PointerEvents.Click(yes);
                Assert.That((pointer.Downs, pointer.Clicks), Is.EqualTo((1, 1)));
            }
            else
            {
                var key = path == "escape" ? Key.Escape : path == "direction" ? Key.UpArrow : Key.Enter;
                // 先行する方向より古くなる場合も別の端末で実際の配送を確認する。
                var source = events.AddKeyboard();
                using var trace = _escape = new KeyTrace(key, source);
                events.Stroke(source, at, key);
                InputSystem.Update();
                Assert.That((trace.Presses, trace.Releases), Is.EqualTo((1, 1)));
            }

            yield return AdvanceInput(flow);
            if (path == "fresh") { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play)); }
            else
            {
                Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 1)));
                events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                yield return AdvanceInput(flow);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
        }

        [UnityTest]
        public IEnumerator LateStateCannotBlockCancel([Values("pair", "down", "readd")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            var during = InputState.currentTime;
            yield return Quiet(flow);
            if (path == "readd")
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.AddDevice(keyboard);
            }

            events.Keys(keyboard, InputState.currentTime, Key.Z);
            InputSystem.Update();
            using var trace = _escape = new KeyTrace(Key.Escape, keyboard);
            events.Keys(keyboard, during, Key.Escape);
            InputSystem.Update();
            if (path != "down")
            {
                events.Keys(keyboard, during);
                InputSystem.Update();
            }

            Assert.That(trace.Presses, Is.EqualTo(1));
            Assert.That(keyboard.escapeKey.ReadValue(), Is.Zero);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            events.Stroke(keyboard, InputState.currentTime, Key.Escape);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
        }

        [UnityTest]
        public IEnumerator NewBrushDuringGuard([Values] bool hold)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = EditedWorld() }, 42);
            yield return Choose(game, 1);
            yield return Live(game);
            var flow = game.Flow;
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            var keyboard = devices.AddKeyboard();
            var point = new Vector2(Screen.width * 0.4f, Screen.height * 0.9f);
            PointerEvents.Click(Buttons(game)[1]);
            for (var i = 0; i < 5 && flow.Screen == FlowScreen.Confirm; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            // 承認した Tick 末より後、30 Tick の待ちの内側で押す。
            var during = flow.TimeOf(flow.Tick) + 0.001;
            devices.Left(mouse, point, true, during);
            InputSystem.Update();
            Assert.That(mouse.leftButton.ReadValue(), Is.EqualTo(1f));
            if (!hold)
            {
                devices.Left(mouse, point, false, during);
                InputSystem.Update();
            }

            for (var i = 0; i <= SandFlow.GuardTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Run!.World.EditedCells, Is.Zero);
            var ready = flow.TimeOf(flow.Tick);
            devices.Left(mouse, point, false, ready);
            devices.Left(mouse, point, true, ready);
            devices.Keys(keyboard, ready, Key.E);
            InputSystem.Update();
            InputSystem.RemoveDevice(keyboard);
            flow.StepOneTick();
            var edited = flow.Run.World.EditedCells;
            Assert.That(edited, Is.Positive);
            devices.Left(mouse, new Vector2(Screen.width * 0.6f, point.y), true, flow.TimeOf(flow.Tick));
            InputSystem.Update();
            flow.StepOneTick();
            Assert.That(flow.Run.World.EditedCells, Is.GreaterThan(edited));
            devices.Left(mouse, point, false, flow.TimeOf(flow.Tick));
            InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator DelayedSnapshot([Values("held", "duplicate", "plain", "guard", "num", "direction",
            "cancel", "release", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            var key = path switch
            {
                "num" => Key.NumpadEnter,
                "direction" or "release" => Key.DownArrow,
                "cancel" => Key.Escape,
                _ => Key.Enter,
            };
            var at = InputState.currentTime;
            using var trace = _escape = new KeyTrace(key, a);
            if (path == "release")
            {
                flow.Start(at);
                events.Keys(a, at, key);
                events.Keys(a, at + 0.003, key, Key.Z);
                events.Keys(a, at + 0.002);
                InputSystem.Update();
                Assert.That(a[key].ReadValue(), Is.EqualTo(1f));
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.EqualTo(1));
                for (var i = 0; i < game.Settings.Flow.RepeatDelayTicks; i++) { flow.StepOneTick(); }
                Assert.That(flow.Cursor, Is.Zero, "端末に反映されない解放でリピートが停止した");
                events.Keys(a, at + 0.01);
                InputSystem.Update();
                flow.StepOneTick();
                for (var i = 0; i < game.Settings.Flow.RepeatDelayTicks; i++) { flow.StepOneTick(); }
                Assert.That(flow.Cursor, Is.Zero);
            }
            else
            {
                events.Keys(a, at, key);
                yield return Quiet(flow);
                if (path != "direction")
                {
                    events.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                }

                var snapshot = path == "guard" ? at + 0.001 : InputState.currentTime;
                yield return null;
                events.Keys(a, InputState.currentTime);
                InputSystem.Update();
                Assert.That(a[key].ReadValue(), Is.Zero);
                yield return AdvanceInput(flow);
                var cursor = flow.Cursor;
                if (path == "plain") { events.Keys(a, snapshot, key); }
                else { events.Keys(a, snapshot, key, Key.Z); }
                if (path == "duplicate") { events.Keys(a, snapshot, key, Key.Z); }
                InputSystem.Update();
                Assert.That(trace.Presses, Is.EqualTo(path == "duplicate" ? 3 : 2));
                Assert.That(a[key].ReadValue(), Is.Zero);
                yield return AdvanceInput(flow);
                if (path == "cancel") { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title)); }
                else
                {
                    Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, cursor)));
                    if (path == "fresh")
                    {
                        events.Stroke(a, InputState.currentTime, key);
                        yield return AdvanceInput(flow);
                        Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
                    }
                }
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
        }

        [UnityTest]
        public IEnumerator UncertainSelection(
            [Values("up", "w", "down", "s", "other", "held", "same", "split", "guard", "click",
                "escape", "ordered", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            if (path != "guard") { yield return Quiet(flow); }
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));

            var direction = path switch
            {
                "w" => Key.W,
                "down" => Key.DownArrow,
                "s" => Key.S,
                _ => Key.UpArrow,
            };
            var answer = path switch
            {
                "escape" => Key.Escape,
                "w" or "s" => Key.NumpadEnter,
                _ => Key.Enter,
            };
            using var trace = _escape = new KeyTrace(direction, a);
            var at = InputState.currentTime;
            if (path == "held")
            {
                events.Keys(a, at, direction);
                yield return AdvanceInput(flow);
                Assert.That(flow.Cursor, Is.Zero);
                at = InputState.currentTime;
            }

            yield return null;
            var up = path == "same" ? at : InputState.currentTime;
            if (path == "ordered") { events.Keys(a, at, direction); }
            events.Keys(a, up);
            if (path == "held") { events.Keys(a, at, direction, Key.Z); }
            else if (path != "ordered") { events.Keys(a, at, direction); }
            InputSystem.Update();
            Assert.That(trace.Presses, Is.EqualTo(path == "held" ? 2 : 1));
            if (path == "split") { yield return AdvanceInput(flow); }
            if (path == "click") { PointerEvents.Click(Buttons(game)[1]); }
            else
            {
                events.Stroke(path == "other" ? b : a, InputState.currentTime, answer);
                InputSystem.Update();
            }

            yield return AdvanceInput(flow);
            if (path == "click") { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play)); }
            else if (path is "ordered" or "escape" or "same" or "held")
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            }
            else
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                if (path == "fresh")
                {
                    events.Stroke(b, InputState.currentTime, Key.DownArrow);
                    events.Stroke(b, InputState.currentTime, Key.Enter);
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
                }
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
        }

        [UnityTest]
        public IEnumerator InterleavedDirections([Values(false, true)] bool pad)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = EditedWorld();
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Quiet(flow);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var c = events.AddKeyboard();
            var first = InputState.currentTime;
            yield return null;
            var last = InputState.currentTime;
            yield return null;
            var stamp = InputState.currentTime;
            Assert.That(stamp, Is.GreaterThan(last));
            Assert.That(last, Is.GreaterThan(first));
            events.Keys(a, stamp, Key.Z);
            events.Keys(c, stamp, Key.Z);
            events.Keys(a, first, Key.UpArrow);
            events.Stroke(b, (first + last) / 2, pad ? Key.NumpadEnter : Key.Enter);
            events.Keys(c, last, Key.W);
            InputSystem.Update();
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
            Assert.That(flow.Cursor, Is.Zero);
        }

        /// <summary>処理落ちで Tick を飛ばす間に届いた取消と方向が失われて、後の承認が正常なセーブを置き換えない。</summary>
        [UnityTest]
        public IEnumerator StallKeepsCancel(
            [Values("escape", "held", "stale", "readded", "late", "enter", "direction", "directionEnter", "staleDirection", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = World(7);
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Quiet(flow);
            var byKey = path is "direction" or "directionEnter" or "staleDirection";
            if (byKey || path == "fresh")
            {
                events.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return AdvanceInput(flow);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (path is "held" or "readded")
            {
                // もう 1 台の別のキーの保持と、同じ端末の付け直し。
                events.Keys(b, InputState.currentTime, Key.F9);
                events.Keys(a, InputState.currentTime, Key.F9);
                yield return AdvanceInput(flow);
            }

            if (path == "readded")
            {
                InputSystem.RemoveDevice(a);
                InputSystem.AddDevice(a);
            }

            var yes = Buttons(game)[1];
            using var trace = _pointer = new PointerTrace(yes);
            if (!byKey) { PointerEvents.Down(yes); }
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            var during = InputState.currentTime - 0.2;
            void Send()
            {
                switch (path)
                {
                    case "fresh": break;
                    case "enter": events.Stroke(a, during, Key.Enter); break;
                    case "direction": events.Stroke(a, during, Key.UpArrow); break;
                    case "directionEnter":
                        events.Stroke(a, during, Key.UpArrow);
                        events.Stroke(a, during + 0.01, Key.Enter);
                        break;
                    case "stale":
                    case "staleDirection":
                        // 新しい状態の後に、過去の押下が届く。
                        events.Keys(a, during + 0.1, Key.F9);
                        events.Keys(a, during, path == "stale" ? Key.Escape : Key.UpArrow);
                        break;
                    default: events.Stroke(a, during, Key.Escape); break;
                }
            }

            if (path != "late") { Send(); }
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            if (path == "late") { Send(); InputSystem.Update(); }
            if (byKey) { events.Stroke(b, InputState.currentTime, Key.Enter); }
            else if (yes.panel != null) { PointerEvents.Up(yes); }
            yield return AdvanceInput(flow);
            if (path != "fresh")
            {
                Assert.That(flow.Screen, Is.EqualTo(byKey ? FlowScreen.Confirm : FlowScreen.Title));
                Assert.That((flow.Run == null, flow.SaveNow()), Is.EqualTo((true, false)));
                Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
                if (!byKey)
                {
                    // 続きから開いても元のまま。
                    yield return Quiet(flow);
                    PointerEvents.Click(Buttons(game)[0]);
                    yield return AdvanceInput(flow);
                    Assert.That((flow.Screen, flow.Run.World.Seed), Is.EqualTo((FlowScreen.Play, 7)));
                    yield break;
                }

                Assert.That(flow.Cursor, Is.Zero);
                events.Stroke(b, InputState.currentTime, Key.DownArrow);
                events.Stroke(b, InputState.currentTime, Key.Enter);
                yield return AdvanceInput(flow);
            }
            else { Assert.That(trace.Clicks, Is.EqualTo(1)); }

            Assert.That((flow.Screen, flow.Run.World.Seed), Is.EqualTo((FlowScreen.Play, 42)));
            Assert.That((store.WriteCalls, flow.SaveNow()), Is.EqualTo((0, true)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content == original), Is.EqualTo((1, 0, false)));
        }

        /// <summary>
        /// 承認のボタンを押したまま処理落ちし、飛ばした間の方向の後で、取消のつもりの Enter と離しが同じフレームに届く。
        /// そのクリックは承認にならず、押し直したクリックは 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator AStallDoesNotLetTheOlderClickApprove()
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = World(7);
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Quiet(flow);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var yes = Buttons(game)[1];
            using var trace = _pointer = new PointerTrace(yes);
            PointerEvents.Down(yes);
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            events.Stroke(a, InputState.currentTime - 0.2, Key.UpArrow);
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 1)));
            // 描き直すと古いボタンは外れるので、離しが届くのは Enter と同じフレームのとき。
            events.Stroke(b, InputState.currentTime, Key.Enter);
            PointerEvents.Up(yes);
            Assert.That((trace.Downs, trace.Ups, trace.Clicks), Is.EqualTo((1, 1, 1)), "UI には届いている");
            yield return AdvanceInput(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 0)));
            Assert.That((flow.Run == null, flow.SaveNow()), Is.EqualTo((true, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That((flow.Screen, flow.Run.World.Seed), Is.EqualTo((FlowScreen.Play, 42)));
            Assert.That((store.WriteCalls, flow.SaveNow(), store.WriteCalls), Is.EqualTo((0, true, 1)));
        }

        /// <summary>処理落ちで方向を捨てた後、「やめる」へ戻したことを描く前の ↓ → Enter は承認にならない（3E10-02）。描いた後に選び直せば効く。</summary>
        [UnityTest]
        public IEnumerator AChoiceMadeBeforeTheRedrawDoesNotApprove()
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var original = World(7);
            var store = new SaveText.TestSupport.ProbeStore(original);
            game.ReinitializeForCaptureOrTests(store, 42);
            yield return Live(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            PointerEvents.Click(Buttons(game)[1]);
            yield return AdvanceInput(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Quiet(flow);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            events.Stroke(a, InputState.currentTime - 0.2, Key.UpArrow);
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 1)));
            events.Stroke(b, InputState.currentTime, Key.Enter);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            events.Stroke(b, InputState.currentTime, Key.Enter);
            yield return AdvanceInput(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, 0)));
            Assert.That((flow.Run == null, flow.SaveNow()), Is.EqualTo((true, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return AdvanceInput(flow);
            events.Stroke(b, InputState.currentTime, Key.Enter);
            yield return AdvanceInput(flow);
            Assert.That((flow.Screen, flow.Run.World.Seed), Is.EqualTo((FlowScreen.Play, 42)));
            Assert.That((store.WriteCalls, flow.SaveNow(), store.WriteCalls), Is.EqualTo((0, true, 1)));
        }

        /// <summary>
        /// 失うもののある確認でフォーカスを失うと、選択は「やめる」へ戻り、復帰後の決定だけでは承認にならない（未適用の取消・方向は失われるため）。
        /// undrawn は描き直す前に届いた方向、beforeDraw は描き直す前の時刻を持ち、描き直した後に届いた方向。
        /// どちらも選び直しにならない。描き直した後に選び直した決定・新しいクリックは 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("new", "save")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "inside", "heldClick", "undrawn", "beforeDraw", "fresh", "freshClick")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<SandGame>();
            var store = new MemorySaveStore { Content = question == "new" ? World(7) : "壊れた記録" };
            var original = store.Content;
            game.ReinitializeForCaptureOrTests(store, 42);
            var flow = game.Flow;
            if (question == "save")
            {
                yield return Choose(game, new List<string>(flow.CurrentItems).IndexOf(Texts.NewWorld));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
                Tap(game, FlowKey.Back);
            }

            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.Confirm;
            yield return Choose(game, new List<string>(flow.CurrentItems).IndexOf(question == "new" ? Texts.NewWorld : Texts.Save));
            Assert.That(flow.Screen, Is.EqualTo(asking));
            yield return Live(game);
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();

            // 押したままのボタンは、行が作り直されないよう「やめる」にいるまま押す。
            if (path != "heldClick")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return AdvanceInput(flow);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (path is "escape" or "sameUpdate" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
            if (path == "heldClick") { PointerEvents.Down(Buttons(game)[1]); }
            InputSystem.Update();
            game.OnApplicationFocus(false);
            if (path != "sameUpdate")
            {
                if (path == "inside")
                {
                    devices.Stroke(a, InputState.currentTime, Key.DownArrow);
                    devices.Stroke(a, InputState.currentTime, Key.Enter);
                }

                yield return null;
            }

            game.OnApplicationFocus(true);

            var returned = InputState.currentTime;
            if (path == "undrawn")
            {
                devices.Stroke(b, returned, Key.DownArrow);
                InputSystem.Update();
            }

            yield return AdvanceInput(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 0)));
            Assert.That((store.Writes, store.Content), Is.EqualTo((0, original)));
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return AdvanceInput(flow);
                    break;
                case "freshClick":
                    PointerEvents.Click(Buttons(game)[1]);
                    yield return AdvanceInput(flow);
                    AssertApproved();
                    yield break;
                case "heldClick":
                    PointerEvents.Up(Buttons(game)[1]);
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Screen, Is.EqualTo(asking), "失う前から押していたボタン");
                    break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return AdvanceInput(flow);
                    Assert.That(flow.Cursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return AdvanceInput(flow);
            if (path == "fresh") { AssertApproved(); }
            else
            {
                Assert.That((flow.Screen, store.Writes, store.Content), Is.EqualTo((from, 0, original)));
            }

            void AssertApproved()
            {
                Assert.That((flow.Screen, store.Writes), Is.EqualTo(question == "new" ? (FlowScreen.Play, 0) : (FlowScreen.Paused, 1)));
            }
        }
    }
}
