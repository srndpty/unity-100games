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
    public sealed class EchoSceneTests
    {
        [UnityTest]
        public IEnumerator PilotSolvesAllStagesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(60 * 900), "操縦が長すぎる");
                pilot.Step();
                if (guard % 60 == 0)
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
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "Enter で始まる");
            yield return keyboard.Tap(Key.H);
            yield return WaitFor(() => game.Flow.Assist);
            Assert.That(game.Flow.Assist, Is.True, "H で補助表示");

            // W を押している間は向いている方（yaw 0 = +Z）へ進み、壁に着けば衝突に数える。離すと止まる。
            var run = game.Flow.Run!;
            var startX = run.PlayerX;
            var startZ = run.PlayerZ;
            var startHits = run.TotalCollisions;
            keyboard.Hold(Key.W);
            yield return WaitFor(() => run.PlayerZ > startZ + 2048 || run.TotalCollisions > startHits);
            keyboard.Hold();
            Assert.That(run.PlayerZ > startZ || run.TotalCollisions > startHits, Is.True, "W で前へ進む");
            Assert.That(run.PlayerX, Is.EqualTo(startX), "前へ進むだけで横にずれない");
            yield return null;
            yield return null;
            var stoppedZ = run.PlayerZ;
            for (var i = 0; i < 10; i++)
            {
                yield return null;
            }

            Assert.That(run.PlayerZ, Is.EqualTo(stoppedZ), "離すと止まる");
        }

        [UnityTest]
        public IEnumerator WalksAfterTurningWithTheMouse()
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
                var run = game.Flow.Run!;

                // 軸に沿わない向き（約 10 度）まで回す。
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(57, 0) });
                yield return WaitFor(() => run.Yaw != 0);
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
                Assert.That(run.Yaw % (65536 / 4), Is.Not.Zero, "軸からずれた向き");

                foreach (var key in new[] { Key.W, Key.S, Key.A, Key.D })
                {
                    var x = run.PlayerX;
                    var z = run.PlayerZ;
                    keyboard.Hold(key);
                    yield return WaitFor(() => run.PlayerX != x || run.PlayerZ != z);
                    keyboard.Hold();
                    yield return null;
                    Assert.That(run.PlayerX != x || run.PlayerZ != z, Is.True, $"{key} で動く");
                }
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
            var camera = Camera.main!.transform;
            var titlePosition = camera.position;
            var titleRotation = camera.rotation;
            Assert.That(RenderSettings.fog, Is.False, "タイトルは全景を霧なしで見せる");
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(game, FlowKey.Up);
            game.Render();
            Assert.That(RenderSettings.fog, Is.True, "迷路の中は暗い");
            Assert.That(camera.position, Is.Not.EqualTo(titlePosition));
            Tap(game, FlowKey.Back);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title), "保存してタイトル");
            Assert.That(game.Flow.HasSave, Is.True);
            game.Render();
            Assert.That(camera.position, Is.EqualTo(titlePosition), "タイトルへ戻った表示は起動直後と同じ");
            Assert.That(camera.rotation, Is.EqualTo(titleRotation));
            Assert.That(RenderSettings.fog, Is.False);
            yield return null;
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "つづきから");
        }

        [UnityTest]
        public IEnumerator EachSourceHasItsOwnFilterAndFollowsTheCue()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Up);
            game.Render();

            // ローパスは同じ GameObject の全ての音源にかかるので、ループ音源は 1 つずつ別の GameObject に置く。
            var filters = game.GetComponentsInChildren<AudioLowPassFilter>();
            Assert.That(filters.Length, Is.GreaterThanOrEqualTo(3), "鐘・水音・風音");
            foreach (var filter in filters)
            {
                Assert.That(filter.GetComponents<AudioSource>().Length, Is.EqualTo(1), filter.name);
                Assert.That(filter.GetComponents<AudioLowPassFilter>().Length, Is.EqualTo(1), filter.name);
            }

            Assert.That(game.GetComponents<AudioLowPassFilter>(), Is.Empty, "効果音の音源はこもらせない");
            var cue = game.Flow.Run!.GoalCue();
            Assert.That(game.BellFilter.gameObject, Is.SameAs(game.BellSource.gameObject));
            Assert.That(game.BellFilter.cutoffFrequency, Is.EqualTo(cue.CutoffHz));
            Assert.That(game.BellSource.panStereo, Is.EqualTo(cue.PanPermille / 1000f).Within(1e-4));
            Assert.That(game.BellSource.volume, Is.Zero, "バッチ実行では消音");
        }

        [UnityTest]
        public IEnumerator PingSchedulesTheEchoReturnFromTheWallDistance()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            game.Render();
            var before = game.PingsPlayed;
            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.PingsPlayed, Is.EqualTo(before + 1));
            var expected = Acoustics.ReturnOf(game.Flow.Run!.LastPingDistance);
            Assert.That(expected.Audible, Is.True, "開始位置の前には 10m 以内に壁がある");
            Assert.That(game.LastEchoReturn.DelayMs, Is.EqualTo(expected.DelayMs));
            Assert.That(game.LastEchoReturn.GainPermille, Is.EqualTo(expected.GainPermille));

            // クールダウン中の押下は鳴らさない。
            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.PingsPlayed, Is.EqualTo(before + 1));
            yield return null;
        }

        private static void Tap(EchoGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Echowalk");
            var game = Object.FindAnyObjectByType<EchoGame>();
            Assert.That(game, Is.Not.Null, "Echowalk シーン（EchoSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static EchoGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<EchoGame>();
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
