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

        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp()
        {
            _firstStore = new MemorySaveStore();
            DeductionGame.UseStoreForTests(_firstStore);
        }

        private EventDevices _devices;
        private Action _unsubscribe;

        [TearDown]
        public void TearDown()
        {
            _unsubscribe?.Invoke();
            _unsubscribe = null;
            _devices?.Dispose();
            DeductionGame.UseStoreForTests(null);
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
                var cancel = path is "manual" or "automatic" or "split" or "reopen";
                if (cancel)
                {
                    events.Stroke(keyboard, InputState.currentTime, Key.Escape);
                    if (path == "automatic") { InputSystem.onAfterUpdate += Release; }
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
                        Release();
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
                Assert.That(downs, Is.EqualTo(1));
                Assert.That(presses, Is.EqualTo(cancel || path == "afterClick" ? 1 : 0));
                Assert.That(releases, Is.EqualTo(presses));
                // 取消の描画後には旧ボタンがパネルから外れ、Up 自体が届かない。
                Assert.That(ups, Is.EqualTo(path is "split" or "reopen" ? 0 : 1));
                Assert.That(clicks, Is.EqualTo(ups));
                Assert.That(flow.Screen, Is.EqualTo(path is "guard" or "reopen" ? FlowScreen.RemakeConfirm : FlowScreen.Title));
                Assert.That(store.Writes, Is.EqualTo(path is "valid" or "afterClick" ? 1 : 0));
                Assert.That(store.Content == original, Is.EqualTo(path is not ("valid" or "afterClick")));
                Assert.That(flow.HasUnsaved, Is.False);
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }
    }
}
