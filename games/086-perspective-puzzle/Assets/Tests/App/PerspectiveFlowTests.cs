using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PerspectiveFlowTests
    {
        private static readonly double[] _irregularFrames = { 0.046, 0.003, 0.019, 0.008 };

        [Test]
        public void TitleIntroPlayClearAndResultRunInOrder()
        {
            PerspectiveFlow flow = new(new(), new[] { ExitAhead() });
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Title));
            Assert.That(flow.StepTick(1, 0), Is.False, "タイトルでは進まない");
            Assert.That(flow.Start(0), Is.True);
            Assert.That(flow.Start(0), Is.False, "進行中は開始しない");
            Assert.That(flow.Match, Is.EqualTo(1));
            for (var i = 0; i < PerspectiveFlow.IntroTicks - 1; i++)
            {
                flow.StepTick(1, 0);
            }

            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomIntro));
            Assert.That(flow.Room!.Tick, Is.Zero, "紹介の間は区画が動かない");
            flow.StepTick(1, 0);
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Playing));
            var ticks = 0;
            while (flow.Screen == PerspectiveScreen.Playing && ticks++ < 300)
            {
                flow.StepTick(1, 0);
            }

            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomClear));
            Assert.That(flow.Records[0].Cleared, Is.True);
            Assert.That(flow.Records[0].Ticks, Is.EqualTo(ticks));
            for (var i = 0; i < PerspectiveFlow.ClearTicks; i++)
            {
                flow.StepTick(0, 0);
            }

            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Result));
            Assert.That(flow.Room, Is.Null);
            Assert.That(flow.StepTick(1, 0), Is.False);
            Assert.That(flow.Intend(10, new(IntentKind.Use, 0, 0)), Is.False, "結果の画面では操作を溜めない");
            Assert.That(flow.Pause(), Is.False);

            Assert.That(flow.Confirm(20), Is.True, "Enter で再挑戦");
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomIntro));
            Assert.That(flow.Match, Is.EqualTo(2));
            Assert.That(flow.Records[0].Cleared, Is.False, "記録は試合ごと");
        }

        [Test]
        public void FailedRoomRestartsOnlyByResetIntent()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[3] });
            flow.Start(0);
            SkipIntro(flow);
            var ticks = 0;
            while (flow.Screen == PerspectiveScreen.Playing && ticks++ < 600)
            {
                flow.StepTick(1, 0);
            }

            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomFailed));
            flow.StepTick(1, 0, new[] { new Intent(IntentKind.Use, 0, 0), new Intent(IntentKind.Jump, 0, 0) });
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomFailed), "失敗の画面では操作が効かない");
            Assert.That(flow.LastResults, Is.Empty);

            Assert.That(flow.Confirm(100), Is.True, "Enter でやり直しを溜める");
            flow.Advance(100 + (1.5 / 60));
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Playing));
            Assert.That(flow.Records[0].Resets, Is.EqualTo(1));
            Assert.That(flow.Room!.Feet, Is.EqualTo(RoomCatalog.Rooms[3].Start));
        }

        [Test]
        public void UseGrabsThenReleasesAndCountsGrabs()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            SkipIntro(flow);
            flow.StepTick(0, 0);
            var room = flow.Room!;
            var box = room.BoxAt(0);
            ViewAngle.LookAt(room.Eye, new((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2, (box.Min.Z + box.Max.Z) / 2), out var yaw, out var pitch);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, yaw, pitch) });
            Assert.That(flow.LastResults.Count, Is.EqualTo(1));
            Assert.That(flow.LastResults[0].Kind, Is.EqualTo(ActionKind.Grab));
            Assert.That(flow.LastResults[0].Accepted, Is.True);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, yaw, pitch) });
            Assert.That(flow.LastResults[0].Kind, Is.EqualTo(ActionKind.Release));
            Assert.That(flow.LastResults[0].Accepted, Is.True);
            flow.StepTick(0, 0);
            Assert.That(flow.LastResults, Is.Empty, "結果はその Tick だけ");
            Assert.That(flow.Records[0].Grabs, Is.EqualTo(1));
        }

        [Test]
        public void ResultsOfEveryTickWaitUntilTaken()
        {
            // 1 フレームに数 Tick 進めても、途中の Tick の拒否を画面が読める。
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            SkipIntro(flow);
            var up = ViewAngle.Degrees(80);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, 0, up) });
            flow.StepTick(0, 0);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, 0, up) });
            Assert.That(flow.LastResults.Count, Is.EqualTo(1), "直前の Tick の分だけ");
            List<ActionResult> taken = new();
            flow.TakeResults(taken);
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(taken[0].Refusal, Is.EqualTo(ActionRefusal.NothingInReach));
            Assert.That(taken[1].Tick, Is.GreaterThan(taken[0].Tick));
            taken.Clear();
            flow.TakeResults(taken);
            Assert.That(taken, Is.Empty, "取り出したら空");
            for (var i = 0; i < PerspectiveFlow.UnreadResultLimit + 5; i++)
            {
                flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, 0, up) });
            }

            flow.TakeResults(taken);
            Assert.That(taken.Count, Is.EqualTo(PerspectiveFlow.UnreadResultLimit), "溜まる数には上限");
            Assert.That(taken[^1].Tick, Is.EqualTo(flow.LastResults[0].Tick), "古いものから捨てる");
        }

        [Test]
        public void HintOpensOnlyInARoomAndIsRecordedPerRoom()
        {
            PerspectiveFlow flow = new(new(), new[] { ExitAhead(), ExitAhead() });
            Assert.That(flow.ToggleHint(), Is.False, "タイトルでは開かない");
            flow.Start(0);
            Assert.That(flow.ToggleHint(), Is.False, "紹介の間は開かない");
            SkipIntro(flow);
            Assert.That(flow.ToggleHint(), Is.True);
            Assert.That(flow.HintVisible, Is.True);
            Assert.That(flow.Records[0].HintUsed, Is.True);
            flow.Pause();
            Assert.That(flow.ToggleHint(), Is.True, "一時停止中も閉じられる");
            Assert.That(flow.HintVisible, Is.False);
            Assert.That(flow.Records[0].HintUsed, Is.True, "閉じても使った記録は残る");
            flow.ToggleHint();
            flow.Resume(0);
            while (flow.RoomIndex == 0 || flow.Screen != PerspectiveScreen.Playing)
            {
                flow.StepTick(1, 0);
            }

            Assert.That(flow.HintVisible, Is.False, "次の区画では閉じる");
            Assert.That(flow.Records[1].HintUsed, Is.False);
            flow.ToggleHint();
            flow.Pause();
            flow.ReturnToTitle();
            Assert.That(flow.HintVisible, Is.False);
        }

        [Test]
        public void PauseStopsTicksLookAndInputUntilResumed()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            SkipIntro(flow);
            Assert.That(flow.Pause(), Is.True);
            Assert.That(flow.Pause(), Is.False);
            var yaw = flow.Yaw;
            flow.Look(5000, 0);
            Assert.That(flow.Yaw, Is.EqualTo(yaw), "止まっている間は視点も動かない");
            Assert.That(flow.StepTick(1, 0), Is.False);
            Assert.That(flow.Intend(1, new(IntentKind.Jump, 0, 0)), Is.False);
            flow.Move(1, MoveKey.Forward, true);
            Assert.That(flow.Confirm(5), Is.True, "Enter で再開");
            Assert.That(flow.Paused, Is.False);
            var z = flow.Room!.Feet.Z;
            flow.Advance(5.5);
            Assert.That(flow.Room.Feet.Z, Is.EqualTo(z), "止まっている間に押したキーは効かない");
            flow.Look(5000, 0);
            Assert.That(flow.Yaw, Is.Not.EqualTo(yaw));
        }

        [Test]
        public void FocusLossForgetsHeldKeysAndPendingActions()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            SkipIntro(flow);
            flow.Resume(0);
            flow.Move(10, MoveKey.Forward, true);
            flow.Intend(10.001, new(IntentKind.Jump, 0, 0));
            flow.LoseFocus();
            Assert.That(flow.Paused, Is.True);
            flow.Resume(20);
            var feet = flow.Room!.Feet;
            flow.Advance(21);
            Assert.That(flow.Room.Feet.Z, Is.EqualTo(feet.Z), "押していたキーは離したとみなす");
            Assert.That(flow.Room.Feet.Y, Is.Zero, "溜まっていた跳躍は捨てる");
        }

        [Test]
        public void ResultCanReturnToTitleAndTitleMatchesAFreshFlow()
        {
            PerspectiveFlow flow = new(new(), new[] { ExitAhead() });
            flow.Start(0);
            Assert.That(flow.ReturnToTitle(), Is.False, "進行中は一時停止してから");
            flow.Pause();
            Assert.That(flow.ReturnToTitle(), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Title));
            Assert.That(flow.Paused, Is.False);
            Assert.That(flow.Room, Is.Null);
            Assert.That(flow.Start(1), Is.True);
            Assert.That(flow.RoomIndex, Is.Zero);
        }

        [Test]
        public void ScreenChangeDropsTheRestOfTheFramesInputs()
        {
            // 出口に着く Tick の後に溜まったやり直しは、次の区画にも持ち越さない。
            PerspectiveFlow flow = new(new(), new[] { ExitAhead(), ExitAhead() });
            flow.Start(0);
            SkipIntro(flow);
            flow.Resume(0);
            flow.Move(0, MoveKey.Forward, true);
            flow.Intend(4.0, new(IntentKind.Reset, 0, 0));
            flow.Advance(0.1);
            flow.Advance(0.2);
            for (var t = 0.3; t < 4.5 && flow.Screen == PerspectiveScreen.Playing; t += 0.1)
            {
                flow.Advance(t);
            }

            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomClear));
            for (var t = 4.6; t < 8 && flow.RoomIndex == 0; t += 0.1)
            {
                flow.Advance(t);
            }

            Assert.That(flow.RoomIndex, Is.EqualTo(1));
            Assert.That(flow.Records[0].Resets, Is.Zero);
            Assert.That(flow.Records[1].Resets, Is.Zero);
        }

        [Test]
        public void SameTimedInputsGiveTheSameRoomAtAnyFrameRate()
        {
            var expected = PlayTimed(new[] { 1d / 240 });
            Assert.That(PlayTimed(new[] { 1d / 30 }), Is.EqualTo(expected));
            Assert.That(PlayTimed(new[] { 1d / 60 }), Is.EqualTo(expected));
            Assert.That(PlayTimed(new[] { 1d / 144 }), Is.EqualTo(expected));
            Assert.That(PlayTimed(_irregularFrames), Is.EqualTo(expected));
        }

        [Test]
        public void InvalidConfigOrRoomsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => _ = new PerspectiveFlow(new() { GrabReach = 0 }));
            Assert.Throws<ArgumentException>(() => _ = new PerspectiveFlow(new(), Array.Empty<RoomDefinition>()));
        }

        [Test]
        public void ReleasingAKeyRightAfterTheIntroStopsTheWalk()
        {
            PerspectiveFlow probe = new(new(), new[] { RoomCatalog.Rooms[0] });
            probe.Start(0);
            SkipIntro(probe);
            var introEnd = probe.Ticks / 60.0;
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            for (var t = 0.0; t < introEnd - 0.12; t += 1 / 60.0)
            {
                flow.Advance(t);
            }

            flow.Move(introEnd - 0.1, MoveKey.Forward, true);
            flow.Advance(introEnd - 0.02);
            flow.Intend(introEnd + 0.005, new(IntentKind.Jump, 0, 0));
            flow.Move(introEnd + 0.005, MoveKey.Forward, false);
            flow.Advance(introEnd + 0.016);
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Playing));
            flow.Advance(introEnd + 0.5);
            var z = flow.Room!.Feet.Z;
            flow.Advance(introEnd + 1.0);
            Assert.That(flow.Room.Feet.Z, Is.EqualTo(z), "紹介の直後に離したキーで止まる");
            Assert.That(flow.Room.Feet.Y, Is.Zero, "紹介の終わりと同じフレームの単発の操作は持ち越さない");
            Assert.That(flow.Room.Grounded, Is.True);
        }

        [Test]
        public void ReleasingAKeyRightAfterAClearDoesNotWalkInTheNextRoom()
        {
            // 前へ歩き続けると何 Tick 目で通過になるかを測る。
            PerspectiveFlow probe = new(new(), new[] { ExitAhead(), ExitAhead() });
            probe.Start(0);
            SkipIntro(probe);
            while (probe.Screen == PerspectiveScreen.Playing)
            {
                probe.StepTick(1, 0);
            }

            var clear = probe.Ticks / 60.0;
            PerspectiveFlow flow = new(new(), new[] { ExitAhead(), ExitAhead() });
            flow.Start(0);
            flow.Move(0, MoveKey.Forward, true);
            for (var t = 1 / 60.0; t < clear - 0.03; t += 1 / 60.0)
            {
                flow.Advance(t);
            }

            // 通過の Tick と同じフレームの、その Tick より後に離す。
            flow.Move(clear + 0.005, MoveKey.Forward, false);
            flow.Advance(clear + 0.01);
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.RoomClear));
            var now = clear + 0.01;
            while (flow.RoomIndex == 0 || flow.Screen != PerspectiveScreen.Playing)
            {
                now += 1 / 60.0;
                flow.Advance(now);
            }

            var z = flow.Room!.Feet.Z;
            for (var i = 0; i < 30; i++)
            {
                now += 1 / 60.0;
                flow.Advance(now);
            }

            Assert.That(flow.Room.Feet.Z, Is.EqualTo(z), "通過の直後に離したキーは次の区画に残らない");
        }

        [Test]
        public void LosingFocusForgetsHeldKeys()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            SkipIntro(flow);
            flow.Move(0.01, MoveKey.Forward, true);
            flow.LoseFocus();
            flow.Resume(5);
            var z = flow.Room!.Feet.Z;
            flow.Advance(5.5);
            Assert.That(flow.Room.Feet.Z, Is.EqualTo(z), "フォーカスを失ったら押していたキーも忘れる");
        }

        [Test]
        public void LookQueuedBeforeARestartIsNotAppliedAfterIt()
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            flow.Start(0);
            var t = 0.0;
            while (flow.Screen != PerspectiveScreen.Playing)
            {
                t += 1 / 60.0;
                flow.Advance(t);
            }

            var start = flow.Yaw;
            flow.Intend(t + 0.002, new(IntentKind.Reset, flow.Yaw, flow.Pitch));
            flow.Look(t + 0.020, ViewAngle.Degrees(40), 0);
            flow.Advance(t + 0.005);
            flow.Advance(t + 0.05);
            Assert.That(flow.Records[0].Resets, Is.EqualTo(1));
            Assert.That(flow.Yaw, Is.EqualTo(start), "やり直しで視点は区画の初めに戻る");
            Assert.That(flow.TickYaw, Is.EqualTo(flow.Yaw), "やり直しの前に溜まった変化を後から当てない");
        }

        [Test]
        public void ListsAreExposedAsReadOnlyViews()
        {
            List<RoomDefinition> rooms = new() { ExitAhead() };
            PerspectiveFlow flow = new(new(), rooms);
            rooms[0] = RoomCatalog.Rooms[0];
            rooms.Add(RoomCatalog.Rooms[1]);
            Assert.That(flow.RoomCount, Is.EqualTo(1), "検証した後に渡した一覧を変えても影響しない");
            Assert.That(flow.CurrentDefinition.Id, Is.EqualTo("exit-ahead"));
            flow.Start(0);
            SkipIntro(flow);
            Assert.That(flow.Records, Is.Not.InstanceOf<RoomRecord[]>(), "記録の配列そのものを渡さない");
            Assert.That(flow.LastResults, Is.Not.InstanceOf<List<ActionResult>>());
            Assert.That(flow.Room!.Results, Is.Not.InstanceOf<List<ActionResult>>());
            Assert.That(new RoutePilot(flow).Failures, Is.Not.InstanceOf<List<string>>());
            Assert.Throws<NotSupportedException>(() => ((IList<RoomRecord>)flow.Records)[0] = new RoomRecord());
        }

        private static void SkipIntro(PerspectiveFlow flow)
        {
            while (flow.Screen == PerspectiveScreen.RoomIntro)
            {
                flow.StepTick(0, 0);
            }
        }

        /// <summary>前へ歩きながらマウスで向きを変えて跳び、箱を掴んで離す。入力は時刻付きで送る。</summary>
        private static (uint Hash, long Tick, int Grabs) PlayTimed(double[] frames)
        {
            PerspectiveFlow flow = new(new(), new[] { RoomCatalog.Rooms[0] });
            const double origin = 50;
            flow.Start(origin);
            var box = RoomCatalog.Rooms[0].Boxes[0].Center;
            var eye = RoomCatalog.Rooms[0].Start + new Vec3i(0, new PerspectiveConfig().EyeHeight, 0);
            ViewAngle.LookAt(eye, box, out var yaw, out var pitch);
            var events = new List<(double Time, Action<double> Send)>
            {
                (1.21, t => flow.Intend(t, new(IntentKind.Use, yaw, pitch))),
                (1.30, t => flow.Move(t, MoveKey.Forward, true)),
                (1.337, t => flow.Intend(t, new(IntentKind.Jump, 0, 0))),
                (1.401, t => flow.Look(t, ViewAngle.Degrees(10), 0)),
                (1.423, t => flow.Look(t, ViewAngle.Degrees(20), ViewAngle.Degrees(-3))),
                (1.468, t => flow.Look(t, ViewAngle.Degrees(30), 0)),
                (1.52, t => flow.Move(t, MoveKey.Right, true)),
                (1.555, t => flow.Look(t, ViewAngle.Degrees(30), ViewAngle.Degrees(5))),
                (1.627, t => flow.Look(t, ViewAngle.Degrees(-45), 0)),
                (1.633, t => flow.Look(t, ViewAngle.Degrees(-15), 0)),
                (1.71, t => flow.Move(t, MoveKey.Forward, false)),
                (1.83, t => flow.Move(t, MoveKey.Right, false)),
                (1.91, t => flow.Intend(t, new(IntentKind.Use, 0, -ViewAngle.Degrees(20)))),
            };
            for (var i = 1; i < events.Count; i++)
            {
                Assert.That(events[i].Time, Is.GreaterThan(events[i - 1].Time), "入力は時刻の順に送る");
            }

            var next = 0;
            var elapsed = 0d;
            for (var frame = 0; elapsed < 2.5; frame++)
            {
                elapsed = Math.Min(2.5, elapsed + frames[frame % frames.Length]);
                // 入力の時刻は、届いた時点の時計（origin + elapsed）を超えない。
                while (next < events.Count && origin + events[next].Time <= origin + elapsed)
                {
                    events[next].Send(origin + events[next].Time);
                    next++;
                }

                flow.Advance(origin + elapsed);
            }

            Assert.That((flow.TickYaw, flow.TickPitch), Is.EqualTo((flow.Yaw, flow.Pitch)), "当て終えたら見えている視点と一致する");
            return (flow.Room!.ComputeHash(), flow.Room.Tick, flow.Records[0].Grabs);
        }

        private static RoomDefinition ExitAhead()
        {
            var source = RoomCatalog.Rooms[0];
            return new(
                "exit-ahead",
                "test",
                "test",
                "test",
                source.Start,
                0,
                source.Solids,
                Array.Empty<BoxSpawn>(),
                Array.Empty<PlateDefinition>(),
                Array.Empty<DoorDefinition>(),
                Box3i.Meters(-1, 0, 4, 1, 2, 5),
                source.KillY);
        }
    }
}
