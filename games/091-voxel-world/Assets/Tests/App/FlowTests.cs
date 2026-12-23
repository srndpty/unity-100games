using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>画面遷移と入力の当て方：時刻付き入力・画面の版・一時停止・フォーカス喪失。</summary>
    public sealed class FlowTests
    {
        private static VoxelFlow NewFlow(MemorySaveStore? store = null, int seed = 42)
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), store ?? new MemorySaveStore(), seed);
            flow.Start(0);
            return flow;
        }

        private static void Tap(VoxelFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            flow.StepOneTick();
        }

        private static VoxelFlow PlayingFlow(MemorySaveStore? store = null, int seed = 42)
        {
            var flow = NewFlow(store, seed);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            for (var i = 0; i < 180 && !flow.Run!.PlayerGrounded; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Run!.PlayerGrounded, Is.True);
            return flow;
        }

        [Test]
        public void TitleToPlayToPauseToTitle()
        {
            var store = new MemorySaveStore();
            var flow = PlayingFlow(store);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.HasSave, Is.True);
            Assert.That(store.Content, Is.Not.Null);
            // つづきからで戻れる。
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Not.Null);
        }

        [Test]
        public void HowToAndBack()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void PauseStopsWorldClock()
        {
            var flow = PlayingFlow();
            var tick = flow.Run!.Tick;
            var hash = flow.Run.StateHash();
            Tap(flow, FlowKey.Back);
            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Run.Tick, Is.EqualTo(tick));
            Assert.That(flow.Run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void FocusLostPausesAndClearsHeldKeys()
        {
            var flow = PlayingFlow();
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Up, true);
            flow.StepOneTick();
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            flow.Run!.PlayerPosition(out _, out _, out var z);
            for (var i = 0; i < 60; i++)
            {
                flow.StepOneTick();
            }

            flow.Run.PlayerPosition(out _, out _, out var afterZ);
            Assert.That(System.Math.Abs(afterZ - z), Is.LessThan(VoxelConfig.UnitsPerBlock));
        }

        [Test]
        public void HeldKeyFromMenuDoesNotLeakIntoPlay()
        {
            var flow = NewFlow();
            // タイトルで Up を押しっぱなしにして決定しても、遊ぶ画面で前へ歩かない。
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Up, true);
            flow.StepOneTick();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            for (var i = 0; i < 180 && !flow.Run!.PlayerGrounded; i++)
            {
                flow.StepOneTick();
            }

            flow.Run!.PlayerPosition(out _, out _, out var z);
            for (var i = 0; i < 60; i++)
            {
                flow.StepOneTick();
            }

            flow.Run.PlayerPosition(out _, out _, out var afterZ);
            Assert.That(System.Math.Abs(afterZ - z), Is.LessThan(VoxelConfig.UnitsPerBlock / 2));
        }

        [Test]
        public void MouseLookAndWheelSelect()
        {
            var flow = PlayingFlow();
            var yaw = flow.Run!.Yaw;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Look(time, 100, 0);
            flow.StepOneTick();
            Assert.That(flow.Run.Yaw, Is.EqualTo(yaw + (100 * flow.Settings.MouseSensitivity)));
            // マウスを上へ動かす（DeltaY が正）と上を向く。
            var pitch = flow.Run.Pitch;
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Look(time, 0, 20);
            flow.StepOneTick();
            Assert.That(flow.Run.Pitch, Is.EqualTo(pitch + (20 * flow.Settings.MouseSensitivity)), "上へ動かすと上を向く");
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Wheel(time, 1);
            flow.StepOneTick();
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Dirt));
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Wheel(time, -1);
            flow.StepOneTick();
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Grass));
            Tap(flow, FlowKey.Digit4);
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Log));
        }

        /// <summary>同じ Tick に届いたホイールは全て数える（最後の 1 回だけにしない）。</summary>
        [Test]
        public void WheelEventsInOneTickAccumulate()
        {
            var flow = PlayingFlow();
            Assert.That(flow.Run!.Selected, Is.EqualTo(BlockKind.Grass));
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Wheel(time, 1);
            flow.Wheel(time + 0.001, 1);
            flow.StepOneTick();
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Stone), "2 回回すと 2 つ先");

            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Wheel(time, 1);
            flow.Wheel(time + 0.001, -1);
            flow.StepOneTick();
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Stone), "前後に 1 回ずつ回すと元のまま");

            time = flow.TimeOf(flow.Tick) + 0.001;
            for (var i = 0; i < 5; i++) { flow.Wheel(time + (i * 0.001), -1); }
            flow.StepOneTick();
            Assert.That(flow.Run.Selected, Is.EqualTo(BlockKind.Log), "先頭をまたいで 5 つ前（石 → 土 → 草 → 砂 → 葉 → 原木）");
        }

        [Test]
        public void FrameSplitDoesNotChangeOutcome()
        {
            // 同じ時刻の入力列を、細かいフレームとまとめたフレームで当てても同じになる。
            var fine = PlayingFlow(seed: 7);
            var coarse = PlayingFlow(seed: 7);
            foreach (var flow in new[] { fine, coarse })
            {
                var start = flow.Tick;
                flow.Key(flow.TimeOf(start + 10) + 0.001, FlowKey.Up, true);
                flow.Key(flow.TimeOf(start + 70) + 0.001, FlowKey.Up, false);
                flow.Key(flow.TimeOf(start + 20) + 0.001, FlowKey.Jump, true);
                flow.Key(flow.TimeOf(start + 35) + 0.001, FlowKey.Jump, false);
                flow.Look(flow.TimeOf(start + 15) + 0.001, 50, -20);
            }

            for (var i = 0; i < 120; i++)
            {
                fine.StepOneTick();
            }

            var target = coarse.Tick + 120;
            while (coarse.Tick < target)
            {
                coarse.Advance(coarse.TimeOf(System.Math.Min(target, coarse.Tick + 4)));
            }

            Assert.That(coarse.Run!.StateHash(), Is.EqualTo(fine.Run!.StateHash()));
        }

        [Test]
        public void SaveFailureKeepsWorld()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = PlayingFlow(store);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            // 保存に失敗したらタイトルへ行かず、一時停止のまま案内が出る。
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Run, Is.Not.Null);
            Assert.That(flow.NoticeShown, Is.True);
        }

        [Test]
        public void CorruptSaveIsRefusedWithReason()
        {
            var store = new MemorySaveStore { Content = "kind=voxel-world\nversion=1\n" };
            var flow = NewFlow(store);
            Assert.That(flow.HasSave, Is.False, "復号まで通らないものは「つづきから」に出さない");
            Assert.That(flow.SaveMessage, Is.Not.Empty, "選ぶ前から理由が読める");
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.NoticeShown, Is.True);
        }

        [Test]
        public void ClickSelectsMenuItem()
        {
            var flow = NewFlow();
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Click(time, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            // 古い画面の版のクリックは捨てる。
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Click(time, flow.ScreenVersion - 1, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
        }
    }
}
