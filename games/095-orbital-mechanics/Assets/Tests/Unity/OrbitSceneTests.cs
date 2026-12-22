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
    public sealed class OrbitSceneTests
    {
        // バッチ実行でない（エディタの画面で流す）ときも、遊ぶ人のセーブに触れないように、シーンを読む前に保存先を決める
        [SetUp]
        public void SetUp() => OrbitGame.SetStoreForTests(new MemorySaveStore());

        [TearDown]
        public void TearDown() => OrbitGame.SetStoreForTests(null);

        [UnityTest]
        public IEnumerator PilotClearsAllMissionsInTheRealScene()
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
            Assert.That(game.Hud.Results.childCount, Is.EqualTo(4));
            for (var i = 0; i < 3; i++)
            {
                var row = game.Hud.Results[i + 1];
                var elements = game.Flow.RecordAt(i).Elements();
                Assert.That(((Label)row[3]).text, Is.EqualTo($"{elements.Eccentricity:F4}"));
            }
        }

        [UnityTest]
        public IEnumerator TargetColorReturnsToNormalWhenOrbitChanges()
        {
            yield return Load();
            var hud = Find().Hud;
            var root = hud.Results.panel.visualTree;
            var ecc = root.Q<Label>("ecc");
            var peri = root.Q<Label>("peri");
            hud.ShowTargets(2, new OrbitalElements(90, 100, 0.04, 30));
            Assert.That(ecc.ClassListContains("met"), Is.True);
            Assert.That(peri.ClassListContains("met"), Is.True);
            hud.ShowTargets(2, new OrbitalElements(90, 120, 0.07, 30));
            Assert.That(ecc.ClassListContains("met"), Is.False);
            Assert.That(ecc.text, Does.Not.Contain("OK"));
            Assert.That(peri.ClassListContains("met"), Is.True);
            hud.ShowTargets(0, new OrbitalElements(90, 100, 0.04, 30));
            Assert.That(peri.ClassListContains("met"), Is.False);
            Assert.That(ecc.ClassListContains("met"), Is.False);
        }

        [UnityTest]
        public IEnumerator HudReportsActualThrustAndFuelExhaustion()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            var root = game.Hud.Results.panel.visualTree;
            var elements = root.Q<Label>("elements");
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.ThrustToggle);
            game.Render();
            Assert.That(elements.text, Does.Contain("噴射中"));
            var flow = game.Flow;
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.ThrottleDown, true);
            for (var i = 0; i < 50; i++)
            {
                flow.StepOneTick();
            }

            game.Render();
            Assert.That(flow.ThrustOn, Is.True);
            Assert.That(elements.text, Does.Not.Contain("噴射中"));
            Tap(game, FlowKey.Retry);
            Tap(game, FlowKey.ThrustToggle);
            Tap(game, FlowKey.Prediction);
            for (var i = 0; i < 600; i++)
            {
                flow.StepOneTick();
            }

            game.Render();
            Assert.That(flow.Ship.Fuel, Is.Zero);
            Assert.That(elements.text, Does.Not.Contain("噴射中"));
            Assert.That(root.Q<Label>("notice").text, Does.Contain("燃料切れ"));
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
            Assert.That(second.samples, Is.EqualTo(4800));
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
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Flight);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Flight), "Enter で飛行へ");
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => game.Flow.ThrustOn);
            Assert.That(game.Flow.ThrustOn, Is.True, "Space で推力");
            yield return keyboard.Tap(Key.P);
            yield return WaitFor(() => !game.Flow.ShowPrediction);
            Assert.That(game.Flow.ShowPrediction, Is.False);
            game.OnApplicationFocus(false);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Flight);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        [UnityTest]
        public IEnumerator MenuClickStartsFlight()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            var button = game.Hud.FirstItem;
            var point = button.worldBound.center;
            var pointer = new Event { type = EventType.MouseDown, mousePosition = point, button = 0 };
            using (var down = PointerDownEvent.GetPooled(pointer))
            {
                button.SendEvent(down);
            }

            pointer.type = EventType.MouseUp;
            using (var up = PointerUpEvent.GetPooled(pointer))
            {
                button.SendEvent(up);
            }

            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Flight);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        [UnityTest]
        public IEnumerator TitleAfterSaveAndReload()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Back);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title), "保存してタイトル");
            Assert.That(game.Flow.HasSave, Is.True);
            game.Render();
            yield return null;
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Flight), "つづきから");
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
            Assert.That(colors, Has.Member(new Color(0.95f, 0.9f, 0.85f)), "機体の色が頂点カラーに出る");
        }

        private static void Tap(OrbitGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Orbit");
            var game = Object.FindAnyObjectByType<OrbitGame>();
            Assert.That(game, Is.Not.Null, "Orbit シーン（OrbitSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static OrbitGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<OrbitGame>();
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
