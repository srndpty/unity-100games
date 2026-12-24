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
        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp() => EchoGame.SetStoreForTests(new MemorySaveStore());

        [TearDown]
        public void TearDown() => EchoGame.SetStoreForTests(null);

        [UnityTest]
        public IEnumerator PilotSolvesAllStagesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store, game.Settings.FirstSeed);
            var pilot = new Pilot(game.Flow, store);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(Pilot.MaxTicks), "操縦が長すぎる");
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

        [UnityTest]
        public IEnumerator ScheduledEchoIsCancelledByPauseAndStageChange()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            game.Render();

            // 鳴らした直後に一時停止すると、返りを鳴らす前に取り消す。
            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.EchoScheduled, Is.True, "返りを予約した");
            var cancelled = game.EchoesCancelled;
            Tap(game, FlowKey.Back);
            game.Render();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(game.EchoScheduled, Is.False, "一時停止で取り消す");
            Assert.That(game.EchoesCancelled, Is.EqualTo(cancelled + 1));

            // フォーカス喪失（一時停止になる）でも取り消す。
            Tap(game, FlowKey.Confirm);
            for (var i = 0; i < game.Settings.Rules.PingCooldownTicks; i++)
            {
                game.Flow.StepOneTick();
            }

            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.EchoScheduled, Is.True);
            game.Flow.FocusLost();
            game.Render();
            Assert.That(game.EchoScheduled, Is.False, "フォーカス喪失で取り消す");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ScheduledEchoIsCancelledWhenTheStageChanges()
        {
            yield return Load();
            var game = Find();
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store, game.Settings.FirstSeed);
            var pilot = new Pilot(game.Flow, store);

            // 実時間を進めずに操縦する（DSP 時計がほぼ止まり、最後のピンの返りは予約のまま残る）。
            var guard = 0;
            var pendingBeforeClear = false;
            while (game.Flow.Run == null || game.Flow.Run.Stage == 0)
            {
                Assert.That(++guard, Is.LessThan(Pilot.MaxTicks), "第 1 問が解けない");
                pendingBeforeClear = game.EchoScheduled;
                pilot.Step();
                if (game.Flow.Run is { Stage: 0 })
                {
                    game.Render();
                }
            }

            Assume.That(pendingBeforeClear, Is.True, "解く直前に返りを予約していた");
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "クリアの待ちの間");
            var cancelled = game.EchoesCancelled;
            game.Render();
            Assert.That(game.EchoScheduled, Is.False, "次の問へ移ったら前の問の返りを鳴らさない");
            Assert.That(game.EchoesCancelled, Is.EqualTo(cancelled + 1));
            yield return null;
        }

        [UnityTest]
        public IEnumerator EchoReturnFitsInsideThePingCooldown()
        {
            yield return Load();
            var game = Find();

            // 最も遅い返りが鳴り終わってから次のピンを鳴らせる（次のピンが前の返りを打ち切らない）。
            Assert.That(game.PingClipSeconds * 1000f, Is.EqualTo(Acoustics.PingSoundMs).Within(1f), "合成音の長さ");
            var longest = (Acoustics.ReturnOf(Acoustics.PingRangeUnits - 1).DelayMs / 1000f) + game.PingClipSeconds;
            var cooldown = game.Settings.Rules.PingCooldownTicks / (float)game.Flow.TickRate;
            Assert.That(longest, Is.LessThanOrEqualTo(cooldown), "設定アセットの再使用待ち");
        }

        [UnityTest]
        public IEnumerator PingOnTheGoalTickDoesNotScheduleAnEchoInTheNextStage()
        {
            yield return Load();
            var game = Find();
            var config = game.Settings.Rules;
            var (beforeGoal, yaw) = GoalStepScene.BeforeGoal(config, game.Settings.FirstSeed);
            var store = new MemorySaveStore { Content = SaveCodec.Encode(beforeGoal, config) };
            game.ReinitializeForCaptureOrTests(store, game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            game.Render();
            Assert.That(game.Flow.Run!.Stage, Is.Zero);

            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            var played = game.PingsPlayed;
            flow.Key(time, FlowKey.Up, true, 1);
            flow.Key(time, FlowKey.Ping, true, 2);
            flow.StepOneTick();
            game.Render();
            Assert.That(flow.Run!.Stage, Is.EqualTo(1), "同じ Tick にゴールした");
            Assert.That(game.PingsPlayed, Is.EqualTo(played + 1), "ピンの音は鳴らす");
            Assert.That(game.LastEchoReturn.Audible, Is.True, "前の問で測った返り");
            Assert.That(game.LastEchoReturn.DelayMs, Is.EqualTo(Acoustics.ReturnOf(beforeGoal.Echo(yaw)).DelayMs));
            Assert.That(game.EchoScheduled, Is.False, "前の問の返りを次の問で鳴らさない");
        }

        [UnityTest]
        public IEnumerator AudioConfigurationChangeRebuildsClipsAndPauses()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.EchoScheduled, Is.True);
            var oldPing = game.PingClip;
            var oldBell = game.BellSource.clip;
            var rebuilds = game.AudioRebuilds;

            // 出力の機器が変わった通知（Unity が呼ぶのと同じ口）。次の Update で作り直す。
            game.OnAudioConfigurationChanged(true);
            yield return WaitFor(() => game.AudioRebuilds > rebuilds);
            yield return null;
            Assert.That(game.AudioRebuilds, Is.EqualTo(rebuilds + 1));
            Assert.That(oldPing == null, Is.True, "前の音は破棄した");
            Assert.That(oldBell == null, Is.True);
            Assert.That(game.PingClip != null, Is.True);
            Assert.That(game.BellSource.clip != null, Is.True, "鐘のループを作り直した");
            Assert.That(game.BellSource.loop, Is.True);
            Assert.That(game.EchoScheduled, Is.False, "予約した返りを取り消した");
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused), "遊んでいる間なら一時停止");
            Assert.That(game.Flow.Notice, Does.Contain("音声の出力"));

            // 再開すると作り直した音で反響が鳴る。
            Tap(game, FlowKey.Confirm);
            for (var i = 0; i < game.Settings.Rules.PingCooldownTicks; i++)
            {
                game.Flow.StepOneTick();
            }

            var played = game.PingsPlayed;
            Tap(game, FlowKey.Ping);
            game.Render();
            Assert.That(game.PingsPlayed, Is.EqualTo(played + 1));
        }

        [UnityTest]
        public IEnumerator AssistArrowPointsBackWhenTheGoalIsBehind()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Assist);
            var run = game.Flow.Run!;

            // ゴールを真後ろに置くよう向きを変える（ゴールの方位 + 半周）。
            var toGoal = Mathf.Atan2(run.GoalX - run.PlayerX, run.GoalZ - run.PlayerZ) * 65536f / (2 * Mathf.PI);
            var target = Mathf.RoundToInt(toGoal + 32768f);
            var delta = (((target - run.Yaw) % 65536) + 65536) % 65536;
            game.Flow.Look(game.Flow.TimeOf(game.Flow.Tick) + 0.001, delta > 32768 ? delta - 65536 : delta);
            game.Flow.StepOneTick();
            game.Render();
            var cue = run.GoalCue();
            Assert.That(Mathf.Abs(cue.PanPermille), Is.LessThan(30), "パンはほぼ中央（前と区別できない）");
            Assert.That(Mathf.Abs(game.Hud.ArrowAngle), Is.EqualTo(180f).Within(1f), "矢印は下（真後ろ）を指す");
            yield return null;
        }

        [Test]
        public void NoiseLoopsHaveNoDcOffset()
        {
            foreach (var clip in new[] { SynthAudio.Water(), SynthAudio.Wind(), SynthAudio.Step() })
            {
                var samples = new float[clip.samples];
                clip.GetData(samples, 0);
                double sum = 0;
                var peak = 0f;
                foreach (var sample in samples)
                {
                    sum += sample;
                    peak = Mathf.Max(peak, Mathf.Abs(sample));
                }

                var mean = sum / samples.Length;
                Assert.That(Math.Abs(mean), Is.LessThan(peak * 0.05f), $"{clip.name} の平均（直流成分）");
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void BoxTopFaceCoversItsOwnCell()
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var colors = new System.Collections.Generic.List<Color>();
            var indices = new System.Collections.Generic.List<int>();
            EchoGame.AddBox(vertices, normals, colors, indices, 4f, 6f, 2f, 3f, Color.gray);
            Assert.That(vertices.Count, Is.EqualTo(20), "5 面 × 4 頂点");
            var top = 0;
            for (var i = 0; i < vertices.Count; i++)
            {
                var v = vertices[i];
                Assert.That(v.x, Is.InRange(4f, 6f), $"頂点 {i} の x");
                Assert.That(v.z, Is.InRange(6f, 8f), $"頂点 {i} の z（1 セル手前へはみ出さない）");
                Assert.That(v.y, Is.InRange(0f, 3f), $"頂点 {i} の y");
                if (normals[i] == Vector3.up)
                {
                    Assert.That(v.y, Is.EqualTo(3f));
                    top++;
                }
            }

            Assert.That(top, Is.EqualTo(4));

            // 各三角形は面の法線の側を向く（他の面と同じ巻き方）。
            for (var t = 0; t < indices.Count; t += 3)
            {
                var a = vertices[indices[t]];
                var b = vertices[indices[t + 1]];
                var c = vertices[indices[t + 2]];
                var normal = normals[indices[t]];
                Assert.That(Vector3.Dot(Vector3.Cross(b - a, c - a), normal), Is.GreaterThan(0f), $"三角形 {t / 3}");
            }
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

    /// <summary>ゴールのセルの 1 歩手前で、向いた先に返る壁がある場面（App テストの GoalStep と同じ作り方）。</summary>
    internal static class GoalStepScene
    {
        public static (EchoRun Run, int Yaw) BeforeGoal(EchoConfig config, int seed)
        {
            var fresh = new EchoRun(config, seed);
            var maze = fresh.Maze;
            var step = config.WalkSpeed / 60;
            for (var heading = 0; heading < 4; heading++)
            {
                var dx = heading == 1 ? 1 : heading == 3 ? -1 : 0;
                var dz = heading == 0 ? 1 : heading == 2 ? -1 : 0;
                if (maze.IsWall(maze.GoalX - dx, maze.GoalZ - dz))
                {
                    continue;
                }

                var back = (Maze.CellUnits / 2) + (step / 2);
                var x = fresh.GoalX - (dx * back);
                var z = fresh.GoalZ - (dz * back);
                var yaw = heading * 16384;
                var run = EchoRun.Restore(config, seed, 0, x, z, yaw, 0, 0, 0, 0, 0, false, 0, -1);
                if (run.CanOccupy(x, z) && Acoustics.ReturnOf(run.Echo(yaw)).Audible)
                {
                    return (run, yaw);
                }
            }

            throw new InvalidOperationException("ゴールの手前の場面が見つからない");
        }
    }
}
