using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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
    public sealed class DeductionSceneTests
    {
        private MemorySaveStore _firstStore;
        private TestKeyboard _keyboard;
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
            DeductionGame.UseStoreForTests(_firstStore);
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
            _keyboard?.Dispose();
            DeductionGame.UseStoreForTests(null);
            Assert.That(InputStateSnapshot(), Is.EqualTo(_inputState));
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            yield return Load();
            var settings = Find().Settings;
            _firstStore.Content = SaveCodec.Encode(settings.Rules, 7, 3);
            yield return Load();
            var game = Find();
            Assert.That(game.FirstStore, Is.SameAs(_firstStore));
            Assert.That((game.Flow.CrewWins, game.Flow.ImpostorWins), Is.EqualTo((7, 3)), "Awake の読み込みが差し替えた保存先に届く");
            if (Application.isBatchMode)
            {
                DeductionGame.UseStoreForTests(null);
                yield return Load();
                Assert.That(Find().FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(DeductionGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)DeductionGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "among-rooms-save.txt"))), "通常プレイは従来の場所");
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
                Assert.That(++guard, Is.LessThan(Pilot.MaxSteps), "操縦が長すぎる");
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
                Is.EqualTo(string.Join("\n", Texts.ResultLines(game.Flow.View, game.Flow.CrewWins, game.Flow.ImpostorWins))));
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
            Assert.That(game.Flow.View.Players.Length, Is.EqualTo(4), "4人で開始");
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
            Assert.That(game.Flow.CrewWins + game.Flow.ImpostorWins, Is.EqualTo(1), "勝敗記録が読み戻る");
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
            Assert.That(colors, Has.Member(new Color(0.85f, 0.30f, 0.30f)), "P1の色が頂点カラーに出る");
        }

        [UnityTest]
        public IEnumerator GuestViewDoesNotRevealImpostor()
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

                Assert.That(guest.Flow.WaitingForMatch, Is.False, "正規の P2 が接続済み");
                Assert.That(guest.Flow.View.IAmImpostor, Is.EqualTo(host.Flow.Session.ViewFor(1).IAmImpostor));
                Assert.That(guest.Flow.View.Me, Is.EqualTo(1));
                Assert.That(guest.Flow.View.ImpostorId, Is.EqualTo(-1),
                    "決着前に妨害者は分からない");

                using var other = new UdpClient(0);
                var hostEndpoint = new IPEndPoint(IPAddress.Loopback, host.LocalUdpEndpoint.Port);
                var guestEndpoint = new IPEndPoint(IPAddress.Loopback, guest.LocalUdpEndpoint.Port);
                Tap(guest, FlowKey.Button6);
                var move = guest.Flow.TakeOutgoing().Find(packet =>
                    PacketCodec.TryDecodeAction(packet, out var action, out _, out _) &&
                    action.Kind == ActionKind.Move);
                Assert.That(move, Is.Not.Null);
                Assert.That(PacketCodec.TryDecodeAction(move, out _, out var match, out var connection), Is.True);
                var hello = PacketCodec.EncodeAction(
                    new PlayerAction(1, 1, ActionKind.Heartbeat, 0), Guid.Empty, Guid.NewGuid());
                other.Send(hello, hello.Length, hostEndpoint);
                other.Send(move, move.Length, hostEndpoint);
                var view = host.Flow.Session.ViewFor(1);
                view.IAmImpostor = !view.IAmImpostor;
                var forged = PacketCodec.EncodeView(view, match, long.MaxValue, connection, default);
                other.Send(forged, forged.Length, guestEndpoint);
                for (var i = 0; i < 5; i++)
                {
                    Exchange(host, guest);
                    yield return null;
                }

                Assert.That(host.Flow.View.Players[1].Room, Is.Zero, "別ソケットからの操作は適用しない");
                Assert.That(other.Available, Is.Zero, "別ソケットに P2 のビューを送らない");
                Assert.That(guest.Flow.View.IAmImpostor, Is.EqualTo(host.Flow.Session.ViewFor(1).IAmImpostor));

                Tap(guest, FlowKey.Button5);
                Exchange(host, guest);
                Assert.That(host.Flow.View.Players[1].Room, Is.EqualTo(4), "正規の P2 は操作を継続できる");
                Assert.That(guest.Flow.View.Players[1].Room, Is.EqualTo(4));
            }
            finally
            {
                Object.Destroy(guest.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator HudUpdatesPartialTaskAndEqualLengthLog()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var flow = game.Flow;
            Assert.That(flow.View.IAmImpostor, Is.False);
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement root = null;
            panel.RegisterUIReloadCallback((_, element, _) => root = element);
            yield return WaitFor(() => root != null);
            Assert.That(root, Is.Not.Null);
            var first = flow.View.MyTasks[0];
            Tap(game, (FlowKey)((int)FlowKey.Button1 + first.Room));
            game.Render();
            Assert.That(root.Q<Label>("task").text, Does.Contain("0/4"));
            Tap(game, FlowKey.Task);
            game.Render();
            Assert.That(root.Q<Label>("task").text, Does.Contain("1/4"));
            Assert.That(flow.View.TasksDoneTotal, Is.Zero);

            Tap(game, FlowKey.Emergency);
            var seq = 100L;
            for (var i = 0; i < DeductionSession.MaxLogEntries; i++)
            {
                flow.Session.Apply(new PlayerAction(0, ++seq, ActionKind.Say, 1));
            }

            game.Render();
            Assert.That(root.Q<Label>("log").text, Does.EndWith("P1「P2 が怪しい」"));
            flow.Session.Apply(new PlayerAction(0, ++seq, ActionKind.Say, 2));
            game.Render();
            Assert.That(root.Q<Label>("log").text, Does.EndWith("P1「P3 が怪しい」"));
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
                // 結果の画面には未保存の勝敗があるので、読み直しは「再試行」に含まれる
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
                yield return Ticks(game, DeductionFlow.GuardTicks + 2);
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
                    Assert.That(root.Q<Label>("body").text, Is.EqualTo("通算 クルー7勝／妨害者3勝"));
                    Assert.That(notice, Is.EqualTo(Texts.ReadBack));
                    break;
                case "つくりなおす":
                    Assert.That(store.Content, Is.EqualTo(Record(game, 1, 0)));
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
            for (var i = 0; i < DeductionFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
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

        /// <summary>保存と通信の長い失敗理由が同時に出ても、全ての項目と案内が画面に収まり、クリックで選べる。</summary>
        [UnityTest]
        public IEnumerator LongReasonsKeepEveryItemUsable([Values(true, false)] bool fromTitle)
        {
            yield return Load();
            var game = Find();
            var reason = string.Concat(Enumerable.Repeat("とても長い失敗の理由 C:/users/someone/very/long/path/", 12));
            var store = new MemorySaveStore { Content = Broken, WriteFailure = reason };
            ShowUnsaved(game, store, fromTitle);
            game.Flow.FailTransport("UDP 通信に失敗しました：" + reason);
            yield return PlayForReal(game);
            var root = game.Hud.Root;
            foreach (var label in new[] { Texts.RemakeItem, "つくりなおす" })
            {
                AssertInside(root);
                Assert.That(PointerClick(root, Item(root, label).worldBound.center), Is.EqualTo(1));
                yield return Ticks(game, DeductionFlow.GuardTicks + 2);
            }

            AssertInside(root);
            var notice = root.Q<Label>("menu-notice");
            var transport = root.Q<Label>("menu-transport");
            Assert.That(notice.text.Split('\n'), Has.Length.EqualTo(3), "未保存・書けない・読めない");
            Assert.That(transport.text, Does.StartWith("UDP 通信に失敗しました"));
            foreach (var text in new[] { notice, transport })
            {
                var unwrapped = text.MeasureTextSize(
                    text.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                Assert.That(text.worldBound.height, Is.GreaterThan(unwrapped.y + 10f), "長い理由は折り返して全て見せる");
            }

            store.WriteFailure = null;
            Assert.That(PointerClick(root, Item(root, Texts.RemakeItem).worldBound.center), Is.EqualTo(1));
            yield return Ticks(game, DeductionFlow.GuardTicks + 2);
            Assert.That(PointerClick(root, Item(root, "つくりなおす").worldBound.center), Is.EqualTo(1));
            yield return WaitFor(() => store.Writes == 1);
            yield return Ticks(game, 2);
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(notice.text, Is.EqualTo(Texts.Saved));
            Assert.That(transport.text, Does.StartWith("UDP 通信に失敗しました"), "保存できても通信の案内は残る");
        }

        /// <summary>遊んでいる間の未保存と通信の案内は、重ならずに両方出る。</summary>
        [UnityTest]
        public IEnumerator PlayShowsBothNoticesSeparately()
        {
            yield return Load();
            var game = Find();
            ShowUnsaved(game, new MemorySaveStore { WriteFailure = "書き込み不可" }, false);
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            game.Flow.FailTransport("UDP 通信に失敗しました：" + new string('長', 300));
            game.Render();
            yield return null;
            yield return null;
            var root = game.Hud.Root;
            var (notice, transport) = (root.Q<Label>("notice"), root.Q<Label>("transport"));
            Assert.That(notice.text, Is.EqualTo("未保存の勝敗があります。"));
            Assert.That(transport.text, Does.StartWith("UDP 通信に失敗しました"));
            foreach (var label in new[] { notice, transport })
            {
                Assert.That(label.worldBound.height, Is.GreaterThan(5));
                Assert.That(label.worldBound.xMin, Is.GreaterThanOrEqualTo(root.worldBound.xMin - 0.5f));
                Assert.That(label.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax + 0.5f));
            }

            Assert.That(notice.worldBound.Overlaps(transport.worldBound), Is.False);
        }

        /// <summary>ロックした実ファイル（専用の一時フォルダ）を、実キーの長押しで 1 回だけ保存し直す。</summary>
        [UnityTest]
        public IEnumerator HeldEnterRetriesALockedFileOnce()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "g098-scene-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            using var keyboard = new TestKeyboard();
            try
            {
                yield return Load();
                var game = Find();
                var path = System.IO.Path.Combine(folder, "among-rooms-save.txt");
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
                yield return Ticks(game, DeductionFlow.GuardTicks * 2);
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
        /// 実際の UDP と毎フレームの処理で、両方の保存が例外を出しても、結果が届き、確認を開いたまま待て、次の試合へ移る。
        /// 例外は、それぞれログに 1 回だけ残る。
        /// </summary>
        [UnityTest]
        public IEnumerator RealUdpMatchSurvivesStoreExceptions()
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                var hostStore = new ProbeStore { WriteThrows = true };
                var guestStore = new ProbeStore(Broken) { WriteThrows = true };
                host.ReinitializeForCaptureOrTests(hostStore);
                guest.ReinitializeForCaptureOrTests(guestStore);
                StartNetworkMatch(host, MatchMode.Host);
                StartNetworkMatch(guest, MatchMode.Guest);
                yield return PlayForReal(host);
                yield return PlayForReal(guest);
                yield return WaitFor(() => !guest.Flow.WaitingForMatch);
                Assert.That(guest.Flow.WaitingForMatch, Is.False, "つながる");
                var port = guest.LocalUdpEndpoint.Port;

                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
                CrewWins(host.Flow.Session);
                yield return WaitFor(() => guest.Flow.Screen == FlowScreen.Result);
                Assert.That((host.Flow.Screen, guest.Flow.Screen), Is.EqualTo((FlowScreen.Result, FlowScreen.Result)));
                Assert.That((host.Flow.CrewWins, guest.Flow.CrewWins), Is.EqualTo((1, 1)));
                Assert.That((hostStore.WriteCalls, guestStore.WriteCalls), Is.EqualTo((1, 0)), "読めない記録には書かない");

                // 参加側が確認を開いている間も、同じ口でつながり続ける
                yield return ChooseForReal(guest, Texts.RemakeItem);
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                yield return Ticks(guest, 40);
                Assert.That(guest.LocalUdpEndpoint.Port, Is.EqualTo(port));
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
                yield return ChooseForReal(guest, "つくりなおす");
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(guestStore.Content, Is.EqualTo(Broken));

                // もう一度開いた確認は、ホストが次の試合を始めると閉じる
                yield return ChooseForReal(guest, Texts.RemakeItem);
                yield return ChooseForReal(host, "もう一度");
                yield return WaitFor(() => guest.Flow.Screen == FlowScreen.Play);
                Assert.That((host.Flow.Screen, guest.Flow.Screen), Is.EqualTo((FlowScreen.Play, FlowScreen.Play)));

                // 2 試合目は、ホストは保存でき、参加側は元の記録を読めるようになっている
                hostStore.WriteThrows = guestStore.WriteThrows = false;
                guestStore.Memory.Content = Record(guest, 20, 30);
                CrewWins(host.Flow.Session);
                yield return WaitFor(() => guest.Flow.Screen == FlowScreen.Result);
                Assert.That(hostStore.Content, Is.EqualTo(Record(host, 2, 0)));
                Assert.That(guestStore.Content, Is.EqualTo(Record(guest, 22, 30)));
                Assert.That(guest.LocalUdpEndpoint.Port, Is.EqualTo(port), "口を開き直していない");
                Assert.That((host.Flow.TransportNotice, guest.Flow.TransportNotice), Is.EqualTo(((string)null, (string)null)));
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

        /// <summary>保存の例外が出たそのフレームのうちに、結果を送り、描く。</summary>
        [UnityTest]
        public IEnumerator ThrowingFrameStillSendsAndDraws()
        {
            yield return Load();
            var host = Find();
            host.ReinitializeForCaptureOrTests(new ProbeStore { WriteThrows = true });
            StartNetworkMatch(host, MatchMode.Host);
            yield return PlayForReal(host);
            Assert.That(host.Flow.ReceivePacket(PacketCodec.EncodeAction(
                new PlayerAction(1, 1, ActionKind.Heartbeat, 0), Guid.Empty, Guid.NewGuid())), Is.True);
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException.*書く"));
            CrewWins(host.Flow.Session);
            for (var i = 0; i < 100000 && host.Flow.Screen != FlowScreen.Result; i++) { yield return null; }
            Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(host.Flow.TakeOutgoing(), Is.Empty, "次のフレームまで送信を待たせない");
            Assert.That(host.Flow.TakeEvents(), Is.Empty, "ゴールの音と表示も同じフレームで出す");
            Assert.That(host.Hud.Root.Q<Label>("body").text, Does.Contain("（未保存分を含む）"));
            yield return null;
            Assert.That(
                host.Hud.Root.Q<Label>("menu-transport").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "空の欄は場所を取らない");
            host.ReinitializeForCaptureOrTests(new MemorySaveStore());
        }

        /// <summary>1 回の受け渡しで保存の例外が出ても、たまった受信と送信を済ませてから伝える。</summary>
        [UnityTest]
        public IEnumerator PumpFinishesTheExchangeBeforeThrowing()
        {
            yield return Load();
            var host = Find();
            var guest = Object.Instantiate(host);
            try
            {
                var store = new ProbeStore { WriteThrows = true };
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(store);
                StartNetworkMatch(host, MatchMode.Host);
                StartNetworkMatch(guest, MatchMode.Guest);
                for (var i = 0; i < 31; i++)
                {
                    guest.Flow.StepOneTick();
                    Exchange(host, guest);
                }

                // 結果と次の試合を、参加側が受け取る前に続けて送る
                CrewWins(host.Flow.Session);
                host.Flow.StepOneTick();
                host.PumpUdp();
                Choose(host, "もう一度");
                host.PumpUdp();
                Tap(guest, FlowKey.Back);
                for (var i = 0; i < 31; i++) { guest.Flow.StepOneTick(); }
                Assert.That(guest.PumpUdp, Throws.InstanceOf<NotSupportedException>());
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.Play), "例外の後ろにたまっていた次の試合まで届く");
                Assert.That(guest.Flow.CrewWins, Is.EqualTo(1));
                Assert.That(guest.Flow.TakeOutgoing(), Is.Empty, "送る分も残さない");
                Assert.That(guest.PumpUdp, Throws.Nothing);
            }
            finally
            {
                Object.Destroy(guest.gameObject);
            }
        }

        /// <summary>
        /// 1 つのシーンで 2 台ぶんを描く。複製しただけでは同じ HUD を取り合うので、Awake の前に専用のパネルを渡す。
        /// </summary>
        private static (DeductionGame Guest, GameObject Panel) CloneWithOwnHud(DeductionGame host)
        {
            var panel = Object.Instantiate(Object.FindAnyObjectByType<PanelRenderer>());
            host.gameObject.SetActive(false);
            var guest = Object.Instantiate(host);
            typeof(DeductionGame).GetField("panel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(guest, panel);
            host.gameObject.SetActive(true);
            guest.gameObject.SetActive(true);
            return (guest, panel.gameObject);
        }

        /// <summary>同じフレームで再試行と受信の両方の保存が例外を出したら、残りを終えて、先の例外を元のまま伝える。</summary>
        [UnityTest]
        public IEnumerator FirstOfTwoSaveErrorsInAFrameIsKept()
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                var store = new ProbeStore { WriteThrows = true };
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(store);
                yield return WaitFor(() => guest.Hud != null);
                Connect(host, guest);
                CrewWins(host.Flow.Session);
                host.Flow.StepOneTick();
                host.PumpUdp();
                Assert.That(guest.PumpUdp, Throws.InstanceOf<NotSupportedException>());
                Assert.That(guest.Flow.Screen, Is.EqualTo(FlowScreen.Result));

                // 次の試合とその決着を届けておき、同じフレームで再試行も選ぶ
                Choose(host, "もう一度");
                CrewWins(host.Flow.Session);
                host.Flow.StepOneTick();
                host.PumpUdp();
                var flow = guest.Flow;
                for (var i = 0; i < DeductionFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
                flow.TakeOutgoing();
                Exception first = null;
                store.BeforeWrite = () => store.BeforeWrite = () => first = store.LastInjected;
                var now = flow.TimeOf(flow.Tick) + 0.001;
                flow.MenuClick(now, flow.MenuVersion, Array.IndexOf(flow.CurrentItems, Texts.RetryItem));
                var thrown = Assert.Catch(() => guest.PlayFrame(flow.TimeOf(flow.Tick + 1) + 0.001));

                Assert.That(store.WriteCalls, Is.EqualTo(3), "最初の決着・再試行・次の決着");
                Assert.That(first, Is.Not.Null.And.Not.SameAs(store.LastInjected));
                Assert.That(thrown, Is.SameAs(first));
                Assert.That(thrown.StackTrace, Does.Contain(nameof(ProbeStore.TryWrite)));
                Assert.That((flow.Screen, flow.CrewWins, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, 2, true)), "受信まで済む");
                Assert.That(flow.TakeOutgoing(), Is.Empty, "送信まで済む");
                Assert.That(guest.Hud.Root.Q<Label>("body").text, Does.Contain("クルー2勝"), "描画まで済む");
                Assert.That(guest.Hud.Root.Q<Label>("menu-notice").text, Does.Contain("書く 3"), "後の失敗の理由も画面に出る");
                Assert.That(() => guest.PlayFrame(flow.TimeOf(flow.Tick + 1) + 0.001), Throws.Nothing, "一度だけ伝わる");
            }
            finally
            {
                Object.Destroy(guest.gameObject);
                Object.Destroy(guestPanel);
            }
        }

        /// <summary>保存以外の例外では、その場で止まり、残りのパケットを当てない。先に起きた保存の例外は、後で伝わる。</summary>
        [UnityTest]
        public IEnumerator OtherErrorsStopTheExchangeAtOnce()
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                var store = new ProbeStore { WriteThrows = true };
                host.ReinitializeForCaptureOrTests(store);
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Connect(host, guest);

                // 呼びかけと移動を続けて届け、進行の側だけを壊す
                for (var i = 0; i < 30; i++) { guest.Flow.StepOneTick(); }
                Tap(guest, FlowKey.Button3);
                guest.PumpUdp();
                var session = host.Flow.Session;
                var property = typeof(DeductionFlow).GetProperty(nameof(DeductionFlow.Session));
                property.SetValue(host.Flow, null);
                Assert.That(host.PumpUdp, Throws.InstanceOf<NullReferenceException>());
                property.SetValue(host.Flow, session);
                host.PumpUdp();
                Assert.That(session.ViewFor(1).Players[1].Room, Is.EqualTo(2), "残りのパケットは当てられずに残っていた");

                // 保存の例外の後、同じフレームで別の例外が出る
                for (var i = 0; i < 30; i++) { guest.Flow.StepOneTick(); }
                guest.PumpUdp();
                CrewWins(session);
                store.BeforeWrite = () => property.SetValue(host.Flow, null);
                var now = host.Flow.TimeOf(host.Flow.Tick + 1) + 0.001;
                Assert.That(() => host.PlayFrame(now), Throws.InstanceOf<NullReferenceException>());
                property.SetValue(host.Flow, session);
                var later = Assert.Catch(() => host.PlayFrame(now));
                Assert.That(later, Is.SameAs(store.LastInjected).And.Not.Null, "保存の例外も失わない");
            }
            finally
            {
                Object.Destroy(guest.gameObject);
                Object.Destroy(guestPanel);
            }
        }

        private static void Connect(DeductionGame host, DeductionGame guest)
        {
            StartNetworkMatch(host, MatchMode.Host);
            StartNetworkMatch(guest, MatchMode.Guest);
            for (var i = 0; i < 31; i++)
            {
                guest.Flow.StepOneTick();
                Exchange(host, guest);
            }

            Assert.That(guest.Flow.WaitingForMatch, Is.False, "つながる");
        }

        private const string Broken = "壊れた記録";

        private static string Record(DeductionGame game, int crew, int impostor) =>
            SaveCodec.Encode(game.Settings.Rules, crew, impostor);

        /// <summary>始まったばかりの試合を、会議と投票でクルーの勝ちにする。</summary>
        private static void CrewWins(DeductionSession session)
        {
            var sequence = 1000000L;
            var impostor = Enumerable.Range(0, 4).Single(player => session.ViewFor(player).IAmImpostor);
            Assert.That(session.Apply(new PlayerAction(0, ++sequence, ActionKind.Emergency, 0)), Is.True);
            for (var left = session.PhaseTicksLeft; left > 0; left--) { session.Advance(); }
            for (var player = 0; player < 4; player++)
            {
                Assert.That(session.Apply(new PlayerAction(player, ++sequence, ActionKind.Vote, impostor)), Is.True);
            }

            Assert.That((session.Finished, session.CrewWon), Is.EqualTo((true, true)));
        }

        private static void ShowUnsaved(DeductionGame game, ISaveStore store, bool fromTitle)
        {
            game.ReinitializeForCaptureOrTests(store);
            Tap(game, FlowKey.Confirm);
            CrewWins(game.Flow.Session);
            game.Flow.StepOneTick();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(game.Flow.HasUnsaved, Is.True);
            if (fromTitle) { Choose(game, "タイトルへ"); }
        }

        private static void Choose(DeductionGame game, string label)
        {
            var flow = game.Flow;
            for (var i = 0; i < DeductionFlow.GuardTicks + 5; i++) { flow.StepOneTick(); }
            for (var i = 0; i < 10 && flow.CurrentItems[flow.Cursor] != label; i++) { Tap(game, FlowKey.Down); }
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(label));
            Tap(game, FlowKey.Confirm);
        }

        /// <summary>毎フレームの処理を通して、メニューの項目を選ぶ。</summary>
        private static IEnumerator ChooseForReal(DeductionGame game, string label)
        {
            yield return Ticks(game, DeductionFlow.GuardTicks + 5);
            var version = game.Flow.MenuVersion;
            game.Flow.MenuClick(InputState.currentTime, version, Array.IndexOf(game.Flow.CurrentItems, label));
            yield return WaitFor(() => game.Flow.MenuVersion != version);
            Assert.That(game.Flow.MenuVersion, Is.Not.EqualTo(version), label);
        }

        /// <summary>台本ではなく、実際の時計と入力で進める状態にする。</summary>
        private static IEnumerator PlayForReal(DeductionGame game)
        {
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return Ticks(game, 3);
        }

        private static IEnumerator Ticks(DeductionGame game, int count)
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

        private static void StartNetworkMatch(DeductionGame game, MatchMode mode)
        {
            game.Flow.MenuClick(0.001, game.Flow.MenuVersion, (int)mode);
            game.Flow.StepOneTick();
            Assert.That(game.Flow.Mode, Is.EqualTo(mode));
        }

        private static void Exchange(DeductionGame host, DeductionGame guest)
        {
            guest.PumpUdp();
            host.PumpUdp();
            guest.PumpUdp();
        }

        private static void Tap(DeductionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Deduction");
            var game = Object.FindAnyObjectByType<DeductionGame>();
            Assert.That(game, Is.Not.Null, "Deduction シーン（DeductionSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static DeductionGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<DeductionGame>();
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
            Choose(game, Texts.RemakeItem);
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
                    Tap(game, FlowKey.Back);
                    Choose(game, Texts.RemakeItem);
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
            Choose(game, Texts.RemakeItem);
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
            Choose(game, Texts.RemakeItem);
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
            Choose(game, Texts.RemakeItem);
            game.Render();
            yield return PlayForReal(game);
            var yes = Item(game.Hud.Root, "つくりなおす");
            if (path != "guard") { yield return new WaitForSecondsRealtime(1.1f); }
            var original = store.Content;
            var point = yes.worldBound.center;
            using var events = _devices = new EventDevices();
            var keyboard = events.AddKeyboard();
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
                        if (path is "split" or "reopen") { yield return new WaitForSecondsRealtime(.72f); }
                        if (path == "reopen")
                        {
                            Choose(game, Texts.RemakeItem);
                            game.Render();
                            yield return new WaitForSecondsRealtime(.72f);
                        }
                        if (_escape.Presses != 0) { PointerEvents.Up(yes, point); }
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

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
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
            using var trace = _escape = new KeyTrace(key, b);
            PointerEvents.Down(yes, point);
            if (path == "after") { PointerEvents.Up(yes, point); }
            if (path == "mixed") { devices.Stroke(b, old, key); }
            devices.Stroke(b, InputState.currentTime, key);
            if (path == "current") { devices.Keys(a, InputState.currentTime, Key.Escape, Key.Z); }
            if (path == "direction") { devices.Stroke(b, InputState.currentTime, Key.Enter); }
            if (path == "auto")
            {
                using var once = _release = new AfterInputUpdate(() => trace.Presses != 0, () => PointerEvents.Up(yes, point));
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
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
            Assert.That(flow.Screen == FlowScreen.RemakeConfirm, Is.EqualTo(path is not ("click" or "cancel" or "equal" or "fresh")));
            if (path == "release")
            {
                Assert.That(a.upArrowKey.ReadValue(), Is.EqualTo(1f));
                Assert.That(flow.Cursor, Is.Zero);
                yield return Ticks(game, 20);
                Assert.That(flow.Cursor, Is.Zero, "方向はリピートしない");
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
                typeof(DeductionGame).GetMethod("OnHudReload", BindingFlags.NonPublic | BindingFlags.Instance)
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            if (path == "direction") { Assert.That(flow.Cursor, Is.Zero); }
            if (path == "fresh")
            {
                PointerEvents.Click(yes);
                yield return Ticks(game, 6);
                Assert.That(store.WriteCalls, Is.EqualTo(1));
            }
        }

        [UnityTest]
        public IEnumerator CancelWithPendingWin([Values] bool fromTitle, [Values] bool impostor)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var store = new ProbeStore(Broken);
            yield return Load();
            var game = Find();
            if (impostor)
            {
                game.ReinitializeForCaptureOrTests(store);
                Tap(game, FlowKey.Confirm);
                var session = game.Flow.Session;
                var killer = Enumerable.Range(0, 4).Single(id => session.ViewFor(id).IAmImpostor);
                var seq = 1000000L;
                foreach (var victim in Enumerable.Range(0, 4).Where(id => id != killer).Take(2))
                {
                    for (var left = session.ViewFor(killer).KillCooldownLeft; left > 0; left--) { session.Advance(); }
                    Assert.That(session.Apply(new PlayerAction(victim, ++seq, ActionKind.Move, 5)), Is.True);
                    Assert.That(session.Apply(new PlayerAction(killer, ++seq, ActionKind.Move, 5)), Is.True);
                    Assert.That(session.Apply(new PlayerAction(killer, ++seq, ActionKind.Kill, victim)), Is.True);
                }

                game.Flow.StepOneTick();
                if (fromTitle) { Choose(game, "タイトルへ"); }
            }
            else
            {
                ShowUnsaved(game, store, fromTitle);
            }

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
            store.Memory.Content = Record(game, 7, 3);
            yield return ChooseForReal(game, Texts.RetryItem);
            Assert.That(store.Memory.Content, Is.EqualTo(Record(game, impostor ? 7 : 8, impostor ? 4 : 3)));
            game.ReinitializeForCaptureOrTests(store);
            Assert.That((game.Flow.CrewWins, game.Flow.ImpostorWins, game.Flow.HasUnsaved), Is.EqualTo((impostor ? 7 : 8, impostor ? 4 : 3, false)));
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ReplayedStateIsNotAnotherAction([Values(Key.T, Key.Digit1, Key.B)] Key key)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            yield return PlayForReal(game);
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            // ルール上失敗する行動も、送信を試みた回数に含める。
            var sequence = typeof(DeductionFlow).GetField("_actionSequence", BindingFlags.NonPublic | BindingFlags.Instance);
            long Count() => (long)sequence.GetValue(game.Flow);
            var before = Count();
            devices.Keys(a, InputState.currentTime, key);
            yield return Ticks(game, 3);
            var old = InputState.currentTime;
            devices.Keys(a, old, key, Key.Z);
            yield return null;
            devices.Keys(a, InputState.currentTime);
            yield return Ticks(game, 3);
            Assert.That(Count(), Is.EqualTo(before + 1));
            devices.Keys(a, old, key, Key.Z);
            yield return Ticks(game, 3);
            Assert.That(Count(), Is.EqualTo(before + 1));
            devices.Keys(a, InputState.currentTime, key);
            devices.Keys(b, InputState.currentTime, key);
            yield return Ticks(game, 3);
            Assert.That(Count(), Is.EqualTo(before + 3));
        }

        [UnityTest]
        public IEnumerator UnfocusedHostContinuesWhilePaused()
        {
            yield return Load();
            var host = Find();
            var (guest, guestPanel) = CloneWithOwnHud(host);
            try
            {
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Connect(host, guest);
                yield return PlayForReal(host);
                yield return PlayForReal(guest);
                host.Flow.Key(InputState.currentTime, FlowKey.Back, true);
                yield return Ticks(host, 4);
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                var tick = host.Flow.Session.Tick;
                Assert.That(host.Flow.Session.Apply(new PlayerAction(0, 1000000L, ActionKind.Emergency, 0)), Is.True);
                host.OnApplicationFocus(false);
                yield return new WaitForSecondsRealtime(0.25f);
                Assert.That(host.Flow.Session.Tick, Is.GreaterThan(tick));
                Assert.That(guest.Flow.View.Phase, Is.EqualTo(Phase.Meeting));
                host.OnApplicationFocus(true);
                yield return Ticks(host, 4);
                Assert.That(host.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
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

        [UnityTest]
        public IEnumerator BeforeReturn([Values] bool disable, [Values("move", "meeting", "vote")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var devices = _devices = new EventDevices();
            yield return Load();
            var host = Find();
            var (guest, panel) = CloneWithOwnHud(host);
            try
            {
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Connect(host, guest);
                yield return PlayForReal(host);
                yield return PlayForReal(guest);
                var key = path == "meeting" ? Key.B : Key.Digit2;
                if (path == "vote")
                {
                    Assert.That(host.Flow.Session.Apply(new PlayerAction(1, 3000000L, ActionKind.Emergency, 0)), Is.True);
                    while (host.Flow.Session.Phase == Phase.Meeting) { host.Flow.Session.Advance(); }
                    Assert.That(host.Flow.View.Phase, Is.EqualTo(Phase.Voting));
                }

                if (disable) { host.enabled = false; }
                else { host.OnApplicationFocus(false); }
                yield return null;
                var old = InputState.currentTime;
                yield return null;
                if (disable) { host.enabled = true; }
                else { host.OnApplicationFocus(true); }
                yield return Ticks(host, 4);
                var keyboard = devices.AddKeyboard();
                var sequence = typeof(DeductionFlow).GetField("_actionSequence", BindingFlags.NonPublic | BindingFlags.Instance);
                long Count() => (long)sequence.GetValue(host.Flow);
                var before = Count();
                devices.Stroke(keyboard, old, key);
                yield return Ticks(host, 4);
                Assert.That(Count(), Is.EqualTo(before));
                devices.Stroke(keyboard, InputState.currentTime, key);
                yield return Ticks(host, 4);
                Assert.That(Count(), Is.EqualTo(before + 1));
                if (path == "vote") { Assert.That(host.Flow.View.IHaveVoted, Is.True); }
            }
            finally
            {
                host.Manual = guest.Manual = true;
                host.ReinitializeForCaptureOrTests(new MemorySaveStore());
                guest.ReinitializeForCaptureOrTests(new MemorySaveStore());
                Object.Destroy(guest.gameObject);
                Object.Destroy(panel);
            }
        }

        /// <summary>処理落ちで Tick を飛ばす間に届いた取消と方向が失われて、後の承認が読めない記録を作り直さない。</summary>
        [UnityTest]
        public IEnumerator StallKeepsCancel(
            [Values("escape", "held", "stale", "readded", "late", "enter", "cancelClick", "direction", "directionEnter", "staleDirection", "fresh")] string path)
        {
            using var settings = _keyboard = new TestKeyboard();
            using var events = _devices = new EventDevices();
            var store = new ProbeStore(Broken);
            DeductionGame.UseStoreForTests(store);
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
            DeductionGame.UseStoreForTests(store);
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
        /// 1 台が押したまま離れても、もう 1 台の押下は 1 回ずつ効き、戻った端末の同じキーも 1 回目から効く。押したままでは動き続けない。
        /// </summary>
        [UnityTest]
        public IEnumerator AKeyboardThatLeavesDoesNotBlockTheNextPress(
            [Values("removed", "disabled", "reset")] string how, [Values] bool confirm)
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
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            }

            var count = flow.CurrentItems.Length;
            var expected = 0;
            IEnumerator Moves(string what)
            {
                expected = (expected + 1) % count;
                yield return Ticks(game, 3);
                Assert.That(flow.Cursor, Is.EqualTo(expected), what);
            }

            events.Keys(a, InputState.currentTime, Key.DownArrow);
            yield return Moves("1 台目を押したまま");
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Moves("1 台目が押している間の 2 台目");
            events.Keys(b, InputState.currentTime, Key.DownArrow);
            yield return Moves("2 台目も押したまま");
            Leave(a, how);
            yield return Ticks(game, 40);
            Assert.That(flow.Cursor, Is.EqualTo(expected), "離れても、押したままでも動かない");
            ComeBack(a, how);
            events.Stroke(a, InputState.currentTime, Key.DownArrow);
            yield return Moves("戻った端末の 1 回目");
            events.Keys(b, InputState.currentTime);
            events.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Moves("離して押し直した 2 台目");
            Assert.That(_firstStore.Writes, Is.Zero);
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
            DeductionGame.UseStoreForTests(store);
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
    }
}
