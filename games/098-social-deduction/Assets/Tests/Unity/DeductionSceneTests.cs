using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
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

        [TearDown]
        public void TearDown() => DeductionGame.UseStoreForTests(null);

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

        private static void StartNetworkMatch(DeductionGame game, MatchMode mode)
        {
            game.Flow.MenuClick(0.001, (int)mode);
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
    }
}
