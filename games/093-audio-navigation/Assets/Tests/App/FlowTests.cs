using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static EchoFlow NewFlow(MemorySaveStore? store = null, int seed = 2026)
        {
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store ?? new MemorySaveStore(), seed);
            flow.Start(0);
            return flow;
        }

        private static void Tap(EchoFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToPlayPauseAndBack()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Up);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Run!.Tick;
            flow.StepOneTick();
            Assert.That(flow.Run.Tick, Is.EqualTo(tick), "一時停止中は進まない");
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void AssistAndDebugToggle()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Assist, Is.False, "補助表示は既定オフ");
            Tap(flow, FlowKey.Assist);
            Assert.That(flow.Assist, Is.True);
            Tap(flow, FlowKey.Debug);
            Assert.That(flow.DebugCues, Is.True);
        }

        [Test]
        public void PingReachesRun()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Ping);
            Assert.That(flow.Run!.LastPingDistance, Is.GreaterThan(0));
        }

        [Test]
        public void HeldKeysDoNotMoveTheNextStageDuringTheClearWait()
        {
            var flow = NewFlow();
            var pilot = new Pilot(flow);
            var guard = 0;
            while (flow.Run == null || flow.Run.Stage == 0)
            {
                Assert.That(++guard, Is.LessThan(60 * 300), "第 1 問が解けない");
                pilot.Step();
            }

            // クリアした Tick に次の問の開始位置へ移る。クリア画面までの待ちで歩き続けない。
            var run = flow.Run;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "待ちの間");
            var startX = run.PlayerX;
            var startZ = run.PlayerZ;
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Up, true, 90);
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 4000);
            while (flow.Screen == FlowScreen.Play)
            {
                Assert.That(++guard, Is.LessThan(60 * 310));
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.StageClear));
            Assert.That(run.PlayerX, Is.EqualTo(startX));
            Assert.That(run.PlayerZ, Is.EqualTo(startZ));
            Assert.That(run.Yaw, Is.Zero, "向きも始めのまま");
            Assert.That(run.Collisions, Is.Zero, "次の問の衝突は 0");
        }

        [Test]
        public void PingDuringCooldownMakesNoSoundEvent()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.TakeEvents();
            Tap(flow, FlowKey.Ping);
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Ping), "受け付けたピンは鳴らす");

            // クールダウン中の押下は Core が受け付けないので、音（と前の距離の返り）を出さない。
            Assert.That(flow.Run!.PingCooldown, Is.GreaterThan(1));
            Tap(flow, FlowKey.Ping);
            Assert.That(flow.TakeEvents(), Has.No.Member(FlowEvent.Ping));
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void SaveFailureKeepsWorld()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Notice, Does.Contain("保存できません"));
        }

        [Test]
        public void CorruptSaveIsRefused()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("読めません"));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTripReproducesRun()
        {
            var config = new EchoConfig();
            var run = new EchoRun(config, 2026);
            for (var i = 0; i < 90; i++)
            {
                run.Step(new MoveIntent(1, 0, 64, false, i == 3));
            }

            var text = SaveCodec.Encode(run, config);
            Assert.That(SaveCodec.TryDecode(text, config, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded!.Hash(), Is.EqualTo(run.Hash()));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new EchoConfig();
            var text = SaveCodec.Encode(new EchoRun(config, 1), config);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _),
                    Is.False,
                    $"length {length}");
            }
        }

        [Test]
        public void SingleCharChangesAreRejected()
        {
            var config = new EchoConfig();
            var text = SaveCodec.Encode(new EchoRun(config, 1), config);
            for (var i = 0; i < text.Length; i++)
            {
                var chars = text.ToCharArray();
                chars[i] = chars[i] == '0' ? '1' : '0';
                Assert.That(
                    SaveCodec.TryDecode(new string(chars), config, out _, out _),
                    Is.False,
                    $"index {i}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotSolvesAllStagesByEcho()
        {
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void PlayabilitySeeds()
        {
            var failures = Playability.CheckSeeds(1, 20, new EchoConfig());
            Assert.That(failures, Is.Empty, string.Join(" / ", failures));
        }
    }
}
