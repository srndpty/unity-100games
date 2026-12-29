using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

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
            Assert.That(flow.HasSave, Is.False, "復号まで通ったセーブだけを「ある」とする");
            Assert.That(flow.SaveMessage, Does.StartWith("セーブが壊れています"));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Is.EqualTo(Texts.StillUnreadable));
            Assert.That(store.Content, Is.EqualTo("garbage"));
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

    public sealed class FlowClockAndInputTests
    {
        private static SandFlow PlayingFlow()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Confirm, true, 1);
            flow.Key(time, FlowKey.Confirm, false, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            return flow;
        }

        private static double In(SandFlow flow, double offset = 0.001) => flow.TimeOf(flow.Tick) + offset;

        [Test]
        public void TicksKeepAdvancingAfterAOneSecondStall()
        {
            var settings = new FlowSettings();
            var flow = new SandFlow(new SandConfig(), settings, new MemorySaveStore(), 1);
            flow.Start(0);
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
            var flow = PlayingFlow();
            flow.Advance(0.5);
            flow.FocusLost();
            var tick = flow.Tick;
            flow.Advance(120.0);
            Assert.That(flow.Tick - tick, Is.EqualTo(new FlowSettings().MaxTicksPerFrame));
            flow.Advance(120.0 + (2.0 / 60) + 1e-6);
            Assert.That(flow.Tick - tick, Is.EqualTo(new FlowSettings().MaxTicksPerFrame + 2), "復帰した後も止まらない");
        }

        [Test]
        public void PressesInTheSkippedSpanDoNotApplyButReleasesDo()
        {
            var flow = PlayingFlow();
            flow.Key(0.3, FlowKey.Digit5, true, 9);
            flow.BrushPointer(0.3, 128, 130, 0, true);
            flow.Advance(1.0);
            Assert.That(flow.Selected, Is.EqualTo(Material.Sand), "飛ばした区間の押下は効かない");
            Assert.That(flow.Run!.World.EditedCells, Is.Zero, "飛ばした区間のクリックは塗らない");

            var now = flow.TimeOf(flow.Tick);
            flow.Key(now + 0.001, FlowKey.Digit5, false, 9);
            flow.Key(now + 0.002, FlowKey.Digit5, true, 9);
            flow.Advance(now + (1.0 / 60) + 1e-6);
            Assert.That(flow.Selected, Is.EqualTo(Material.Stone), "離して押し直せば効く");
            Assert.That(flow.Run.World.EditedCells, Is.Zero, "飛ばした区間のクリックは後からまとめて当たらない");
        }

        [Test]
        public void HoldingTheBrushThroughResetDoesNotPaintTheNewWorld()
        {
            var flow = PlayingFlow();
            flow.BrushPointer(In(flow), 128, 130, 0, true);
            flow.StepOneTick();
            Assert.That(flow.Run!.World.EditedCells, Is.GreaterThan(0));

            flow.Key(In(flow), FlowKey.Reset, true, 17);
            flow.Key(In(flow, 0.002), FlowKey.Reset, false, 17);
            flow.Key(In(flow, 0.003), FlowKey.Reset, true, 17);
            flow.BrushPointer(In(flow, 0.004), 60, 130, 0, true);
            flow.StepOneTick();
            var events = flow.TakeEvents();
            Assert.That(events.FindAll(e => e == FlowEvent.Reset), Has.Count.EqualTo(1), "同じ Tick の C は 1 回だけ");
            for (var i = 0; i < 10; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Run!.World.EditedCells, Is.Zero, "押したままのブラシ・同じ Tick の後のクリックは新しい世界を塗らない");
            Assert.That(flow.Run.Hash(), Is.EqualTo(Untouched(flow)), "初期の地形を汚さない");

            flow.BrushPointer(In(flow), 0, 0, 0, false);
            flow.BrushPointer(In(flow, 0.002), 128, 130, 0, true);
            flow.StepOneTick();
            Assert.That(flow.Run.World.EditedCells, Is.GreaterThan(0), "押し直せば塗れる");
        }

        [Test]
        public void ReleasingOneButtonReturnsToTheOtherHeldButton()
        {
            var flow = PlayingFlow();
            flow.Key(In(flow), FlowKey.Digit5, true, 9);
            flow.Key(In(flow, 0.002), FlowKey.Digit5, false, 9);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Material.Stone));

            flow.BrushPointer(In(flow), 128, 130, 0, true);
            flow.StepOneTick();
            Assert.That(flow.Run!.World.At(128, 130), Is.EqualTo(Material.Stone), "左で置く");

            flow.BrushPointer(In(flow), 128, 130, 1, true);
            flow.StepOneTick();
            Assert.That(flow.Run.World.At(128, 130), Is.EqualTo(Material.Air), "後から押した右で消す");

            flow.BrushPointer(In(flow), 128, 130, 1, false);
            flow.StepOneTick();
            Assert.That(flow.Run.World.At(128, 130), Is.EqualTo(Material.Stone), "右を離すと押したままの左に戻る");

            flow.BrushPointer(In(flow), 128, 130, 1, true);
            flow.BrushPointer(In(flow, 0.002), 128, 130, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Run.World.At(128, 130), Is.EqualTo(Material.Air), "左を離しても右は消し続ける");

            flow.BrushPointer(In(flow), 128, 130, 1, false);
            var edited = flow.Run.World.EditedCells;
            flow.StepOneTick();
            flow.StepOneTick();
            Assert.That(flow.Run.World.EditedCells, Is.EqualTo(edited), "両方離すと止まる");
        }

        [Test]
        public void RecordsCountBrushApplicationsSeparatelyFromChangedCells()
        {
            var flow = PlayingFlow();
            flow.BrushPointer(In(flow), 128, 130, 0, true);
            flow.BrushPointer(In(flow, 0.002), 128, 130, 0, false);
            flow.BrushPointer(In(flow, 0.003), 128, 130, 0, true);
            flow.BrushPointer(In(flow, 0.004), 128, 130, 0, false);
            flow.BrushPointer(In(flow, 0.005), 60, 130, 0, true);
            flow.BrushPointer(In(flow, 0.006), 60, 130, 0, false);
            flow.StepOneTick();
            var record = flow.Records[flow.Records.Count - 1];
            Assert.That(record.BrushApplied, Is.EqualTo(3), "当てた回数は 3");
            Assert.That(record.PaintedCells, Is.GreaterThan(0));

            flow.Key(In(flow), FlowKey.Digit5, true, 9);
            flow.Key(In(flow, 0.002), FlowKey.Digit5, false, 9);
            flow.StepOneTick();
            flow.BrushPointer(In(flow), 200, 130, 0, true);
            flow.StepOneTick();
            flow.BrushPointer(In(flow), 200, 130, 0, false);
            flow.BrushPointer(In(flow, 0.002), 200, 130, 0, true);
            flow.BrushPointer(In(flow, 0.003), 200, 130, 0, false);
            flow.StepOneTick();
            record = flow.Records[flow.Records.Count - 1];
            Assert.That(record.BrushApplied, Is.EqualTo(1), "置いた石の上に塗り重ねても当てた回数に数える");
            Assert.That(record.PaintedCells, Is.Zero, "変わったセルは 0");
        }

        [Test]
        public void UnrelatedKeysDoNotChangeTheMenuRepeat()
        {
            var held = PausedFlow();
            var withQ = PausedFlow();
            Press(held, FlowKey.Down, true, 3);
            Press(withQ, FlowKey.Down, true, 3);
            for (var i = 0; i < 40; i++)
            {
                if (i == 20)
                {
                    Press(withQ, FlowKey.BrushSmaller, true, 13);
                }

                if (i == 25)
                {
                    Press(withQ, FlowKey.BrushSmaller, false, 13);
                }

                held.StepOneTick();
                withQ.StepOneTick();
                Assert.That(withQ.Cursor, Is.EqualTo(held.Cursor), $"{i} Tick 目：Q を押して離しても Down のリピートは続く");
            }

            var flow = PausedFlow();
            Press(flow, FlowKey.Down, true, 3);
            flow.StepOneTick();
            Press(flow, FlowKey.BrushSmaller, true, 13);
            flow.StepOneTick();
            Press(flow, FlowKey.Down, false, 3);
            flow.StepOneTick();
            var cursor = flow.Cursor;
            for (var i = 0; i < 40; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Cursor, Is.EqualTo(cursor), "Down を離せば Q を押したままでもリピートしない");
        }

        [Test]
        public void ReleasingInTheSameTickAsTheLastMovePaintsTheReleasePosition()
        {
            var flow = PlayingFlow();
            flow.Key(In(flow), FlowKey.Digit5, true, 9);
            flow.Key(In(flow, 0.002), FlowKey.Digit5, false, 9);
            flow.StepOneTick();
            Assert.That(flow.Run!.World.At(40, 130), Is.EqualTo(Material.Air));
            Assert.That(flow.Run!.World.At(200, 130), Is.EqualTo(Material.Air));
            flow.BrushPointer(In(flow), 40, 130, 0, true);
            flow.BrushPointer(In(flow, 0.002), 200, 130, 0, false, isMove: true);
            flow.BrushPointer(In(flow, 0.002), 200, 130, 0, false);
            flow.StepOneTick();
            var world = flow.Run!.World;
            Assert.That(world.At(40, 130), Is.EqualTo(Material.Stone), "押した位置");
            Assert.That(world.At(200, 130), Is.EqualTo(Material.Stone), "離した位置まで塗る");
            Assert.That(flow.Records[flow.Records.Count - 1].BrushApplied, Is.EqualTo(2));

            flow.BrushPointer(In(flow), 100, 130, 0, true);
            flow.BrushPointer(In(flow, 0.002), 100, 130, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Records[flow.Records.Count - 1].BrushApplied, Is.EqualTo(1), "動かずに離したら塗り直さない");
        }

        [TestCase(FlowKey.Up, FlowKey.Up, false)]
        [TestCase(FlowKey.Down, FlowKey.Down, false)]
        [TestCase(FlowKey.Up, FlowKey.Down, false)]
        [TestCase(FlowKey.Up, FlowKey.Down, true)]
        public void OnlyLatestDirectionRepeats(FlowKey first, FlowKey next, bool releaseLatest)
        {
            var flow = PausedFlow();
            var size = flow.CurrentItems.Length;
            var cursor = flow.Cursor;
            var delta = next == FlowKey.Up ? -1 : 1;
            var time = flow.TimeOf(flow.Tick);
            flow.Key(time, first, true, 0);
            flow.Key(time, next, true, 1);
            flow.Key(time, next, true, 1);
            flow.Key(time, releaseLatest ? next : first, false, releaseLatest ? 1 : 0);
            flow.StepOneTick();
            var expected = (cursor + (2 * size) + (first == FlowKey.Up ? -1 : 1) + delta) % size;
            Assert.That(flow.Cursor, Is.EqualTo(expected));
            var delay = new FlowSettings().RepeatDelayTicks;
            for (var i = 1; i < delay; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(releaseLatest ? expected : (expected + size + delta) % size));
        }

        [Test]
        public void SourcesThirtyTwoApartRemainIndependent()
        {
            var flow = PausedFlow();
            var cursor = flow.Cursor;
            var size = flow.CurrentItems.Length;
            var time = flow.TimeOf(flow.Tick);
            flow.Key(time, FlowKey.Down, true, 3);
            flow.Key(time, FlowKey.Down, true, 35);
            flow.Key(time, FlowKey.Down, false, 3);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo((cursor + 2) % size));
        }

        [Test]
        public void TwoKeyboardsMatchLatestPressSchedule()
        {
            var flow = PausedFlow();
            var cursor = flow.Cursor;
            var size = flow.CurrentItems.Length;
            var held = new bool[8];
            var random = new System.Random(9242);
            var owner = -1;
            var next = -1;
            var settings = new FlowSettings();
            for (var tick = 0; tick < 3000; tick++)
            {
                if (tick % 5 == 0)
                {
                    var slot = random.Next(held.Length);
                    var down = random.Next(2) == 0;
                    var key = slot % 4 < 2 ? FlowKey.Up : FlowKey.Down;
                    flow.Key(flow.TimeOf(flow.Tick), key, down, slot % 4, 1 + (slot / 4));
                    if (down && !held[slot])
                    {
                        owner = slot;
                        cursor = (cursor + size + (key == FlowKey.Up ? -1 : 1)) % size;
                        next = tick + settings.RepeatDelayTicks - 1;
                    }
                    else if (!down && slot == owner)
                    {
                        owner = -1;
                    }

                    held[slot] = down;
                }

                if (owner >= 0 && tick == next)
                {
                    cursor = (cursor + size + (owner % 4 < 2 ? -1 : 1)) % size;
                    next += settings.RepeatIntervalTicks;
                }

                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.EqualTo(cursor), $"Tick {tick}");
            }
        }

        [Test]
        public void RemovingKeyboardDoesNotCancelBrushButDisablingInputDoes()
        {
            var flow = PlayingFlow();
            var time = flow.TimeOf(flow.Tick);
            flow.Key(time, FlowKey.PauseToggle, true, 14, 1);
            flow.BrushPointer(time, 128, 130, 0, true);
            flow.StepOneTick();
            Assert.That(flow.TimeFrozen, Is.True);
            var count = flow.Run!.World.EditedCells;
            Assert.That(count, Is.Positive);
            time = flow.TimeOf(flow.Tick);
            flow.Key(time, FlowKey.PauseToggle, false, 14, 1);
            flow.BrushPointer(time, 100, 130, 0, false, isMove: true);
            flow.StepOneTick();
            Assert.That(flow.Run.World.EditedCells, Is.GreaterThan(count));
            flow.ResetInput();
            var hash = flow.Run.Hash();
            flow.BrushPointer(flow.TimeOf(flow.Tick), 90, 130, 0, false, isMove: true);
            flow.StepOneTick();
            Assert.That(flow.Run.Hash(), Is.EqualTo(hash));
            time = flow.TimeOf(flow.Tick);
            flow.BrushPointer(time, 128, 130, 1, true);
            flow.BrushPointer(time, 128, 130, 1, false);
            flow.StepOneTick();
            Assert.That(flow.Run.Hash(), Is.Not.EqualTo(hash));
        }

        [Test]
        public void OpeningQuestionExpiresDirectionAndGuardsNewBrush()
        {
            var config = new SandConfig();
            var store = new MemorySaveStore { Content = SaveCodec.Encode(new SandRun(config, 7), config) };
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), store, 42);
            flow.Start(0);
            flow.Key(0, FlowKey.Down, true, 2, 1);
            flow.Key(0, FlowKey.Confirm, true, 4, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            for (var i = 0; i < SandFlow.GuardTicks; i++)
            {
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.Zero);
            }

            flow.MenuClick(flow.TimeOf(flow.Tick), flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            flow.BrushPointer(flow.TimeOf(flow.Tick) + 0.001, 128, 130, 0, true);
            for (var i = 0; i <= SandFlow.GuardTicks; i++) { flow.StepOneTick(); }
            Assert.That(flow.Run!.World.EditedCells, Is.Zero);
            Assert.That(store.Writes, Is.Zero);
        }

        private static SandFlow PausedFlow()
        {
            var flow = PlayingFlow();
            Press(flow, FlowKey.Back, true, 7);
            Press(flow, FlowKey.Back, false, 7, 0.002);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            return flow;
        }

        private static void Press(SandFlow flow, FlowKey key, bool down, int source, double offset = 0.001) =>
            flow.Key(In(flow, offset), key, down, source);

        private static uint Untouched(SandFlow flow)
        {
            var run = new SandRun(new SandConfig(), flow.Run!.World.Seed);
            while (run.World.Tick < flow.Run.World.Tick)
            {
                run.Step();
            }

            return run.Hash();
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
        public void FinishBeforeTheEndFailsEvenWithAllGoals()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 60 * 300 && pilot.Phase != Pilot.PilotPhase.WaitResult; i++)
            {
                pilot.Step();
            }

            Assert.That(flow.Run!.Goal.All, Is.True, "目標は達成した");
            Assert.That(pilot.Finish(), Is.False, "結果・保存・再読込の前は成功にしない");
            Assert.That(pilot.Failures, Has.Member("操縦が完了していない"));
        }

        [Test]
        public void TicksOutsideThePilotAreDetected()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 30; i++)
            {
                pilot.Step();
            }

            flow.StepOneTick();
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Some.StartsWith("操縦役の外で Tick が進んだ"));
        }

        [Test]
        public void FailedAutoSaveFailsThePilotEvenIfLaterSavesWork()
        {
            var store = new ProbeStore { WriteFailure = "書き込めません（テスト）" };
            store.BeforeWrite = () => store.BeforeWrite = () => store.WriteFailure = null; // 2 回目の書き込みの直前に直る
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(store.WriteCalls, Is.GreaterThan(1), "自動保存の後に手動保存もした");
            Assert.That(flow.HasSave, Is.True, "手動保存は成功した");
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Member("達成時の自動保存がない"));
        }

        [Test]
        public void BrushInputsOutsideThePilotAreDetected()
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (pilot.Phase != Pilot.PilotPhase.BurnWood)
            {
                pilot.Step();
            }

            pilot.Step();
            var time = flow.TimeOf(flow.Tick) + 0.0005;
            flow.BrushPointer(time, 20, 130, 0, true);
            flow.BrushPointer(time, 20, 130, 0, false);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Some.StartsWith("送ったブラシの操作が当たらない"));
        }

        [Test]
        public void PlayabilitySeeds()
        {
            var failures = Playability.CheckSeeds(1, 30, new SandConfig());
            Assert.That(failures, Is.Empty, string.Join(" / ", failures));
        }
    }
}
