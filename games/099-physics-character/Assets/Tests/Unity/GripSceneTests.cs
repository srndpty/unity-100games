using System;
using System.Collections;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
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
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復・掴み Joint。</summary>
    public sealed class GripSceneTests
    {
        private const string Broken = "壊れた記録";

        private static readonly string _longReason =
            "The process cannot access the file 'C:\\Users\\" + new string('あ', 400) + "' because it is being used by another process.";

        private MemorySaveStore _firstStore;

        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp()
        {
            _firstStore = new MemorySaveStore();
            GripGame.UseStoreForTests(_firstStore);
        }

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

        [TearDown]
        public void TearDown()
        {
            StopObserving();
            _devices?.Dispose();
            GripGame.UseStoreForTests(null);
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            _firstStore.Content = Record(3600, 7);
            yield return Load();
            Assert.That(Find().FirstStore, Is.SameAs(_firstStore));
            Assert.That(Find().Flow.Clears, Is.EqualTo(7), "Awake の読み込みが差し替えた保存先に届く");
            if (Application.isBatchMode)
            {
                GripGame.UseStoreForTests(null);
                yield return Load();
                Assert.That(Find().FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(GripGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)GripGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "grip-climber-save.txt"))), "通常プレイは従来の場所");
        }

        /// <summary>UI のクリックから Flow までの実際の経路で、保存の項目の位置を続けて押す。</summary>
        [UnityTest]
        public IEnumerator RepeatedPointerClicksActOnce(
            [Values("再試行", "読み直し", "確認を開く", "確認をやめる", "つくりなおす")] string action,
            [Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = Broken };
            var screen = fromTitle ? FlowScreen.Title : FlowScreen.Result;
            if (action == "読み直し")
            {
                if (!fromTitle) { yield break; }
                store.Content = Record(3000, 7);
                store.ReadFailure = "ロック中";
                game.ReinitializeForCaptureOrTests(store);
                store.ReadFailure = null;
            }
            else
            {
                if (action == "再試行") { (store.Content, store.WriteFailure) = (Record(3000, 7), "書き込み不可"); }
                ShowUnsaved(game, store, fromTitle);
                store.WriteFailure = null;
            }

            yield return PlayForReal(game);
            var root = game.Hud.Root;
            if (action is "確認をやめる" or "つくりなおす")
            {
                Assert.That(PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center), Is.EqualTo(1));
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.RemakeConfirm);
                yield return Ticks(game, GripFlow.GuardTicks + 2);
            }

            var label = action switch
            {
                "再試行" => Texts.RetryItem,
                "読み直し" => Texts.RereadItem,
                "確認を開く" => Texts.RemakeItem,
                "確認をやめる" => "やめる",
                _ => "つくりなおす",
            };
            if (action == "確認を開く") { screen = FlowScreen.RemakeConfirm; }
            var point = Item(root, label).worldBound.center;
            Assert.That(PointerClick(root, point), Is.EqualTo(1));
            PointerClick(root, point);
            for (var click = 0; click < 8; click++)
            {
                yield return Ticks(game, 3);
                PointerClick(root, point);
                Assert.That(game.Flow.Screen, Is.EqualTo(screen), $"{click} 回目");
            }

            yield return Ticks(game, 2);
            Assert.That(game.Flow.Screen, Is.EqualTo(screen));
            Assert.That(store.Writes, Is.EqualTo(action is "再試行" or "つくりなおす" ? 1 : 0));
            var notice = root.Q<Label>("menu-notice").text;
            switch (action)
            {
                case "再試行":
                    Assert.That(game.Flow.Clears, Is.EqualTo(8));
                    Assert.That(notice, Is.EqualTo(Texts.Saved));
                    break;
                case "読み直し":
                    Assert.That(store.Content, Is.EqualTo(Record(3000, 7)));
                    Assert.That(root.Q<Label>("body").text, Is.EqualTo("ベスト 50.0秒／通算7回"));
                    Assert.That(notice, Is.EqualTo(Texts.ReadBack));
                    break;
                case "つくりなおす":
                    Assert.That(notice, Is.EqualTo(Texts.Saved));
                    break;
                default:
                    Assert.That(store.Content, Is.EqualTo(Broken));
                    break;
            }
        }

        /// <summary>カーソルだけが動いたときは、同じボタンのまま印だけを移す。項目が変わったら作り直す。</summary>
        [UnityTest]
        public IEnumerator MovingTheCursorKeepsTheButtons()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = "壊れた記録" });
            var (flow, hud) = (game.Flow, game.Hud);
            hud.Show(flow);
            var first = hud.Root.Q("items").Children().ToArray();
            Assert.That(first.Cast<Button>().Select(button => button.text), Is.EqualTo(flow.CurrentItems));
            for (var i = 0; i <= first.Length; i++)
            {
                Assert.That(hud.Root.Q("items").Children(), Is.EqualTo(first), $"{i} 回目");
                Assert.That(
                    first.Select(button => button.ClassListContains("cursor")),
                    Is.EqualTo(first.Select((_, index) => index == flow.Cursor)), $"{i} 回目");
                Tap(game, FlowKey.Down);
                hud.Show(flow);
            }

            // 作り直していないボタンのクリックは、今の項目に効く
            yield return PlayForReal(game);
            var remake = Array.IndexOf(flow.CurrentItems, Texts.RemakeItem);
            Assert.That(PointerClick(hud.Root, first[remake].worldBound.center), Is.EqualTo(1));
            yield return WaitFor(() => flow.Screen == FlowScreen.RemakeConfirm);
            yield return Ticks(game, 1);
            var second = hud.Root.Q("items").Children().ToArray();
            Assert.That(second.Cast<Button>().Select(button => button.text), Is.EqualTo(new[] { "やめる", "つくりなおす" }));
            Assert.That(second.Intersect(first), Is.Empty);
        }

        /// <summary>
        /// 描き直す前のボタンに遅れて届いたクリックは、連打を捨てる時間が過ぎた後でも、同じ位置の新しい項目に効かない（レビュー P3-2）。
        /// </summary>
        [UnityTest]
        public IEnumerator LateClickOnAnOldButtonDoesNothing([Values("再試行", "確認を開く", "確認を閉じる")] string action)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = Broken };
            if (action == "再試行") { (store.Content, store.WriteFailure) = (Record(3000, 7), "書き込み不可"); }
            ShowUnsaved(game, store, false);
            store.WriteFailure = null;
            var flow = game.Flow;
            if (action == "確認を閉じる") { Choose(flow, Texts.RemakeItem); }
            yield return PlayForReal(game);
            var root = game.Hud.Root;
            var old = Item(root, action switch { "再試行" => Texts.RetryItem, "確認を開く" => Texts.RemakeItem, _ => "つくりなおす" });
            var point = old.worldBound.center;

            // 同じフレームの中で、画面を描かずに Flow だけを進める
            Choose(flow, action switch { "再試行" => Texts.RetryItem, "確認を開く" => Texts.RemakeItem, _ => "やめる" });
            for (var i = 0; i < GripFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
            var before = (flow.Screen, store.Writes, string.Join("|", flow.CurrentItems));
            Assert.That(old.panel, Is.Not.Null, "古いボタンがまだ画面にある");
            Assert.That(PointerClick(root, point), Is.EqualTo(1));
            yield return Ticks(game, 3);
            Assert.That((flow.Screen, store.Writes, string.Join("|", flow.CurrentItems)), Is.EqualTo(before));

            // 描き直したボタンなら効く
            Assert.That(PointerClick(root, Item(root, flow.CurrentItems[0]).worldBound.center), Is.EqualTo(1));
            yield return Ticks(game, 3);
            Assert.That(flow.Screen, Is.Not.EqualTo(before.Screen));
        }

        private static void Choose(GripFlow flow, string label)
        {
            for (var i = 0; i < GripFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
            for (var i = 0; i < 10 && flow.CurrentItems[flow.Cursor] != label; i++) { Press(flow, FlowKey.Down); }
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(label));
            Press(flow, FlowKey.Confirm);
        }

        private static void Press(GripFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, 99);
            flow.Key(time, key, false, 99);
            flow.StepOneTick();
        }

        /// <summary>長い失敗理由でも、全ての項目と案内が画面に収まり、クリックで選べる。</summary>
        [UnityTest]
        public IEnumerator LongReasonsKeepEveryItemUsable([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = Broken, WriteFailure = _longReason };
            ShowUnsaved(game, store, fromTitle);
            yield return PlayForReal(game);
            var root = game.Hud.Root;
            foreach (var label in new[] { Texts.RemakeItem, "つくりなおす" })
            {
                AssertInside(root);
                Assert.That(PointerClick(root, Item(root, label).worldBound.center), Is.EqualTo(1));
                yield return Ticks(game, GripFlow.GuardTicks + 2);
            }

            var notice = root.Q<Label>("menu-notice");
            Assert.That(notice.text.Split('\n'), Has.Length.EqualTo(3), "未保存・書けない・読めない");
            var unwrapped = notice.MeasureTextSize(
                notice.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
            Assert.That(notice.worldBound.height, Is.GreaterThan(unwrapped.y + 10f), "長い理由は折り返して全て見せる");
            AssertInside(root);
            store.WriteFailure = null;
            Assert.That(PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center), Is.EqualTo(1));
            yield return Ticks(game, GripFlow.GuardTicks + 2);
            Assert.That(PointerClick(root, Item(root, "つくりなおす").worldBound.center), Is.EqualTo(1));
            yield return WaitFor(() => store.Writes == 1);
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        /// <summary>ロックした実ファイル（専用の一時フォルダ）を、実キーの長押しで 1 回だけ保存し直す。</summary>
        [UnityTest]
        public IEnumerator HeldEnterRetriesALockedFileOnce()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "g099-scene-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            using var keyboard = new TestKeyboard();
            try
            {
                var path = System.IO.Path.Combine(folder, "grip-climber-save.txt");
                System.IO.File.WriteAllText(path, Record(1, 9));
                yield return Load();
                var game = Find();
                using (new System.IO.FileStream(
                    path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                {
                    ShowUnsaved(game, new FileSaveStore(path, SaveCodec.MaxFileBytes), true);
                }

                yield return PlayForReal(game);
                for (var i = 1; i <= Texts.TitleItems.Length; i++)
                {
                    yield return keyboard.Tap(Key.DownArrow);
                    yield return WaitFor(() => game.Flow.Cursor == i);
                }

                Assert.That(game.Flow.CurrentItems[game.Flow.Cursor], Is.EqualTo(Texts.RetryItem));
                keyboard.Hold(Key.Enter);
                yield return WaitFor(() => !game.Flow.HasUnsaved);
                yield return Ticks(game, GripFlow.GuardTicks * 2);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title), "押したままでは次の項目が動かない");
                Assert.That(System.IO.File.ReadAllText(path), Is.EqualTo(Record(1, 10)));
                keyboard.Hold();
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "離して押し直せば始まる");
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>ゴールの保存で例外が出ても、結果画面へ移り、手を離し、例外はログに残る。</summary>
        [UnityTest]
        public IEnumerator StoreExceptionAtTheGoalStillFinishesTheRun()
        {
            yield return Load();
            var game = BeginLiveRun(new ProbeStore { WriteThrows = true, DeleteThrows = true });
            game.Flow.ObserveSwitch(true);
            game.Flow.ObserveSection(0);
            game.Flow.ObserveSection(1);
            Body("Box").position = new Vector3(26.8f, 9.6f, 1.1f);
            Attach(game, Hand.Left, "Box");
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
            Body("Body").position = new Vector3(26.8f, 10.05f, 0f); // 箱に引かれても中央より奥に残る
            var held = false;
            yield return WaitFor(() =>
            {
                if (game.Flow.Screen == FlowScreen.Result) { return true; }
                held = game.HasJoint(Hand.Left);
                return false;
            });
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(held, Is.True, "ゴールの直前まで掴んでいる");
            yield return null;
            yield return null;
            Assert.That(game.HasJoint(Hand.Left), Is.False);
            Assert.That(game.Flow.Clears, Is.EqualTo(1));
            Assert.That(game.Hud.Root.Q<Label>("menu-notice").text, Does.Contain("書く"));
            Item(game.Hud.Root, Texts.RetryItem);
        }

        private static string Record(int best, int clears) => SaveCodec.Encode(new GripConfig(), best, clears);

        private static void ShowUnsaved(GripGame game, ISaveStore store, bool fromTitle)
        {
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            for (var i = 0; i < 600 && !pilot.Done; i++) { pilot.Step(); }
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            if (fromTitle)
            {
                var flow = game.Flow;
                flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, Array.IndexOf(flow.CurrentItems, "タイトルへ"));
                flow.StepOneTick();
            }
        }

        /// <summary>台本ではなく、実際の時計と入力で進める状態にする。</summary>
        private static IEnumerator PlayForReal(GripGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return Ticks(game, 3);
        }

        private static IEnumerator Ticks(GripGame game, int count)
        {
            var until = game.Flow.Tick + count;
            yield return WaitFor(() => game.Flow.Tick >= until);
            Assert.That(game.Flow.Tick, Is.GreaterThanOrEqualTo(until), "時計が進む");
            yield return null;
            yield return null;
        }

        /// <summary>その位置にある要素へポインタの押下と解放を送り、clicked が呼ばれたボタンの数を返す。</summary>
        private static int PointerClick(VisualElement root, Vector2 position)
        {
            var target = root.panel.Pick(position);
            if (target == null) { return 0; }
            var clicked = 0;
            var button = target as Button ?? target.GetFirstAncestorOfType<Button>();
            void Count() => clicked++;
            if (button != null) { button.clicked += Count; }
            try
            {
                PointerEvents.Down(target, position);
                PointerEvents.Up(target, position);
            }
            finally
            {
                if (button != null) { button.clicked -= Count; }
            }
            return clicked;
        }

        private static Button Item(VisualElement root, string label)
        {
            var found = root.Q("items").Query<Button>().Where(button => button.text == label).First();
            Assert.That(found, Is.Not.Null, label);
            return found;
        }

        private static void AssertInside(VisualElement root)
        {
            var screen = root.worldBound;
            Assert.That(screen.height, Is.GreaterThan(100));
            root.Q("menu").Query<VisualElement>().ForEach(element =>
            {
                if (element is not (Button or Label) || element.worldBound.height <= 0) { return; }
                var bound = element.worldBound;
                Assert.That(bound.yMin, Is.GreaterThanOrEqualTo(screen.yMin - 0.5f), element.name);
                Assert.That(bound.yMax, Is.LessThanOrEqualTo(screen.yMax + 0.5f), element.name);
                Assert.That(bound.xMin, Is.GreaterThanOrEqualTo(screen.xMin - 0.5f), element.name);
                Assert.That(bound.xMax, Is.LessThanOrEqualTo(screen.xMax + 0.5f), element.name);
            });
            root.Q("items").Query<Button>().ForEach(button =>
                Assert.That(button.worldBound.height, Is.GreaterThan(30), "潰れていない"));
        }

        [UnityTest]
        public IEnumerator PilotCompletesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(600), "操縦が長すぎる");
                pilot.Step();
            }

            game.Render();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement hud = null;
            panel.RegisterUIReloadCallback((_, element, _) => hud = element);
            yield return WaitFor(() => hud != null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(
                hud.Q<Label>("body").text,
                Is.EqualTo(string.Join(
                    "\n",
                    Texts.ResultLines(
                        game.Flow.Session.ElapsedTicks,
                        game.Flow.BestTicks,
                        game.Flow.Clears))));
        }

        [UnityTest]
        public IEnumerator RealKeyboardInput()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find(manual: false);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "Enter で開始");
        }

        [UnityTest]
        public IEnumerator RecordSurvivesReload()
        {
            yield return Load();
            var store = new MemorySaveStore();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(store.Content, Is.Not.Null, "クリア後に記録が保存される");
            game.ReinitializeForCaptureOrTests(store);
            Assert.That(game.Flow.Clears, Is.EqualTo(1), "クリア回数が読み戻る");
        }

        [UnityTest]
        public IEnumerator GripCreatesAndReleasesJoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var target = GameObject.Find("Box").GetComponent<GripTarget>();
            Assert.That(target, Is.Not.Null, "掴める対象がある");
            // 手を対象の近くへ寄せてから掴む。
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            hand.position = target.transform.position + Vector3.up * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, target), Is.True);
            Assert.That(game.HasJoint(Hand.Left), Is.True, "Joint が結ばれる");
            game.ReleaseHand(Hand.Left);
            yield return null;
            Assert.That(game.HasJoint(Hand.Left), Is.False, "離すと Joint 解放");
        }

        [UnityTest]
        public IEnumerator DestroyedTargetReleasesJoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var target = GameObject.Find("Grip 0-1").GetComponent<GripTarget>();
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            hand.position = target.transform.position + Vector3.up * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, target), Is.True);
            Object.Destroy(target.gameObject);

            yield return WaitFor(() => !game.HasJoint(Hand.Left));
            Assert.That(game.HasJoint(Hand.Left), Is.False);
            Assert.That(game.Flow.Session.StateOf(Hand.Left), Is.EqualTo(GripState.Free));
        }

        [UnityTest]
        public IEnumerator RunawayBodyReturnsToCheckpoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var body = GameObject.Find("Body").GetComponent<Rigidbody>();
            body.position = Vector3.down * 100f;

            yield return WaitFor(() => game.Flow.Session.Resets == 1);
            Assert.That(game.Flow.Session.Resets, Is.EqualTo(1));
            Assert.That(Vector3.Distance(body.position, new Vector3(-6, 2, 0)), Is.LessThan(0.3f));
        }

        [UnityTest]
        public IEnumerator FixedWallGripLiftsTheBody()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            Tap(game, FlowKey.Confirm);
            var body = GameObject.Find("Body").GetComponent<Rigidbody>();
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            var grip = GameObject.Find("Grip 1-1").GetComponent<GripTarget>();
            body.position = new Vector3(20.3f, 1.05f, 0);
            hand.position = grip.transform.position + Vector3.back * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, grip), Is.True);
            game.Manual = false;
            game.OnApplicationFocus(true);

            yield return WaitFor(() => body.position.y >= 2.4f || !game.HasJoint(Hand.Left));
            Assert.That(game.HasJoint(Hand.Left), Is.True,
                $"画面 {game.Flow.Screen}、胴体 {body.position}、手 {hand.position}");
            Assert.That(body.position.y, Is.GreaterThanOrEqualTo(2.4f),
                $"画面 {game.Flow.Screen}、手 {hand.position}");
        }

        [UnityTest]
        public IEnumerator AudioResetReplacesGeneratedTone()
        {
            yield return Load();
            var game = Find();
            var previous = game.Tone;
            game.OnAudioConfigurationChanged(true);
            yield return WaitFor(() => game.Tone != previous);
            yield return null;
            Assert.That(previous == null, Is.True);
            Assert.That(game.Tone, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator PausePreservesBodyPositionDuringClimb()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            body.position = new Vector3(20.4f, 3.5f, 0f);
            Attach(game, Hand.Left, "Grip 2-1");
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            var position = body.position;
            var velocity = body.linearVelocity;
            var elapsed = game.Flow.Session.ElapsedTicks;

            yield return new WaitForSecondsRealtime(0.2f);

            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Vector3.Distance(body.position, position), Is.LessThan(0.001f));
            Assert.That(body.linearVelocity, Is.EqualTo(velocity));
            Assert.That(game.Flow.Session.ElapsedTicks, Is.EqualTo(elapsed));
            Assert.That(game.HasJoint(Hand.Left), Is.True);
            yield return SceneManager.LoadSceneAsync("GripClimber");
            Assert.That(Time.timeScale, Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator PausePreservesCarriedBoxAndReconcilesReleasedButton()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = BeginLiveRun();
                var box = Body("Box");
                Body("Body").position = new Vector3(-4f, 1f, 0);
                box.position = new Vector3(-3f, 1.6f, 0);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left)
                    .WithButton(MouseButton.Right));
                yield return null;
                Attach(game, Hand.Left, "Box");
                Attach(game, Hand.Right, "Box");
                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
                var position = box.position;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));

                yield return new WaitForSecondsRealtime(0.2f);

                Assert.That(Vector3.Distance(box.position, position), Is.LessThan(0.001f));
                Assert.That(game.HasJoint(Hand.Left), Is.True);
                Assert.That(game.HasJoint(Hand.Right), Is.True);
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
                Assert.That(game.HasJoint(Hand.Left), Is.False);
                Assert.That(game.HasJoint(Hand.Right), Is.True);
                Assert.That(Time.timeScale, Is.EqualTo(1f));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator FocusLossDoesNotDropClimber()
        {
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            body.position = new Vector3(20.4f, 3.5f, 0f);
            Attach(game, Hand.Left, "Grip 2-1");
            var position = body.position;
            game.OnApplicationFocus(false);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Vector3.Distance(body.position, position), Is.LessThan(0.001f));
            Assert.That(game.HasJoint(Hand.Left), Is.True);
            game.OnApplicationFocus(true);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [UnityTest]
        public IEnumerator JumpCannotRepeatUntilLanding()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            BeginLiveRun();
            var body = Body("Body");
            yield return null;
            yield return null;
            yield return WaitFor(() => body.position.y < 1.01f && Mathf.Abs(body.linearVelocity.y) < 0.1f);
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => body.linearVelocity.y > 1f);
            Assert.That(body.linearVelocity.y, Is.GreaterThan(1f));
            for (var i = 0; i < 4; i++)
            {
                yield return keyboard.Tap(Key.Space);
                yield return new WaitForFixedUpdate();
                Assert.That(body.position.y, Is.LessThan(1.24f));
                Assert.That(body.linearVelocity.y, Is.LessThan(2.1f));
            }

            yield return WaitFor(() => body.position.y < 1.01f && Mathf.Abs(body.linearVelocity.y) < 0.1f);
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => body.linearVelocity.y > 1f);
            Assert.That(body.linearVelocity.y, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator GoalRequiresLandingOnTopAndRecordsOnce()
        {
            yield return Load();
            var game = BeginLiveRun();
            game.Flow.ObserveSwitch(true);
            game.Flow.ObserveSection(0);
            game.Flow.ObserveSection(1);
            var body = Body("Body");
            body.position = new Vector3(26f, 9.3f, 4.25f);
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "側面では達成しない");

            body.position = new Vector3(26f, 10.05f, 0f);
            body.linearVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "5 cm の空中では達成しない");
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Result);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Clears, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FallingBoxReleasesOnlyItsOwnGripAndDoesNotLaunchTheHand()
        {
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            var box = Body("Box");
            var spawn = box.position;
            var wallTarget = GameObject.Find("Grip 0-1").GetComponent<GripTarget>();
            // 箱の落下時にも別の固定取っ手を掴める境界状態を作る。
            wallTarget.transform.position = new Vector3(18f, -9.1f, 0f);
            body.position = new Vector3(18f, -9.1f, 0f);
            box.position = new Vector3(18f, -10.2f, 0f);
            Attach(game, Hand.Left, "Box");
            Attach(game, Hand.Right, "Grip 0-1");

            yield return WaitFor(() => Vector3.Distance(box.position, spawn) < 0.1f);

            Assert.That(game.HasJoint(Hand.Left), Is.False);
            Assert.That(game.HasJoint(Hand.Right), Is.True);
            Assert.That(Vector3.Distance(box.position, spawn), Is.LessThan(0.1f));
            Assert.That(Body("LeftHand").linearVelocity.magnitude, Is.LessThan(10f));
        }

        [UnityTest]
        public IEnumerator CheckpointRequiresHeldMovementKeysToBeReleased(
            [Values(false, true)] bool automatic)
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            yield return null;
            yield return null;
            keyboard.Hold(Key.W, Key.D);
            yield return WaitFor(() => body.position.x > -5.8f);
            Assert.That(body.position.x, Is.GreaterThan(-5.8f));
            if (automatic)
            {
                body.position = Vector3.down * 100f;
            }
            else
            {
                keyboard.Hold(Key.W, Key.D, Key.R);
            }

            yield return WaitFor(() => body.position.x <= -5.99f);
            Assert.That(automatic ? game.Flow.Session.Resets : 0, Is.EqualTo(automatic ? 1 : 0));
            keyboard.Hold(Key.W, Key.D);
            yield return new WaitForSecondsRealtime(0.35f);
            Assert.That(body.position.x, Is.EqualTo(-6f).Within(0.05f));
            Assert.That(body.position.z, Is.EqualTo(0f).Within(0.05f));

            keyboard.Hold(Key.D);
            yield return null;
            yield return null;
            keyboard.Hold(Key.W, Key.D);
            yield return WaitFor(() => body.position.x > -5.8f);
            Assert.That(body.position.x, Is.GreaterThan(-5.8f));
            Assert.That(body.position.z, Is.EqualTo(0f).Within(0.05f), "D は離すまで無効");
        }

        [UnityTest]
        public IEnumerator KeyboardAndMouseCompleteThePhysicalCourse()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find();
                var store = new MemorySaveStore();
                game.ReinitializeForCaptureOrTests(store);
                game.Flow.Start(InputState.currentTime);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));

                SendMouse(mouse, left: true, right: true);
                keyboard.Hold(Key.W);
                yield return WaitFor(() => game.Flow.Session.DoorOpen);
                Assert.That(game.Flow.Session.DoorOpen, Is.True,
                    $"箱 {Body("Box").position}、胴体 {Body("Body").position}、" +
                    $"左 {game.Flow.Session.TargetOf(Hand.Left)}、右 {game.Flow.Session.TargetOf(Hand.Right)}、" +
                    $"W {Keyboard.current.wKey.isPressed}、画面 {game.Flow.Screen}");
                SendMouse(mouse);
                var body = Body("Body");
                keyboard.Hold(Key.D);
                yield return WaitFor(() => body.position.z <= -1.9f);
                Assert.That(body.position.z, Is.LessThanOrEqualTo(-1.9f));
                keyboard.Hold(Key.W);
                yield return WaitFor(() => body.position.x >= 17.8f);
                keyboard.Hold(Key.A);
                yield return WaitFor(() => body.position.z >= -0.9f);
                keyboard.Hold(Key.W);
                yield return WaitFor(() => body.position.x >= 19.8f);
                Assert.That(game.Flow.Session.Section, Is.EqualTo(1));

                SendMouse(mouse, left: true);
                yield return WaitFor(() => body.position.x >= 20.5f || game.HasJoint(Hand.Left));
                keyboard.Hold();
                yield return WaitFor(() => game.Flow.Session.TargetOf(Hand.Left) >= 10);
                Assert.That(game.Flow.Session.TargetOf(Hand.Left), Is.GreaterThanOrEqualTo(10),
                    $"胴体 {Body("Body").position}、手 {Body("LeftHand").position}");
                SendMouse(mouse, left: true, pitchDelta: 500f);
                var holding = Hand.Left;
                for (var row = 1; row < 8; row++)
                {
                    var hand = holding == Hand.Left ? Hand.Right : Hand.Left;
                    SendMouse(mouse, left: true, right: true);
                    var minimumTarget = 10 + (row * 3);
                    yield return WaitFor(() => game.Flow.Session.TargetOf(hand) >= minimumTarget);
                    Assert.That(game.Flow.Session.TargetOf(hand), Is.GreaterThanOrEqualTo(minimumTarget),
                        $"段 {row}、胴体 {body.position}、手 {Body(hand == Hand.Left ? "LeftHand" : "RightHand").position}");
                    holding = hand;
                    SendMouse(mouse, left: holding == Hand.Left, right: holding == Hand.Right);
                    var height = 1.35f + (row * 1.3f);
                    yield return WaitFor(() => body.position.y >= height);
                    Assert.That(body.position.y, Is.GreaterThanOrEqualTo(height), $"段 {row}");
                    // 次の押下を別の Input System 更新に送る。
                    yield return null;
                }

                keyboard.Hold(Key.W);
                yield return WaitFor(() => game.Flow.Session.Section >= 2);
                Assert.That(game.Flow.Session.Section, Is.EqualTo(2), $"乗り移り {body.position}");
                SendMouse(mouse);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Result);
                keyboard.Hold();
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result), $"ゴール {body.position}");
                var record = new GripFlow(game.Settings.Rules, game.Settings.Flow, store);
                Assert.That(record.Clears, Is.EqualTo(1));
                Assert.That(record.BestTicks, Is.GreaterThan(0));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        private static void SendMouse(Mouse mouse, bool left = false, bool right = false, float pitchDelta = 0f)
        {
            var state = new MouseState { delta = new Vector2(0f, pitchDelta) };
            if (left)
            {
                state = state.WithButton(MouseButton.Left);
            }

            if (right)
            {
                state = state.WithButton(MouseButton.Right);
            }

            InputSystem.QueueStateEvent(mouse, state);
        }

        private static GripGame BeginLiveRun(ISaveStore store = null)
        {
            var game = Find();
            game.ReinitializeForCaptureOrTests(store ?? new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            Tap(game, FlowKey.Confirm);
            game.Manual = false;
            game.OnApplicationFocus(true);
            return game;
        }

        private static Rigidbody Body(string name) => GameObject.Find(name).GetComponent<Rigidbody>();

        private static void Attach(GripGame game, Hand hand, string objectName)
        {
            var target = GameObject.Find(objectName).GetComponent<GripTarget>();
            var position = target.TryGetComponent<Rigidbody>(out var rigidbody)
                ? rigidbody.position
                : target.transform.position;
            var handBody = Body(hand == Hand.Left ? "LeftHand" : "RightHand");
            handBody.position = position + Vector3.forward * (hand == Hand.Left ? 0.65f : -0.65f);
            Physics.SyncTransforms();
            Assert.That(game.TryGrip(hand, target), Is.True);
        }

        private static void Tap(GripGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("GripClimber");
            var game = Object.FindAnyObjectByType<GripGame>();
            Assert.That(game, Is.Not.Null, "GripClimber シーン（GripSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static GripGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<GripGame>();
            game.Manual = manual;
            return game;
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
        public IEnumerator BoundaryPointer([Values("submit", "cancel", "focus", "late", "mixed", "other", "again", "normal", "duplicate", "reopen", "disable", "disabled", "guard")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var store = _firstStore;
            var flow = game.Flow;
            var old = InputState.currentTime;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var yes = Item(game.Hud.Root, "つくりなおす");
            if (path != "guard") { yield return new WaitForSecondsRealtime(1.1f); }
            var original = store.Content;
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            if (path is "late" or "mixed")
            {
                devices.Click(mouse, Vector2.zero, old);
                if (path == "mixed") { devices.Click(mouse, Vector2.zero); }

                yield return null;
            }

            var point = yes.worldBound.center;
            if (path == "submit")
            {
                PointerEvents.Submit(yes);
            }
            else
            {
                if (path == "disabled") { game.enabled = false; }
                PointerEvents.Down(yes, point);
                if (path == "disable")
                {
                    game.enabled = false;
                    game.enabled = true;
                }

                if (path == "cancel")
                {
                    PointerEvents.Cancel(yes);
                }

                if (path == "focus")
                {
                    game.OnApplicationFocus(false);
                    game.OnApplicationFocus(true);
                    yield return null;
                    yield return null;
                    yield return null;
                }

                if (path == "guard") { yield return new WaitForSecondsRealtime(1.1f); }
                if (path == "duplicate") { game.OnApplicationFocus(true); }
                if (path == "reopen")
                {
                    Press(flow, FlowKey.Back);
                    Choose(flow, Texts.RemakeItem);
                    game.Render();
                }

                if (path == "other")
                {
                    var no = Item(game.Hud.Root, "やめる");
                    PointerEvents.Down(no, no.worldBound.center);
                }

                PointerEvents.Up(yes, point);
                game.enabled = true;
                if (path == "again")
                {
                    PointerEvents.Submit(yes);
                }
            }

            yield return new WaitForSecondsRealtime(0.15f);
            if (path is "normal" or "again" or "duplicate")
            {
                Assert.That(store.Writes, Is.EqualTo(1));
            }
            else
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                Assert.That(store.Content, Is.EqualTo(original));
                Assert.That(store.Writes, Is.Zero);

                if (path is "late" or "disable" or "disabled")
                {
                    // 消費した旧押下を、次の UI 直接操作の発生時刻に再利用しない。
                    Assert.That(PointerClick(game.Hud.Root, yes.worldBound.center), Is.EqualTo(1));
                    yield return Ticks(game, 5);
                    Assert.That(store.Writes, Is.EqualTo(1));
                }
            }
        }
        [UnityTest]
        public IEnumerator BoundaryKeyboard([Values(false, true)] bool oldDirection,
            [Values(false, true)] bool oldDecision)
        {
            _firstStore.Content = Broken;
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var old = InputState.currentTime;
            yield return null;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 40);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            using var devices = _devices = new EventDevices();
            var direction = devices.AddKeyboard();
            var decision = devices.AddKeyboard();
            devices.Keys(direction, oldDirection ? old : InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            var cursor = flow.Cursor;
            devices.Keys(direction, -1);
            yield return Ticks(game, 2);
            devices.Keys(decision, oldDecision ? old : InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            var remake = !oldDirection && !oldDecision;
            Assert.That(_firstStore.Writes, Is.EqualTo(remake ? 1 : 0));
            Assert.That(cursor, Is.EqualTo(oldDirection ? 0 : 1));
            Assert.That(flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            if (!remake) { Assert.That(_firstStore.Content, Is.EqualTo(Broken)); }
        }

        [UnityTest]
        public IEnumerator BoundaryFirstDisplayAndRestore([Values] bool restore)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            // App の境界と同時、HUD の初回反映より前の押下を観測する。
            var old = InputState.currentTime;
            yield return null;
            Choose(flow, Texts.RemakeItem);
            flow.Start(old);
            game.Render();
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return Ticks(game, 4);
            if (restore)
            {
                game.OnApplicationFocus(false);
                yield return null;
                old = InputState.currentTime;
                yield return null;
                game.OnApplicationFocus(true);
                yield return Ticks(game, 4);
            }

            using var devices = _devices = new EventDevices();
            var delayed = devices.AddKeyboard();
            devices.Keys(delayed, old, Key.DownArrow);
            yield return Ticks(game, 4);
            Assert.That(flow.Cursor, Is.Zero);
            devices.Keys(delayed, -1);
            yield return Ticks(game, 2);
            devices.Keys(delayed, -1, Key.S);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Assert.That(_firstStore.Writes, Is.Zero);
        }
        [UnityTest]
        public IEnumerator AnswerCompletionOrder([Values("manual", "automatic", "split", "valid", "guard", "reopen", "afterClick")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var store = _firstStore;
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var yes = Item(game.Hud.Root, "つくりなおす");
            if (path != "guard") { yield return new WaitForSecondsRealtime(1.1f); }
            var original = store.Content;
            var point = yes.worldBound.center;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            // 最初のフレームから短押しを観測できるよう、事前に状態を照会する。
            Assert.That(keyboard.escapeKey.wasPressedThisFrame, Is.False);
            try
            {
                _pointer = new PointerTrace(yes);
                _escape = new KeyTrace(Key.Escape, keyboard);
                PointerEvents.Down(yes, point);
                yield return null;
                var cancel = path is "manual" or "automatic" or "split" or "reopen";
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
                        if (path is "split" or "reopen") { game.SendMessage("Update"); }
                        if (path is "split" or "reopen") { yield return new WaitForSecondsRealtime(.72f); }
                        if (path == "reopen")
                        {
                            Choose(flow, Texts.RemakeItem);
                            game.Render();
                            yield return new WaitForSecondsRealtime(.72f);
                        }
                        if (_escape.Presses != 0) { PointerEvents.Up(yes, point); }
                        if (path == "manual") { game.SendMessage("Update"); }
                    }
                }
                else
                {
                    if (path == "guard") { yield return new WaitForSecondsRealtime(.72f); }
                    PointerEvents.Up(yes, point);
                    if (path == "afterClick")
                    {
                        events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                        InputSystem.Update();
                        game.SendMessage("Update");
                    }
                }

                yield return new WaitForSecondsRealtime(.72f);
                Assert.That(_pointer.Downs, Is.EqualTo(1));
                Assert.That(_escape.Presses, Is.EqualTo(cancel || path == "afterClick" ? 1 : 0));
                Assert.That(_escape.Releases, Is.EqualTo(_escape.Presses));
                // 取消の描画後には旧ボタンがパネルから外れ、Up 自体が届かない。
                Assert.That(_pointer.Ups, Is.EqualTo(path is "split" or "reopen" ? 0 : 1));
                Assert.That(_pointer.Clicks, Is.EqualTo(_pointer.Ups));
                Assert.That(flow.Screen, Is.EqualTo(path is "guard" or "reopen" ? FlowScreen.RemakeConfirm : FlowScreen.Title));
                Assert.That(store.Writes, Is.EqualTo(path is "valid" or "afterClick" ? 1 : 0));
                Assert.That(store.Content == original, Is.EqualTo(path is not ("valid" or "afterClick")));
                Assert.That(flow.HasUnsaved, Is.False);
            }
            finally
            {
                StopObserving();
            }
        }

        [UnityTest]
        public IEnumerator AnswerEscDelivery(
            [Values("mixed", "switch", "cold", "immediate", "around", "twice", "held", "disconnect", "old", "fresh")] string path,
            [Values] bool click)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var old = InputState.currentTime;
            yield return null;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
            var yes = Item(game.Hud.Root, "つくりなおす");
            var point = yes.worldBound.center;
            try
            {
                _pointer = new PointerTrace(yes);
                _escape = new KeyTrace(Key.Escape, keyboard);
                if (path is not ("cold" or "immediate")) { Assert.That(keyboard.escapeKey.wasPressedThisFrame, Is.False); }
                PointerEvents.Down(yes, point);
                if (path != "immediate") { yield return null; }
                var now = InputState.currentTime;
                if (path is "mixed" or "old") { events.Stroke(keyboard, old, Key.Escape); }
                if (path == "twice") { events.Stroke(keyboard, now, Key.Escape); }
                if (path is "held" or "disconnect") { events.Keys(keyboard, now, Key.Escape); }
                else if (path != "old") { events.Stroke(keyboard, now, Key.Escape); }

                var other = path is "switch" or "held" ? events.AddKeyboard() : null;
                if (other != null) { events.Keys(other, now, Key.A); }
                InputSystem.Update();
                if (other != null) { Assert.That(Keyboard.current, Is.SameAs(other)); }
                if (path == "disconnect") { InputSystem.RemoveDevice(keyboard); }
                if (click) { PointerEvents.Up(yes, point); }
                if (path == "around")
                {
                    events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                    InputSystem.Update();
                }

                game.SendMessage("Update");
                yield return Ticks(game, 3);
                if (path == "held")
                {
                    events.Keys(keyboard, InputState.currentTime);
                    yield return Ticks(game, 2);
                }

                Assert.That(_pointer.Downs, Is.EqualTo(1));
                Assert.That(_pointer.Ups, Is.EqualTo(click ? 1 : 0));
                Assert.That(_pointer.Clicks, Is.EqualTo(_pointer.Ups));
                Assert.That(_escape.Presses, Is.EqualTo(path is "mixed" or "twice" or "around" ? 2 : 1));
                Assert.That(_escape.Releases, Is.EqualTo(path == "disconnect" ? 0 : _escape.Presses));
                Assert.That(_firstStore.Writes, Is.EqualTo(path == "old" && click ? 1 : 0));
                Assert.That(_firstStore.Content == Broken, Is.EqualTo(path != "old" || !click));
                Assert.That(flow.HasUnsaved, Is.False);
                Assert.That(flow.Screen, Is.EqualTo(path == "old" && !click
                    ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            }
            finally
            {
                StopObserving();
                if (!click && yes.panel != null) { PointerEvents.Cancel(yes); }
            }
        }

        [UnityTest]
        public IEnumerator AnswerKeyOrder(
            [Values(Key.UpArrow, Key.W, Key.DownArrow, Key.S, Key.Enter)] Key key,
            [Values("mixed", "switch", "cold")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var old = InputState.currentTime;
            yield return null;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            using var events = _devices = new EventDevices();
            var control = events.AddKeyboard();
            Assert.That(control.enterKey.wasPressedThisFrame, Is.False);
            Assert.That(control.downArrowKey.wasPressedThisFrame, Is.False);
            events.Stroke(control, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var keyboard = events.AddKeyboard();
            var now = InputState.currentTime;
            if (path != "cold") { Assert.That(keyboard[key].wasPressedThisFrame, Is.False); }
            if (path == "mixed") { events.Stroke(keyboard, old, key); }
            events.Stroke(keyboard, now, key);
            if (path == "switch") { events.Keys(control, now, Key.A); }
            InputSystem.Update();
            game.SendMessage("Update");
            yield return Ticks(game, 3);
            if (key != Key.Enter)
            {
                events.Stroke(control, InputState.currentTime, Key.Enter);
                yield return Ticks(game, 3);
            }

            Assert.That(_firstStore.Writes, Is.EqualTo(key == Key.Enter ? 1 : 0));
            Assert.That(_firstStore.Content == Broken, Is.EqualTo(key != Key.Enter));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator AnswerPhysicalKeys([Values("repeat", "second", "reconnect", "focus", "disable",
            "transition", "duplicate", "release", "order", "old")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var old = InputState.currentTime;
            yield return null;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var now = InputState.currentTime;
            if (path is "focus" or "disable")
            {
                events.Stroke(a, now, Key.DownArrow);
                events.Stroke(a, now, Key.Enter);
                InputSystem.Update();
                if (path == "focus")
                {
                    game.OnApplicationFocus(false);
                    game.OnApplicationFocus(true);
                }
                else
                {
                    game.enabled = false;
                    game.enabled = true;
                }

                yield return Ticks(game, 4);
                Assert.That(_firstStore.Writes, Is.Zero);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                Assert.That(flow.Cursor, Is.Zero);
            }
            else if (path == "order")
            {
                events.Stroke(a, now, Key.Escape);
                events.Stroke(b, now, Key.DownArrow);
                events.Stroke(b, now, Key.Enter);
                InputSystem.Update();
                game.SendMessage("Update");
                yield return Ticks(game, 3);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(_firstStore.Writes, Is.Zero);
                yield break;
            }
            else if (path == "old")
            {
                events.Stroke(a, old, Key.DownArrow);
                events.Stroke(a, old, Key.Enter);
                yield return Ticks(game, 3);
                Assert.That(flow.Cursor, Is.Zero);
                Assert.That(_firstStore.Writes, Is.Zero);
            }
            else
            {
                events.Keys(a, now, Key.DownArrow);
                if (path == "duplicate") { events.Keys(a, now, Key.DownArrow); }
                if (path == "repeat")
                {
                    events.Keys(a, now);
                    events.Keys(a, now, Key.DownArrow);
                }
                if (path == "second") { events.Keys(b, now, Key.DownArrow); }
                InputSystem.Update();
                game.SendMessage("Update");
                yield return Ticks(game, 3);
                Assert.That(flow.Cursor, Is.EqualTo(path is "repeat" or "second" ? 0 : 1));
                if (path == "transition")
                {
                    events.Stroke(b, InputState.currentTime, Key.Escape);
                    yield return Ticks(game, 3);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                    events.Keys(a, InputState.currentTime);
                    yield return Ticks(game, 3);
                    Choose(flow, Texts.RemakeItem);
                    game.Render();
                    yield return Ticks(game, 32);
                }
                else
                {
                    if (path == "reconnect")
                    {
                        InputSystem.RemoveDevice(a);
                        InputSystem.AddDevice(a);
                    }
                    else
                    {
                        events.Keys(a, InputState.currentTime);
                        events.Keys(b, InputState.currentTime);
                    }

                    yield return Ticks(game, 3);
                    if (flow.Cursor != 0)
                    {
                        events.Stroke(b, InputState.currentTime, Key.UpArrow);
                        yield return Ticks(game, 3);
                    }
                }
            }

            Assert.That(flow.Cursor, Is.Zero);
            events.Stroke(a, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            events.Stroke(a, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 3);
            Assert.That(_firstStore.Writes, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AnswerQueueKeepsEachEdgeOnce()
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            // 適用後は重複した押下が保持判定で隠れるため、Advance 直前の登録列も照合する。
            var queue = (IList)flow.GetType().GetField("_queue",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(flow);
            events.Stroke(a, InputState.currentTime - 5, Key.Escape);
            InputSystem.Update();
            Assert.That(queue.Count, Is.Zero);
            var now = InputState.currentTime;
            events.Keys(a, now, Key.DownArrow);
            events.Keys(a, now, Key.DownArrow);
            events.Keys(b, now, Key.DownArrow);
            events.Keys(a, now);
            events.Keys(b, now);
            InputSystem.Update();
            Assert.That(queue.Count, Is.EqualTo(4));
            var type = queue[0].GetType();
            var source = type.GetField("Source");
            Assert.That(source.GetValue(queue[0]), Is.Not.EqualTo(source.GetValue(queue[1])));
            for (var i = 0; i < queue.Count; i++)
            {
                Assert.That(type.GetField("Down").GetValue(queue[i]), Is.EqualTo(i < 2));
                Assert.That(type.GetField("Time").GetValue(queue[i]), Is.EqualTo(now).Within(.00001));
                Assert.That(source.GetValue(queue[i]), Is.EqualTo(source.GetValue(queue[i % 2])));
            }

            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.Zero);
        }

        [UnityTest]
        public IEnumerator AnswerPendingRecovery()
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new ProbeStore(Broken);
            ShowUnsaved(game, store, false);
            var flow = game.Flow;
            Assert.That(flow.HasUnsaved, Is.True);
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            var recovered = Record(3000, 7);
            store.Content = recovered;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var button = Item(game.Hud.Root, "つくりなおす");
            var point = button.worldBound.center;
            PointerEvents.Down(button, point);
            events.Stroke(a, InputState.currentTime, Key.Escape);
            events.Keys(b, InputState.currentTime, Key.A);
            InputSystem.Update();
            PointerEvents.Up(button, point);
            yield return Ticks(game, 4);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(store.Content, Is.EqualTo(recovered));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.DeleteCalls, Is.Zero);
            Choose(flow, Texts.RetryItem);
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.Clears, Is.EqualTo(8));
            game.ReinitializeForCaptureOrTests(store);
            Assert.That(game.Flow.Clears, Is.EqualTo(8));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(store.DeleteCalls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator AnswerPolledRelease(
            [Values(Key.DownArrow, Key.Escape)] Key key,
            [Values("pending", "switch", "applied", "cross")] string path)
        {
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new ProbeStore(Broken);
            game.ReinitializeForCaptureOrTests(store);
            game.Render();
            yield return PlayForReal(game);
            var flow = game.Flow;
            using var events = _devices = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var now = InputState.currentTime;
            events.Keys(a, now - .010, key);
            InputSystem.Update();
            flow.Start(InputState.currentTime);
            game.SendMessage("Update");
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var queue = (IList)flow.GetType().GetField("_queue", flags).GetValue(flow);
            var held = flow.GetType().GetField("_held", flags).GetValue(flow);
            int Held() => (int)held.GetType().GetProperty("Count").GetValue(held);
            Assert.That(queue.Count, Is.EqualTo(1));
            var down = queue[0];
            Assert.That((double)down.GetType().GetField("Time").GetValue(down), Is.GreaterThan(now - .005));
            if (path is "applied" or "cross")
            {
                flow.StepOneTick();
                Assert.That(Held(), Is.EqualTo(1));
                if (path == "cross") { Choose(flow, Texts.RemakeItem); }
            }

            events.Keys(a, now - .005);
            if (path == "switch") { events.Keys(b, now, Key.A); }
            InputSystem.Update();
            if (path == "switch") { Assert.That(Keyboard.current, Is.SameAs(b)); }
            var ordered = queue.Count == 1 || queue[0].Equals(down);
            Assert.That(queue.Count, Is.EqualTo(path is "applied" or "cross" ? 1 : 2));
            flow.StepOneTick();
            var remaining = Held();
            if (path != "cross") { Choose(flow, Texts.RemakeItem); }
            game.Render();
            yield return Ticks(game, 32);
            events.Stroke(a, InputState.currentTime, key);
            InputSystem.Update();
            yield return Ticks(game, 3);
            TestContext.WriteLine($"ordered={ordered}, held={remaining}, screen={flow.Screen}, cursor={flow.Cursor}");
            if (key == Key.DownArrow)
            {
                Assert.That(flow.Cursor, Is.EqualTo(1));
                Press(flow, FlowKey.Back);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(ordered, Is.True);
            Assert.That(remaining, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(Broken));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.DeleteCalls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ReaddedEscape([Values] bool queryDown, [Values] bool queryUp, [Values] bool held)
        {
            using var settings = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            var a = events.AddKeyboard();
            if (queryDown) { _ = a.escapeKey.wasPressedThisFrame; }
            if (queryUp) { _ = a.escapeKey.wasReleasedThisFrame; }
            var id = a.deviceId;
            events.Keys(a, InputState.currentTime, Key.Escape);
            InputSystem.Update();
            InputSystem.RemoveDevice(a);
            InputSystem.AddDevice(a);
            // 最初の取消を破棄し、同じ端末の新しい押下だけを検査する。
            flow.Start(InputState.currentTime);
            Assert.That(a.escapeKey.ReadValue(), Is.Zero);
            TestContext.WriteLine($"再接続 {id} -> {a.deviceId}, isPressed={a.escapeKey.isPressed}");
            var yes = Item(game.Hud.Root, "つくりなおす");
            using var trace = _pointer = new PointerTrace(yes);
            PointerEvents.Down(yes);
            if (held) { events.Keys(a, InputState.currentTime, Key.Escape); }
            else { events.Stroke(a, InputState.currentTime, Key.Escape); }
            InputSystem.Update();
            PointerEvents.Up(yes);
            yield return Ticks(game, 5);
            Assert.That(trace.Clicks, Is.EqualTo(1));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator DelayedSnapshot([Values("enter", "release", "other", "between", "single", "resolve", "escape", "fresh", "equal")] string path)
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            if (path == "enter") { events.Keys(a, InputState.currentTime, Key.Enter); }
            yield return Ticks(game, 35);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var old = InputState.currentTime;
            yield return null;
            var now = InputState.currentTime;
            var middle = (old + now) / 2;
            if (path is "release" or "other")
            {
                if (path == "other") { events.Keys(b, old, Key.DownArrow); }
                events.Keys(a, old, Key.UpArrow);
                events.Keys(a, now, Key.UpArrow, Key.Z);
                if (path == "other") { events.Keys(b, now); }
                else { events.Keys(a, old); }
                InputSystem.Update();
                Assert.That(a.upArrowKey.ReadValue(), Is.EqualTo(1));
                yield return Ticks(game, 3);
                var held = flow.GetType().GetField("_held",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(flow);
                Assert.That(held.GetType().GetProperty("Count").GetValue(held), Is.EqualTo(1));
                events.Keys(a, InputState.currentTime);
                yield return Ticks(game, 2);
                Assert.That(held.GetType().GetProperty("Count").GetValue(held), Is.Zero);
                yield break;
            }

            events.Keys(a, now, Key.Z);
            if (path == "enter")
            {
                // 先に解放を Flow まで通す。同じ更新に入れると保持中の重複として隠れる。
                yield return Ticks(game, 3);
                events.Keys(a, old, Key.Enter, Key.Z);
            }
            else
            {
                events.Keys(a, old, path == "escape" ? Key.Escape : Key.UpArrow);
                if (path == "resolve") { events.Stroke(b, middle, Key.DownArrow); }
                if (path is not ("escape" or "fresh")) { events.Stroke(b, path == "equal" ? old : middle, Key.Enter); }
                if (path == "between") { events.Keys(a, now - 0.00001, Key.W); }
            }

            InputSystem.Update();
            yield return Ticks(game, 5);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That(flow.Screen, Is.EqualTo(path is "escape" or "resolve"
                ? FlowScreen.Title : FlowScreen.RemakeConfirm));
            if (path == "fresh")
            {
                PointerEvents.Click(Item(game.Hud.Root, "つくりなおす"));
                yield return Ticks(game, 4);
                Assert.That(store.WriteCalls, Is.EqualTo(1));
                yield break;
            }
            if (flow.Screen == FlowScreen.RemakeConfirm)
            {
                if (flow.Cursor == 0) { events.Stroke(b, InputState.currentTime, Key.DownArrow); }
                events.Stroke(b, InputState.currentTime, Key.Enter);
                yield return Ticks(game, 4);
                Assert.That(store.WriteCalls, Is.EqualTo(1));
            }
        }

        [UnityTest]
        public IEnumerator ReconnectWithQueuedPress()
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 32);
            var a = events.AddKeyboard();
            var at = InputState.currentTime;
            events.Keys(a, at, Key.DownArrow);
            InputSystem.Update();
            InputSystem.RemoveDevice(a);
            InputSystem.AddDevice(a);
            events.Keys(a, InputState.currentTime, Key.DownArrow);
            InputSystem.Update();
            var queue = (IList)flow.GetType().GetField("_queue",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(flow);
            Assert.That(queue.Count, Is.EqualTo(3));
            var source = queue[0].GetType().GetField("Source");
            Assert.That(source.GetValue(queue[1]), Is.EqualTo(source.GetValue(queue[0])));
            Assert.That(source.GetValue(queue[2]), Is.Not.EqualTo(source.GetValue(queue[0])));
            events.Keys(a, at - 0.01);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.Zero);
            events.Keys(a, InputState.currentTime);
            yield return Ticks(game, 2);
            events.Stroke(a, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ReturnDuringQuestion([Values] bool disable)
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            events.Stroke(events.AddKeyboard(), InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 3);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            if (disable) { game.enabled = false; }
            else { game.OnApplicationFocus(false); }
            yield return null;
            var old = InputState.currentTime;
            yield return null;
            if (disable) { game.enabled = true; }
            else { game.OnApplicationFocus(true); }
            yield return Ticks(game, 5);
            var a = events.AddKeyboard();
            events.Stroke(a, old, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero, "選択は「やめる」へ戻る");
            events.Stroke(a, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            events.Stroke(a, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        /// <summary>処理落ちで Tick を飛ばす間に届いた取消と方向が、その後の承認で失われない。</summary>
        [UnityTest]
        public IEnumerator StallKeepsCancel(
            [Values("escape", "held", "stale", "readded", "late", "direction", "staleDirection", "enter", "fresh")] string path)
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            var byKey = path is "direction" or "staleDirection";
            if (byKey || path == "fresh")
            {
                events.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return Ticks(game, 3);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (path is "held" or "readded")
            {
                // もう 1 台の別のキーの保持と、同じ端末の付け直し。
                events.Keys(b, InputState.currentTime, Key.Z);
                events.Keys(a, InputState.currentTime, Key.Z);
                yield return Ticks(game, 2);
            }

            if (path == "readded")
            {
                InputSystem.RemoveDevice(a);
                InputSystem.AddDevice(a);
            }

            var yes = Item(game.Hud.Root, "つくりなおす");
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
                    case "direction": events.Stroke(a, during, Key.UpArrow); break;
                    case "enter": events.Stroke(a, during, Key.Enter); break;
                    case "stale":
                    case "staleDirection":
                        // 新しい状態の後に、過去の押下が届く。
                        events.Keys(a, during + 0.1, Key.Z);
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
            else if (path is "late" or "fresh") { PointerEvents.Up(yes); }
            else
            {
                // 離す前に確認が閉じる。古いボタンは画面に残らないので、離しは届かない。
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(yes.panel, Is.Null);
            }

            yield return Ticks(game, 5);
            if (path == "fresh")
            {
                Assert.That((trace.Clicks, store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 1, 0)));
                yield break;
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That(flow.Screen, Is.EqualTo(byKey ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            if (!byKey) { yield break; }
            Assert.That(flow.Cursor, Is.Zero);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            events.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
        }

        /// <summary>
        /// 承認のボタンを押したまま処理落ちし、飛ばした間の方向の後で、取消のつもりの Enter と離しが同じフレームか次のフレームに届く。
        /// そのクリックは承認にならず、押し直したクリックは 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator AStallDoesNotLetTheOlderClickApprove([Values] bool nextFrame)
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var yes = Item(game.Hud.Root, "つくりなおす");
            using var trace = _pointer = new PointerTrace(yes);
            PointerEvents.Down(yes);
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            events.Stroke(a, InputState.currentTime - 0.2, Key.UpArrow);
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 1)));
            events.Stroke(b, InputState.currentTime, Key.Enter);
            if (nextFrame) { yield return Ticks(game, 4); }
            PointerEvents.Up(yes);
            Assert.That((trace.Downs, trace.Ups, trace.Clicks), Is.EqualTo((1, 1, 1)), "UI には届いている");
            yield return Ticks(game, 4);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            PointerEvents.Click(Item(game.Hud.Root, "つくりなおす"));
            yield return Ticks(game, 4);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
        }

        /// <summary>処理落ちで方向を捨てた後、「やめる」へ戻したことを描く前の ↓ → Enter は承認にならない（3E10-02）。描いた後に選び直せば効く。</summary>
        [UnityTest]
        public IEnumerator AChoiceMadeBeforeTheRedrawDoesNotApprove()
        {
            using var keys = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            GripGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(flow, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(600);
            events.Stroke(a, InputState.currentTime - 0.2, Key.UpArrow);
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 1)));
            events.Stroke(b, InputState.currentTime, Key.Enter);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            events.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            events.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
        }

        /// <summary>
        /// 失うもののある確認でフォーカスを失うと、選択は「やめる」へ戻り、復帰後の決定だけでは承認にならない（未適用の取消・方向は失われるため）。
        /// undrawn は描き直す前に届いた方向、beforeDraw は描き直す前の時刻を持ち、描き直した後に届いた方向。
        /// どちらも選び直しにならない。描き直した後に選び直した決定・新しいクリックは 1 回で効く。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values(true, false)] bool fromTitle,
            [Values("nothing", "escape", "direction", "sameUpdate", "inside", "heldClick", "undrawn", "beforeDraw", "disabled", "disabledUndrawn", "fresh", "freshClick")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new ProbeStore(Broken);
            ShowUnsaved(game, store, fromTitle);
            var flow = game.Flow;
            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.RemakeConfirm;
            Choose(flow, Texts.RemakeItem);
            Assert.That(flow.Screen, Is.EqualTo(asking));
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();

            // 押したままのボタンは、行が作り直されないよう「やめる」にいるまま押す。
            var yes = Item(game.Hud.Root, "つくりなおす");
            if (path != "heldClick")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return Ticks(game, 4);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            if (path is "escape" or "sameUpdate" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
            if (path == "heldClick") { PointerEvents.Down(yes); }
            InputSystem.Update();
            if (path is "disabled" or "disabledUndrawn")
            {
                game.enabled = false;
                yield return null;
                game.enabled = true;
            }
            else
            {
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
            }

            var returned = InputState.currentTime;
            if (path is "undrawn" or "disabledUndrawn")
            {
                devices.Stroke(b, returned, Key.DownArrow);
                InputSystem.Update();
            }

            yield return Ticks(game, 4);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 0)));
            AssertKept();
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return Ticks(game, 4);
                    break;
                case "freshClick":
                    PointerEvents.Click(Item(game.Hud.Root, "つくりなおす"));
                    yield return Ticks(game, 4);
                    AssertApproved();
                    yield break;
                case "heldClick":
                    PointerEvents.Up(yes);
                    yield return Ticks(game, 4);
                    Assert.That(flow.Screen, Is.EqualTo(asking), "失う前から押していたボタン");
                    break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return Ticks(game, 4);
                    Assert.That(flow.Cursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            if (path == "fresh") { AssertApproved(); }
            else
            {
                Assert.That(flow.Screen, Is.EqualTo(from));
                AssertKept();
            }

            void AssertKept()
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
                Assert.That(flow.HasUnsaved, Is.True);
            }

            void AssertApproved()
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, flow.HasUnsaved), Is.EqualTo((1, 0, false)));
                Assert.That(store.Content, Is.Not.EqualTo(Broken));
            }
        }
    }
}
