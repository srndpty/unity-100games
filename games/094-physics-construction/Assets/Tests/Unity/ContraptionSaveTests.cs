using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの保存：保存先の隔離、読めないセーブの保護、確認の画面の配置と実際のキー・マウス。</summary>
    public sealed class ContraptionSaveTests
    {
        private EventDevices _devices;

        private const string Locked = "別のプログラムが使用中です。";
        private const string Broken = "garbage";

        private string _folder;

        private string SavePath => Path.Combine(_folder, "contraption-save.txt");

        [SetUp]
        public void SetUp()
        {
            _initial = InputSystem.settings.disableRedundantEventsMerging;
            _folder = Path.Combine(Path.GetTempPath(), "g094-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            ContraptionGame.SetStoreForTests(new MemorySaveStore());
        }

        [TearDown]
        public void TearDown()
        {
            InputSystem.onSettingsChange -= CountChanges;
            if (_other != null) { Object.Destroy(_other.gameObject); }
            if (_owner != null) { _owner.enabled = false; }
            InputSystem.onEvent -= ObserveMouse;
            InputSystem.settings.disableRedundantEventsMerging = _initial;
            _devices?.Dispose();
            ContraptionGame.SetStoreForTests(null);
            Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void PlayerSaveStaysWhereItWasAndTestsNeverUseIt()
        {
            Assert.That(ContraptionGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var store = (FileSaveStore)ContraptionGame.CreateStore(isolated: false);
            Assert.That(store.FilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(Application.persistentDataPath, "contraption-save.txt"))));
        }

        [UnityTest]
        public IEnumerator FirstReadAlreadyUsesTheTestStore()
        {
            var store = new MemorySaveStore { ReadFailure = Locked };
            ContraptionGame.SetStoreForTests(store);
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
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

            ContraptionGame.SetStoreForTests(null);
            yield return Load();
            Assert.That(Object.FindAnyObjectByType<ContraptionGame>().FirstStore, Is.TypeOf<MemorySaveStore>());
        }

        /// <summary>実ファイルをロックしたまま始め、解けた後に、確かめてから上書きする。操作は実際のキーで行う。</summary>
        [UnityTest]
        public IEnumerator LockedFileIsProtectedFromTheRealKeyboard()
        {
            File.WriteAllText(SavePath, Save(true, false, false));
            var before = File.ReadAllBytes(SavePath);
            ContraptionGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            ContraptionFlow flow;
            ContraptionGame game;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                yield return Load();
                game = Object.FindAnyObjectByType<ContraptionGame>();
                flow = game.Flow;
                yield return Live(game);
                Assert.That(flow.CurrentItems[0], Is.EqualTo(Texts.Reread));
                Assert.That(Has(Text(game, "menu-save-message"), "読めません"), Is.True);
                yield return keyboard.Tap(Key.DownArrow);
                yield return WaitFor(() => flow.Cursor == 1);
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            }

            yield return null;
            Assert.That(Has(Text(game, "save-message"), "保留"), Is.True);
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
            File.WriteAllText(SavePath, Save(true, false, false));
            ContraptionGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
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
            yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, false)));

            File.WriteAllText(SavePath, Save(false, true, false));
            var other = File.ReadAllBytes(SavePath);
            yield return Quiet(flow);
            Assert.That(flow.SaveNow(), Is.False);
            yield return null;
            Assert.That(Text(game, "save-message").Contains("前のセーブを残しています", StringComparison.Ordinal), Is.True, Text(game, "save-message"));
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

        /// <summary>
        /// F26：実ファイルの記録を保存した結果から、実際のキーで「もう一度」。確かめずに始まるが、最初の保存に失敗したら次の自動保存は書かず、案内を出す。
        /// 始めた後や結果の画面にいる間に別のセーブへ入れ替わったら、置き換えない（結果の画面なら、失うセーブを見せて確かめる）。
        /// </summary>
        [UnityTest]
        public IEnumerator ReplayAgreesOnlyToTheRecordItWrote([Values("最初の保存に失敗", "始めた後に入れ替わる", "結果で入れ替わる")] string scene)
        {
            File.WriteAllText(SavePath, Save(true, true, false));
            ContraptionGame.SetStoreForTests(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var flow = game.Flow;
            yield return WriteResult(game);
            var written = File.ReadAllBytes(SavePath);
            if (scene == "結果で入れ替わる") { File.WriteAllText(SavePath, Save(false, true, false)); }
            var before = File.ReadAllBytes(SavePath);
            yield return Live(game);
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen != FlowScreen.Result);
            yield return null;
            if (scene == "結果で入れ替わる")
            {
                Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
                yield return null;
                AssertOnScreen(game);
                AssertAllText(game, flow.ConfirmMessage);
                yield return Quiet(flow);
                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => flow.Screen == FlowScreen.Result);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before), "やめたら、ファイルも 1 バイトも変わらない");
                Assert.That(flow.SaveNow(), Is.False, "見つけた別のセーブは、やめた後も確かめるまで守る");
                yield return null;
                yield return null;
                Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
                Assert.That(Text(game, "menu-save-message").Contains("前のセーブを残しています", StringComparison.Ordinal), Is.True, Text(game, "menu-save-message"));
                yield break;
            }

            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, false)), "書いた記録のままなら、確かめずに始まる");
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(written), "始めただけでは書かない");
            if (scene == "始めた後に入れ替わる") { File.WriteAllText(SavePath, Save(false, true, false)); }
            before = File.ReadAllBytes(SavePath);
            if (scene == "最初の保存に失敗")
            {
                using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.Read)) { Assert.That(flow.SaveNow(), Is.False); }
            }

            Assert.That(flow.SaveNow(), Is.False, "許可は最初の 1 回だけ");
            yield return null;
            yield return null;
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before), "1 バイトも変わらない");
            Assert.That(Text(game, "save-message").Contains("前のセーブを残しています", StringComparison.Ordinal), Is.True, Text(game, "save-message"));

            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            Assert.That(flow.SaveFailed, Is.False, flow.SaveMessage);
            Assert.That(File.ReadAllBytes(SavePath), Is.Not.EqualTo(before), "確かめれば保存できる");
        }

        /// <summary>
        /// 実際のマウスの連打で、確認の「はい」にも、始めた後の盤のマス・パレットにも当たらない。間を空ければ効く。
        /// </summary>
        [UnityTest]
        public IEnumerator RepeatedMouseClicksNeverAnswerOrEdit()
        {
            using var keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var content = Save(true, false, false);
            var store = new MemorySaveStore { Content = content };
            game.ReinitializeForCaptureOrTests(store);
            yield return Live(game);
            var flow = game.Flow;
            yield return Click(mouse, game.Hud.ScreenCenterOfItem(1));
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return null;
            yield return null;
            var yes = game.Hud.ScreenCenterOfItem(1);
            for (var i = 0; i < 12; i++)
            {
                yield return Click(mouse, yes);
                yield return Ticks(flow, 6);
            }

            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, content)));
            yield return Quiet(flow);
            yield return Click(mouse, yes);
            yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            var cell = game.ScreenOfCell(10, 6);
            yield return Click(mouse, cell);
            yield return Click(mouse, game.Hud.ScreenCenterOf(Part.Iron));
            yield return Ticks(flow, 3);
            Assert.That((flow.Machine.At(10, 6), flow.Selected), Is.EqualTo((Part.Empty, Part.Wood)), "始めた直後の連打は盤に届かない");
            yield return Quiet(flow);
            yield return Click(mouse, cell);
            yield return WaitFor(() => flow.Machine.At(10, 6) == Part.Wood);
            Assert.That((flow.Machine.At(10, 6), store.Content), Is.EqualTo((Part.Wood, content)));
        }

        /// <summary>
        /// メニューの項目の実際の位置をダブルクリックしても、同じ位置にある盤のマスに部品を置かない。
        /// 2 回目が同じフレームでも、後の Tick でも同じ。間を空ければ、その位置のマスに置ける。
        /// </summary>
        [UnityTest]
        public IEnumerator DoubleClickOnAMenuItemDoesNotEditTheCellBelow(
            [Values(Texts.Continue, Texts.NewRun, Texts.PlayAgain, Texts.Resume)] string item, [Values(true, false)] bool sameFrame)
        {
            using var keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore
            {
                Content = item == Texts.NewRun ? null : item == Texts.PlayAgain ? Save(true, true, false) : Save(true, false, false),
            };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            if (item == Texts.PlayAgain) { yield return WriteResult(game); }
            yield return Live(game);
            if (item == Texts.Resume)
            {
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => flow.Screen != FlowScreen.Title);
            }

            if (item == Texts.Resume)
            {
                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            }

            yield return Quiet(flow);
            var index = Array.IndexOf(flow.CurrentItems, item);
            var point = game.Hud.ScreenCenterOfItem(index);
            Assert.That(game.Hud.MenuItemAt(point), Is.EqualTo(index));
            if (sameFrame)
            {
                devices.Left(mouse, point, false);
                for (var i = 0; i < 2; i++)
                {
                    devices.Click(mouse, point);
                }
            }
            else
            {
                yield return Click(mouse, point);
            }

            yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            var before = flow.Machine.ToBytes();
            Assert.That(game.CellAt(point, out var x, out var y), Is.True, "項目の位置は盤の中");
            TestContext.WriteLine($"{item}：画面 {Screen.width}x{Screen.height} の {point} はマス ({x}, {y})、今は {flow.Machine.At(x, y)}");
            Assert.That((flow.Machine.At(x, y), game.Hud.PartAt(point)), Is.EqualTo((Part.Empty, Part.Empty)));
            if (!sameFrame)
            {
                yield return Ticks(flow, 6);
                yield return Click(mouse, point);
            }

            yield return Ticks(flow, 3);
            Assert.That(flow.Machine.ToBytes(), Is.EqualTo(before), "ダブルクリックで置かない");
            yield return Quiet(flow);
            yield return Click(mouse, point);
            yield return WaitFor(() => flow.Machine.At(x, y) == Part.Wood);
            Assert.That(flow.Machine.At(x, y), Is.EqualTo(Part.Wood), "間を空ければ置ける");
        }

        /// <summary>「保存しました。」は、編集の画面へ戻っても出ているが、部品を置く・消すと消える。</summary>
        [UnityTest]
        public IEnumerator SavedNoticeDisappearsWhenTheMachineChanges([Values(true, false)] bool erase)
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = Save(false, false, false) });
            var flow = game.Flow;
            yield return Choose(game, 0);
            Tap(game, FlowKey.Back);
            yield return Choose(game, 1);
            yield return Choose(game, 0);
            Assert.That((flow.Screen, Text(game, "notice")), Is.EqualTo((FlowScreen.Edit, Texts.Saved)));
            Tap(game, FlowKey.Digit3);
            flow.CellClick(flow.TimeOf(flow.Tick) + 0.001, 12, 8, true);
            flow.StepOneTick();
            yield return Settle(game);
            Assert.That(Text(game, "notice"), Is.EqualTo(Texts.Saved), "選択と空振りでは消さない");
            flow.CellClick(flow.TimeOf(flow.Tick) + 0.001, erase ? 0 : 12, erase ? 0 : 8, erase);
            flow.StepOneTick();
            yield return Settle(game);
            Assert.That((flow.HasUnsaved, Text(game, "notice")), Is.EqualTo((true, "")));
        }

        /// <summary>確認の間は、左右のクリック・ホイール・数字・Tab・R が後ろの機械に届かない。</summary>
        [UnityTest]
        public IEnumerator EditingInputDoesNothingBehindTheQuestion()
        {
            using var keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = Broken });
            yield return Live(game);
            var flow = game.Flow;
            yield return Click(mouse, game.Hud.ScreenCenterOfItem(1));
            yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => flow.Screen == FlowScreen.Paused);
            yield return null;
            yield return null;
            yield return Click(mouse, game.Hud.ScreenCenterOfItem(1));
            yield return WaitFor(() => flow.Screen == FlowScreen.Confirm);
            yield return Quiet(flow);
            var (bytes, selected) = (flow.Machine.ToBytes(), flow.Selected);
            foreach (var cell in new[] { game.ScreenOfCell(0, 0), game.ScreenOfCell(Machine.Width - 1, Machine.Height - 1) })
            {
                Assert.That(game.Hud.MenuItemAt(cell), Is.EqualTo(-1), "項目の外");
                yield return Click(mouse, cell);
                yield return Click(mouse, cell, MouseButton.Right);
            }

            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0, -1) });
            yield return null;
            foreach (var key in new[] { Key.Digit8, Key.Tab, Key.R }) { yield return keyboard.Tap(key); }
            yield return Ticks(flow, 3);
            Assert.That((flow.Screen, flow.Selected, flow.Challenge, flow.Simulation), Is.EqualTo((FlowScreen.Confirm, selected, 0, default(Simulation))));
            Assert.That(flow.Machine.ToBytes(), Is.EqualTo(bytes));
        }

        /// <summary>全課題を達成したセーブで「つづきから」を実際のキーとマウスで連打しても、「もう一度」は選ばれない。</summary>
        [UnityTest]
        public IEnumerator MashingContinueOnAFinishedSaveStaysOnTheResult()
        {
            using var keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var content = Save(true, true, true);
            var store = new MemorySaveStore { Content = content };
            game.ReinitializeForCaptureOrTests(store);
            yield return Live(game);
            var flow = game.Flow;
            for (var i = 0; i < 12; i++)
            {
                // 同じ Tick に続けて届くと、押した時の画面の版だけで捨てられる。人の連打のように Tick を空ける
                if (i % 3 == 2) { yield return Click(mouse, game.Hud.ScreenCenterOfItem(0)); }
                else { yield return keyboard.Tap(Key.Enter); }
                yield return Ticks(flow, 6);
            }

            Assert.That((flow.Screen, flow.AllCleared, store.Content), Is.EqualTo((FlowScreen.Result, true, content)));
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen != FlowScreen.Result);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun), "続きから読んだだけの記録なので、失うと確かめる");
            yield return Quiet(flow);
            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => flow.Screen == FlowScreen.Edit);
            Assert.That((flow.Screen, flow.AllCleared, store.Content), Is.EqualTo((FlowScreen.Edit, false, content)));
        }

        /// <summary>保存できていない達成は、達成の演出・次の編集・一時停止で名前を示し、達成の案内も隠さない。保存できたら全て消える。</summary>
        [UnityTest]
        public IEnumerator UnsavedClearIsNamedUntilItIsSaved()
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(false, false, false) };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            const string Unsaved = "未保存の達成：課題 1";
            yield return Choose(game, 0);
            store.WriteFailure = new string('長', 400);
            RunToGoal(game);
            yield return Settle(game);
            Assert.That((flow.Screen, flow.GoalPending), Is.EqualTo((FlowScreen.Run, true)));
            Assert.That(Text(game, "notice"), Is.EqualTo("課題達成！"));
            Assert.That(Has(Text(game, "save-message"), Unsaved), Is.True);
            AssertPlayHud(game);
            while (flow.Screen == FlowScreen.Run) { flow.StepOneTick(); }
            yield return Settle(game);
            Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 1)));
            Assert.That(Has(Text(game, "save-message"), Unsaved), Is.True);
            AssertPlayHud(game);

            // 編集中に保存の成否だけが変わっても、知らせを描き直す
            store.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.True);
            yield return Settle(game);
            Assert.That(Text(game, "save-message"), Is.Empty);
            store.WriteFailure = new string('長', 400);
            RunToGoal(game);
            while (flow.Screen == FlowScreen.Run) { flow.StepOneTick(); }
            Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 2)));
            Tap(game, FlowKey.Back);
            yield return Settle(game);
            Assert.That(Has(Text(game, "menu-save-message"), "未保存の達成：課題 2"), Is.True);
            AssertOnScreen(game);
            store.WriteFailure = null;
            yield return Choose(game, 1);
            Assert.That((flow.SaveFailed, Text(game, "menu-save-message"), Text(game, "menu-notice")), Is.EqualTo((false, "", Texts.Saved)));
            yield return Choose(game, 0);
            Assert.That((flow.Screen, Text(game, "save-message")), Is.EqualTo((FlowScreen.Edit, "")));
        }

        /// <summary>理由が長く、項目が最も多いときも、全ての画面の項目と確認の文が画面に収まる。</summary>
        [UnityTest]
        public IEnumerator EveryMenuFitsWithLongReasons()
        {
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var reason = new string('長', 400);

            // 3 課題とも保存できないまま結果まで進む
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            store.WriteFailure = reason;
            var pilot = new Pilot(flow, store);
            while (flow.Screen != FlowScreen.Result && !pilot.Done) { pilot.Step(); }
            yield return Settle(game);
            Assert.That((flow.Screen, flow.CurrentItems.Length), Is.EqualTo((FlowScreen.Result, 3)));
            AssertOnScreen(game);
            foreach (var (item, kind) in new[] { (1, ConfirmKind.Restart), (2, ConfirmKind.Leave) })
            {
                yield return Choose(game, item);
                Assert.That(flow.Confirming, Is.EqualTo(kind));
                Assert.That(Has(flow.ConfirmMessage, "課題 1・2・3"), Is.True, flow.ConfirmMessage);
                AssertOnScreen(game);
                AssertAllText(game, flow.ConfirmMessage);
                yield return Choose(game, 0);
            }

            // 読めない・壊れたセーブのあるタイトルと、一時停止・上書きの確認
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { ReadFailure = reason });
            yield return Settle(game);
            AssertOnScreen(game);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = Broken });
            yield return Settle(game);
            AssertOnScreen(game);
            yield return Choose(game, 2);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            AssertOnScreen(game);
            Tap(game, FlowKey.Back);
            yield return Choose(game, 1);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Edit));
            AssertPlayHud(game);
            Tap(game, FlowKey.Back);
            yield return Settle(game);
            Assert.That(game.Flow.CurrentItems.Length, Is.EqualTo(4));
            AssertOnScreen(game);
            yield return Choose(game, 1);
            Assert.That(game.Flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            AssertOnScreen(game);
            AssertAllText(game, game.Flow.ConfirmMessage);

            // 読めるセーブがある時の、新規開始の確認
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = Save(true, true, false) });
            yield return Choose(game, 1);
            Assert.That(game.Flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
            AssertOnScreen(game);
            AssertAllText(game, game.Flow.ConfirmMessage);
        }

        /// <summary>見本の機械を組んだセーブ。</summary>
        private static string Save(params bool[] cleared)
        {
            var machines = Enumerable.Range(0, cleared.Length).Select(SampleDesigns.For).ToArray();
            var next = Array.IndexOf(cleared, false);
            return SaveCodec.Encode(new ContraptionConfig(), machines, cleared, next < 0 ? cleared.Length - 1 : next, 600);
        }

        /// <summary>残り 1 課題のセーブから最後の課題を達成して、保存できた結果の画面にする（台本の時計で進める）。</summary>
        private static IEnumerator WriteResult(ContraptionGame game)
        {
            var flow = game.Flow;
            yield return Choose(game, 0);
            RunToGoal(game);
            while (flow.Screen == FlowScreen.Run) { flow.StepOneTick(); }
            yield return Settle(game);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Result, false)));
        }

        private static void RunToGoal(ContraptionGame game)
        {
            var flow = game.Flow;
            Tap(game, FlowKey.ToggleRun);
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, true, 90);
            for (var i = 0; i < 3000 && !flow.GoalPending; i++) { flow.StepOneTick(); }
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, false, 90);
            Assert.That(flow.GoalPending, Is.True);
        }

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Contraption");
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null);
        }

        /// <summary>台本の時計から実時間の入力に戻す。</summary>
        private static IEnumerator Live(ContraptionGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return null;
        }

        private static IEnumerator Settle(ContraptionGame game)
        {
            game.Render();
            yield return null;
            yield return null;
        }

        private static IEnumerator Ticks(ContraptionFlow flow, int count)
        {
            var until = flow.Tick + count;
            yield return WaitFor(() => flow.Tick >= until);
            Assert.That(flow.Tick, Is.GreaterThanOrEqualTo(until));
        }

        /// <summary>連打とみなされない間を空ける（実時間）。</summary>
        private static IEnumerator Quiet(ContraptionFlow flow) => Ticks(flow, ContraptionFlow.GuardTicks + 3);

        private static void Tap(ContraptionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Choose(ContraptionGame game, int item)
        {
            var flow = game.Flow;
            for (var i = 0; i <= ContraptionFlow.GuardTicks; i++) { flow.StepOneTick(); }
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, item);
            flow.StepOneTick();
            for (var i = 0; i <= ContraptionFlow.GuardTicks; i++) { flow.StepOneTick(); }
            yield return Settle(game);
        }

        private IEnumerator Click(Mouse mouse, Vector2 position, MouseButton button = MouseButton.Left)
        {
            _devices.Left(mouse, position, false);
            yield return null;
            if (button == MouseButton.Left) { _devices.Left(mouse, position, true); }
            else { InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(button)); }
            yield return null;
            _devices.Left(mouse, position, false);
            yield return null;
        }

        private static VisualElement Root(ContraptionGame game) => game.Hud.Items.panel.visualTree;

        private static List<Button> Buttons(ContraptionGame game) => game.Hud.Items.Query<Button>().ToList();

        private static string Text(ContraptionGame game, string name) => Root(game).Q<Label>(name).text;

        private static bool OnScreen(ContraptionGame game, Rect bound)
        {
            var screen = Root(game).worldBound;
            return bound.height > 10 && bound.xMin >= screen.xMin && bound.xMax <= screen.xMax &&
                bound.yMin >= screen.yMin && bound.yMax <= screen.yMax;
        }

        private static void AssertOnScreen(ContraptionGame game)
        {
            // バッチ実行の画面は 4:3 で縦に長いので、基準の 16:9（1280 × 720）の高さにも収まることを見る
            var card = game.Hud.Items.parent.worldBound;
            Assert.That(OnScreen(game, card), Is.True, $"{game.Flow.Screen} 札 {card}");
            AssertAllText(game, Text(game, "title"));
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

        /// <summary>遊ぶ画面の保存の知らせが、16:10 でも編集するマスの左に収まり、ほかの表示と重ならない。</summary>
        private static void AssertPlayHud(ContraptionGame game)
        {
            var root = Root(game);
            var message = root.Q<Label>("save-message");
            var bound = message.worldBound;
            Assert.That(OnScreen(game, bound), Is.True, bound.ToString());
            Assert.That(bound.xMax, Is.LessThanOrEqualTo(216f), "マスの左端（カメラの中心から 8 m、720 の高さに 16 m、幅 1152）");
            Assert.That(bound.yMax, Is.LessThanOrEqualTo(720f - 90f), "16:9 の高さで、下のパレットにかからない");
            Assert.That(root.Q("challenge").worldBound.Overlaps(bound), Is.False);
            AssertAllText(game, message.text);
        }

        /// <summary>本文の全ての行が、折り返しも含めて枠の中に描かれている。</summary>
        private static void AssertAllText(ContraptionGame game, string text)
        {
            var label = Root(game).Query<Label>().ToList().Find(x => Has(x.text, text));
            Assert.That(label, Is.Not.Null, text);
            var need = label.MeasureTextSize(label.text, label.contentRect.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
            Assert.That(label.contentRect.height + 1, Is.GreaterThanOrEqualTo(need.y), $"{label.contentRect} {need}");
            Assert.That(need.x, Is.LessThanOrEqualTo(label.contentRect.width + 1), $"{label.contentRect} {need}");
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
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, false, false) };
            var original = store.Content;
            var before = InputState.currentTime;
            yield return null;
            game.ReinitializeForCaptureOrTests(store);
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
            Assert.That(flow.Screen, Is.EqualTo(path == "valid" ? FlowScreen.Edit :
                path == "decision" ? FlowScreen.Confirm : FlowScreen.Title));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [UnityTest]
        public IEnumerator BoundaryMouse([Values("late", "focus", "duplicate", "valid")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, false, false) };
            var original = store.Content;
            var before = InputState.currentTime;
            yield return null;
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            yield return Choose(game, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            yield return Live(game);
            yield return Quiet(flow);

            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            game.OnApplicationFocus(false);
            var old = InputState.currentTime;
            yield return null;
            game.OnApplicationFocus(true);
            yield return Settle(game);
            yield return null;
            if (path == "duplicate") { game.OnApplicationFocus(true); }
            var point = game.Hud.ScreenCenterOfItem(1);
            var at = path == "focus" ? old : path == "late" ? before : InputState.currentTime;
            devices.Click(mouse, point, at);
            yield return Quiet(flow);
            if (path is "late" or "focus")
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                yield return Click(mouse, point);
                yield return Quiet(flow);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(store.Content, Is.EqualTo(original));
            Assert.That(store.Writes, Is.Zero);
        }

        [UnityTest]
        public IEnumerator BoundaryBeforeFirstDraw()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, false, false) };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, 1);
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
        public IEnumerator DeliveryControlMouse()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, false, false) };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, 1);
            flow.StepOneTick();
            yield return Settle(game);
            yield return Live(game);
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            var at = InputState.currentTime;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(at, Is.LessThan(flow.TimeOf(ContraptionFlow.GuardTicks - 1)));
            var original = store.Content;
            var yes = game.Hud.ScreenCenterOfItem(1);
            var no = game.Hud.ScreenCenterOfItem(0);
            Assert.That((game.Hud.MenuItemAt(yes), game.Hud.MenuItemAt(no)), Is.EqualTo((1, 0)));
            yield return Quiet(flow);
            devices.Left(mouse, yes, true, at);
            yield return null;
            Assert.That(mouse.leftButton.isPressed, Is.True);
            devices.Left(mouse, no, false);
            yield return Quiet(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That((store.Content, store.Writes), Is.EqualTo((original, 0)));

            // 解放位置は「やめる」。判断に使うのは押下イベントの位置。
            devices.Left(mouse, yes, true);
            yield return null;
            devices.Left(mouse, no, true);
            devices.Left(mouse, no, false);
            yield return Ticks(flow, 3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(mouse.position.ReadValue(), Is.EqualTo(no));
            Assert.That(mouse.leftButton.isPressed, Is.False);
            var cell = game.ScreenOfCell(10, 6);
            var early = InputState.currentTime;
            Assert.That(flow.Machine.At(10, 6), Is.EqualTo(Part.Empty));
            yield return Quiet(flow);
            devices.Click(mouse, cell, early);
            yield return Ticks(flow, 3);
            Assert.That(flow.Machine.At(10, 6), Is.EqualTo(Part.Empty));
            devices.Click(mouse, cell);
            yield return Ticks(flow, 3);
            Assert.That(flow.Machine.At(10, 6), Is.EqualTo(Part.Wood));
        }

        private bool _initial;
        private ContraptionGame _owner;
        private ContraptionGame _other;
        private int _changes;

        private void CountChanges() => _changes++;

        [UnityTest]
        public IEnumerator PressPositionLifetime([Values] bool initial)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = _owner = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, true, false) };
            game.ReinitializeForCaptureOrTests(store);
            yield return Choose(game, 1);
            var settings = InputSystem.settings;
            settings.disableRedundantEventsMerging = initial;
            _changes = 0;
            InputSystem.onSettingsChange += CountChanges;
            try
            {
                yield return Live(game);
                Assert.That(settings.disableRedundantEventsMerging, Is.True);
                game.Render();
                game.OnApplicationFocus(true);
                Assert.That(_changes, Is.EqualTo(initial ? 0 : 1));
                game.OnApplicationFocus(false);
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));
                game.OnApplicationFocus(true);
                Assert.That(settings.disableRedundantEventsMerging, Is.True);
                game.enabled = false;
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));
                game.enabled = true;
                Assert.That(settings.disableRedundantEventsMerging, Is.True);
                game.ReinitializeForCaptureOrTests(store);
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));
                Assert.That(_changes, Is.EqualTo(initial ? 0 : 6));

                yield return Choose(game, 1);
                yield return Live(game);
                yield return Quiet(game.Flow);
                yield return keys.Tap(Key.Escape);
                yield return Ticks(game.Flow, 3);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));

                game.ReinitializeForCaptureOrTests(store);
                yield return Choose(game, 1);
                yield return Live(game);
                Object.Destroy(game);
                yield return null;
                Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(initial));
            }
            finally { InputSystem.onSettingsChange -= CountChanges; }
        }

        [UnityTest]
        public IEnumerator ConcurrentConfirmations()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var settings = InputSystem.settings;
            settings.disableRedundantEventsMerging = false;
            var game = _owner = Object.FindAnyObjectByType<ContraptionGame>();
            var other = _other = Object.Instantiate(game);
            foreach (var owner in new[] { game, other })
            {
                owner.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = Save(true, true, false) });
                yield return Choose(owner, 1);
                yield return Live(owner);
            }

            game.enabled = false;
            Assert.That(settings.disableRedundantEventsMerging, Is.True);
            other.enabled = false;
            Assert.That(settings.disableRedundantEventsMerging, Is.False);
            game.enabled = true;
            yield return Quiet(game.Flow);

            // 外から統合を再開された場合に、不確かな押下で同意しない。
            settings.disableRedundantEventsMerging = false;
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            devices.Click(mouse, game.Hud.ScreenCenterOfItem(1));
            yield return Ticks(game.Flow, 5);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(settings.disableRedundantEventsMerging, Is.False);
            game.enabled = false;
            game.enabled = true;
            Assert.That(settings.disableRedundantEventsMerging, Is.True);
            yield return Load();
            Assert.That(settings.disableRedundantEventsMerging, Is.False);
        }

        private Mouse _observed;
        private readonly List<Vector2> _positions = new();

        private void ObserveMouse(InputEventPtr e, InputDevice device)
        {
            if (device != _observed || !e.IsA<StateEvent>()) { return; }
            var position = _observed.position.ReadValueFromEvent(e);
            var left = _observed.leftButton.ReadValueFromEvent(e);
            TestContext.WriteLine($"受信 {e.time} {position} {left}");
            if (left >= 0.5f) { _positions.Add(position); }
        }

        [UnityTest]
        public IEnumerator PressPosition([Values] bool sameUpdate, [Values] bool initial,
            [Values("noYes", "yesNo", "outYes", "yesOut", "yes", "no", "again", "moves")] string path)
        {
            InputSystem.settings.disableRedundantEventsMerging = initial;
            using var devices = _devices = new EventDevices();
            using var keys = new TestKeyboard();
            yield return Load();
            var game = _owner = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = Save(true, true, false) };
            var original = store.Content;
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            yield return Choose(game, 1);
            yield return Live(game);
            yield return Quiet(flow);

            var mouse = _observed = devices.AddMouse();
            var yes = game.Hud.ScreenCenterOfItem(1);
            var no = game.Hud.ScreenCenterOfItem(0);
            var outside = Vector2.one;
            Assert.That(game.Hud.MenuItemAt(outside), Is.LessThan(0));
            var approve = path is "yesNo" or "yesOut" or "yes";
            var start = approve ? yes : path == "outYes" ? outside : no;
            var end = path is "yesNo" or "no" ? no : path == "yesOut" ? outside : yes;
            void Send(Vector2 point, bool down)
            {
                TestContext.WriteLine($"登録 {point} {down}");
                devices.Left(mouse, point, down);
            }

            _positions.Clear();
            InputSystem.onEvent += ObserveMouse;
            try
            {
                Send(start, true);
                if (!sameUpdate) { yield return null; }
                if (path == "moves") { Send(outside, true); }
                if (end != start) { Send(end, true); }
                Send(end, false);
                if (path == "again") { devices.Click(mouse, yes); }
                yield return Ticks(flow, 5);
            }
            finally
            {
                InputSystem.onEvent -= ObserveMouse;
            }

            var screen = flow.Screen;
            Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(screen == FlowScreen.Confirm || initial));
            Assert.That(store.Writes, Is.Zero);
            if (screen == FlowScreen.Edit)
            {
                game.Manual = true;
                CompleteFirst(game);
            }

            game.ReinitializeForCaptureOrTests(store);
            yield return Choose(game, 0);
            TestContext.WriteLine($"画面 {screen} 保存 {store.Writes} 第2達成 {game.Flow.IsCleared(1)}");
            Assert.That(store.Writes, Is.EqualTo(approve ? 1 : 0));
            Assert.That(store.Content == original, Is.EqualTo(!approve));
            Assert.That(game.Flow.IsCleared(0), Is.True);
            Assert.That(game.Flow.IsCleared(1), Is.EqualTo(!approve));
            Assert.That(screen, Is.EqualTo(approve ? FlowScreen.Edit :
                path == "outYes" ? FlowScreen.Confirm : FlowScreen.Title));
            Assert.That(_positions.First(), Is.EqualTo(start));
        }

        private static void CompleteFirst(ContraptionGame game)
        {
            var flow = game.Flow;
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            var sample = SampleDesigns.For(flow.Challenge);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    var part = sample.At(x, y);
                    if (part == Part.Empty || flow.Machine.At(x, y) == part) { continue; }
                    flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, part);
                    flow.CellClick(flow.TimeOf(flow.Tick) + 0.002, x, y, false);
                    flow.StepOneTick();
                }
            }
            RunToGoal(game);
        }

        /// <summary>
        /// 処理落ちで Tick を飛ばす間の取消と方向（「やめる」への選び直し）を失って、後の決定・クリックが承認にならない。
        /// 画面を見て選び直した決定は 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator AStallDoesNotTurnACancelIntoAnApproval(
            [Values("new", "save")] string question,
            [Values("escape", "noClick", "direction", "olderClick", "redraw", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = question == "new" ? Save(true, false, false) : Broken };
            var original = store.Content;
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            if (question == "save")
            {
                yield return Choose(game, Array.IndexOf(flow.CurrentItems, Texts.NewRun));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
                Tap(game, FlowKey.Back);
            }

            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.Confirm;
            yield return Choose(game, Array.IndexOf(flow.CurrentItems, question == "new" ? Texts.NewRun : Texts.Save));
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((asking, question == "new" ? ConfirmKind.NewRun : ConfirmKind.Overwrite)));
            yield return Live(game);
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            if (path != "noClick")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return Ticks(flow, 4);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            var mouse = devices.AddMouse();
            var yes = game.Hud.ScreenCenterOfItem(1);
            var no = game.Hud.ScreenCenterOfItem(0);
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            var during = InputState.currentTime - 0.2;
            if (path == "escape") { devices.Stroke(a, during, Key.Escape); }
            if (path is "direction" or "olderClick" or "redraw") { devices.Stroke(a, during, Key.UpArrow); }
            if (path is not ("escape" or "noClick"))
            {
                yield return null;
                Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 1)), "方向は飛ばされた");
            }

            if (path != "noClick") { devices.Stroke(b, InputState.currentTime, Key.Enter); }
            if (path == "redraw")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                devices.Stroke(b, InputState.currentTime, Key.Enter);
            }

            if (path == "noClick") { devices.Click(mouse, no, during); }
            if (path is "noClick" or "olderClick") { devices.Click(mouse, yes, InputState.currentTime); }
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            yield return Ticks(flow, 4);
            if (path == "fresh")
            {
                AssertApproved();
                yield break;
            }

            Assert.That((store.Writes, store.Content), Is.EqualTo((0, original)));
            if (path is "escape" or "noClick")
            {
                Assert.That(flow.Screen, Is.EqualTo(from));
                yield break;
            }

            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 0)));
            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(flow, 4);
            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(flow, 4);
            AssertApproved();

            void AssertApproved()
            {
                Assert.That((flow.Screen, store.Writes), Is.EqualTo(question == "new" ? (FlowScreen.Edit, 0) : (FlowScreen.Paused, 1)));
            }
        }

        /// <summary>
        /// 失うもののある確認でフォーカスを失うと、選択は「やめる」へ戻り、復帰後の決定だけでは承認にならない（未適用の取消・方向は失われるため）。
        /// undrawn は描き直す前に届いた方向、beforeDraw は描き直す前の時刻を持ち、描き直した後に届いた方向。
        /// どちらも選び直しにならない。描き直した後に選び直した決定・新しいクリックは 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("new", "save")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "inside", "undrawn", "beforeDraw", "fresh", "freshClick")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            var store = new MemorySaveStore { Content = question == "new" ? Save(true, false, false) : Broken };
            var original = store.Content;
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            if (question == "save")
            {
                yield return Choose(game, Array.IndexOf(flow.CurrentItems, Texts.NewRun));
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
                Tap(game, FlowKey.Back);
            }

            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.Confirm;
            yield return Choose(game, Array.IndexOf(flow.CurrentItems, question == "new" ? Texts.NewRun : Texts.Save));
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((asking, question == "new" ? ConfirmKind.NewRun : ConfirmKind.Overwrite)));
            yield return Live(game);
            yield return Quiet(flow);
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var mouse = devices.AddMouse();
            var yesPoint = game.Hud.ScreenCenterOfItem(1);
            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(flow, 4);
            Assert.That(flow.Cursor, Is.EqualTo(1));

            if (path is "escape" or "sameUpdate" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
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

            yield return Ticks(flow, 4);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 0)));
            Assert.That((store.Writes, store.Content), Is.EqualTo((0, original)));
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return Ticks(flow, 4);
                    break;
                case "freshClick":
                    devices.Click(mouse, yesPoint, InputState.currentTime);
                    yield return Ticks(flow, 4);
                    AssertApproved();
                    yield break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return Ticks(flow, 4);
                    Assert.That(flow.Cursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(flow, 4);
            if (path == "fresh") { AssertApproved(); }
            else
            {
                Assert.That((flow.Screen, store.Writes, store.Content), Is.EqualTo((from, 0, original)));
            }

            void AssertApproved()
            {
                Assert.That((flow.Screen, store.Writes), Is.EqualTo(question == "new" ? (FlowScreen.Edit, 0) : (FlowScreen.Paused, 1)));
            }
        }
    }
}
