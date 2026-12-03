using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・入力・介入の受付。</summary>
    public sealed class FlowTests
    {
        private static void Key(EcoFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key));
            flow.FlushIntents();
        }

        private static void Drag(EcoFlow flow, Vec2i from, Vec2i to)
        {
            var v = flow.PickVersion;
            flow.Enqueue(Intent.DragBegin(flow.Map.IndexOf(from), PointerButton.Left, v));
            flow.Enqueue(Intent.DragEnd(flow.Map.IndexOf(to), PointerButton.Left, v));
            flow.FlushIntents();
        }

        /// <summary>60fps で <paramref name="from"/> 秒から <paramref name="to"/> 秒まで時計を進める（1 フレームの刻みの上限を超えないように）。</summary>
        private static void Frames(EcoFlow flow, double from, double to)
        {
            for (var i = 0; from + (i / 60.0) <= to + 1e-9; i++) { flow.Advance(from + (i / 60.0)); }
        }

        private static EcoFlow ToPlaying(int baseSeed = 3)
        {
            var flow = new EcoFlow(new EcoConfig(), baseSeed);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Setup));
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            return flow;
        }

        [Test]
        public void TitleSetupPlayResultAgain()
        {
            var flow = ToPlaying();
            Assert.That(flow.Eco, Is.Not.Null);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped), "試合は止めた状態で始まる");
            Assert.That(flow.Eco!.Setup.Herbivores, Is.EqualTo(new EcoConfig().DefaultHerbivores));
            var firstSeed = flow.Eco.Setup.Seed;

            Drive.ToEnd(flow, new Ranger { Passive = true });
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Eco!.IsFinished, Is.True);
            Assert.That(flow.Cues.Win + flow.Cues.Lose, Is.EqualTo(1));

            // 結果の後の介入は届かない（画面が違う）
            var executed = flow.Executed;
            Drag(flow, new Vec2i(5, 5), new Vec2i(5, 5));
            Assert.That(flow.Executed, Is.EqualTo(executed));

            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Serial, Is.EqualTo(2));
            Assert.That(flow.Eco!.Setup.Seed, Is.Not.EqualTo(firstSeed), "再戦は新しいシード");
            Assert.That(flow.Eco.Tick, Is.Zero);
            Assert.That(flow.Log, Is.Empty, "記録は試合ごと");
        }

        [Test]
        public void ResultCanReturnToSetupOrTitle()
        {
            var flow = ToPlaying();
            Drive.ToEnd(flow, new Ranger { Passive = true });
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Setup));
            Assert.That(flow.Eco, Is.Null);
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void SetupAdjustsAndClamps()
        {
            var config = new EcoConfig();
            var flow = new EcoFlow(config, 3);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.MenuCursor, Is.EqualTo(EcoFlow.SetupBegin));
            flow.Enqueue(Intent.Pick(PickTarget.Adjust, (EcoFlow.SetupHerbivores * 2) + 1, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.SetupValue.Herbivores, Is.EqualTo(config.DefaultHerbivores + 5));

            Assert.That(flow.MenuCursor, Is.EqualTo(EcoFlow.SetupHerbivores), "マウスで調整した行にカーソルが移る");
            Key(flow, InputKey.Down);
            Assert.That(flow.MenuCursor, Is.EqualTo(EcoFlow.SetupCarnivores));
            for (var i = 0; i < 100; i++) { Key(flow, InputKey.Left); }
            Assert.That(flow.SetupValue.Carnivores, Is.EqualTo(1), "下限で止まる");
            var rejects = flow.Cues.Reject;
            Key(flow, InputKey.Left);
            Assert.That(flow.Cues.Reject, Is.EqualTo(rejects + 1), "端でさらに押すと拒否の音");

            Key(flow, InputKey.Down);
            for (var i = 0; i < 5; i++) { Key(flow, InputKey.Right); }
            Assert.That(flow.SetupValue.RegrowLevel, Is.EqualTo(EcoConfig.RegrowLevels - 1));

            Key(flow, InputKey.Confirm);
            Assert.That(flow.Eco!.Setup.Carnivores, Is.EqualTo(1));
            Assert.That(flow.Eco.CarnivoreCount, Is.EqualTo(1));
            Assert.That(flow.Eco.Setup.RegrowLevel, Is.EqualTo(2));
        }

        [Test]
        public void SeedIsTypedWithDigits()
        {
            var flow = new EcoFlow(new EcoConfig(), 3);
            Key(flow, InputKey.Confirm);
            for (var i = 0; i < 12; i++) { Key(flow, InputKey.Backspace); }
            Assert.That(flow.SetupValue.Seed, Is.Zero);
            Key(flow, InputKey.Digit4);
            Key(flow, InputKey.Digit2);
            Assert.That(flow.SetupValue.Seed, Is.EqualTo(42));
            for (var i = 0; i < 10; i++) { Key(flow, InputKey.Digit9); }
            Assert.That(flow.SetupValue.Seed, Is.EqualTo(429_999_999), "9 桁まで");
            Key(flow, InputKey.Backspace);
            Assert.That(flow.SetupValue.Seed, Is.EqualTo(42_999_999));
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Eco!.Setup.Seed, Is.EqualTo(42_999_999));
        }

        [Test]
        public void SameSeedTypedAgainReproducesTheSeries()
        {
            static uint Play(int seed)
            {
                var flow = new EcoFlow(new EcoConfig(), 99);
                flow.StartNew(EcoSetup.Default(new EcoConfig(), seed));
                Drive.ToEnd(flow, new Ranger());
                return flow.Eco!.SeriesHash();
            }

            Assert.That(Play(1234), Is.EqualTo(Play(1234)));
        }

        [Test]
        public void InterventionIsScheduledWhileStoppedAndAppliedOnTheNextTick()
        {
            var flow = ToPlaying();
            var eco = flow.Eco!;
            var cell = FreeMeadow(eco, Animal.Carnivore);
            Key(flow, InputKey.Digit2);
            Assert.That(flow.Tool, Is.EqualTo(ToolKind.ReleaseCarnivore));
            var before = eco.CarnivoreCount;
            Drag(flow, cell, cell);
            Assert.That(flow.Log[0].Accepted, Is.True);
            Assert.That(flow.Log[0].Intervention, Is.EqualTo(Intervention.Release(Animal.Carnivore, cell)));
            Assert.That(eco.Pending.Count, Is.EqualTo(1));
            flow.Step(30);
            Assert.That(eco.Tick, Is.Zero, "止めている間は Tick が進まない");
            Key(flow, InputKey.Stop);
            flow.StepTicks(1);
            Assert.That(eco.CarnivoreAt(cell), Is.Not.Null);
            Assert.That(eco.Tally.Released(Animal.Carnivore), Is.EqualTo(1));
            Assert.That(flow.Cues.Released, Is.EqualTo(1));
            Assert.That(eco.CarnivoreCount, Is.GreaterThanOrEqualTo(before - 1));
        }

        [Test]
        public void AreaIsClampedTowardTheRelease()
        {
            var flow = ToPlaying();
            var side = new EcoConfig().MaxAreaSide;
            var iv = flow.Resolve(flow.Map.IndexOf(new Vec2i(10, 10)), flow.Map.IndexOf(new Vec2i(30, 2)), ToolKind.Plant);
            Assert.That(iv.Area, Is.EqualTo(new Area(10, 10 - (side - 1), 10 + side - 1, 10)));
            var rel = flow.Resolve(flow.Map.IndexOf(new Vec2i(1, 1)), flow.Map.IndexOf(new Vec2i(4, 4)), ToolKind.ReleaseHerbivore);
            Assert.That(rel, Is.EqualTo(Intervention.Release(Animal.Herbivore, new Vec2i(4, 4))), "放つは離したマス");
        }

        [Test]
        public void RefusalKeepsStateAndExplains()
        {
            var flow = ToPlaying();
            var eco = flow.Eco!;
            var rock = new Vec2i(11, 1);
            Assert.That(eco.Map.GroundAt(rock), Is.EqualTo(Ground.Rock));
            var hash = eco.StateHash();
            Drag(flow, rock, rock);
            Assert.That(flow.Log[0].Refusal, Is.EqualTo(Refusal.Blocked));
            Assert.That(eco.StateHash(), Is.EqualTo(hash));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice.Contains(Texts.RefusalText(Refusal.Blocked), System.StringComparison.Ordinal), Is.True);
            Assert.That(flow.Preview(eco.Map.IndexOf(rock))!.Value.Refusal, Is.EqualTo(Refusal.Blocked), "プレビューは同じ判定");
        }

        [Test]
        public void DragBelongsToTheFirstButtonAndCanBeCancelled()
        {
            var flow = ToPlaying();
            Key(flow, InputKey.Digit5);
            var v = flow.PickVersion;
            var a = flow.Map.IndexOf(new Vec2i(2, 2));
            flow.Enqueue(Intent.DragBegin(a, PointerButton.Left, v));
            flow.Enqueue(Intent.DragBegin(flow.Map.IndexOf(new Vec2i(20, 20)), PointerButton.Left, v));
            flow.FlushIntents();
            Assert.That(flow.DragCell, Is.EqualTo(a), "2 回目の押下で上書きしない");
            flow.Enqueue(Intent.DragEnd(flow.Map.IndexOf(new Vec2i(3, 3)), PointerButton.Right, v));
            flow.FlushIntents();
            Assert.That(flow.DragCell, Is.EqualTo(a), "別のボタンの離しでは終わらない");
            flow.Enqueue(Intent.DragCancel());
            flow.FlushIntents();
            Assert.That(flow.DragCell, Is.EqualTo(-1));
            flow.Enqueue(Intent.DragEnd(flow.Map.IndexOf(new Vec2i(3, 3)), PointerButton.Left, v));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "取り消した後の離しは何もしない");

            // Esc はドラッグ中なら取り消し、そうでなければ一時停止
            flow.Enqueue(Intent.DragBegin(a, PointerButton.Left, v));
            flow.FlushIntents();
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.DragCell, Is.EqualTo(-1));
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void PauseStopsTheClockAndIgnoresMapInput()
        {
            var flow = ToPlaying();
            Key(flow, InputKey.Stop);
            Frames(flow, 0, 1);
            var tick = flow.Eco!.Tick;
            Assert.That(tick, Is.EqualTo(8), "1 倍は 8 Tick/秒");
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Advance(5);
            Assert.That(flow.Eco.Tick, Is.EqualTo(tick));
            Drag(flow, new Vec2i(5, 5), new Vec2i(5, 5));
            Assert.That(flow.Executed, Is.Zero);
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Frames(flow, 5, 6);
            Assert.That(flow.Eco.Tick, Is.EqualTo(tick + 8), "再開した時刻から数え直す");
        }

        [Test]
        public void SpeedsChangeTicksPerSecond()
        {
            var flow = ToPlaying();
            Key(flow, InputKey.Speed4);
            Frames(flow, 0, 1);
            Assert.That(flow.Eco!.Tick, Is.EqualTo(32));
            Key(flow, InputKey.Speed16);
            Frames(flow, 1 + (1 / 60.0), 2);
            Assert.That(flow.Eco.Tick, Is.EqualTo(32 + 128));
        }

        [Test]
        public void FocusLossPausesAndDropsTheRegainClick()
        {
            var flow = ToPlaying();
            Key(flow, InputKey.Stop);
            flow.OnFocusChanged(false, 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.OnFocusChanged(true, 2.0);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, EcoFlow.PauseResume, flow.PickVersion, 2.05));
            flow.Advance(2.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻した直後のクリックは捨てる");
            flow.Enqueue(Intent.Pick(PickTarget.Menu, EcoFlow.PauseResume, flow.PickVersion, 2.5));
            flow.Advance(2.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void InputAfterTheMatchEndsWithinTheFrameIsDropped()
        {
            var config = new EcoConfig { Days = 1, DayTicks = 4 };
            var flow = new EcoFlow(config, 1);
            flow.StartNew(EcoSetup.Default(config, 1));
            Key(flow, InputKey.Stop);
            flow.Advance(0);
            var cell = flow.Map.IndexOf(FreeMeadow(flow.Eco!, Animal.Herbivore));
            Frames(flow, 0, 0.3);

            // 1 秒後に押した（その時刻までに試合は終わっている）
            flow.Enqueue(Intent.DragBegin(cell, PointerButton.Left, flow.PickVersion, 1.0));
            flow.Enqueue(Intent.DragEnd(cell, PointerButton.Left, flow.PickVersion, 1.0));
            flow.Advance(1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void SameInputsAtDifferentFrameRatesGiveTheSameState()
        {
            uint Play(double fps)
            {
                var flow = new EcoFlow(new EcoConfig(), 1);
                flow.StartNew(EcoSetup.Default(new EcoConfig(), 5));
                flow.Enqueue(Intent.Press(InputKey.Stop, 0));
                var cell = flow.Map.IndexOf(new Vec2i(20, 12));
                var v = flow.PickVersion;
                flow.Enqueue(Intent.Press(InputKey.Digit5, 0.51));
                flow.Enqueue(Intent.DragBegin(cell, PointerButton.Left, v, 1.37));
                flow.Enqueue(Intent.DragEnd(cell + 3, PointerButton.Left, v, 1.52));
                for (var t = 0.0; t <= 4.0; t += 1.0 / fps) { flow.Advance(t); }
                flow.Advance(4.0);
                Assert.That(flow.Executed, Is.EqualTo(1));
                return flow.Eco!.StateHash();
            }

            var a = Play(30);
            Assert.That(Play(60), Is.EqualTo(a));
            Assert.That(Play(144), Is.EqualTo(a));
        }

        [Test]
        public void LateRefusalIsExplained()
        {
            var flow = ToPlaying();
            var eco = flow.Eco!;
            Key(flow, InputKey.Digit3);
            Creature? target = null;
            foreach (var c in eco.Creatures)
            {
                if (c.Animal == Animal.Herbivore) { target = c; break; }
            }

            Drag(flow, target!.Position, target.Position);
            Drag(flow, target.Position, target.Position);
            Assert.That(flow.Log.Count, Is.EqualTo(2));
            Assert.That(flow.Log[1].Accepted, Is.True, "積む時点ではまだいる");
            Key(flow, InputKey.Stop);
            flow.StepTicks(1);
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice.Contains(Texts.RefusalText(Refusal.Nothing), System.StringComparison.Ordinal), Is.True);
        }

        internal static Vec2i FreeMeadow(Ecosystem eco, Animal animal)
        {
            for (var i = 0; i < eco.Map.CellCount; i++)
            {
                var p = eco.Map.PointOf(i);
                if (eco.Check(Intervention.Release(animal, p)) == Refusal.None) { return p; }
            }

            throw new System.InvalidOperationException("空いた草地がない");
        }
    }
}
