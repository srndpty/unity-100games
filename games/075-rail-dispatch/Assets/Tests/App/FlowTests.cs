using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static readonly int[] _descending = { 4, 1 };

        /// <summary>乱れのない設定（入線と停車が予定どおり）。</summary>
        private static RailConfig Calm() => new() { EntryDelayMax = 0, DwellExtraMax = 0 };

        /// <summary>タイトル → 遊び方 → 運行まで進めた Flow（時刻 0 で始める）。</summary>
        private static DispatchFlow Started(RailConfig? config = null, int seed = 1)
        {
            var flow = new DispatchFlow(config ?? Calm(), new ClockConfig(), seed);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Advance(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
            return flow;
        }

        private static int Signal(DispatchFlow flow, string name)
        {
            var id = flow.Layout.FindSignal(name);
            Assert.That(id, Is.GreaterThanOrEqualTo(0), name);
            return id;
        }

        private static int Section(DispatchFlow flow, string name)
        {
            var id = flow.Layout.FindSection(name);
            Assert.That(id, Is.GreaterThanOrEqualTo(0), name);
            return id;
        }

        /// <summary>クリックを 1 つ送ってすぐ当てる（時計は進めない）。</summary>
        private static void Click(DispatchFlow flow, PickTarget target, int value, bool queue = false)
        {
            flow.Enqueue(Intent.Pick(target, value, flow.PickVersion, double.NaN, queue));
            flow.Advance(double.NaN);
        }

        private static void Press(DispatchFlow flow, InputKey key, double time = double.NaN)
        {
            flow.Enqueue(Intent.KeyPress(key, time));
            flow.Advance(time);
        }

        private static CommandRecord Last(DispatchFlow flow) => flow.Find(flow.Executed)!.Value;

        private static void StepUntil(DispatchFlow flow, Func<RailRun, bool> until, int max = 5000)
        {
            for (var i = 0; i < max && !until(flow.Run!); i++) { flow.StepTick(); }
            Assert.That(until(flow.Run!), Is.True, "条件に届かない");
        }

        [Test]
        public void ScreensFollowTitleHowToRunningPauseAndResult()
        {
            var flow = new DispatchFlow(Calm(), new ClockConfig(), 5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "遊び方から Esc でタイトルへ");
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
            Assert.That(flow.Seed, Is.EqualTo(5));
            Assert.That(flow.Match, Is.EqualTo(1));

            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));

            // 一時停止メニューの「同じ運行でやり直す」：同じシードで試合を作り直す。
            Press(flow, InputKey.Back);
            Press(flow, InputKey.Retry);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
            Assert.That(flow.Seed, Is.EqualTo(5));
            Assert.That(flow.Match, Is.EqualTo(2));

            Press(flow, InputKey.Back);
            Press(flow, InputKey.Title);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);

            // タイトルの「終わる」。
            Press(flow, InputKey.Down);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void ResultMenuStartsANewSeedWithEnterAndTheSameSeedWithR()
        {
            var flow = Started(new RailConfig { GraceTicks = 0 }, 30);
            StepUntil(flow, r => r.Status != RunStatus.Running);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Result!.Value.Status, Is.EqualTo(RunStatus.Timeout), "進路を設定しなければ打ち切りで負ける");
            Assert.That(flow.TakeToast(), Does.StartWith("打ち切り"));

            Press(flow, InputKey.Retry);
            Assert.That((flow.Seed, flow.Match), Is.EqualTo((30, 2)));
            StepUntil(flow, r => r.Status != RunStatus.Running);
            Press(flow, InputKey.Confirm);
            Assert.That((flow.Seed, flow.Match), Is.EqualTo((31, 3)), "Enter は新しいシード");
            StepUntil(flow, r => r.Status != RunStatus.Running);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Seed, Is.EqualTo(32), "やり直しの後でも新しいシードは使っていない値");
        }

        [Test]
        public void ClockRunsAtTheChosenSpeedAndStopsWhilePausedOrHalted()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Advance(1.0);
            Assert.That(run.Tick, Is.EqualTo(4), "等速は 1 秒 4 Tick");

            Press(flow, InputKey.Back, 1.0);
            flow.Advance(100.0);
            Assert.That(run.Tick, Is.EqualTo(4), "一時停止の間は進まない");
            Press(flow, InputKey.Back, 100.0);
            flow.Advance(101.0);
            Assert.That(run.Tick, Is.EqualTo(8), "再開した時刻から数え直す");

            Press(flow, InputKey.Halt, 101.0);
            Assert.That(flow.Halted, Is.True);
            flow.Advance(200.0);
            Assert.That(run.Tick, Is.EqualTo(8), "時計を止めている間は進まない");
            Press(flow, InputKey.Halt, 200.0);

            flow.Enqueue(Intent.KeyPress(InputKey.Speed, 1, 200.0));
            flow.Advance(201.0);
            Assert.That(flow.SpeedMultiplier, Is.EqualTo(4));
            Assert.That(run.Tick, Is.EqualTo(24), "×4 は 1 秒 16 Tick");

            flow.Enqueue(Intent.KeyPress(InputKey.Speed, 2, 201.0));
            flow.Advance(205.0);
            Assert.That(run.Tick, Is.EqualTo(24 + ClockConfig.DefaultMaxTicksPerFrame), "1 フレームの上限を超えた区間は飛ばす");
            Assert.That(flow.DroppedTicks, Is.EqualTo((16 * 4 * 4) - ClockConfig.DefaultMaxTicksPerFrame));
        }

        [Test]
        public void IntentsTakeEffectAtTheTickOfTheirTime()
        {
            var flow = Started();
            var run = flow.Run!;
            flow.Enqueue(Intent.KeyPress(InputKey.Halt, 0.6));
            flow.Advance(3.0);
            Assert.That(run.Tick, Is.EqualTo(2), "0.6 秒の押下は 2 Tick 進めた後で効き、その後は進まない");
        }

        [Test]
        public void ClickingSignalThenDestinationSetsTheRoute()
        {
            var flow = Started();
            flow.StepTick();
            var start = Signal(flow, "W>");
            Click(flow, PickTarget.Signal, start);
            Assert.That(flow.SelectedSignal, Is.EqualTo(start));
            Assert.That(Last(flow).Kind, Is.EqualTo(CommandKind.Select));

            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            var record = Last(flow);
            Assert.That(record.Kind, Is.EqualTo(CommandKind.SetRoute));
            Assert.That(flow.Layout.RouteAt(record.Value).Name, Is.EqualTo("W>-A1"));
            Assert.That(record.Answer.Result, Is.EqualTo(RouteResult.Set));
            Assert.That(flow.SelectedSignal, Is.EqualTo(-1), "開通したら選択を外す");
            Assert.That(flow.Run!.RouteSetAt(start), Is.EqualTo(record.Value));
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.RouteSet), Is.True);

            // セクションのクリックでも行き先を選べる（A1E から L1a へ）。
            StepUntil(flow, r => r.TrainAt(0).AtStop);
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            Click(flow, PickTarget.Section, Section(flow, "L1a"));
            Assert.That(flow.Layout.RouteAt(Last(flow).Value).Name, Is.EqualTo("A1E-L1E"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
        }

        /// <summary>列車 0 を A1 に止めたまま、列車 2 が西から入って W> に向かう場面。</summary>
        private static DispatchFlow SecondTrainBehindTheFirst()
        {
            var flow = Started();
            flow.StepTick();
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            StepUntil(flow, r => r.Approaching(r.Layout.FindSignal("W>")) == 2);
            return flow;
        }

        [Test]
        public void ConflictIsRefusedWithAReasonAndShiftQueuesIt()
        {
            var flow = SecondTrainBehindTheFirst();
            var start = Signal(flow, "W>");
            flow.TakeToast();
            Click(flow, PickTarget.Signal, start);
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Occupied));
            Assert.That(Last(flow).Accepted, Is.False);
            Assert.That(flow.TakeToast(), Does.Contain("A1").And.Contain("列車1"), "どこに誰がいるかを出す");
            Assert.That(flow.SelectedSignal, Is.EqualTo(start), "拒否なら選択を残す");
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.Refused), Is.True);

            Click(flow, PickTarget.Signal, Signal(flow, "A1E"), queue: true);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Queued));
            Assert.That(flow.Run!.PendingAt(start), Is.EqualTo(Last(flow).Value));

            Click(flow, PickTarget.Cancel, start);
            Assert.That(Last(flow).Kind, Is.EqualTo(CommandKind.Cancel));
            Assert.That(Last(flow).Cancel, Is.EqualTo(CancelResult.Queue));
            Assert.That(flow.Run!.PendingAt(start), Is.EqualTo(-1));

            // 空いている副本線へは開通する。
            Click(flow, PickTarget.Signal, start);
            Click(flow, PickTarget.Signal, Signal(flow, "A2E"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
        }

        [Test]
        public void QueuedRouteOpensWhenTheBlockIsReleased()
        {
            var flow = SecondTrainBehindTheFirst();
            var start = Signal(flow, "W>");
            Click(flow, PickTarget.Signal, start);
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"), queue: true);
            var queued = Last(flow).Value;
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            Click(flow, PickTarget.Section, Section(flow, "L1a"));
            flow.TakeEvents();
            flow.TakeToast();
            StepUntil(flow, r => r.RouteSetAt(start) == queued);
            Assert.That(flow.TakeToast(), Does.Contain("待っていた"));
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.RouteSet), Is.True, "待ちから開通した Tick の出来事を拾う");
        }

        [Test]
        public void SectionWithoutRouteAndExitSignalAreRefused()
        {
            var flow = Started();
            flow.StepTick();
            var executed = flow.Executed;
            Click(flow, PickTarget.Section, Section(flow, "L1a"));
            Assert.That(flow.Executed, Is.EqualTo(executed), "始点がなければ命令にしない");
            Assert.That(flow.TakeToast(), Is.EqualTo(Texts.SelectStartFirst));

            Click(flow, PickTarget.Signal, Signal(flow, "W<"));
            Assert.That(flow.SelectedSignal, Is.EqualTo(-1), "出口の信号は始点にならない");

            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Click(flow, PickTarget.Section, Section(flow, "D1"));
            Assert.That(Last(flow).Kind, Is.EqualTo(CommandKind.SetRoute));
            Assert.That(Last(flow).Value, Is.EqualTo(-1));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.UnknownRoute));
            Assert.That(flow.Run!.RouteSetAt(Signal(flow, "W>")), Is.EqualTo(-1));

            // 同じ信号をもう一度クリックすると選択を外す。Esc でも外す。
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Assert.That((flow.SelectedSignal, Last(flow).Kind), Is.EqualTo((-1, CommandKind.Deselect)));
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Press(flow, InputKey.Back);
            Assert.That(flow.SelectedSignal, Is.EqualTo(-1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running), "選択中の Esc は一時停止にしない");
        }

        [Test]
        public void ClickWithAnOldVersionIsDropped()
        {
            var flow = Started();
            flow.StepTick();
            var version = flow.PickVersion;
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));

            // 選択を替える前に押した（古い版の）クリックは、選び替えた後の始点に当たらない（074）。
            var executed = flow.Executed;
            flow.Enqueue(Intent.Pick(PickTarget.Signal, Signal(flow, "A1E"), version));
            flow.Advance(double.NaN);
            Assert.That(flow.Executed, Is.EqualTo(executed));
            Assert.That(flow.Run!.RouteSetAt(Signal(flow, "W>")), Is.EqualTo(-1));
        }

        [Test]
        public void RoutesCannotBeSetWhilePausedButCanWhileHalted()
        {
            var flow = Started();
            flow.StepTick();
            Press(flow, InputKey.Back);
            var executed = flow.Executed;
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Assert.That(flow.Executed, Is.EqualTo(executed), "一時停止中のクリックは命令にしない");

            Press(flow, InputKey.Back);
            Press(flow, InputKey.Halt);
            Click(flow, PickTarget.Signal, Signal(flow, "W>"));
            Click(flow, PickTarget.Signal, Signal(flow, "A1E"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set), "時計を止めていても進路は設定できる");
        }

        [Test]
        public void InputsAfterTheTickThatEndedTheRunAreDropped()
        {
            var flow = Started(new RailConfig { GraceTicks = 0 });
            var run = flow.Run!;
            StepUntil(flow, r => r.Tick == r.Deadline - 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));

            // 同じフレームに、打ち切りの Tick より後に押した Enter と R がある：結果の画面の操作にしない（060・073）。
            var at = 1.0 / new ClockConfig().TicksPerSecond * 2;
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, at));
            flow.Enqueue(Intent.KeyPress(InputKey.Retry, at));
            flow.Advance(at);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Match, Is.EqualTo(1));
            Assert.That(flow.QueuedIntents, Is.EqualTo(0));

            Press(flow, InputKey.Retry);
            Assert.That(flow.Match, Is.EqualTo(2), "次のフレームの入力は効く");
            Assert.That(run.Status, Is.EqualTo(RunStatus.Timeout));
        }

        [Test]
        public void FocusLossPausesAndTheFirstClickAfterReturnIsDropped()
        {
            var flow = Started();
            flow.StepTick();
            flow.Enqueue(Intent.Pick(PickTarget.Signal, Signal(flow, "W>"), flow.PickVersion));
            flow.SetFocus(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.QueuedIntents, Is.EqualTo(0), "失う前にためた意図も捨てる");

            flow.SetFocus(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても自動では再開しない");
            Click(flow, PickTarget.Menu, DispatchFlow.PauseResume);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            Click(flow, PickTarget.Menu, DispatchFlow.PauseResume);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
        }

        [Test]
        public void TextsCoverEveryAnswer()
        {
            var flow = Started();
            var run = flow.Run!;
            // Enum.GetValues<T> は Unity の Mono にないので、最初から最後の値まで回す。
            for (var result = RouteResult.Set; result <= RouteResult.OpposingDirection; result++)
            {
                Assert.That(Texts.RouteAnswer(run, 0, new RouteAnswer(result, 0, 0)), Is.Not.Empty, result.ToString());
            }

            for (var result = CancelResult.Queue; result <= CancelResult.NotLast; result++)
            {
                Assert.That(Texts.CancelAnswer(run.Layout, 0, result), Is.Not.Empty, result.ToString());
            }

            Assert.That(Texts.Clock(125), Is.EqualTo("2:05"));
            Assert.That(Texts.Delay(0), Is.EqualTo("定時"));
            Assert.That(Texts.StarGuide(new RailConfig()), Does.Contain("1:00").And.Contain("4:00").And.Contain("10:00"));
        }

        [Test]
        public void ShippedConfigIsPlayable()
        {
            var problems = Playability.Problems(new RailConfig(), new ClockConfig());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void PilotRunIsReproducible()
        {
            var first = Playability.Play(new RailConfig(), new ClockConfig(), 7501);
            var second = Playability.Play(new RailConfig(), new ClockConfig(), 7501);
            TestContext.WriteLine(first.ToString());
            Assert.That(first.Grade.Won, Is.True);
            Assert.That((second.Grade.TotalDelay, second.Frames, second.Sent), Is.EqualTo((first.Grade.TotalDelay, first.Frames, first.Sent)));
            Assert.That(first.RoutesSet, Is.GreaterThan(0));
            Assert.That(first.Sent, Is.EqualTo(first.RoutesSet * 2), "進路ごとに始点と行き先の 2 クリック");
        }

        [Test]
        public void PilotCountsAClickThatNeverArrivedAsAFailure()
        {
            var flow = Started();
            var pilot = new Dispatcher(flow);
            flow.StepTick();
            pilot.Step();
            Assert.That(pilot.Sent, Is.EqualTo(1));
            flow.SetFocus(false);
            pilot.Finish();
            Assert.That(pilot.Clean, Is.False);
            Assert.That(pilot.Failures.Single(), Does.Contain("届かず"));
            Assert.That(pilot.Sent, Is.EqualTo(pilot.Verified));
        }

        [Test]
        public void PilotVerifiesTheClickSentOnTheLastTick()
        {
            // 最後の列車が退場する Tick の直前に送ったクリックも、試合の後の Finish で照合する（069・071・073）。
            var flow = Started();
            var pilot = new Dispatcher(flow);
            var time = 0.0;
            while (flow.Screen == FlowScreen.Running && time < 10000)
            {
                time += 1.0 / Playability.FramesPerSecond;
                pilot.Step();
                flow.Advance(time);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(pilot.Sent, Is.EqualTo(pilot.Verified));
            Assert.That(flow.Result!.Value.Won, Is.True);
        }

        [Test]
        public void ClockConfigIsValidated()
        {
            Assert.That(() => new ClockConfig().Validate(), Throws.Nothing);
            Assert.That(() => new ClockConfig { TicksPerSecond = 0 }.Validate(), Throws.ArgumentException);
            Assert.That(() => new ClockConfig { Speeds = _descending }.Validate(), Throws.ArgumentException);
            Assert.That(() => new ClockConfig { Speeds = Array.Empty<int>() }.Validate(), Throws.ArgumentException);
            Assert.That(() => new ClockConfig { MaxTicksPerFrame = 0 }.Validate(), Throws.ArgumentException);
            Assert.That(Playability.Problems(new RailConfig(), new ClockConfig { TicksPerSecond = 0 }).Single(), Does.StartWith("設定"));
        }
    }
}
