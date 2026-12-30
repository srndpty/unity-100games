using System;
using System.Collections;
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
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復。</summary>
    public sealed class CoopSceneTests
    {
        private MemorySaveStore _firstStore;

        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp()
        {
            _firstStore = new MemorySaveStore();
            CoopGame.UseStoreForTests(_firstStore);
        }

        private EventDevices _devices;

        [TearDown]
        public void TearDown()
        {
            _devices?.Dispose();
            CoopGame.UseStoreForTests(null);
        }

        [UnityTest]
        public IEnumerator PilotEscapesInTheRealScene()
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
            Assert.That(game.Flow.Session.Finished, Is.True);
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement hud = null;
            panel.RegisterUIReloadCallback((_, element, _) => hud = element);
            yield return WaitFor(() => hud != null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(hud.Q<Label>("body").text,
                Is.EqualTo(string.Join("\n", Texts.ResultLines(game.Flow.View.Won, game.Flow.Clears))));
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
            Assert.That(game.Flow.MyRole, Is.EqualTo(Role.Librarian), "図書係で開始");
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
            Assert.That(game.Flow.Clears, Is.EqualTo(1), "クリア回数が読み戻る");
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
            Assert.That(colors, Has.Member(new Color(0.45f, 0.32f, 0.20f)), "扉の色が頂点カラーに出る");
        }

        [UnityTest]
        public IEnumerator TwoUdpPeersCompleteAllThreePuzzles()
        {
            yield return Load();
            var host = Find();
            var guest = Object.Instantiate(host);
            try
            {
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                StartNetworkMatch(host, MatchMode.Host);
                StartNetworkMatch(guest, MatchMode.Guest);
                for (var i = 0; i < 31; i++)
                {
                    guest.Flow.StepOneTick();
                    Exchange(host, guest);
                }

                yield return WaitFor(() =>
                {
                    Exchange(host, guest);
                    return guest.Flow.View.PartnerConnected;
                });
                Assert.That(guest.Flow.View.PartnerConnected, Is.True, host.Flow.Notice ?? guest.Flow.Notice);
                Assert.That(guest.Flow.View.SymbolOrder, Is.Empty);

                foreach (var symbol in host.Flow.View.SymbolOrder)
                {
                    Tap(guest, (FlowKey)((int)FlowKey.Button1 + symbol));
                    Exchange(host, guest);
                }

                Assert.That(guest.Flow.View.Puzzle, Is.EqualTo(1));
                for (var i = 0; i <= host.Settings.Rules.DisconnectTicks; i++)
                {
                    host.Flow.StepOneTick();
                }

                Assert.That(host.Flow.View.PartnerConnected, Is.False);
                var remaining = host.Flow.View.RemainingTicks;
                host.Flow.StepOneTick();
                Assert.That(host.Flow.View.RemainingTicks, Is.EqualTo(remaining));
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                StartNetworkMatch(guest, MatchMode.Guest);
                for (var i = 0; i < 30; i++)
                {
                    guest.Flow.StepOneTick();
                    Exchange(host, guest);
                }
                Assert.That(host.Flow.View.PartnerConnected, Is.True);
                Assert.That(guest.Flow.View.Puzzle, Is.EqualTo(1));
                Assert.That(guest.Flow.View.DialTarget, Is.EqualTo(new[] { -1, -1, -1 }));
                var targets = host.Flow.View.DialTarget;
                for (var dial = 0; dial < targets.Length; dial++)
                {
                    for (var turn = 0; turn < targets[dial]; turn++)
                    {
                        Tap(guest, FlowKey.Up);
                        Exchange(host, guest);
                    }

                    Tap(guest, FlowKey.Right);
                }

                Tap(host, FlowKey.Confirm);
                Tap(guest, FlowKey.Confirm);
                Exchange(host, guest);
                Assert.That(guest.Flow.View.Puzzle, Is.EqualTo(2));

                foreach (var button in host.Flow.View.MySwitchOrder)
                {
                    Tap(host, (FlowKey)((int)FlowKey.Button1 + button));
                }

                foreach (var button in guest.Flow.View.MySwitchOrder)
                {
                    Tap(guest, (FlowKey)((int)FlowKey.Button1 + button));
                    Exchange(host, guest);
                }

                host.Flow.StepOneTick();
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(host.Flow.View.DoorsOpen, Is.All.True);
                Assert.That(guest.Flow.View.DoorsOpen, Is.All.True);
                Assert.That(host.Flow.Clears, Is.EqualTo(1));
                Assert.That(guest.Flow.Clears, Is.EqualTo(1));
            }
            finally
            {
                Object.Destroy(guest.gameObject);
            }
        }

        private static void StartNetworkMatch(CoopGame game, MatchMode mode)
        {
            game.Flow.MenuClick(0.001, game.Flow.MenuVersion, (int)mode);
            game.Flow.StepOneTick();
            Assert.That(game.Flow.Mode, Is.EqualTo(mode));
        }

        private static void Exchange(CoopGame host, CoopGame guest)
        {
            guest.PumpUdp();
            host.PumpUdp();
            guest.PumpUdp();
        }

        private static void Tap(CoopGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            _firstStore.Content = SaveCodec.Encode(new CoopConfig(), 7);
            yield return Load();
            var game = Find();
            Assert.That(game.FirstStore, Is.SameAs(_firstStore));
            Assert.That(game.Flow.Clears, Is.EqualTo(7), "Awake の読み込みが差し替えた保存先に届く");
            var second = Object.Instantiate(game);
            try
            {
                Assert.That(second.FirstStore, Is.SameAs(_firstStore), "複製した進行役の Awake も同じ");
            }
            finally
            {
                Object.Destroy(second.gameObject);
            }

            if (Application.isBatchMode)
            {
                CoopGame.UseStoreForTests(null);
                yield return Load();
                Assert.That(Find().FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(CoopGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)CoopGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "two-keys-save.txt"))), "通常プレイは従来の場所");
        }

        /// <summary>保存し直した後も、押した場所には同じ項目が残る。続けて押したクリックが隣に効かない。</summary>
        [UnityTest]
        public IEnumerator RetryItemStaysInPlaceAfterSuccess([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績", WriteFailure = LongReason };
            ShowUnsaved(game, store, fromTitle);
            yield return Settle(game);
            var root = Root();
            var retry = Item(root, Texts.RetryItem).worldBound;
            store.WriteFailure = null;
            store.Content = SaveCodec.Encode(new CoopConfig(), 9);
            for (var click = 0; click < 3; click++)
            {
                Click(game, root, retry.center);
                yield return Settle(game);
            }

            Assert.That(game.Flow.Screen, Is.EqualTo(fromTitle ? FlowScreen.Title : FlowScreen.Result));
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(game.Flow.Clears, Is.EqualTo(10));
            var done = Item(root, Texts.SavedItem).worldBound;
            Assert.That(done.y, Is.EqualTo(retry.y).Within(0.5f));
            Assert.That(root.Q<Label>("menu-notice").text, Is.Empty);
        }

        /// <summary>「つくりなおす」は、確認を開いた項目とも、ふだんの項目とも重ならない所に出る。</summary>
        [UnityTest]
        public IEnumerator RepeatedClicksNeverPassTheRemakeQuestion([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            ShowUnsaved(game, store, fromTitle);
            yield return Settle(game);
            var root = Root();
            var opener = Item(root, Texts.RemakeItem).worldBound;
            Click(game, root, opener.center);
            yield return Settle(game);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            var remake = Item(root, "つくりなおす").worldBound;
            Assert.That(remake.xMin, Is.GreaterThan(opener.xMax), "開いた項目の右の外");
            AssertInside(root);
            for (var click = 0; click < 6; click++)
            {
                Click(game, root, opener.center);
                yield return Settle(game);
            }

            Assert.That(store.Content, Is.EqualTo("壊れた成績"));
            Assert.That(store.Writes, Is.Zero);
        }

        /// <summary>つくりなおした後に続けて押しても、同じ場所にあるのは結果の表示だけ。</summary>
        [UnityTest]
        public IEnumerator RemakeByMouseThenRepeatedClicksDoNothingElse()
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            ShowUnsaved(game, store, true);
            yield return Settle(game);
            var root = Root();
            Click(game, root, Item(root, Texts.RemakeItem).worldBound.center);
            yield return Settle(game);
            var remake = Item(root, "つくりなおす").worldBound.center;
            for (var click = 0; click < 4; click++)
            {
                Click(game, root, remake);
                yield return Settle(game);
            }

            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(root.Q<Label>("body").text, Is.EqualTo(Texts.Remade(1)));
        }

        /// <summary>長い失敗理由が 2 つ重なっても、全ての項目と案内が画面に収まる。</summary>
        [UnityTest]
        public IEnumerator LongReasonsKeepEveryItemOnScreen([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績", WriteFailure = LongReason };
            ShowUnsaved(game, store, fromTitle);
            SelectItem(game, Texts.RemakeItem);
            SelectItem(game, "つくりなおす");
            yield return Settle(game);
            AssertInside(Root());
            SelectItem(game, Texts.Return);
            yield return Settle(game);
            Assert.That(game.Flow.CurrentItems, Has.Member(Texts.RemakeItem));
            AssertInside(Root());
        }

        /// <summary>ロックした実ファイル（専用の一時フォルダ）を、実キーの長押しで保存し直す。</summary>
        [UnityTest]
        public IEnumerator HeldEnterRetriesALockedFileOnce()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "g097-scene-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            using var keyboard = new TestKeyboard();
            try
            {
                var path = System.IO.Path.Combine(folder, "two-keys-save.txt");
                System.IO.File.WriteAllText(path, SaveCodec.Encode(new CoopConfig(), 9));
                yield return Load();
                var game = Find();
                using (new System.IO.FileStream(
                    path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                {
                    ShowUnsaved(game, new FileSaveStore(path, SaveCodec.MaxFileBytes), true);
                }

                game.Flow.Start(InputState.currentTime);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                for (var i = 0; i < Texts.TitleItems.Length; i++) { yield return keyboard.Tap(Key.DownArrow); }
                yield return WaitFor(() => game.Flow.Cursor == Texts.TitleItems.Length);
                Assert.That(game.Flow.CurrentItems[game.Flow.Cursor], Is.EqualTo(Texts.RetryItem));
                keyboard.Hold(Key.Enter);
                yield return WaitFor(() => game.Flow.IsDone(game.Flow.Cursor));
                var until = Time.realtimeSinceStartup + 0.5f;
                while (Time.realtimeSinceStartup < until) { yield return null; }
                keyboard.Hold();
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(game.Flow.IsDone(game.Flow.Cursor), Is.True);
                Assert.That(
                    SaveCodec.TryDecode(System.IO.File.ReadAllText(path), new CoopConfig(), out var clears, out var reason),
                    Is.True, reason);
                Assert.That(clears, Is.EqualTo(10));
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// UI Toolkit のポインタイベントから、Button の clicked、進行役、Flow までの実際の経路で、やり直した項目の
        /// 位置を押し続ける。各クリックがその位置のボタンに届いたことも数える。
        /// </summary>
        [UnityTest]
        public IEnumerator PointerClicksOnTheFinishedItemDoNothingElse(
            [Values("結果で保存", "タイトルで保存", "タイトルで読みなおし")] string scene)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            var reread = scene == "タイトルで読みなおし";
            if (reread)
            {
                store.ReadFailure = "ロック中";
                game.ReinitializeForCaptureOrTests(store);
                store.ReadFailure = null;
            }
            else
            {
                store.Content = SaveCodec.Encode(new CoopConfig(), 9);
                store.WriteFailure = "書き込み不可";
                ShowUnsaved(game, store, scene == "タイトルで保存");
                store.WriteFailure = null;
            }

            yield return PlayForReal(game);
            var root = Root();
            var screen = game.Flow.Screen;
            var point = Item(root, reread ? Texts.RereadItem : Texts.RetryItem).worldBound.center;
            Assert.That(PointerClick(root, point), Is.EqualTo(1));
            Assert.That(PointerClick(root, point), Is.EqualTo(1), "同じフレームの 2 回目");
            yield return WaitFor(() => game.Flow.IsDone(game.Flow.Cursor));
            yield return Ticks(game, 2);
            for (var click = 0; click < 5; click++)
            {
                Assert.That(PointerClick(root, point), Is.EqualTo(1), "結果の表示に届く");
                yield return Ticks(game, 2);
                Assert.That(game.Flow.Screen, Is.EqualTo(screen));
                Assert.That(game.Flow.IsDone(game.Flow.Cursor), Is.True);
            }

            Assert.That(store.Writes, Is.EqualTo(reread ? 0 : 1));
            Assert.That(store.Content, Is.EqualTo(reread ? "壊れた成績" : SaveCodec.Encode(new CoopConfig(), 10)));
        }

        /// <summary>同じ経路で、確認を開いた位置を押し続けても通過せず、「つくりなおす」を押したときだけ書く。</summary>
        [UnityTest]
        public IEnumerator PointerClicksNeverPassTheRemakeQuestion([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            ShowUnsaved(game, store, fromTitle);
            yield return PlayForReal(game);
            var root = Root();
            var opener = Item(root, Texts.RemakeItem).worldBound.center;
            Assert.That(PointerClick(root, opener), Is.EqualTo(1));
            Assert.That(PointerClick(root, opener), Is.EqualTo(1), "同じフレームの 2 回目");
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.RemakeConfirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            for (var click = 0; click < 6; click++)
            {
                yield return Ticks(game, 2);
                PointerClick(root, opener);
            }

            yield return Ticks(game, 2);
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo("壊れた成績"));
            if (game.Flow.Screen != FlowScreen.RemakeConfirm)
            {
                PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.RemakeConfirm);
                yield return Ticks(game, 2);
            }

            Assert.That(PointerClick(root, Item(root, "つくりなおす").worldBound.center), Is.EqualTo(1));
            yield return WaitFor(() => store.Writes == 1);
            Assert.That(store.Content, Is.EqualTo(SaveCodec.Encode(new CoopConfig(), 1)));
        }

        /// <summary>項目の意味が変わった後、描き直す前の古いボタンに届いたクリックは、どれも効かない。</summary>
        [UnityTest]
        public IEnumerator LateClickOnAnOldButtonDoesNothing(
            [Values("再試行", "読みなおし", "確認を開く", "確認をやめる", "つくりなおす")] string action)
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            if (action == "再試行") { (store.Content, store.WriteFailure) = (SaveCodec.Encode(new CoopConfig(), 9), "書き込み不可"); }
            if (action == "読みなおし") { store.ReadFailure = "ロック中"; }
            if (action == "読みなおし") { game.ReinitializeForCaptureOrTests(store); }
            else { ShowUnsaved(game, store, false); }
            (store.ReadFailure, store.WriteFailure) = (null, null);
            var flow = game.Flow;
            if (action is "確認をやめる" or "つくりなおす") { SelectItem(game, Texts.RemakeItem); }
            yield return PlayForReal(game);
            var root = Root();
            var items = root.Q("items");
            var old = new Button[items.childCount];
            for (var i = 0; i < old.Length; i++) { old[i] = (Button)items[i]; }

            // 同じフレームの中で、画面を描かずに Flow だけを進める
            SelectItem(game, action switch
            {
                "再試行" => Texts.RetryItem,
                "読みなおし" => Texts.RereadItem,
                "確認を開く" => Texts.RemakeItem,
                "確認をやめる" => "やめる",
                _ => "つくりなおす",
            });
            var before = (flow.Screen, store.Writes, string.Join("|", flow.CurrentItems));
            foreach (var button in old)
            {
                Assert.That(button.panel, Is.Not.Null, "古いボタンがまだ画面にある");
                Assert.That(PointerClick(root, button.worldBound.center), Is.EqualTo(1), button.text);
            }

            yield return Ticks(game, 3);
            Assert.That((flow.Screen, store.Writes, string.Join("|", flow.CurrentItems)), Is.EqualTo(before));

            // 描き直したボタンなら効く
            Assert.That(PointerClick(root, Item(root, flow.CurrentItems[0]).worldBound.center), Is.EqualTo(1));
            yield return Ticks(game, 3);
            Assert.That(flow.Screen, Is.Not.EqualTo(before.Screen));
        }

        /// <summary>台本ではなく、実際の時計と入力で進める状態にする。</summary>
        private static IEnumerator PlayForReal(CoopGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return Settle(game);
            yield return Ticks(game, 2);
        }

        private static IEnumerator Ticks(CoopGame game, int count)
        {
            var until = game.Flow.Tick + count;
            yield return WaitFor(() => game.Flow.Tick >= until);
            Assert.That(game.Flow.Tick, Is.GreaterThanOrEqualTo(until), "時計が進む");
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

        private static readonly string LongReason =
            "The process cannot access the file 'C:\\Users\\" + new string('あ', 400) + "' because it is being used by another process.";

        private static void ShowUnsaved(CoopGame game, ISaveStore store, bool fromTitle)
        {
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            if (fromTitle) { SelectItem(game, "タイトルへ"); }
        }

        private static void SelectItem(CoopGame game, string label)
        {
            var flow = game.Flow;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, Array.IndexOf(flow.CurrentItems, label));
            flow.StepOneTick();
        }

        /// <summary>その位置に見えている項目を押す（項目がなければ何もしない）。</summary>
        private static void Click(CoopGame game, VisualElement root, Vector2 position)
        {
            var items = root.Q("items");
            for (var i = 0; i < items.childCount; i++)
            {
                if (items[i].worldBound.Contains(position))
                {
                    game.Flow.MenuClick(game.Flow.TimeOf(game.Flow.Tick) + 0.001, game.Flow.MenuVersion, i);
                    game.Flow.StepOneTick();
                    return;
                }
            }
        }

        private static IEnumerator Settle(CoopGame game)
        {
            game.Render();
            for (var i = 0; i < 3; i++) { yield return null; }
        }

        private static VisualElement Root() => Object.FindAnyObjectByType<CoopGame>().Hud.Root;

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
            var card = root.Q("menu")[0].worldBound;
            root.Q("menu").Query<VisualElement>().ForEach(element =>
            {
                if (element is not (Button or Label) || element.worldBound.height <= 0) { return; }
                var bound = element.worldBound;
                Assert.That(bound.yMin, Is.GreaterThanOrEqualTo(screen.yMin - 0.5f), element.name);
                Assert.That(bound.yMax, Is.LessThanOrEqualTo(screen.yMax + 0.5f), element.name);
                Assert.That(bound.xMin, Is.GreaterThanOrEqualTo(card.xMin - 0.5f), element.name);
                Assert.That(bound.xMax, Is.LessThanOrEqualTo(card.xMax + 0.5f), element.name);
            });
            var items = root.Q("items");
            for (var i = 0; i < items.childCount; i++)
            {
                Assert.That(items[i].worldBound.height, Is.GreaterThan(30), "潰れていない");
            }
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Coop");
            var game = Object.FindAnyObjectByType<CoopGame>();
            Assert.That(game, Is.Not.Null, "Coop シーン（CoopSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static CoopGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<CoopGame>();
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
        public IEnumerator BoundaryPointer([Values("submit", "cancel", "focus", "late", "mixed", "other", "again", "normal", "duplicate", "reopen", "disable", "disabled")] string path)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = "壊れた成績";
            yield return Load();
            var game = Find();
            var store = _firstStore;
            var flow = game.Flow;
            var old = InputState.currentTime;
            SelectItem(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var yes = Item(Root(), "つくりなおす");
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

                if (path == "duplicate") { game.OnApplicationFocus(true); }
                if (path == "reopen")
                {
                    Tap(game, FlowKey.Back);
                    SelectItem(game, Texts.RemakeItem);
                    game.Render();
                }

                if (path == "other")
                {
                    var no = Item(Root(), "やめる");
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
                    Assert.That(PointerClick(Root(), yes.worldBound.center), Is.EqualTo(1));
                    yield return Ticks(game, 5);
                    Assert.That(store.Writes, Is.EqualTo(1));
                }
            }
        }
        [UnityTest]
        public IEnumerator BoundaryKeyboard([Values(false, true)] bool oldDirection,
            [Values(false, true)] bool oldDecision)
        {
            _firstStore.Content = "壊れた成績";
            using var keys = new TestKeyboard();
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            var old = InputState.currentTime;
            yield return null;
            SelectItem(game, Texts.RemakeItem);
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
            Assert.That(flow.Screen, Is.EqualTo(oldDecision || remake ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            if (!remake) { Assert.That(_firstStore.Content, Is.EqualTo("壊れた成績")); }
        }

        [UnityTest]
        public IEnumerator BoundaryFirstDisplayAndRestore([Values] bool restore)
        {
            using var keys = new TestKeyboard();
            _firstStore.Content = "壊れた成績";
            yield return Load();
            var game = Find();
            var flow = game.Flow;
            // App の境界と同時、HUD の初回反映より前の押下を観測する。
            var old = InputState.currentTime;
            yield return null;
            SelectItem(game, Texts.RemakeItem);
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

        /// <summary>
        /// 処理落ちで Tick を飛ばす間の取消と方向（「やめる」への選び直し）を失って、後の決定・クリックが承認にならない。
        /// 画面を見て選び直した決定は 1 回で効く。
        /// heldClick は止まる前から押していた承認のボタンを、曖昧な決定の結果を描いた後に離す。
        /// </summary>
        [UnityTest]
        public IEnumerator AStallDoesNotTurnACancelIntoAnApproval(
            [Values("title", "result")] string question,
            [Values("escape", "noClick", "direction", "olderClick", "heldClick", "redraw", "fresh")] string path)
        {
            using var settings = new TestKeyboard();
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore { Content = "壊れた成績" };
            var original = store.Content;
            ShowUnsaved(game, store, question == "title");
            var flow = game.Flow;
            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.RemakeConfirm;
            SelectItem(game, Texts.RemakeItem);
            Assert.That(flow.Screen, Is.EqualTo(asking));
            game.Render();
            yield return PlayForReal(game);
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            if (path != "noClick")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                yield return Ticks(game, 4);
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }

            var yes = Item(Root(), "つくりなおす");
            using var trace = new PointerTrace(yes);
            var tick = flow.Tick;
            var began = InputState.currentTime;
            if (path is "olderClick" or "heldClick") { PointerEvents.Down(yes); }
            System.Threading.Thread.Sleep(400);
            if (path == "noClick") { PointerEvents.Click(Item(Root(), "やめる")); }
            System.Threading.Thread.Sleep(200);
            var during = InputState.currentTime - 0.2;
            if (path == "escape") { devices.Stroke(a, during, Key.Escape); }
            if (path is "direction" or "olderClick" or "heldClick" or "redraw") { devices.Stroke(a, during, Key.UpArrow); }
            if (path == "heldClick") { devices.Stroke(a, during + 0.001, Key.Enter); }
            if (path is not ("escape" or "noClick"))
            {
                yield return null;
                Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 1)), "方向は飛ばされた");
            }

            if (path is not ("noClick" or "heldClick")) { devices.Stroke(b, InputState.currentTime, Key.Enter); }
            if (path == "redraw")
            {
                devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                devices.Stroke(b, InputState.currentTime, Key.Enter);
            }

            if (path is "olderClick" or "heldClick") { PointerEvents.Up(yes); }
            if (path == "noClick") { PointerEvents.Click(yes); }
            if (path is "olderClick" or "heldClick" or "noClick") { Assert.That((trace.Downs, trace.Ups, trace.Clicks), Is.EqualTo((1, 1, 1)), "UI には届いている"); }
            yield return null;
            Assert.That((flow.Tick - tick) / 60d, Is.LessThan(InputState.currentTime - began - 0.2), "Tick を飛ばしている");
            yield return Ticks(game, 4);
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

            if (path == "heldClick")
            {
                Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 1)));
                PointerEvents.Click(yes);
                yield return Ticks(game, 4);
                AssertApproved();
                yield break;
            }

            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((asking, 0)));
            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Ticks(game, 4);
            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Ticks(game, 4);
            AssertApproved();

            void AssertApproved()
            {
                Assert.That((flow.Screen, store.Writes, store.Content), Is.EqualTo((asking, 1, SaveCodec.Encode(new CoopConfig(), 1))));
            }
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
            const string original = "壊れた記録";
            var store = new MemorySaveStore { Content = original };
            ShowUnsaved(game, store, fromTitle);
            var flow = game.Flow;
            var from = flow.Screen;
            const FlowScreen asking = FlowScreen.RemakeConfirm;
            SelectItem(game, Texts.RemakeItem);
            Assert.That(flow.Screen, Is.EqualTo(asking));
            game.Render();
            yield return PlayForReal(game);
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
                Assert.That((store.Writes, store.Content), Is.EqualTo((0, original)));
            }

            void AssertApproved()
            {
                Assert.That((store.Writes, store.Content), Is.EqualTo((1, SaveCodec.Encode(new CoopConfig(), 1))));
            }
        }
    }
}
