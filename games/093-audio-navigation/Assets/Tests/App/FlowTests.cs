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
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow, store);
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
            var tick = run.Tick;
            var stageTick = run.StageTick;
            var totalTicks = run.TotalTicks;
            Assert.That(stageTick, Is.Zero);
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

            // 待ちの間は Core の時計も止める（演出の時間を次の問の記録に足さない）。
            Assert.That(run.Tick, Is.EqualTo(tick));
            Assert.That(run.StageTick, Is.EqualTo(stageTick));
            Assert.That(run.TotalTicks, Is.EqualTo(totalTicks));
        }

        [Test]
        public void PingOnTheGoalTickIsRecordedWithTheStageItWasAcceptedOn()
        {
            // ゴールの手前のセーブから続け、W と Space を同じ Tick に押す（ピンを受け付けた Tick にゴールへ入る）。
            var config = new EchoConfig();
            var (beforeGoal, yaw) = GoalStep.BeforeGoal(config, 2026);
            var expected = Acoustics.ReturnOf(beforeGoal.Echo(yaw));
            Assert.That(expected.Audible, Is.True);
            var store = new MemorySaveStore { Content = SaveCodec.Encode(beforeGoal, config) };
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run!.Stage, Is.Zero);
            flow.TakeEvents();
            flow.TakePings();

            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Up, true, 1);
            flow.Key(time, FlowKey.Ping, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Run.Stage, Is.EqualTo(1), "同じ Tick にゴールした");
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Ping));
            var pings = flow.TakePings();
            Assert.That(pings.Count, Is.EqualTo(1));
            Assert.That(pings[0].Stage, Is.Zero, "受け付けた問");
            Assert.That(pings[0].Yaw, Is.EqualTo(yaw));
            Assert.That(pings[0].Echo.Audible, Is.True, "前の問で測った返り（次の問の -1 ではない）");
            Assert.That(pings[0].Echo.DelayMs, Is.EqualTo(expected.DelayMs));
        }

        [Test]
        public void TicksKeepAdvancingAfterAOneSecondStall()
        {
            var settings = new FlowSettings();
            var flow = NewFlow();
            flow.Advance(1.0);
            Assert.That(flow.Tick, Is.EqualTo(settings.MaxTicksPerFrame), "1 フレームに進めるのは上限まで");
            var frame = 1.0 / settings.TickRate;
            for (var i = 1; i <= 5; i++)
            {
                flow.Advance(1.0 + (i * frame) + 1e-6);
                Assert.That(flow.Tick, Is.EqualTo(settings.MaxTicksPerFrame + i), $"処理落ちの後の {i} フレーム目も 1 Tick 進む");
            }

            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(1.0 + (5 * frame)).Within(1e-5), "時計は実時間と合う");
        }

        [Test]
        public void TicksKeepAdvancingAfterALongFocusLoss()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.Advance(0.5);
            flow.FocusLost();
            var tick = flow.Tick;
            flow.Advance(120.0);
            Assert.That(flow.Tick - tick, Is.EqualTo(new FlowSettings().MaxTicksPerFrame));
            flow.Advance(120.0 + (2.0 / 60) + 1e-6);
            Assert.That(flow.Tick - tick, Is.EqualTo(new FlowSettings().MaxTicksPerFrame + 2), "復帰した後も止まらない");
        }

        [Test]
        public void PressesLooksAndClicksInTheSkippedSpanDoNotApplyButReleasesDo()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            var run = flow.Run!;
            var startTicks = run.StageTick;
            var start = flow.TimeOf(flow.Tick);
            flow.Key(start + 0.05, FlowKey.Up, true, 1);
            flow.Key(start + 0.06, FlowKey.Down, true, 3);
            flow.Look(start + 0.07, 8000);
            flow.Key(start + 0.08, FlowKey.Back, true, 11);
            flow.Key(start + 0.09, FlowKey.Down, false, 3);
            flow.Advance(start + 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "飛ばした区間の Esc は効かない");
            Assert.That(run.Yaw, Is.Zero, "飛ばした区間の視点は当てない");
            Assert.That(run.StageTick - startTicks, Is.EqualTo(new FlowSettings().MaxTicksPerFrame), "進めた分だけ");
            var x = run.PlayerX;
            var z = run.PlayerZ;
            Assert.That((x, z), Is.EqualTo((Maze.CenterOf(run.Maze.StartX), Maze.CenterOf(run.Maze.StartZ))), "押したままの W も効かない");

            // 押したままの W は離して押し直せば効く。S の解放は当たっている（押し直しを求めない）。
            var now = flow.TimeOf(flow.Tick);
            flow.Key(now + 0.001, FlowKey.Up, false, 1);
            flow.Key(now + 0.002, FlowKey.Up, true, 1);
            flow.Advance(now + (3.0 / 60) + 1e-6);
            Assert.That(run.PlayerZ, Is.GreaterThan(z), "押し直した W で前へ進む");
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
        public void AudioResetPausesPlayAndTellsWhy()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Up, true, 1);
            flow.AudioReset();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Notice, Does.Contain("音声の出力"));

            // ためていた W は捨てる（再開しても歩かない）。
            var run = flow.Run!;
            var z = run.PlayerZ;
            Tap(flow, FlowKey.Confirm);
            for (var i = 0; i < 10; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(run.PlayerZ, Is.EqualTo(z));

            // タイトルでは画面を変えない。
            var title = NewFlow();
            title.AudioReset();
            Assert.That(title.Screen, Is.EqualTo(FlowScreen.Title));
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

        [Test]
        public void ConnectedKeysMatchIndependentAxes([Values(7, 42, 2026)] int seed)
        {
            var random = new System.Random(seed);
            var flow = NewFlow(seed: seed);
            var reference = new EchoRun(new EchoConfig(), seed);
            Tap(flow, FlowKey.Confirm);
            reference.Step(new MoveIntent(0, 0, 0, false, false));
            var actions = new[] { FlowKey.Up, FlowKey.Down, FlowKey.Left, FlowKey.Right, FlowKey.Slow };
            var connection = new long[] { 1, 2, 3 };
            // 各接続の各割当を独立のスイッチとして扱う。0 は解放、1 は有効、-1 は遷移前からの保持。
            var switches = new int[3, 10];
            bool Active(int action)
            {
                for (var i = 0; i < 3; i++)
                {
                    if (switches[i, action * 2] > 0 || switches[i, (action * 2) + 1] > 0) { return true; }
                }

                return false;
            }

            for (var tick = 0; tick < 1500; tick++)
            {
                var time = flow.TimeOf(flow.Tick);
                var yaw = random.Next(-15, 16);
                if (tick % 97 == 96)
                {
                    Tap(flow, FlowKey.Back);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                    for (var i = 0; i < 3; i++)
                    {
                        for (var j = 0; j < 10; j++)
                        {
                            if (switches[i, j] != 0) { switches[i, j] = -1; }
                        }
                    }

                    Tap(flow, FlowKey.Back);
                    yaw = 0;
                }
                else
                {
                    for (var count = random.Next(1, 6); count > 0; count--)
                    {
                        var device = random.Next(3);
                        if (random.Next(20) == 0)
                        {
                            for (var j = 0; j < 10; j++)
                            {
                                flow.Key(time, actions[j / 2], false, j % 2, connection[device]);
                                switches[device, j] = 0;
                            }

                            connection[device] += 3;
                        }

                        var slot = random.Next(10);
                        var down = random.Next(2) == 0;
                        flow.Key(time, actions[slot / 2], down, slot % 2, connection[device]);
                        if (!down) { switches[device, slot] = 0; }
                        else if (switches[device, slot] == 0) { switches[device, slot] = 1; }
                    }

                    flow.Look(time, yaw);
                    flow.StepOneTick();
                }

                var forward = (Active(0) ? 1 : 0) - (Active(1) ? 1 : 0);
                var strafe = (Active(3) ? 1 : 0) - (Active(2) ? 1 : 0);
                reference.Step(new MoveIntent(forward, strafe, yaw, Active(4), false));
                Assert.That(flow.Slow, Is.EqualTo(Active(4)));
                Assert.That(flow.Run!.Hash(), Is.EqualTo(reference.Hash()), $"Tick {tick}");
            }
        }

        [Test]
        public void QueuedShiftFromTitleNeedsARelease()
        {
            var flow = NewFlow();
            flow.Key(0, FlowKey.Confirm, true);
            flow.Key(0, FlowKey.Slow, true, 11, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Slow, Is.False);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Slow, true, 11, 2);
            flow.StepOneTick();
            Assert.That(flow.Slow, Is.True);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Slow, false, 11, 2);
            flow.StepOneTick();
            Assert.That(flow.Slow, Is.False);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Slow, false, 11, 1);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Slow, true, 11, 1);
            flow.StepOneTick();
            Assert.That(flow.Slow, Is.True);
        }

        [Test]
        public void RepeatUsesRemainingKey([Values(true, false)] bool sameDevice)
        {
            var store = new MemorySaveStore { Content = SaveCodec.Encode(new EchoRun(new EchoConfig(), 7), new EchoConfig()) };
            var flow = NewFlow(store);
            flow.Key(0, FlowKey.Down, true, 2, 1);
            flow.Key(0, FlowKey.Down, true, sameDevice ? 3 : 2, sameDevice ? 1 : 2);
            flow.Key(0, FlowKey.Down, false, 2, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(2));
            for (var i = 1; i < new FlowSettings().RepeatDelayTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(3 % flow.CurrentItems.Length));
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Up, true, 0, 1);
            flow.StepOneTick();
            var up = flow.Cursor;
            for (var i = 1; i < new FlowSettings().RepeatDelayTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo((up + flow.CurrentItems.Length - 1) % flow.CurrentItems.Length));
        }

        [Test]
        public void CancelAcrossDevices([Values("escape", "direction", "enter", "same", "after", "before")] string path)
        {
            var original = SaveCodec.Encode(new EchoRun(new EchoConfig(), 7), new EchoConfig());
            var store = new SaveText.TestSupport.ProbeStore(original);
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store, 42);
            flow.Start(300);
            var key = path switch
            {
                "direction" => FlowKey.Up,
                "enter" => FlowKey.Confirm,
                _ => FlowKey.Back,
            };
            if (path == "enter") { Tap(flow, FlowKey.Down); }
            var at = flow.TimeOf(flow.Tick);
            flow.Key(at, key, true, 0, 1);
            if (path != "enter") { flow.MenuClick(at, flow.ScreenVersion, 1); }
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            if (path == "direction") { Tap(flow, FlowKey.Down); }
            var time = flow.TimeOf(flow.Tick);
            var click = time + 0.005;
            if (path is "before" or "after") { flow.MenuClick(click, flow.ScreenVersion, 1, time); }
            flow.Key(path switch { "same" => click, "after" => click + 0.001, _ => time + 0.001 }, key, true, 0, 2);
            if (path == "direction") { flow.Key(click, FlowKey.Confirm, true, 1, 2); }
            else if (path is "escape" or "same") { flow.MenuClick(click, flow.ScreenVersion, 1, time); }
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(path == "after" ? FlowScreen.Play : FlowScreen.Title));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, original)));
            Assert.That(SaveCodec.TryDecode(store.Content!, new EchoConfig(), out var saved, out var error), Is.True, error);
            Assert.That(saved!.Seed, Is.EqualTo(7));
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

        private static EchoRun PlayTo(int ticks, System.Func<int, MoveIntent> input)
        {
            var run = new EchoRun(new EchoConfig(), 2026);
            for (var i = 0; i < ticks; i++)
            {
                run.Step(input(i));
            }

            return run;
        }

        private static void AssertRoundTrip(EchoRun run, string label)
        {
            var config = new EchoConfig();
            var text = SaveCodec.Encode(run, config);
            Assert.That(SaveCodec.TryDecode(text, config, out var loaded, out var reason), Is.True, label + "：" + reason);
            Assert.That(loaded!.Hash(), Is.EqualTo(run.Hash()), label);

            // 読み戻した後に同じ入力を与えると、同じ状態のまま進む。
            for (var i = 0; i < 120; i++)
            {
                var intent = new MoveIntent(1, i % 3 - 1, 300, i % 5 == 0, i % 7 == 0);
                run.Step(intent);
                loaded.Step(intent);
                Assert.That(loaded.Hash(), Is.EqualTo(run.Hash()), $"{label}：読み戻して {i + 1} Tick 後");
            }
        }

        [Test]
        public void RoundTripRightAfterAPing()
        {
            var run = PlayTo(10, i => new MoveIntent(0, 0, 0, false, i == 9));
            Assert.That(run.PingCooldown, Is.GreaterThan(0));
            Assert.That(run.LastPingDistance, Is.GreaterThan(0));
            AssertRoundTrip(run, "ピンの直後");
        }

        [Test]
        public void RoundTripWhilePushingIntoAWall()
        {
            var probe = new EchoRun(new EchoConfig(), 2026);
            var heading = 0;
            while (probe.Echo(heading * 16384) > Maze.CellUnits)
            {
                heading++;
            }

            var run = PlayTo(200, i => new MoveIntent(1, 0, i == 0 ? heading * 16384 : 0, false, false));
            Assert.That(run.TouchingWall, Is.True);
            AssertRoundTrip(run, "壁を押している間");
        }

        [Test]
        public void RoundTripInTheMiddleOfALaterStageAndAfterTheLastStage()
        {
            var store = new MemorySaveStore();
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            var guard = 0;
            var checkedMiddle = false;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(Pilot.MaxTicks));
                pilot.Step();
                var run = flow.Run;
                if (!checkedMiddle && run != null && run.Stage == 2 && run.StageTick == 300)
                {
                    checkedMiddle = true;
                    AssertRoundTrip(run.Clone(), "第 3 問の途中");
                }
            }

            Assert.That(checkedMiddle, Is.True);
            Assert.That(flow.Run!.Finished, Is.True);
            AssertRoundTrip(flow.Run.Clone(), "全問の後");
        }

        private static string EncodeRestored(
            int x, int z, long tick = 100, long stageTick = 50, int collisions = 0, int totalCollisions = 0,
            long totalTicks = 100, int stage = 0, int pingCooldown = 0, int lastPing = -1)
        {
            var config = new EchoConfig();
            var run = EchoRun.Restore(
                config, 2026, stage, x, z, 0, tick, stageTick, collisions, totalCollisions, totalTicks,
                false, pingCooldown, lastPing);
            return SaveCodec.Encode(run, config);
        }

        [Test]
        public void ResignedSavesWithImpossibleStatesAreRejected()
        {
            var config = new EchoConfig();
            var fresh = new EchoRun(config, 2026);
            var x = fresh.PlayerX;
            var z = fresh.PlayerZ;
            Assert.That(SaveCodec.TryDecode(EncodeRestored(x, z), config, out _, out var ok), Is.True, ok);

            // 中心は床のセルだが、体の端が隣の壁に重なる位置（中心のセルだけの検査では通っていた）。
            var heading = 0;
            while (fresh.Echo(heading * 16384) > Maze.CellUnits)
            {
                heading++;
            }

            var (dx, dz) = heading switch { 0 => (0, 1), 1 => (1, 0), 2 => (0, -1), _ => (-1, 0) };
            var edge = (Maze.CellUnits / 2) - (config.BodyRadius / 2);
            var overlapping = EncodeRestored(x + (dx * edge), z + (dz * edge));
            Assert.That(SaveCodec.TryDecode(overlapping, config, out _, out var reason), Is.False);
            Assert.That(reason, Does.Contain("壁に重なる"));

            var cases = new[]
            {
                ("問の衝突が全体より多い", EncodeRestored(x, z, collisions: 3, totalCollisions: 2)),
                ("TotalTicks と Tick が違う", EncodeRestored(x, z, totalTicks: 101)),
                ("StageTick が Tick より大きい", EncodeRestored(x, z, stageTick: 101)),
                ("再使用待ちが設定より長い", EncodeRestored(x, z, pingCooldown: config.PingCooldownTicks + 1)),
                ("届く範囲より遠い反響", EncodeRestored(x, z, lastPing: Acoustics.PingRangeUnits + 1)),
                ("全問の後なのにゴールにいない", EncodeRestored(x, z, stage: config.StageCount)),
                ("X が int の最大", EncodeRestored(int.MaxValue, z)),
                ("X が int の最小", EncodeRestored(int.MinValue, z)),
                ("Z が int の最大", EncodeRestored(x, int.MaxValue)),
                ("Z が int の最小", EncodeRestored(x, int.MinValue)),
            };
            foreach (var (label, text) in cases)
            {
                Assert.That(SaveCodec.TryDecode(text, config, out _, out _), Is.False, label);
            }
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

    /// <summary>ゴールのセルの 1 歩手前（W を 1 Tick 押すとゴールに入る）で、向いた先に返る壁がある場面。</summary>
    public static class GoalStep
    {
        public static (EchoRun Run, int Yaw) BeforeGoal(EchoConfig config, int seed)
        {
            var fresh = new EchoRun(config, seed);
            var maze = fresh.Maze;
            var step = config.WalkSpeed / 60;
            for (var heading = 0; heading < 4; heading++)
            {
                var (dx, dz) = heading switch { 0 => (0, 1), 1 => (1, 0), 2 => (0, -1), _ => (-1, 0) };
                if (maze.IsWall(maze.GoalX - dx, maze.GoalZ - dz))
                {
                    continue;
                }

                // ゴールのセルの境界から、1 歩より少し内側の手前。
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

            throw new System.InvalidOperationException("ゴールの手前の場面が見つからない");
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotSolvesAllStagesByEcho()
        {
            var store = new MemorySaveStore();
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));

            // 進路は Space の入力で受け付けられたピンの返りだけで決めた（受け付けたピンは全て聞いた）。
            Assert.That(pilot.PingsHeard, Is.EqualTo(flow.PingLog.Count));
            Assert.That(pilot.PingsSent, Is.EqualTo(pilot.PingsHeard), "再使用待ちの間は押さない");
            Assert.That(flow.AutoSaves, Is.EqualTo(new EchoConfig().StageCount));
            TestContext.Progress.WriteLine($"ticks {flow.Run!.TotalTicks} pings {pilot.PingsHeard}/{pilot.PingsSent} hash {flow.Run.Hash():x8}");
        }

        [Test]
        public void FinishBeforeTheResultFails()
        {
            var store = new MemorySaveStore();
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            for (var i = 0; i < 600; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Some.Contains("終わる前"));
        }

        [Test]
        public void FailingAutosavesFailThePilot()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = new EchoFlow(new EchoConfig { StageCount = 1 }, new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            pilot.RunToEnd();
            Assert.That(flow.Run!.Finished, Is.True, "通しそのものは終わる");
            Assert.That(pilot.Finish(), Is.False, "保存できていないので失敗");
            Assert.That(flow.AutoSaveFailures, Is.EqualTo(1));
        }

        [Test]
        public void LargestAllowedBodyStillSolves()
        {
            var config = new EchoConfig { StageCount = 2, BodyRadius = EchoConfig.MaxBodyRadius };
            var store = new MemorySaveStore();
            var flow = new EchoFlow(config, new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new EchoConfig { BodyRadius = EchoConfig.MaxBodyRadius + 1 }.Validate());
        }

        [Test]
        public void PlayabilitySeeds()
        {
            var failures = Playability.CheckSeeds(1, 20, new EchoConfig());
            Assert.That(failures, Is.Empty, string.Join(" / ", failures));
        }
    }
}
