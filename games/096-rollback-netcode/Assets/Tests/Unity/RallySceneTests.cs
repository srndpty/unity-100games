using System;
using System.Collections;
using System.Linq;
using System.Reflection;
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
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復。</summary>
    public sealed class RallySceneTests
    {
        private MemorySaveStore _firstStore;
        private TestKeyboard _keyboard;
        private KeyTrace _trace;
        private AfterInputUpdate _afterInput;
        private RallyGame _host;
        private RallyGame _guest;
        private GameObject _guestPanel;
        private object _inputState;

        private static object InputStateSnapshot()
        {
            var settings = InputSystem.settings;
            var ids = InputSystem.devices.Select(device => device.enabled ? device.deviceId : -device.deviceId);
            return (string.Join(",", ids.OrderBy(id => id)), settings.backgroundBehavior,
                settings.editorInputBehaviorInPlayMode, settings.disableRedundantEventsMerging);
        }

        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp()
        {
            _inputState = InputStateSnapshot();
            _firstStore = new MemorySaveStore();
            RallyGame.UseStoreForTests(_firstStore);
        }

        private EventDevices _devices;
        private PointerTrace _pointer;

        [TearDown]
        public void TearDown()
        {
            _afterInput?.Dispose();
            _afterInput = null;
            _trace?.Dispose();
            _trace = null;
            _devices?.Dispose();
            _pointer?.Dispose();
            _pointer = null;
            _keyboard?.Dispose();
            _keyboard = null;
            ClosePair();
            RallyGame.UseStoreForTests(null);
            Assert.That(InputStateSnapshot(), Is.EqualTo(_inputState));
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            yield return Load();
            var settings = Find().Settings;
            _firstStore.Content = SaveCodec.Encode(settings.Rules, 7, 3, new LinkSettings { DelayTicks = 20 });
            yield return Load();
            var game = Find();
            Assert.That(game.FirstStore, Is.SameAs(_firstStore));
            Assert.That((game.Flow.Wins, game.Flow.Losses, game.Flow.Link.DelayTicks), Is.EqualTo((7, 3, 20)), "成績も回線設定も差し替えた保存先から読む");
            if (Application.isBatchMode)
            {
                RallyGame.UseStoreForTests(null);
                yield return Load();
                Assert.That(Find().FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(RallyGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)RallyGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "rollback-rally-save.txt"))), "通常プレイは従来の場所");
        }

        [Test]
        public void OpponentDisplayCorrectsWithoutJumpingAndIgnoresFramePartition()
        {
            const float halfLife = 0.035f;
            const float before = 10000;
            const float corrected = 8000;
            var first = RallyGame.SmoothOpponent(before, corrected, halfLife, halfLife);
            Assert.That(first, Is.EqualTo(9000).Within(0.01f));

            var split = RallyGame.SmoothOpponent(before, corrected, halfLife / 2, halfLife);
            split = RallyGame.SmoothOpponent(split, corrected, halfLife / 2, halfLife);
            Assert.That(split, Is.EqualTo(first).Within(0.01f));
            Assert.That(RallyGame.SmoothOpponent(first, corrected, 0, 0), Is.EqualTo(corrected));
        }

        [UnityTest]
        public IEnumerator PilotFinishesMatchInTheRealScene()
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(60 * 900), "操縦が長すぎる");
                pilot.Step();
                if (guard % 120 == 0)
                {
                    game.Render();
                    yield return null;
                }
            }

            game.Render();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(game.Flow.Session.State.Finished, Is.True);
            Assert.That(game.Flow.Session.RollbackCount, Is.Positive);
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement hud = null;
            panel.RegisterUIReloadCallback((_, element, _) => hud = element);
            yield return WaitFor(() => hud != null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(hud.Q<Label>("body").text,
                Is.EqualTo(string.Join("\n", Texts.ResultLines(game.Flow.Won, game.Flow.Wins, game.Flow.Losses))));
        }

        [UnityTest]
        public IEnumerator AudioResetReplacesGeneratedToneOncePerFrame()
        {
            yield return Load();
            var game = Find();
            var first = game.Tone;
            Assert.That(first != null, Is.True);
            game.OnAudioConfigurationChanged(true);
            game.OnAudioConfigurationChanged(false);
            yield return WaitFor(() => game.Tone != first);
            var second = game.Tone;
            yield return null;
            Assert.That(first == null, Is.True);
            Assert.That(second != null, Is.True);
            Assert.That(second.samples, Is.EqualTo(2400));
            Assert.That(game.Tone, Is.SameAs(second));

            game.OnAudioConfigurationChanged(false);
            yield return WaitFor(() => game.Tone != second);
            yield return null;
            Assert.That(second == null, Is.True);
            Assert.That(game.Tone != null, Is.True);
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
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "Enter で対戦へ");
            keyboard.Hold(Key.UpArrow);
            yield return WaitFor(() => game.Flow.Session.State.LeftY > PongMatch.FieldHeight / 2);
            Assert.That(
                game.Flow.Session.State.LeftY,
                Is.GreaterThan(PongMatch.FieldHeight / 2), "↑ でパドルが上がる");
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [UnityTest]
        public IEnumerator RecordSurvivesReload()
        {
            yield return Load();
            var store = new MemorySaveStore();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(store.Content, Is.Not.Null, "試合後に成績が保存される");
            game.ReinitializeForCaptureOrTests(store);
            Assert.That(game.Flow.Wins + game.Flow.Losses, Is.EqualTo(1), "成績が読み戻る");
        }

        /// <summary>
        /// 盤は頂点カラーで描く。URP の Unlit は頂点カラーを使わず全部白になり、
        /// 実行時の Shader.Find はビルドで削られて null になった。
        /// </summary>
        [UnityTest]
        public IEnumerator BoardIsDrawnWithVertexColors()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            game.Render();
            yield return null;
            var renderer = Object.FindAnyObjectByType<MeshRenderer>();
            Assert.That(renderer.sharedMaterial, Is.Not.Null);
            Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("Sprites/Default"));
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetVector("_Flip"), Is.EqualTo(Vector4.one), "_Flip が 0 だと潰れて消える");
            var colors = new System.Collections.Generic.List<Color>();
            renderer.GetComponent<MeshFilter>().sharedMesh.GetColors(colors);
            Assert.That(colors, Has.Member(Color.white), "ボールの色が頂点カラーに出る");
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
                // 結果の画面には未保存の成績があるので、読み直しは「再試行」に含まれる
                if (!fromTitle) { yield break; }
                store.Content = Record(game, 7, 3);
                store.ReadFailure = "ロック中";
                game.ReinitializeForCaptureOrTests(store);
                store.ReadFailure = null;
            }
            else
            {
                if (action == "再試行") { (store.Content, store.WriteFailure) = (Record(game, 7, 3), "書き込み不可"); }
                ShowUnsaved(game, store, fromTitle);
                store.WriteFailure = null;
            }

            yield return PlayForReal(game);
            var root = game.Hud.Root;
            if (action is "確認をやめる" or "つくりなおす")
            {
                Assert.That(PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center), Is.EqualTo(1));
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.RemakeConfirm);
                yield return Ticks(game, RallyFlow.GuardTicks + 2);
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
                    Assert.That(store.Content, Is.EqualTo(Record(game, 8, 3)));
                    Assert.That(notice, Is.EqualTo(Texts.Saved));
                    break;
                case "読み直し":
                    Assert.That(store.Content, Is.EqualTo(Record(game, 7, 3)));
                    Assert.That(root.Q<Label>("body").text, Is.EqualTo("通算 7勝 3敗"));
                    Assert.That(notice, Is.EqualTo(Texts.ReadBack));
                    break;
                case "つくりなおす":
                    Assert.That(store.Content, Is.EqualTo(NewRecord(game, 1, 0)));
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

        /// <summary>描き直す前のボタンに遅れて届いたクリックは、連打を捨てる時間が過ぎた後でも、新しい項目に効かない。</summary>
        [UnityTest]
        public IEnumerator LateClickOnAnOldButtonDoesNothing([Values("再試行", "確認を開く", "確認を閉じる")] string action)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = Broken };
            if (action == "再試行") { (store.Content, store.WriteFailure) = (Record(game, 7, 3), "書き込み不可"); }
            ShowUnsaved(game, store, false);
            store.WriteFailure = null;
            var flow = game.Flow;
            if (action == "確認を閉じる") { Choose(game, Texts.RemakeItem); }
            yield return PlayForReal(game);
            var root = game.Hud.Root;
            var old = Item(root, action switch { "再試行" => Texts.RetryItem, "確認を開く" => Texts.RemakeItem, _ => "つくりなおす" });
            var point = old.worldBound.center;

            // 同じフレームの中で、画面を描かずに Flow だけを進める
            Choose(game, action switch { "再試行" => Texts.RetryItem, "確認を開く" => Texts.RemakeItem, _ => "やめる" });
            for (var i = 0; i < RallyFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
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

        /// <summary>長い失敗理由でも、全ての項目と案内が画面に収まり、クリックで選べる。</summary>
        [UnityTest]
        public IEnumerator LongReasonsKeepEveryItemUsable([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var reason = string.Concat(Enumerable.Repeat("とても長い失敗の理由 C:/users/someone/very/long/path/", 12));
            var store = new MemorySaveStore { Content = Broken, WriteFailure = reason };
            ShowUnsaved(game, store, fromTitle);
            yield return PlayForReal(game);
            var root = game.Hud.Root;
            foreach (var label in new[] { Texts.RemakeItem, "つくりなおす" })
            {
                AssertInside(root);
                Assert.That(PointerClick(root, Item(root, label).worldBound.center), Is.EqualTo(1));
                yield return Ticks(game, RallyFlow.GuardTicks + 2);
            }

            AssertInside(root);
            var notice = root.Q<Label>("menu-notice");
            Assert.That(notice.text.Split('\n'), Has.Length.EqualTo(3), "未保存・書けない・読めない");
            AssertWrapped(notice);
            store.WriteFailure = null;
            Assert.That(PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center), Is.EqualTo(1));
            yield return Ticks(game, RallyFlow.GuardTicks + 2);
            Assert.That(PointerClick(root, Item(root, "つくりなおす").worldBound.center), Is.EqualTo(1));
            yield return WaitFor(() => store.Writes == 1);
            yield return Ticks(game, 2);
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(notice.text, Is.EqualTo(Texts.Saved));
        }

        /// <summary>遊んでいる間と同期失敗の画面で、未保存と試合の案内が重ならずに両方出る。</summary>
        [UnityTest]
        public IEnumerator MatchAndSaveNoticesAreShownSeparately()
        {
            yield return Load();
            var game = Find();
            ShowUnsaved(game, new MemorySaveStore { WriteFailure = "書き込み不可" }, true);
            var root = game.Hud.Root;
            Choose(game, "ホスト（UDP 待ち受け）");
            game.Render();
            yield return null;
            yield return null;
            AssertApart(root.Q<Label>("notice"), root.Q<Label>("match-notice"), "UDP 待ち受け中");
            game.Flow.FailTransport("UDP を開けません：" + new string('長', 300));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            game.Render();
            yield return null;
            yield return null;
            var match = root.Q<Label>("menu-match");
            AssertApart(root.Q<Label>("menu-notice"), match, "UDP を開けません");
            AssertInside(root);
            AssertWrapped(match);
            Assert.That(root.Q<Label>("body").text, Is.EqualTo("同期失敗"));
            Choose(game, "タイトルへ");
            game.Render();
            yield return null;
            Assert.That(match.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "空の欄は場所を取らない");
        }

        private static void AssertApart(Label save, Label match, string matchStarts)
        {
            Assert.That(save.text, Is.EqualTo("未保存の成績があります。"));
            Assert.That(match.text, Does.StartWith(matchStarts));
            Assert.That(save.worldBound.height, Is.GreaterThan(5));
            Assert.That(match.worldBound.height, Is.GreaterThan(5));
            Assert.That(save.worldBound.Overlaps(match.worldBound), Is.False);
        }

        private static void AssertWrapped(Label text)
        {
            var unwrapped = text.MeasureTextSize(
                text.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
            Assert.That(text.worldBound.height, Is.GreaterThan(unwrapped.y + 10f), "長い理由は折り返して全て見せる");
        }

        /// <summary>ロックした実ファイル（専用の一時フォルダ）を、実キーの長押しで 1 回だけ保存し直す。</summary>
        [UnityTest]
        public IEnumerator HeldEnterRetriesALockedFileOnce()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "g096-scene-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            using var keyboard = new TestKeyboard();
            try
            {
                yield return Load();
                var game = Find();
                var path = System.IO.Path.Combine(folder, "rollback-rally-save.txt");
                System.IO.File.WriteAllText(path, Record(game, 9, 2));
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
                yield return Ticks(game, RallyFlow.GuardTicks * 2);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title), "押したままでは次の項目が動かない");
                Assert.That(System.IO.File.ReadAllText(path), Is.EqualTo(Record(game, 10, 2)));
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

        /// <summary>
        /// 実際の UDP と毎フレームの処理で、両方の保存が例外を出しても、双方が決着し、確認を開いたまま送り続け、次の試合ができる。
        /// 例外は、それぞれログに 1 回だけ残る。
        /// </summary>
        [UnityTest]
        [Timeout(120000)]
        public IEnumerator RealUdpMatchSurvivesStoreExceptions()
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                var hostStore = new ProbeStore { WriteThrows = true };
                var guestStore = new ProbeStore(Broken) { WriteThrows = true };
                Prepare(host, hostStore);
                Prepare(guest, guestStore);
                yield return Connect(host, guest);
                var port = guest.LocalUdpPort;
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
                yield return PlayMatch(host, guest, hostWins: true);
                Assert.That((host.Flow.Wins, guest.Flow.Losses), Is.EqualTo((1, 1)));
                Assert.That((hostStore.WriteCalls, guestStore.WriteCalls), Is.EqualTo((1, 0)), "読めない記録には書かない");

                // 参加側が確認を開いている間も、同じ口で最終パケットを送り続ける
                yield return ChooseForReal(guest, Texts.RemakeItem);
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                yield return Ticks(guest, 40);
                Assert.That(guest.LocalUdpPort, Is.EqualTo(port));
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
                yield return ChooseForReal(guest, "つくりなおす");
                Assert.That((guest.Flow.Screen, guestStore.Content), Is.EqualTo((FlowScreen.Result, Broken)));

                // 2 試合目は、ホストは保存でき、参加側は元の記録を読めるようになっている
                hostStore.WriteThrows = guestStore.WriteThrows = false;
                guestStore.Memory.Content = SaveCodec.Encode(FastRules, 20, 30, new LinkSettings { DelayTicks = 0 });
                yield return ChooseForReal(host, "再戦");
                yield return ChooseForReal(guest, "再戦");
                yield return PlayMatch(host, guest, hostWins: false);
                Assert.That(hostStore.Content, Is.EqualTo(SaveCodec.Encode(FastRules, 1, 1, new LinkSettings())));
                Assert.That(guestStore.Content, Is.EqualTo(SaveCodec.Encode(FastRules, 21, 31, new LinkSettings { DelayTicks = 0 })));
                Assert.That((host.Flow.MatchNotice, guest.Flow.MatchNotice), Is.EqualTo(((string)null, (string)null)));
            }
            finally
            {
                host.Manual = guest.Manual = true;
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Object.Destroy(guest.gameObject);
                Object.Destroy(guestPanel);
            }
        }

        /// <summary>
        /// 保存の例外が出たそのフレームのうちに、最終パケットを送り、描く。次のフレームではもう伝わらない。
        /// 後から別の例外が同じフレームで出たら、その場で伝わり、保存の例外は次のフレームで伝わる。
        /// </summary>
        [UnityTest]
        public IEnumerator ThrowingFrameStillSendsAndDraws([Values(true, false)] bool anotherError)
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                var store = new ProbeStore { WriteThrows = true };
                Prepare(host, store);
                Prepare(guest, new MemorySaveStore());
                yield return WaitFor(() => guest.Hud != null);
                Select(host, MatchMode.Host);
                host.PumpUdp();
                Select(guest, MatchMode.Guest);
                var property = typeof(RallyFlow).GetProperty(nameof(RallyFlow.Session));
                var session = host.Flow.Session;
                if (anotherError)
                {
                    store.BeforeWrite = () =>
                    {
                        session = host.Flow.Session;
                        property.SetValue(host.Flow, null);
                    };
                }

                Exception thrown = null;
                for (var i = 0; i < 3000 && thrown == null; i++)
                {
                    Steer(host, true);
                    Steer(guest, false);
                    guest.PlayFrame(guest.Flow.TimeOf(guest.Flow.Tick + 1) + 0.001);
                    thrown = CatchAny(() => host.PlayFrame(host.Flow.TimeOf(host.Flow.Tick + 1) + 0.001));
                }

                Assert.That(thrown, Is.Not.Null);
                Assert.That(store.WriteCalls, Is.EqualTo(1));
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(host.Flow.TakeOutgoing(), Is.Empty, "送る分を次のフレームまで残さない");
                if (anotherError)
                {
                    Assert.That(thrown, Is.InstanceOf<NullReferenceException>());
                    property.SetValue(host.Flow, session);
                    thrown = CatchAny(() => host.PlayFrame(host.Flow.TimeOf(host.Flow.Tick + 1) + 0.001));
                }

                Assert.That(thrown, Is.SameAs(store.LastInjected), "元の例外のまま");
                Assert.That(host.Flow.TakeEvents(), Is.Empty, "ゴールの音も同じフレームで出す");
                Assert.That(host.Hud.Root.Q<Label>("body").text, Does.Contain("通算 1勝 0敗（未保存分を含む）"));
                Assert.That(() => host.PlayFrame(host.Flow.TimeOf(host.Flow.Tick + 1) + 0.001), Throws.Nothing, "一度だけ伝わる");

                // 送られていた最終パケットだけで、参加側も決着する
                guest.PlayFrame(guest.Flow.TimeOf(guest.Flow.Tick + 1) + 0.001);
                guest.PlayFrame(guest.Flow.TimeOf(guest.Flow.Tick + 1) + 0.001);
                Assert.That((guest.Flow.Screen, guest.Flow.Losses), Is.EqualTo((FlowScreen.Result, 1)));
            }
            finally
            {
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Object.Destroy(guest.gameObject);
                Object.Destroy(guestPanel);
            }
        }

        private static Exception CatchAny(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception error) when (error is NotSupportedException or NullReferenceException)
            {
                return error;
            }
        }

        /// <summary>1 点で終わる速い規則。シーンの設定は書き換えず、Flow だけを差し替える。</summary>
        private static PongConfig FastRules => new() { WinScore = 1, BallSpeed = 1024, PaddleSpeed = 1024 };

        private static void Prepare(RallyGame game, ISaveStore store)
        {
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            var flow = new RallyFlow(FastRules, game.Settings.Flow, store);
            flow.Start(0);
            typeof(RallyGame).GetField("_flow", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(game, flow);
        }

        private static IEnumerator Connect(RallyGame host, RallyGame guest)
        {
            yield return PlayForReal(host);
            yield return PlayForReal(guest);
            yield return ChooseForReal(host, "ホスト（UDP 待ち受け）");
            yield return ChooseForReal(guest, "参加（UDP 接続）");
            yield return WaitFor(() => host.Flow.Session.CurrentTick > 0 && guest.Flow.Session.CurrentTick > 0);
            Assert.That((host.Flow.MatchNotice, guest.Flow.MatchNotice), Is.EqualTo(((string)null, (string)null)), "つながる");
        }

        /// <summary>勝つ側は球を追い、負ける側は逃げて、双方の結果の画面まで進める。</summary>
        private static IEnumerator PlayMatch(RallyGame host, RallyGame guest, bool hostWins)
        {
            var deadline = Time.realtimeSinceStartup + 40;
            while ((host.Flow.Screen != FlowScreen.Result || guest.Flow.Screen != FlowScreen.Result) &&
                host.Flow.Screen != FlowScreen.SyncFailed && guest.Flow.Screen != FlowScreen.SyncFailed &&
                Time.realtimeSinceStartup < deadline)
            {
                Steer(host, hostWins);
                Steer(guest, !hostWins);
                yield return null;
            }

            Assert.That((host.Flow.Screen, guest.Flow.Screen), Is.EqualTo((FlowScreen.Result, FlowScreen.Result)), $"{host.Flow.MatchNotice}／{guest.Flow.MatchNotice}");
            Assert.That((host.Flow.Won, guest.Flow.Won), Is.EqualTo((hostWins, !hostWins)));
        }

        private static void Steer(RallyGame game, bool track)
        {
            var flow = game.Flow;
            var direction = 0;
            if (flow.Screen == FlowScreen.Play)
            {
                var state = flow.Session.State;
                var left = flow.Session.LocalPlayer == 0;
                var me = left ? state.LeftY : state.RightY;
                var target = track ? state.BallY : state.BallY > PongMatch.FieldHeight / 2 ? 0 : PongMatch.FieldHeight;
                direction = target > me + 1024 ? 1 : target < me - 1024 ? -1 : 0;
            }

            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Up, direction > 0, 50);
            flow.Key(time, FlowKey.Down, direction < 0, 51);
        }

        /// <summary>
        /// 1 つのシーンで 2 台ぶんを描く。複製しただけでは同じ HUD を取り合うので、Awake の前に専用のパネルを渡す。
        /// </summary>
        private static (RallyGame Guest, GameObject Panel) CloneWithOwnHud(RallyGame host)
        {
            var panel = Object.Instantiate(Object.FindAnyObjectByType<PanelRenderer>());
            host.gameObject.SetActive(false);
            var guest = Object.Instantiate(host);
            typeof(RallyGame).GetField("panel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(guest, panel);
            host.gameObject.SetActive(true);
            guest.gameObject.SetActive(true);
            return (guest, panel.gameObject);
        }

        private const string Broken = "壊れた記録";

        /// <summary>既定値とは違う回線の設定の付いた記録。</summary>
        private static string Record(RallyGame game, int wins, int losses) => SaveCodec.Encode(
            game.Settings.Rules, wins, losses,
            new LinkSettings { DelayTicks = 4, JitterTicks = 1, LossPermille = 40, ReorderPermille = 250 });

        private static string NewRecord(RallyGame game, int wins, int losses) =>
            SaveCodec.Encode(game.Settings.Rules, wins, losses, new LinkSettings());

        /// <summary>仮想相手に、操縦役で勝つ。</summary>
        private static void ShowUnsaved(RallyGame game, ISaveStore store, bool fromTitle)
        {
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That((game.Flow.Screen, game.Flow.Won, game.Flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, true, true)));
            if (fromTitle) { Choose(game, "タイトルへ"); }
        }

        private static void Choose(RallyGame game, string label)
        {
            var flow = game.Flow;
            for (var i = 0; i < RallyFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
            for (var i = 0; i < 10 && flow.CurrentItems[flow.Cursor] != label; i++) { Tap(game, FlowKey.Down); }
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(label));
            Tap(game, FlowKey.Confirm);
        }

        /// <summary>毎フレームの処理を通して、メニューの項目を選ぶ。</summary>
        private static IEnumerator ChooseForReal(RallyGame game, string label)
        {
            yield return Ticks(game, RallyFlow.GuardTicks + 5);
            var version = game.Flow.MenuVersion;
            game.Flow.MenuClick(InputState.currentTime, version, Array.IndexOf(game.Flow.CurrentItems, label));
            yield return WaitFor(() => game.Flow.MenuVersion != version);
            Assert.That(game.Flow.MenuVersion, Is.Not.EqualTo(version), label);
        }

        /// <summary>台本ではなく、実際の時計と入力で進める状態にする。</summary>
        private static IEnumerator PlayForReal(RallyGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return Ticks(game, 3);
        }

        private static IEnumerator Ticks(RallyGame game, int count)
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

        private static void Select(RallyGame game, MatchMode mode)
        {
            game.Flow.MenuClick(0.001, game.Flow.MenuVersion, (int)mode);
            game.Flow.StepOneTick();
            Assert.That(game.Flow.Mode, Is.EqualTo(mode));
        }

        private static void Tap(RallyGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Rally");
            var game = Object.FindAnyObjectByType<RallyGame>();
            Assert.That(game, Is.Not.Null, "Rally シーン（RallySceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static RallyGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<RallyGame>();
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
        public IEnumerator DelayedKeysCannotRemake([Values(false, true)] bool oldDirection,
            [Values(false, true)] bool oldDecision)
        {
            _firstStore.Content = "壊れた記録";
            using var keyboard = new TestKeyboard();
            yield return Load();
            var flow = Find(manual: false).Flow;
            yield return new WaitForSecondsRealtime(0.9f);
            for (var i = 0; i < flow.CurrentItems.Length && flow.CurrentItems[flow.Cursor] != Texts.RemakeItem; i++)
            {
                yield return keyboard.Tap(Key.DownArrow);
                yield return new WaitForSecondsRealtime(0.1f);
            }

            var before = InputState.currentTime;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return new WaitForSecondsRealtime(0.95f);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            keyboard.HoldAt(oldDirection ? before : InputState.currentTime, Key.DownArrow);
            yield return new WaitForSecondsRealtime(0.08f);
            keyboard.HoldAt(InputState.currentTime);
            yield return null;
            Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1));
            keyboard.HoldAt(oldDecision ? before : InputState.currentTime, Key.Enter);
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            var remake = !oldDirection && !oldDecision;
            Assert.That(_firstStore.Writes, Is.EqualTo(remake ? 1 : 0));
            if (!remake) { Assert.That(_firstStore.Content, Is.EqualTo("壊れた記録")); }
        }

        [UnityTest]
        public IEnumerator ApprovalNeedsItsOwnPress([Values("submit", "cancel", "focus", "late", "mixed", "other", "again", "normal")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var store = _firstStore;
            var flow = game.Flow;
            var old = InputState.currentTime;
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var yes = Item(game.Hud.Root, "つくりなおす");
            yield return new WaitForSecondsRealtime(1.1f);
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
                PointerEvents.Down(yes, point);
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

                if (path == "other")
                {
                    var no = Item(game.Hud.Root, "やめる");
                    PointerEvents.Down(no, no.worldBound.center);
                }

                PointerEvents.Up(yes, point);
                if (path == "again")
                {
                    PointerEvents.Submit(yes);
                }
            }

            yield return new WaitForSecondsRealtime(0.15f);
            if (path is "normal" or "again")
            {
                Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.RemakeConfirm));
            }
            else
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                Assert.That(store.Content, Is.EqualTo(original));
                Assert.That(store.Writes, Is.Zero);
            }
        }

        [UnityTest]
        public IEnumerator AnswerHold([Values("direct", "mixed", "freshMouse", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var mouse = devices.AddMouse();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var flow = game.Flow;
            var yes = Item(game.Hud.Root, "つくりなおす");
            var at = InputState.currentTime;
            Assert.That(at, Is.LessThan(flow.TimeOf(RallyFlow.GuardTicks - 1)));
            try
            {
                _pointer = new PointerTrace(yes);
                if (path == "direct") { PointerEvents.Down(yes); }
                yield return Ticks(game, 40);
                if (path == "mixed" || path == "freshMouse")
                {
                    devices.Click(mouse, Vector2.zero, path == "mixed" ? at : InputState.currentTime);
                    InputSystem.Update();
                }

                if (path != "direct") { PointerEvents.Down(yes); }
                PointerEvents.Up(yes);
                var fresh = path is "fresh" or "freshMouse";
                yield return Ticks(game, 8);
                Assert.That((_pointer.Downs, _pointer.Clicks), Is.EqualTo((1, 1)));
                Assert.That(_firstStore.Writes, Is.EqualTo(fresh ? 1 : 0));
                Assert.That(flow.InConfirm, Is.EqualTo(!fresh));
                if (flow.InConfirm) { Assert.That(_firstStore.Content, Is.EqualTo(Broken)); }
            }
            finally
            {
                _pointer?.Dispose();
                _pointer = null;
            }
        }

        [UnityTest]
        public IEnumerator IndependentCancel([Values("held", "remove", "disable", "soft", "hard", "reconnect",
            "pending", "unsubscribe", "current", "mixed", "auto", "after", "guard", "enter", "direction")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            yield return PlayForReal(game);
            var flow = game.Flow;
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var key = path == "enter" ? Key.Enter : path == "direction" ? Key.UpArrow : Key.Escape;
            var old = InputState.currentTime;
            yield return Ticks(game, 32);
            if (path == "enter")
            {
                for (var i = 0; i < flow.CurrentItems.Length && flow.CurrentItems[flow.Cursor] != Texts.RemakeItem; i++)
                {
                    Tap(game, FlowKey.Down);
                }

                Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(Texts.RemakeItem));
            }

            devices.Keys(a, InputState.currentTime, key);
            InputSystem.Update();
            if (path == "pending") { InputSystem.RemoveDevice(a); }
            yield return Ticks(game, 4);
            if (path != "enter")
            {
                flow.MenuClick(InputState.currentTime, flow.MenuVersion, Array.IndexOf(flow.CurrentItems, Texts.RemakeItem));
                yield return Ticks(game, 4);
            }

            Assert.That(flow.InConfirm, Is.True);
            if (path != "guard") { yield return Ticks(game, 35); }
            switch (path)
            {
                case "remove": InputSystem.RemoveDevice(a); break;
                case "disable": InputSystem.DisableDevice(a); break;
                case "soft": InputSystem.ResetDevice(a); break;
                case "hard": InputSystem.ResetDevice(a, true); break;
                case "reconnect":
                    InputSystem.RemoveDevice(a);
                    InputSystem.AddDevice(a);
                    b = a;
                    break;
                case "unsubscribe":
                    game.enabled = false;
                    devices.Keys(a, InputState.currentTime);
                    InputSystem.Update();
                    game.enabled = true;
                    game.Render();
                    b = a;
                    break;
            }

            if (path == "direction")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return Ticks(game, 4);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            var yes = Item(game.Hud.Root, "つくりなおす");
            var point = yes.worldBound.center;
            using var pointer = _pointer = new PointerTrace(yes);
            using var trace = _trace = new KeyTrace(key, b);
            PointerEvents.Down(yes, point);
            if (path == "after") { PointerEvents.Up(yes, point); }
            if (path == "mixed") { devices.Stroke(b, old, key); }
            devices.Stroke(b, InputState.currentTime, key);
            if (path == "current") { devices.Keys(a, InputState.currentTime, Key.Escape, Key.Z); }
            if (path == "direction") { devices.Stroke(b, InputState.currentTime, Key.Enter); }
            if (path == "auto")
            {
                using var once = _afterInput = new AfterInputUpdate(() => trace.Presses != 0, () => PointerEvents.Up(yes, point));
                yield return Ticks(game, 5);
            }
            else
            {
                InputSystem.Update();
                if (path is not ("after" or "guard" or "enter" or "direction")) { PointerEvents.Up(yes, point); }
                yield return Ticks(game, 5);
            }

            Assert.That(trace.Presses, Is.Positive);
            Assert.That(pointer.Downs, Is.EqualTo(1));
            if (path is not ("guard" or "enter" or "direction")) { Assert.That(pointer.Clicks, Is.EqualTo(1)); }
            Assert.That(store.WriteCalls, Is.EqualTo(path == "after" ? 1 : 0));
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            if (path != "after") { Assert.That(store.Memory.Content, Is.EqualTo(Broken)); }
            game.ReinitializeForCaptureOrTests(store);
            Assert.That(game.Flow.IsProtected, Is.EqualTo(path != "after"));
        }

        [UnityTest]
        public IEnumerator LateSelection([Values("up", "w", "down", "s", "equal", "held", "pad", "release",
            "cancel", "click", "fresh", "draw", "focus", "other")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            flow.Start(InputState.currentTime - 0.1);
            flow.MenuClick(flow.TimeOf(0), flow.MenuVersion, Array.IndexOf(flow.CurrentItems, Texts.RemakeItem));
            flow.StepOneTick();
            var beforeDraw = InputState.currentTime;
            Assert.That(beforeDraw, Is.GreaterThan(flow.TimeOf(flow.Tick)));
            yield return null;
            game.Render();
            game.Manual = false;
            var enter = path == "pad" ? Key.NumpadEnter : Key.Enter;
            if (path is "held" or "pad") { devices.Keys(a, InputState.currentTime, enter); }
            yield return Ticks(game, 40);
            Assert.That(flow.InConfirm, Is.True);
            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var at = InputState.currentTime;
            yield return Ticks(game, 2);
            var now = InputState.currentTime;
            if (path is "draw" or "focus")
            {
                if (path == "focus")
                {
                    game.OnApplicationFocus(false);
                    game.OnApplicationFocus(true);
                    yield return Ticks(game, 6);
                }

                devices.Stroke(a, path == "draw" ? beforeDraw : at, Key.Escape);
            }
            else if (path is "held" or "pad")
            {
                devices.Keys(a, now);
                yield return Ticks(game, 4);
                devices.Keys(a, at, enter, Key.Z);
            }
            else if (path == "release")
            {
                devices.Keys(a, at, Key.UpArrow);
                devices.Keys(a, now, Key.UpArrow, Key.Z);
                devices.Keys(a, (at + now) / 2);
            }
            else
            {
                var key = path switch { "w" => Key.W, "s" => Key.S, "down" => Key.DownArrow, _ => Key.UpArrow };
                devices.Keys(a, now);
                devices.Keys(a, path == "equal" ? now : at, key);
                if (path == "fresh") { devices.Stroke(b, now, Key.DownArrow); }
                if (path != "click") { devices.Stroke(path == "other" ? b : a, now, path == "cancel" ? Key.Escape : Key.Enter); }
            }

            InputSystem.Update();
            if (path == "click") { PointerEvents.Click(Item(game.Hud.Root, "つくりなおす")); }
            yield return Ticks(game, 6);
            Assert.That(_firstStore.Writes, Is.EqualTo(path == "click" ? 1 : 0));
            if (path != "click") { Assert.That(_firstStore.Content, Is.EqualTo(Broken)); }
            Assert.That(flow.InConfirm, Is.EqualTo(path is not ("click" or "cancel" or "equal" or "fresh")));
            if (path == "release")
            {
                Assert.That(a.upArrowKey.ReadValue(), Is.EqualTo(1f));
                Assert.That(flow.Cursor, Is.Zero);
                yield return Ticks(game, game.Settings.Flow.RepeatDelayTicks - 5);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }
        }

        [UnityTest]
        public IEnumerator AnswerLifetime([Values("disabled", "gameObject", "up", "before", "during",
            "direction", "mouse", "pending", "cancel", "fresh", "reload", "again")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var keyboard = devices.AddKeyboard();
            var mouse = devices.AddMouse();
            var store = new ProbeStore(Broken);
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 40);
            var flow = game.Flow;
            var yes = Item(game.Hud.Root, "つくりなおす");
            var point = yes.worldBound.center;
            using var trace = _pointer = new PointerTrace(yes);
            if (path is "before" or "during")
            {
                devices.Stroke(keyboard, InputState.currentTime, Key.DownArrow);
                yield return Ticks(game, 4);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            var before = InputState.currentTime;
            if (path is "up" or "reload" or "again") { PointerEvents.Down(yes, point); }
            if (path == "pending") { PointerEvents.Click(yes); }
            if (path == "cancel")
            {
                devices.Stroke(keyboard, before, Key.Escape);
                InputSystem.Update();
            }

            if (path == "reload")
            {
                typeof(RallyGame).GetMethod("OnHudReload", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(game, new object[] { null, game.Hud.Root, 0 });
            }
            else if (path == "again")
            {
                devices.Stroke(keyboard, before, Key.Escape);
                yield return Ticks(game, 5);
                yield return ChooseForReal(game, Texts.RemakeItem);
                yield return Ticks(game, 40);
            }
            else if (path == "gameObject") { game.gameObject.SetActive(false); }
            else { game.enabled = false; }
            yield return null;
            var during = InputState.currentTime;
            if (path is "gameObject" or "disabled")
            {
                PointerEvents.Down(yes, point);
                PointerEvents.Up(yes, point);
            }
            yield return null;
            if (path == "gameObject") { game.gameObject.SetActive(true); }
            else { game.enabled = true; }
            if (path is "before" or "during" or "direction")
            {
                devices.Stroke(keyboard, path == "before" ? before : during, path == "direction" ? Key.DownArrow : Key.Enter);
                InputSystem.Update();
            }
            else if (path is "up" or "again" or "reload") { PointerEvents.Up(yes, point); }
            else if (path == "mouse")
            {
                devices.Click(mouse, Vector2.zero, during);
                InputSystem.Update();
                PointerEvents.Click(yes);
            }

            yield return Ticks(game, 6);
            TestContext.WriteLine($"UI {trace.Downs}/{trace.Ups}/{trace.Clicks}");
            if (path is "disabled" or "up" or "mouse" or "pending")
            {
                Assert.That((trace.Downs, trace.Ups, trace.Clicks), Is.EqualTo((1, 1, 1)));
            }

            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(Broken));
            Assert.That(flow.InConfirm, Is.True);
            if (path == "direction") { Assert.That(flow.Cursor, Is.Zero); }
            if (path == "fresh")
            {
                PointerEvents.Click(yes);
                yield return Ticks(game, 6);
                Assert.That(store.WriteCalls, Is.EqualTo(1));
            }
        }

        [UnityTest]
        public IEnumerator UdpKeepsRunningWithoutFocus()
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            yield return Load();
            var host = _host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            _guest = guest;
            _guestPanel = guestPanel;
            try
            {
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                yield return Connect(host, guest);
                var port = host.LocalUdpPort;
                devices.Keys(a, InputState.currentTime, Key.W);
                devices.Keys(b, InputState.currentTime, Key.W);
                yield return Ticks(host, 3);
                InputSystem.RemoveDevice(a);
                yield return Ticks(host, 3);
                Assert.That(host.Flow.Session.RecentLocalInputs(1)[0].Input, Is.EqualTo(1));
                host.OnApplicationFocus(false);
                var tick = host.Flow.Session.CurrentTick;
                yield return new WaitForSecondsRealtime(0.15f);
                Assert.That(host.Flow.Session.CurrentTick, Is.GreaterThan(tick));
                Assert.That(host.Flow.Session.RecentLocalInputs(1)[0].Input, Is.Zero);
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Play));
                host.OnApplicationFocus(true);
                yield return Ticks(host, 4);
                devices.Stroke(b, InputState.currentTime, Key.Escape);
                yield return Ticks(host, 4);
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                tick = host.Flow.Session.CurrentTick;
                yield return Ticks(host, 5);
                Assert.That(host.Flow.Session.CurrentTick, Is.GreaterThan(tick));
                Assert.That(host.LocalUdpPort, Is.EqualTo(port));
            }
            finally
            {
                ClosePair();
            }
        }

        private void ClosePair()
        {
            if (_host) { _host.ReinitializeForCaptureOrTests(new MemorySaveStore()); }
            if (_guest)
            {
                _guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Object.Destroy(_guest.gameObject);
            }

            if (_guestPanel) { Object.Destroy(_guestPanel); }
            _host = _guest = null;
            _guestPanel = null;
        }

        [UnityTest]
        public IEnumerator CancelWithPendingWin([Values] bool fromTitle)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var store = new ProbeStore(Broken);
            yield return Load();
            var game = Find();
            ShowUnsaved(game, store, fromTitle);
            game.Render();
            yield return PlayForReal(game);
            devices.Keys(a, InputState.currentTime, Key.Escape);
            yield return ChooseForReal(game, Texts.RemakeItem);
            yield return Ticks(game, 35);
            var yes = Item(game.Hud.Root, "つくりなおす");
            using var trace = _pointer = new PointerTrace(yes);
            PointerEvents.Down(yes);
            devices.Stroke(b, InputState.currentTime, Key.Escape);
            InputSystem.Update();
            PointerEvents.Up(yes);
            yield return Ticks(game, 5);
            Assert.That(trace.Clicks, Is.EqualTo(1));
            Assert.That(game.Flow.Screen, Is.EqualTo(fromTitle ? FlowScreen.Title : FlowScreen.Result));
            Assert.That(game.Flow.HasUnsaved, Is.True);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
            Assert.That(store.Memory.Content, Is.EqualTo(Broken));
            var link = new LinkSettings { DelayTicks = 9, JitterTicks = 1, LossPermille = 40, ReorderPermille = 250 };
            store.Memory.Content = SaveCodec.Encode(game.Settings.Rules, 7, 3, link);
            yield return ChooseForReal(game, Texts.RetryItem);
            Assert.That(store.Memory.Content, Is.EqualTo(SaveCodec.Encode(game.Settings.Rules, 8, 3, link)));
            game.ReinitializeForCaptureOrTests(store);
            Assert.That((game.Flow.Wins, game.Flow.Losses, game.Flow.HasUnsaved), Is.EqualTo((8, 3, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
        }

        [UnityTest]
        public IEnumerator InterleavedDirections([Values(false, true)] bool pad)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            _firstStore.Content = Broken;
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            flow.Start(InputState.currentTime - 0.1);
            flow.MenuClick(flow.TimeOf(0), flow.MenuVersion, Array.IndexOf(flow.CurrentItems, Texts.RemakeItem));
            flow.StepOneTick();
            var beforeDraw = InputState.currentTime;
            Assert.That(beforeDraw, Is.GreaterThan(flow.TimeOf(flow.Tick)));
            yield return null;
            game.Render();
            game.Manual = false;
            yield return Ticks(game, 40);
            Assert.That(flow.InConfirm, Is.True);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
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
            yield return Ticks(game, 5);
            Assert.That(_firstStore.Writes, Is.Zero);
            Assert.That(flow.InConfirm, Is.True);
            Assert.That(flow.Cursor, Is.Zero);
        }

        /// <summary>処理落ちで Tick を飛ばす間に届いた取消と方向が失われて、後の承認が読めない記録を作り直さない。</summary>
        [UnityTest]
        public IEnumerator StallKeepsCancel(
            [Values("escape", "held", "stale", "readded", "late", "enter", "cancelClick", "direction", "directionEnter", "staleDirection", "fresh")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            RallyGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            var byKey = path is "direction" or "directionEnter" or "staleDirection";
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
            if (!byKey && path != "cancelClick") { PointerEvents.Down(yes); }
            var tick = flow.Tick;
            var began = InputState.currentTime;
            System.Threading.Thread.Sleep(400);
            if (path == "cancelClick") { PointerEvents.Click(Item(game.Hud.Root, "やめる")); }
            System.Threading.Thread.Sleep(200);
            var during = InputState.currentTime - 0.2;
            void Send()
            {
                switch (path)
                {
                    case "fresh":
                    case "cancelClick": break;
                    case "enter": events.Stroke(a, during, Key.Enter); break;
                    case "direction": events.Stroke(a, during, Key.UpArrow); break;
                    case "directionEnter":
                        events.Stroke(a, during, Key.UpArrow);
                        events.Stroke(a, during + 0.01, Key.Enter);
                        break;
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
            if (path == "cancelClick") { PointerEvents.Click(yes); }
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            if (path == "late") { Send(); InputSystem.Update(); }
            if (byKey) { events.Stroke(b, InputState.currentTime, Key.Enter); }
            else if (path != "cancelClick" && yes.panel != null) { PointerEvents.Up(yes); }
            yield return Ticks(game, 5);
            if (path is "fresh" or "cancelClick" or "late") { Assert.That((trace.Downs, trace.Clicks), Is.EqualTo((1, 1)), "UI には届いている"); }
            if (path == "fresh")
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, flow.IsProtected), Is.EqualTo((1, 0, false)));
                yield break;
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That((flow.Screen, flow.Cursor == 0 || !byKey), Is.EqualTo((byKey ? FlowScreen.RemakeConfirm : FlowScreen.Title, true)));
            if (!byKey) { yield break; }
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
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            RallyGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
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

        /// <summary>
        /// 押したまま離れた端末のキーは、メニューのリピートも確認の選択もパドルも動かし続けない。もう 1 台で押している分（other）は残り、
        /// 戻った端末の押下は効く。
        /// </summary>
        [UnityTest]
        public IEnumerator AKeyboardThatLeavesReleasesItsKeys(
            [Values("removed", "disabled", "reset")] string how, [Values] bool other, [Values] bool confirm)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            if (confirm) { _firstStore.Content = Broken; }
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            if (confirm) { Choose(game, Texts.RemakeItem); }
            yield return PlayForReal(game);
            if (confirm)
            {
                game.Render();
                yield return Ticks(game, 35);
                Assert.That(flow.InConfirm, Is.True);
            }

            events.Keys(a, InputState.currentTime, Key.DownArrow);
            if (other) { events.Keys(b, InputState.currentTime, Key.DownArrow); }
            yield return Ticks(game, 3);
            flow.TakeEvents();
            var cursor = flow.Cursor;
            yield return WaitFor(() => flow.Cursor != cursor);
            Assert.That(flow.Cursor, Is.Not.EqualTo(cursor), "押したままのリピート");
            Leave(a, how);
            yield return Ticks(game, 3);
            cursor = flow.Cursor;
            var moved = false;
            var until = flow.Tick + 60;
            yield return WaitFor(() => { moved |= flow.Cursor != cursor; return flow.Tick >= until; });
            Assert.That(moved, Is.EqualTo(other));
            Assert.That(_firstStore.Writes, Is.Zero);
            events.Keys(b, InputState.currentTime);
            if (confirm)
            {
                events.Stroke(b, InputState.currentTime, Key.Escape);
                yield return Ticks(game, 35);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            }

            flow.MenuClick(InputState.currentTime, flow.MenuVersion, (int)MatchMode.Virtual);
            yield return Ticks(game, 3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            ComeBack(a, how);
            // パドルに効くまでの入力の遅れ（既定 2 Tick）より長く待つ。
            var y = flow.Session.State.LeftY;
            events.Keys(a, InputState.currentTime, Key.W);
            yield return Ticks(game, 6);
            Assert.That(flow.Session.State.LeftY, Is.GreaterThan(y), "戻った端末で動く");
            // もう 1 台は逆向きに押して釣り合わせる。残っていれば、1 台目が離れた後に動き出す。
            if (other) { events.Keys(b, InputState.currentTime, Key.DownArrow); }
            else { Leave(a, how); }
            yield return Ticks(game, 6);
            y = flow.Session.State.LeftY;
            if (other) { Leave(a, how); }
            yield return Ticks(game, 6);
            if (other) { Assert.That(flow.Session.State.LeftY, Is.LessThan(y)); }
            else { Assert.That(flow.Session.State.LeftY, Is.EqualTo(y)); }
        }

        private static void Leave(Keyboard keyboard, string how)
        {
            switch (how)
            {
                case "removed": InputSystem.RemoveDevice(keyboard); break;
                case "disabled": InputSystem.DisableDevice(keyboard); break;
                default: InputSystem.ResetDevice(keyboard, true); break;
            }
        }

        private static void ComeBack(Keyboard keyboard, string how)
        {
            if (how == "removed") { InputSystem.AddDevice(keyboard); }
            if (how == "disabled") { InputSystem.EnableDevice(keyboard); }
        }

        /// <summary>処理落ちで方向を捨てた後、「やめる」へ戻したことを描く前の ↓ → Enter は承認にならない（3E10-02）。描いた後に選び直せば効く。</summary>
        [UnityTest]
        public IEnumerator AChoiceMadeBeforeTheRedrawDoesNotApprove()
        {
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            RallyGame.UseStoreForTests(store);
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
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
            using var settings = _keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new ProbeStore(Broken);
            ShowUnsaved(game, store, fromTitle);
            var flow = game.Flow;
            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.RemakeConfirm;
            Choose(game, Texts.RemakeItem);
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

        /// <summary>
        /// 同じフォーカスの状態が重ねて通知されても、受け取った取消・承認・メニューのクリックを捨てず、受付も止めない。
        /// 捨てると、取り消したつもりの確認が続く決定で承認になる。本当に失って戻った時は、前のクリックを捨てて選び直しを求める。
        /// </summary>
        [UnityTest]
        public IEnumerator RepeatedFocusNoticesKeepAcceptedInput(
            [Values(true, false)] bool fromTitle,
            [Values("cancelClick", "approveClick", "escapeAtOnce", "menuClick", "lostAndReturned", "repeatedLoss")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new ProbeStore(Broken);
            ShowUnsaved(game, store, fromTitle);
            var flow = game.Flow;
            var from = flow.Screen;
            game.Render();
            using var devices = _devices = new EventDevices();
            var keyboard = devices.AddKeyboard();
            if (path == "menuClick")
            {
                yield return PlayForReal(game);
                yield return Ticks(game, 35);
                PointerEvents.Click(Item(game.Hud.Root, Texts.RemakeItem));
                game.OnApplicationFocus(true);
                yield return Ticks(game, 4);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                yield break;
            }

            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            yield return Ticks(game, 35);
            devices.Stroke(keyboard, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 1)));
            if (path != "escapeAtOnce") { PointerEvents.Click(Item(game.Hud.Root, path == "approveClick" ? "つくりなおす" : "やめる")); }
            if (path is "lostAndReturned" or "repeatedLoss")
            {
                game.OnApplicationFocus(false);
                if (path == "repeatedLoss") { game.OnApplicationFocus(false); }
                game.OnApplicationFocus(true);
            }

            game.OnApplicationFocus(true);
            if (path == "escapeAtOnce")
            {
                devices.Stroke(keyboard, InputState.currentTime, Key.Escape);
                InputSystem.Update();
            }

            yield return Ticks(game, 4);
            if (path == "approveClick")
            {
                Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, flow.HasUnsaved), Is.EqualTo((from, 1, 0, false)));
                yield break;
            }

            if (path is "lostAndReturned" or "repeatedLoss") { Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0))); }
            else { Assert.That(flow.Screen, Is.EqualTo(from)); }
            devices.Stroke(keyboard, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, Broken)));
            Assert.That(flow.HasUnsaved, Is.True);
        }
    }
}
