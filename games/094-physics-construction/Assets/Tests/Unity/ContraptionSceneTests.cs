using System;
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復。</summary>
    public sealed class ContraptionSceneTests
    {
        [UnityTest]
        public IEnumerator PilotClearsAllChallengesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(60 * 600), "操縦が長すぎる");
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
        }

        [UnityTest]
        public IEnumerator RealKeyboardInput()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find(manual: false);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Edit);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Edit), "Enter で編集へ");
            yield return keyboard.Tap(Key.Digit4);
            yield return WaitFor(() => game.Flow.Selected == Part.Wheel);
            Assert.That(game.Flow.Selected, Is.EqualTo(Part.Wheel), "4 で車輪選択");
        }

        [UnityTest]
        public IEnumerator CellCoordinatesMatchScreen()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            game.Render();
            yield return null;
            // 編集画面の中央付近はグリッドの中。
            var center = new Vector2(Screen.width / 2f, Screen.height / 2f);
            Assert.That(game.CellAt(center, out var cellX, out var cellY), Is.True);
            Assert.That(cellX, Is.InRange(0, Machine.Width - 1));
            Assert.That(cellY, Is.InRange(0, Machine.Height - 1));
            // 画面の上はセルの上（y が大きい）。
            game.CellAt(new Vector2(center.x, Screen.height * 0.9f), out _, out var topY);
            game.CellAt(new Vector2(center.x, Screen.height * 0.1f), out _, out var bottomY);
            Assert.That(topY, Is.GreaterThan(bottomY));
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
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Edit), "つづきから");
        }

        private static void Tap(ContraptionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Contraption");
            var game = Object.FindAnyObjectByType<ContraptionGame>();
            Assert.That(game, Is.Not.Null, "Contraption シーン（ContraptionSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static ContraptionGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<ContraptionGame>();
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
