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
using Material = Game.Core.Material;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・座標の一致・実入力・タイトル復帰。</summary>
    public sealed class SandSceneTests
    {
        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp() => SandGame.SetStoreForTests(new MemorySaveStore());

        [TearDown]
        public void TearDown() => SandGame.SetStoreForTests(null);

        [UnityTest]
        public IEnumerator PilotCompletesLoopInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(60 * 300), "操縦が長すぎる");
                pilot.Step();
                if (guard % 30 == 0)
                {
                    game.Render();
                    yield return null;
                }
            }

            game.Render();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Run!.Goal.All, Is.True);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [UnityTest]
        public IEnumerator CellCoordinatesMatchScreen()
        {
            yield return Load();
            var game = Find();
            // 画面の左下はセルの左下、右上はセルの右上（y の向きが Core と一致する）。
            var bottomLeft = game.CellAt(new Vector2(0, 0));
            var topRight = game.CellAt(new Vector2(Screen.width - 1, Screen.height - 1));
            Assert.That(bottomLeft.X, Is.LessThan(SandWorld.Width / 2));
            Assert.That(bottomLeft.Y, Is.LessThan(SandWorld.Height / 2));
            Assert.That(topRight.X, Is.GreaterThan(SandWorld.Width / 2));
            Assert.That(topRight.Y, Is.GreaterThan(SandWorld.Height / 2));
        }

        [UnityTest]
        public IEnumerator RealKeyboardAndMouseInput()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "Enter で始まる");

                yield return keyboard.Tap(Key.Digit5);
                yield return WaitFor(() => game.Flow.Selected == Material.Stone);
                Assert.That(game.Flow.Selected, Is.EqualTo(Material.Stone), "5 で石を選ぶ");

                var edited = game.Flow.Run!.World.EditedCells;
                var hover = new Vector2(Screen.width * 0.3f, Screen.height * 0.9f);
                var center = new Vector2(Screen.width / 2f, Screen.height * 0.9f);
                var (cx, cy) = game.CellAt(center);
                var (hx, hy) = game.CellAt(hover);
                Assert.That(game.Flow.Run.World.At(cx, cy), Is.EqualTo(Material.Air), "押す位置は空気");
                Assert.That(game.Flow.Run.World.At(hx, hy), Is.EqualTo(Material.Air), "移動前の位置は空気");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = hover });
                yield return null;
                // 移動と押下が同じイベントで届いても、押した位置に塗る。
                InputSystem.QueueStateEvent(
                    mouse, new MouseState { position = center, buttons = 1 });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = center });
                yield return WaitFor(() => game.Flow.Run.World.EditedCells > edited);
                Assert.That(
                    game.Flow.Run.World.EditedCells,
                    Is.GreaterThan(edited),
                    "マウスのクリックでブラシが効く");
                Assert.That(
                    game.Flow.Run.World.At(cx, cy),
                    Is.EqualTo(Material.Stone),
                    "押したイベントの位置に塗る");
                Assert.That(
                    game.Flow.Run.World.At(hx, hy),
                    Is.EqualTo(Material.Air),
                    "押す前の位置には塗らない");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator TitleAfterSaveAndReload()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(game, FlowKey.Back);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title), "保存してタイトル");
            Assert.That(game.Flow.HasSave, Is.True);
            game.Render();
            yield return null;
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "つづきから");
        }

        [UnityTest]
        public IEnumerator HudChecksTheSandGoalEvenWhenWaterAndWoodDoNotChange()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Digit1);
            var flow = game.Flow;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Selected, Is.EqualTo(Material.Sand));
            var run = flow.Run!;
            var water = run.World.CountOf(Material.Water);
            var burned = run.World.BurnedWood;
            game.Render();
            Assert.That(game.Hud.GoalsText, Does.Contain("□ 砂山"));
            var sum = 0L;
            var count = 0;
            for (var y = 0; y < SandWorld.Height; y++)
            {
                for (var x = 0; x < SandWorld.Width; x++)
                {
                    if (run.World.At(x, y) == Material.Sand)
                    {
                        sum += x;
                        count++;
                    }
                }
            }

            var center = (int)(sum / count);
            for (var i = 0; i < 3600 && !run.Goal.SandPiled; i++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                flow.BrushPointer(time, center, SandWorld.Height - 10, 0, true);
                flow.BrushPointer(time, center, SandWorld.Height - 10, 0, false);
                flow.StepOneTick();
                game.Render();
            }

            Assert.That(run.Goal.SandPiled, Is.True, "砂山の目標だけ達成した");
            Assert.That(run.World.CountOf(Material.Water), Is.EqualTo(water), "水の数は変わらない");
            Assert.That(run.World.BurnedWood, Is.EqualTo(burned), "燃えた木の数も変わらない");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(game.Hud.GoalsText, Does.Contain("✓ 砂山"), "HUD が達成の印に替わる");
            yield return null;
        }

        private static void Tap(SandGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Sandlab");
            var game = Object.FindAnyObjectByType<SandGame>();
            Assert.That(game, Is.Not.Null, "Sandlab シーン（SandSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static SandGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<SandGame>();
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
