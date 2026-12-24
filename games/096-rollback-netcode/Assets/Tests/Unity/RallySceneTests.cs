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
    public sealed class RallySceneTests
    {
        private MemorySaveStore _firstStore;

        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp()
        {
            _firstStore = new MemorySaveStore();
            RallyGame.UseStoreForTests(_firstStore);
        }

        [TearDown]
        public void TearDown() => RallyGame.UseStoreForTests(null);

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            yield return Load();
            var settings = Find().Settings;
            _firstStore.Content = SaveCodec.Encode(settings.Rules, 7, 3, new LinkSettings { DelayTicks = 20 });
            yield return Load();
            var game = Find();
            Assert.That(game.FirstStore, Is.SameAs(_firstStore));
            Assert.That((game.Flow.Wins, game.Flow.Losses, game.Flow.Link.DelayTicks), Is.EqualTo((7, 3, 20)), "成績も回線設定も差し替えた保存先から読む");
            if (Application.isBatchMode)
            {
                RallyGame.UseStoreForTests(null);
                yield return Load();
                Assert.That(Find().FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(RallyGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)RallyGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "rollback-rally-save.txt"))), "通常プレイは従来の場所");
        }

        [Test]
        public void OpponentDisplayCorrectsWithoutJumpingAndIgnoresFramePartition()
        {
            const float halfLife = 0.035f;
            const float before = 10000;
            const float corrected = 8000;
            var first = RallyGame.SmoothOpponent(before, corrected, halfLife, halfLife);
            Assert.That(first, Is.EqualTo(9000).Within(0.01f));

            var split = RallyGame.SmoothOpponent(before, corrected, halfLife / 2, halfLife);
            split = RallyGame.SmoothOpponent(split, corrected, halfLife / 2, halfLife);
            Assert.That(split, Is.EqualTo(first).Within(0.01f));
            Assert.That(RallyGame.SmoothOpponent(first, corrected, 0, 0), Is.EqualTo(corrected));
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
            Assert.That(game.Flow.Session.State.Finished, Is.True);
            Assert.That(game.Flow.Session.RollbackCount, Is.Positive);
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement hud = null;
            panel.RegisterUIReloadCallback((_, element, _) => hud = element);
            yield return WaitFor(() => hud != null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(hud.Q<Label>("body").text,
                Is.EqualTo(string.Join("\n", Texts.ResultLines(game.Flow.Won, game.Flow.Wins, game.Flow.Losses))));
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
            keyboard.Hold(Key.UpArrow);
            yield return WaitFor(() => game.Flow.Session.State.LeftY > PongMatch.FieldHeight / 2);
            Assert.That(
                game.Flow.Session.State.LeftY,
                Is.GreaterThan(PongMatch.FieldHeight / 2), "↑ でパドルが上がる");
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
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
            Assert.That(game.Flow.Wins + game.Flow.Losses, Is.EqualTo(1), "成績が読み戻る");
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
            Assert.That(colors, Has.Member(Color.white), "ボールの色が頂点カラーに出る");
        }

        private static void Tap(RallyGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Rally");
            var game = Object.FindAnyObjectByType<RallyGame>();
            Assert.That(game, Is.Not.Null, "Rally シーン（RallySceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static RallyGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<RallyGame>();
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
