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
            game.Flow.MenuClick(0.001, (int)mode);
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
    }
}
