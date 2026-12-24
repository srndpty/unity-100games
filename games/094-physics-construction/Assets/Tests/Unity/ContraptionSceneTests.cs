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
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復。</summary>
    public sealed class ContraptionSceneTests
    {
        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp() => ContraptionGame.SetStoreForTests(new MemorySaveStore());

        [TearDown]
        public void TearDown() => ContraptionGame.SetStoreForTests(null);

        [UnityTest]
        public IEnumerator PilotClearsAllChallengesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow, store);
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

        /// <summary>画面下のパレットの札をマウスで押すと部品が切り替わり、セルを押すとその部品が置かれる。</summary>
        [UnityTest]
        public IEnumerator PaletteClickSelectsPartWithRealMouse()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.ReinitializeForCaptureOrTests(new MemorySaveStore());
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Edit);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Edit));
                yield return null;

                foreach (var part in new[] { Part.Balloon, Part.Propeller, Part.Core, Part.Iron })
                {
                    var slot = game.Hud.ScreenCenterOf(part);
                    Assert.That(game.Hud.PartAt(slot), Is.EqualTo(part), "札の中心はその部品");
                    yield return Click(mouse, slot);
                    yield return WaitFor(() => game.Flow.Selected == part);
                    Assert.That(game.Flow.Selected, Is.EqualTo(part), $"{part} の札で選ぶ");
                }

                var cell = game.ScreenOfCell(10, 6);
                Assert.That(game.Hud.PartAt(cell), Is.EqualTo(Part.Empty), "セルの上はパレットではない");
                yield return Click(mouse, cell);
                yield return WaitFor(() => game.Flow.Machine.At(10, 6) == Part.Iron);
                Assert.That(game.Flow.Machine.At(10, 6), Is.EqualTo(Part.Iron), "選んだ部品がセルに置かれる");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        /// <summary>
        /// 一時停止の画面で、ウィンドウを選び直すクリックが「つづける」の上でも再開しない。
        /// フォーカスの通知が先・押下が先の両方の順序で確かめ、その後の押下は効くことも確かめる。
        /// </summary>
        [UnityTest]
        public IEnumerator MenuClickThatRefocusesTheWindowIsIgnored()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.ReinitializeForCaptureOrTests(new MemorySaveStore());
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Edit);
                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                yield return null;
                yield return null;
                var resume = game.Hud.ScreenCenterOfItem(0);
                Assert.That(game.Hud.MenuItemAt(resume), Is.EqualTo(0), "「つづける」の中心");

                // フォーカスの通知が先：同じフレームの押下は捨てる。
                game.OnApplicationFocus(false);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = resume });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = resume }.WithButton(MouseButton.Left));
                game.OnApplicationFocus(true);
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = resume });
                for (var i = 0; i < 10; i++)
                {
                    yield return null;
                }

                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused), "通知が先：再開しない");

                // 押下が先：フォーカスを失っている間の押下は捨て、その後の通知で効かせない。
                game.OnApplicationFocus(false);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = resume }.WithButton(MouseButton.Left));
                yield return null;
                game.OnApplicationFocus(true);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = resume });
                for (var i = 0; i < 10; i++)
                {
                    yield return null;
                }

                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused), "押下が先：再開しない");

                // 落ち着いた後の押下は効く（同じ経路で押せることの確認）。
                yield return Click(mouse, resume);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Edit);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Edit), "「つづける」で再開する");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        /// <summary>音声の構成が変わったら、実行時に作った操作音を破棄して作り直す。</summary>
        [UnityTest]
        public IEnumerator AudioConfigurationChangeRebuildsTone()
        {
            yield return Load();
            var game = Find();
            var old = game.Tone;
            Assert.That(old != null, Is.True, "消音中も音は作る");
            var rebuilds = game.AudioRebuilds;
            game.OnAudioConfigurationChanged(true);
            yield return WaitFor(() => game.AudioRebuilds > rebuilds);
            yield return null;
            Assert.That(game.AudioRebuilds, Is.EqualTo(rebuilds + 1), "1 回だけ作り直す");
            Assert.That(old == null, Is.True, "前の音は破棄した");
            Assert.That(game.Tone != null, Is.True);
            Assert.That(game.Tone.samples, Is.EqualTo(4800));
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
            Assert.That(colors, Has.Member(new Color(0.95f, 0.78f, 0.3f)), "コアの色が頂点カラーに出る");
        }

        private static void Tap(ContraptionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Click(Mouse mouse, Vector2 position)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
            InputSystem.QueueStateEvent(
                mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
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
