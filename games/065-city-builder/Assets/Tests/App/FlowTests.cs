using System;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・時計と速さ・入力の照合（版・道具・フォーカス）。</summary>
    public sealed class FlowTests
    {
        private const int EntranceY = 11;

        private static Vec2i P(int x, int y) => new(x, y);

        private static CityFlow Started(Action<CityConfig>? tweak = null, int seed = 3)
        {
            var c = new CityConfig();
            tweak?.Invoke(c);
            var flow = new CityFlow(c, seed);
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            return flow;
        }

        private static void Press(CityFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key));
            flow.FlushIntents();
        }

        private static void Drag(CityFlow flow, BuildTool tool, Vec2i from, Vec2i to)
        {
            flow.Enqueue(Intent.Drag(tool, from, to, flow.PickVersion));
            flow.FlushIntents();
        }

        [Test]
        public void TitleHowToStartPauseTitleQuit()
        {
            var flow = new CityFlow(new CityConfig(), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Down);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.MenuCursor, Is.EqualTo(CityFlow.TitleStart));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run, Is.Not.Null);
            Press(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Press(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "Esc で再開");
            Press(flow, InputKey.Cancel);
            Press(flow, InputKey.Down);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);
            Press(flow, InputKey.Up);
            Assert.That(flow.MenuCursor, Is.EqualTo(CityFlow.TitleQuit));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void DragBuildsAndIsRecorded()
        {
            var flow = Started();
            var funds = flow.Run!.Funds;
            Drag(flow, BuildTool.Road, P(1, EntranceY), P(10, EntranceY));
            Assert.That(flow.Executed, Is.EqualTo(1));
            var r = flow.Find(1)!.Value;
            Assert.That(r.Tool, Is.EqualTo(BuildTool.Road));
            Assert.That(r.Outcome.Accepted, Is.True);
            Assert.That(r.Cost, Is.EqualTo(100));
            Assert.That(flow.Run.Funds, Is.EqualTo(funds - 100));
            Assert.That(flow.Cues.Build, Is.EqualTo(1));
            Assert.That(flow.Notice, Does.Contain("100"));
        }

        [Test]
        public void RejectedBuildShowsReasonAndCost()
        {
            var flow = Started(c => c.StartFunds = 50);
            var hash = flow.Run!.StateHash();
            Drag(flow, BuildTool.Road, P(1, EntranceY), P(10, EntranceY));
            Assert.That(flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Does.Contain("100"));
            Assert.That(flow.Run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void DragUsesToolAtPressNotCurrentTool()
        {
            var flow = Started();
            var version = flow.PickVersion;
            Press(flow, InputKey.ToolResidential);
            Assert.That(flow.Tool, Is.EqualTo(BuildTool.Residential));
            flow.Enqueue(Intent.Drag(BuildTool.Road, P(1, EntranceY), P(4, EntranceY), version));
            flow.FlushIntents();
            Assert.That(flow.Run!.Tile(3, EntranceY).Facility, Is.EqualTo(Facility.Road), "押したときの道具で建てる");
        }

        [Test]
        public void StaleDragIsDiscarded()
        {
            var flow = Started();
            var version = flow.PickVersion;
            Press(flow, InputKey.Cancel);
            Press(flow, InputKey.Cancel);
            Assert.That(flow.PickVersion, Is.Not.EqualTo(version));
            flow.Enqueue(Intent.Drag(BuildTool.Road, P(1, EntranceY), P(4, EntranceY), version));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "一時停止の前に押したドラッグは建てない");

            // 同じ版の 2 回目は建つ（建設は版を進めない：続けて引ける）
            Drag(flow, BuildTool.Road, P(1, EntranceY), P(4, EntranceY));
            Drag(flow, BuildTool.Line, P(1, EntranceY), P(4, EntranceY));
            Assert.That(flow.Executed, Is.EqualTo(2));
            Assert.That(flow.Log.All(r => r.Outcome.Accepted), Is.True);
        }

        [Test]
        public void ToolsSpeedAndOverlayKeys()
        {
            var flow = Started();
            var keys = new[] { (InputKey.ToolLine, BuildTool.Line), (InputKey.ToolCommercial, BuildTool.Commercial), (InputKey.ToolIndustrial, BuildTool.Industrial), (InputKey.ToolPlant, BuildTool.Plant), (InputKey.ToolBulldoze, BuildTool.Bulldoze), (InputKey.ToolRoad, BuildTool.Road) };
            foreach (var (key, tool) in keys)
            {
                Press(flow, key);
                Assert.That(flow.Tool, Is.EqualTo(tool));
            }

            flow.Enqueue(Intent.Pick(PickTarget.Tool, (int)BuildTool.Residential, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Tool, Is.EqualTo(BuildTool.Residential));
            flow.Enqueue(Intent.Pick(PickTarget.Tool, 99, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Tool, Is.EqualTo(BuildTool.Residential), "未知の道具は無視");

            Press(flow, InputKey.Fast);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Fast));
            Press(flow, InputKey.Stop);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Press(flow, InputKey.Stop);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Fast), "止める前の速さに戻る");
            Press(flow, InputKey.Normal);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
            Press(flow, InputKey.Overlay);
            Assert.That(flow.PowerOverlay, Is.True);
            flow.Enqueue(Intent.Pick(PickTarget.Overlay, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.PowerOverlay, Is.False);
        }

        [Test]
        public void SpeedDecidesCoreTicksPerStep()
        {
            foreach (var (speed, steps, ticks) in new[] { (GameSpeed.Normal, 30, 10), (GameSpeed.Fast, 30, 30), (GameSpeed.Stopped, 30, 0) })
            {
                var flow = Started();
                flow.Enqueue(Intent.Pick(PickTarget.Speed, (int)speed, flow.PickVersion));
                flow.Step(steps);
                Assert.That(flow.Run!.Ticks, Is.EqualTo(ticks), $"{speed}");
            }
        }

        [Test]
        public void StoppedTimeStillAcceptsBuildingAndClearsNotices()
        {
            var flow = Started(c => c.StartFunds = 5);
            Press(flow, InputKey.Stop);
            Drag(flow, BuildTool.Road, P(1, EntranceY), P(10, EntranceY));
            Assert.That(flow.Notice, Is.Not.Empty);
            flow.Step(new FlowSettings().NoticeSteps);
            Assert.That(flow.Notice, Is.Empty, "時間を止めても案内は消える");
            Assert.That(flow.Run!.Ticks, Is.Zero);
            Press(flow, InputKey.Stop);
            Drag(flow, BuildTool.Road, P(1, EntranceY), P(1, EntranceY));
            Assert.That(flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
        }

        [Test]
        public void ClockAdvancesByRealTimeAndPauseStopsIt()
        {
            var flow = Started();
            flow.Advance(0);
            flow.Advance(0.25);
            flow.Advance(0.5);
            flow.Advance(0.75);
            flow.Advance(1.0);
            Assert.That(flow.Run!.Ticks, Is.EqualTo(10), "1 倍で 10 Tick/秒");

            flow.Enqueue(Intent.Press(InputKey.Cancel, 1.0));
            flow.Advance(1.0);
            for (var t = 1.1; t < 5; t += 0.1) { flow.Advance(t); }
            Assert.That(flow.Run.Ticks, Is.EqualTo(10), "一時停止の間は進まない");
            flow.Enqueue(Intent.Press(InputKey.Cancel, 5.0));
            flow.Advance(5.0);
            for (var t = 5.1; t < 6; t += 0.1) { flow.Advance(t); }
            flow.Advance(6.05);
            Assert.That(flow.Run.Ticks, Is.EqualTo(20), "再開した時刻から数え直す");
        }

        [Test]
        public void SameTimedInputsGiveSameHashAtAnyFrameRate()
        {
            // 時刻付きの建設・速さの切替を、30〜240fps と不規則な間隔で届けて同じ状態になる（022）
            uint Play(Func<int, double> frameTime, int frames)
            {
                var flow = Started(seed: 9);
                var events = new (double Time, Intent Intent)[]
                {
                    (0.13, Intent.Drag(BuildTool.Road, P(1, EntranceY), P(10, EntranceY), flow.PickVersion)),
                    (0.41, Intent.Drag(BuildTool.Residential, P(1, EntranceY + 1), P(4, EntranceY + 1), flow.PickVersion)),
                    (0.77, Intent.Drag(BuildTool.Industrial, P(5, EntranceY + 1), P(8, EntranceY + 1), flow.PickVersion)),
                    (1.05, Intent.Press(InputKey.Fast)),
                    (1.52, Intent.Drag(BuildTool.Plant, P(1, EntranceY + 2), P(1, EntranceY + 2), flow.PickVersion)),
                    (4.31, Intent.Press(InputKey.Stop)),
                    (4.90, Intent.Press(InputKey.Stop)),
                    (7.77, Intent.Drag(BuildTool.Commercial, P(9, EntranceY + 1), P(10, EntranceY + 1), flow.PickVersion)),
                };
                var next = 0;
                flow.Advance(0);
                for (var f = 1; f <= frames; f++)
                {
                    var now = frameTime(f);
                    while (next < events.Length && events[next].Time <= now)
                    {
                        flow.Enqueue(events[next].Intent.At(events[next].Time));
                        next++;
                    }

                    flow.Advance(now);
                }

                Assert.That(flow.Run!.Ticks, Is.GreaterThan(200));
                return flow.Run.StateHash();
            }

            var baseline = Play(f => f / 60.0, 60 * 20);
            Assert.That(Play(f => f / 30.0, 30 * 20), Is.EqualTo(baseline), "30fps");
            Assert.That(Play(f => f / 144.0, 144 * 20), Is.EqualTo(baseline), "144fps");
            Assert.That(Play(f => f / 240.0, 240 * 20), Is.EqualTo(baseline), "240fps");
            Assert.That(Play(f => (f / 50.0) + (f % 7 == 0 ? 0.013 : 0), 50 * 20), Is.EqualTo(baseline), "不規則な間隔");
        }

        [Test]
        public void FocusLossPausesAndDropsPendingInput()
        {
            var flow = Started();
            flow.Enqueue(Intent.Drag(BuildTool.Road, P(1, EntranceY), P(4, EntranceY), flow.PickVersion));
            flow.OnFocusChanged(false, 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスのない間の入力は捨てる");
            Assert.That(flow.Executed, Is.Zero);

            // 戻ったクリック（ウィンドウを選び直す）は捨て、それより後のクリックは効く
            flow.OnFocusChanged(true, 2.0);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, CityFlow.PauseResume, flow.PickVersion, 2.05));
            flow.Advance(2.05);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Pick(PickTarget.Menu, CityFlow.PauseResume, flow.PickVersion, 2.5));
            flow.Advance(2.5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void ResultAfterFinishThenReplayWithNewSeed()
        {
            var flow = Started(c =>
            {
                c.Months = 2;
                c.ThreeStarMonth = 1;
                c.TwoStarMonth = 2;
                c.TicksPerMonth = 5;
            });
            var seed = flow.Run!.Seed;
            var serial = flow.Serial;
            flow.StepTicks(10);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Run.Result, Is.EqualTo(CityOutcome.TimeUp));
            Assert.That(flow.Cues.Failure, Is.EqualTo(1));
            var ticks = flow.Run.Ticks;
            flow.StepTicks(10);
            Assert.That(flow.Run.Ticks, Is.EqualTo(ticks), "結果の画面では進まない");
            flow.Enqueue(Intent.Drag(BuildTool.Road, P(1, EntranceY), P(4, EntranceY), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "結果の画面ではドラッグは建てない");

            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Serial, Is.EqualTo(serial + 1));
            Assert.That(flow.Run!.Seed, Is.Not.EqualTo(seed), "再プレイは新しいシード");
            Assert.That(flow.Run.Ticks, Is.Zero);
        }

        [Test]
        public void InputsAfterScreenChangeInSameFrameAreDropped()
        {
            // 同じフレームで Esc の後に届いたドラッグは、一時停止の画面に当たらない
            var flow = Started();
            flow.Enqueue(Intent.Press(InputKey.Cancel, 0.5));
            flow.Enqueue(Intent.Drag(BuildTool.Road, P(1, EntranceY), P(4, EntranceY), flow.PickVersion, 0.5));
            flow.Advance(0.5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void InvalidSettingsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => new CityFlow(new CityConfig { Months = 0 }, 1));
            Assert.Throws<ArgumentException>(() => new CityFlow(new CityConfig(), 1, new FlowSettings { MaxStepsPerFrame = 0 }));
            Assert.Throws<ArgumentException>(() => new CityFlow(new CityConfig(), 1, new FlowSettings { FocusGuardSeconds = double.NaN }));
        }
    }
}
