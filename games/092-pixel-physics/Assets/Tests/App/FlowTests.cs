using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static SandFlow NewFlow(MemorySaveStore? store = null, int seed = 2026)
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), store ?? new MemorySaveStore(), seed);
            flow.Start(0);
            return flow;
        }

        private static void Tap(SandFlow flow, FlowKey key)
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Up);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Not.Null);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Run!.World.Tick;
            flow.StepOneTick();
            Assert.That(flow.Run.World.Tick, Is.EqualTo(tick), "一時停止中は世界が進まない");
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void HowToAndBack()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void BrushPaintsAndSelects()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit2);
            Assert.That(flow.Selected, Is.EqualTo(Material.Water));
            var before = flow.Run!.World.CountOf(Material.Water);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.BrushPointer(time, 128, 130, 0, true);
            flow.BrushPointer(time, 128, 130, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Run.World.CountOf(Material.Water), Is.GreaterThan(before));
            Tap(flow, FlowKey.BrushLarger);
            Assert.That(flow.BrushRadius, Is.EqualTo(7));
            flow.Wheel(flow.TimeOf(flow.Tick) + 0.001, 1);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Material.Fire));
        }

        [Test]
        public void TimeFreezeAndStepOnce()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.PauseToggle);
            var tick = flow.Run!.World.Tick;
            flow.StepOneTick();
            flow.StepOneTick();
            Assert.That(flow.Run.World.Tick, Is.EqualTo(tick), "止めている間は進まない");
            Tap(flow, FlowKey.StepOnce);
            Assert.That(flow.Run.World.Tick, Is.EqualTo(tick + 1));
        }

        [Test]
        public void FocusLostPausesAndClearsPointer()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.BrushPointer(time, 128, 130, 0, true);
            flow.StepOneTick();
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            var edited = flow.Run!.World.EditedCells;
            flow.StepOneTick();
            Assert.That(flow.Run.World.EditedCells, Is.EqualTo(edited), "押したままが残らない");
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "保存失敗でタイトルへ移らない");
            Assert.That(flow.Run, Is.Not.Null);
            Assert.That(flow.Notice, Does.Contain("保存できません"));
        }

        [Test]
        public void CorruptSaveIsRefused()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = NewFlow(store);
            Assert.That(flow.HasSave, Is.True);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("読めません"));
        }

        [Test]
        public void FrameSplitInvariance()
        {
            var a = NewFlow();
            var b = NewFlow();
            foreach (var flow in new[] { a, b })
            {
                flow.Key(0.001, FlowKey.Confirm, true, 1);
                flow.Key(0.001, FlowKey.Confirm, false, 1);
                flow.BrushPointer(0.05, 128, 130, 0, true);
                flow.BrushPointer(0.09, 128, 130, 0, false);
            }

            a.Advance(0.1);
            for (var i = 1; i <= 10; i++)
            {
                b.Advance(i / 100.0);
            }

            Assert.That(a.Run!.Hash(), Is.EqualTo(b.Run!.Hash()));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTripReproducesWorld()
        {
            var config = new SandConfig();
            var run = new SandRun(config, 2026);
            run.Paint(128, 80, 5, Material.Fire);
            run.Paint(60, 110, 5, Material.Water);
            for (var i = 0; i < 120; i++)
            {
                run.Step();
            }

            var text = SaveCodec.Encode(run, config);
            Assert.That(SaveCodec.TryDecode(text, config, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded!.Hash(), Is.EqualTo(run.Hash()));
            Assert.That(loaded.World.Tick, Is.EqualTo(run.World.Tick));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new SandConfig();
            var run = new SandRun(config, 1);
            var text = SaveCodec.Encode(run, config);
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
            var config = new SandConfig();
            var run = new SandRun(config, 1);
            var text = SaveCodec.Encode(run, config);
            for (var i = 0; i < text.Length; i += 7)
            {
                var chars = text.ToCharArray();
                chars[i] = chars[i] == '0' ? '1' : '0';
                Assert.That(
                    SaveCodec.TryDecode(new string(chars), config, out _, out _),
                    Is.False,
                    $"index {i}");
            }
        }

        [Test]
        public void DifferentConfigIsRejected()
        {
            var run = new SandRun(new SandConfig(), 1);
            var text = SaveCodec.Encode(run, new SandConfig());
            Assert.That(
                SaveCodec.TryDecode(text, new SandConfig { WaterDispersion = 5 }, out _, out _),
                Is.False);
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotCompletesAllGoals()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Run!.Goal.All, Is.True);
        }

        [Test]
        public void PilotFailsWithoutExceptionWhenTheWorldDoesNotStart()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Down, true, 1);
            flow.Key(time, FlowKey.Down, false, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1), "カーソルを「あそびかた」に置く");

            var pilot = new Pilot(flow);
            Assert.DoesNotThrow(pilot.RunToEnd);
            Assert.That(pilot.Done, Is.True);
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Member("新しい世界が始まらない"));
        }

        [Test]
        public void PlayabilitySeeds()
        {
            var failures = Playability.CheckSeeds(1, 30, new SandConfig());
            Assert.That(failures, Is.Empty, string.Join(" / ", failures));
        }
    }
}
