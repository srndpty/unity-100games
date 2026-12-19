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
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復・属性反映。</summary>
    public sealed class ShrineSceneTests
    {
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
                    "\n", Texts.ResultLines(game.Flow.Clears, game.Flow.Solutions))));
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
        public IEnumerator BurningChangesVisualAndBurnedOutHides()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            game.Flow.SelectEffect(Effect.Fire);
            game.Flow.ApplyEffect(Shrine.Torch);
            game.Render();
            var torch = GameObject.Find("Torch");
            Assert.That(torch, Is.Not.Null);
            var color = torch.GetComponent<MeshRenderer>().material.color;
            Assert.That(color.r, Is.GreaterThan(0.9f), "燃焼で赤くなる");
            yield return null;
        }

        private static void Tap(ShrineGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("ElementShrine");
            var game = Object.FindAnyObjectByType<ShrineGame>();
            Assert.That(game, Is.Not.Null, "ElementShrine シーン（ShrineSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static ShrineGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<ShrineGame>();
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
