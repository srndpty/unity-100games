using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static readonly int[] _descending = { 4, 1 };
        private static readonly int[] _fastStart = { 4, 16, 32 };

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

        /// <summary>信号から番線（か境界のセクション）までの行程。</summary>
        private static int Itinerary(DispatchFlow flow, string from, string end)
        {
            var id = flow.Layout.ItineraryTo(Signal(flow, from), flow.Layout.FindSection(end));
            Assert.That(id, Is.GreaterThanOrEqualTo(0), from + "-" + end);
            return id;
        }

        /// <summary>クリックを 1 つ送ってすぐ当てる（時計は進めない）。</summary>
        private static void Click(DispatchFlow flow, PickTarget target, int value, bool rush = false)
        {
            flow.Enqueue(Intent.Pick(target, value, flow.PickVersion, double.NaN, rush));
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
        public void ClickingATrainThenADestinationOpensTheWholeItinerary()
        {
            var flow = Started();
            flow.StepTick();
            var run = flow.Run!;
            var toA1 = Itinerary(flow, "W>", "A1");
            Assert.That(Orders.NeedsOrder(run, 0), Is.True, "入線した列車は指示待ち");
            Assert.That(Texts.Hint(flow), Does.Contain("指示待ち").And.Contain("列車1"));
            Assert.That(Orders.Destinations(run, 0), Does.Contain(toA1));

            var version = flow.PickVersion;
            Click(flow, PickTarget.Train, 0);
            Assert.That(flow.SelectedTrain, Is.Zero);
            Assert.That(flow.PickVersion, Is.GreaterThan(version), "列車の選択を替えたら版を進める（074）");
            Assert.That(Last(flow).Kind, Is.EqualTo(CommandKind.Select));
            Assert.That(Texts.Hint(flow), Does.Contain("行き先"));

            Click(flow, PickTarget.Destination, toA1);
            var record = Last(flow);
            Assert.That((record.Kind, record.Train, record.Value), Is.EqualTo((CommandKind.Dispatch, 0, toA1)));
            Assert.That(record.Answer.Result, Is.EqualTo(RouteResult.Set));
            Assert.That(flow.SelectedTrain, Is.EqualTo(-1), "開通したら選択を外す");
            Assert.That(run.RouteSetAt(Signal(flow, "W>")), Is.GreaterThanOrEqualTo(0));
            Assert.That(Orders.NeedsOrder(run, 0), Is.False, "行き先まで開いた列車は指示待ちでない");
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.RouteSet), Is.True);
            Assert.That(flow.TakeToast(), Does.Contain("A 駅 1番線（本線）"));

            // 単線の中間の信号を通り抜ける行程は、1 回の指示で全ての進路を開く。
            StepUntil(flow, r => r.TrainAt(0).AtStop && r.Tick + 1 >= r.Schedule(0).Stops[0].Depart);
            var toB = Orders.Destinations(run, 0)[0];
            Assert.That(flow.Layout.ItineraryAt(toB).Routes.Count, Is.GreaterThan(1));
            Click(flow, PickTarget.Train, 0);
            Click(flow, PickTarget.Destination, toB);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
            foreach (var route in flow.Layout.ItineraryAt(toB).Routes)
            {
                Assert.That(run.RouteSetAt(flow.Layout.RouteAt(route).From), Is.EqualTo(route));
            }

            // 同じ列車をもう一度クリックすると選択を外す。Esc でも外す（一時停止にはしない）。
            Click(flow, PickTarget.Train, 1);
            Click(flow, PickTarget.Train, 1);
            Assert.That((flow.SelectedTrain, Last(flow).Kind), Is.EqualTo((-1, CommandKind.Deselect)));
            Click(flow, PickTarget.Train, 1);
            Press(flow, InputKey.Back);
            Assert.That(flow.SelectedTrain, Is.EqualTo(-1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
        }

        /// <summary>列車 0 を A1 に止めたまま、列車 2 が西から入って W> に向かう場面。</summary>
        private static DispatchFlow SecondTrainBehindTheFirst()
        {
            var flow = Started();
            flow.StepTick();
            Click(flow, PickTarget.Train, 0);
            Click(flow, PickTarget.Destination, Itinerary(flow, "W>", "A1"));
            StepUntil(flow, r => r.Approaching(r.Layout.FindSignal("W>")) == 2);
            return flow;
        }

        [Test]
        public void ABlockedDestinationIsBookedWithAReasonAndCanBeCancelled()
        {
            var flow = SecondTrainBehindTheFirst();
            var run = flow.Run!;
            var toA1 = Itinerary(flow, "W>", "A1");
            flow.TakeToast();
            flow.TakeEvents();
            Click(flow, PickTarget.Train, 2);
            Click(flow, PickTarget.Destination, toA1);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Booked));
            Assert.That(Last(flow).Accepted, Is.True);
            Assert.That(flow.TakeToast(), Does.Contain("A1").And.Contain("列車1").And.Contain("予約"), "どこを誰が使っているかを出す");
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.Booked), Is.True);
            Assert.That(run.BookingOf(2), Is.EqualTo(toA1));
            Assert.That(run.RouteSetAt(Signal(flow, "W>")), Is.EqualTo(-1), "予約は何も開けない");
            Assert.That(Orders.Destinations(run, 2), Is.Empty, "予約のある列車には行き先の印を出さない");
            Assert.That(Orders.NeedsOrder(run, 2), Is.False);
            Assert.That(Texts.Selected(run, 2), Does.Contain("予約"));
            var blocker = Orders.BlockedBy(run, 2);
            Assert.That(blocker, Is.GreaterThanOrEqualTo(0));
            Assert.That(Texts.OrderState(run, 2), Is.EqualTo($"予約：A 駅 1番線（{Texts.Train(run, blocker)} 待ち）"));

            Click(flow, PickTarget.Cancel, 2);
            Assert.That((Last(flow).Kind, Last(flow).Train, Last(flow).Cancel), Is.EqualTo((CommandKind.Cancel, 2, CancelResult.Booking)));
            Assert.That(run.BookingOf(2), Is.EqualTo(-1));
            Assert.That(Texts.OrderState(run, 2), Does.StartWith("指示待ち"));
            Click(flow, PickTarget.Cancel, 2);
            Assert.That(Last(flow).Cancel, Is.EqualTo(CancelResult.Nothing));
            Assert.That(Last(flow).Accepted, Is.False);

            // 空いている副線へは開通する。
            Click(flow, PickTarget.Train, 2);
            Click(flow, PickTarget.Destination, Itinerary(flow, "W>", "A2"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
            Assert.That(flow.TakeToast(), Does.Contain("2番線（副線）"));
        }

        [Test]
        public void ABookingOpensOnTheTickTheTrackIsFree()
        {
            var flow = SecondTrainBehindTheFirst();
            var run = flow.Run!;
            var toA1 = Itinerary(flow, "W>", "A1");
            Click(flow, PickTarget.Train, 2);
            Click(flow, PickTarget.Destination, toA1);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Booked));

            Click(flow, PickTarget.Train, 0);
            Click(flow, PickTarget.Destination, Orders.Destinations(run, 0)[0]);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
            flow.TakeEvents();
            flow.TakeToast();
            StepUntil(flow, r => r.BookingOf(2) < 0);
            Assert.That(run.RouteSetAt(Signal(flow, "W>")), Is.GreaterThanOrEqualTo(0));
            Assert.That(flow.TakeToast(), Does.Contain("予約していた").And.Contain("列車3"));
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.RouteSet), Is.True, "予約から開通した Tick の出来事を拾う");
        }

        [Test]
        public void DestinationsNeedASelectedTrainAheadOfThem()
        {
            var flow = Started();
            flow.StepTick();
            var run = flow.Run!;
            var executed = flow.Executed;
            Click(flow, PickTarget.Destination, Itinerary(flow, "W>", "A1"));
            Assert.That(flow.Executed, Is.EqualTo(executed), "列車を選んでいなければ命令にしない");
            Assert.That(flow.TakeToast(), Is.EqualTo(Texts.SelectTrainFirst));

            Click(flow, PickTarget.Train, 0);
            Click(flow, PickTarget.Destination, Itinerary(flow, "A1E", "B1"));
            Assert.That((Last(flow).Kind, Last(flow).Answer.Result), Is.EqualTo((CommandKind.Dispatch, RouteResult.NotAhead)));
            Assert.That(Last(flow).Accepted, Is.False);
            Assert.That(flow.SelectedTrain, Is.Zero, "拒否なら選んだまま");
            Assert.That(flow.TakeEvents().HasFlag(FlowEvents.Refused), Is.True);
            Click(flow, PickTarget.Destination, -1);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.UnknownItinerary));
            Assert.That(run.RouteSetAt(Signal(flow, "W>")), Is.EqualTo(-1));

            // まだ入線していない列車も選べるが、行き先はない。
            Click(flow, PickTarget.Train, 1);
            Assert.That(flow.TakeToast(), Does.Contain("まだ入線していません"));
            Assert.That(Orders.Destinations(run, 1), Is.Empty);
            Assert.That(Texts.Hint(flow), Does.Contain("指示できる行き先がありません"));
        }

        [Test]
        public void ATrainHeadingToItsTurnBackHasNoDestinationsUntilItArrives()
        {
            // 折り返す駅（D）へ向かう列車には、着いて向きを変えるまで行き先を出さない（東の出口へ向けられない）。
            var flow = Started();
            var run = flow.Run!;
            var pilot = new Dispatcher(flow);
            var checkedBefore = false;
            for (var frame = 0; frame < 20000 && run.Status == RunStatus.Running; frame++)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                var view = run.TrainAt(0);
                var schedule = run.Schedule(0);
                if (view.Phase == TrainPhase.Running && !view.AtStop && view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Reverse)
                {
                    var head = run.Layout.SectionAt(run.Layout.SignalAt(run.SignalAhead(0)).Section);
                    if (head.Kind == SectionKind.Platform && head.Station == schedule.Stops[view.NextStop].Station)
                    {
                        Assert.That(Orders.Destinations(run, 0), Is.Empty);
                        checkedBefore = true;
                    }
                }

                if (checkedBefore && view.AtStop) { break; }
                flow.StepTick();
            }

            Assert.That(checkedBefore, Is.True);
            Assert.That(Orders.Destinations(run, 0).All(i => run.Layout.ItineraryAt(i).Heading == Heading.West), Is.True, "着いたら西向きの行き先");
        }

        [Test]
        public void ClickWithAnOldVersionIsDropped()
        {
            var flow = Started();
            flow.StepTick();
            var version = flow.PickVersion;
            Click(flow, PickTarget.Train, 0);

            // 列車を選び替える前に押した（古い版の）クリックは、選び替えた後の列車に当たらない（074）。
            var executed = flow.Executed;
            flow.Enqueue(Intent.Pick(PickTarget.Destination, Itinerary(flow, "W>", "A1"), version));
            flow.Advance(double.NaN);
            Assert.That(flow.Executed, Is.EqualTo(executed));
            Assert.That(flow.Run!.RouteSetAt(Signal(flow, "W>")), Is.EqualTo(-1));
        }

        [Test]
        public void OrdersCannotBeGivenWhilePausedButCanWhileHalted()
        {
            var flow = Started();
            flow.StepTick();
            Press(flow, InputKey.Back);
            var executed = flow.Executed;
            Click(flow, PickTarget.Train, 0);
            Assert.That(flow.Executed, Is.EqualTo(executed), "一時停止中のクリックは命令にしない");

            Press(flow, InputKey.Back);
            Press(flow, InputKey.Halt);
            Click(flow, PickTarget.Train, 0);
            Click(flow, PickTarget.Destination, Itinerary(flow, "W>", "A1"));
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set), "時計を止めていても指示できる");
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
            flow.Enqueue(Intent.Pick(PickTarget.Train, 0, flow.PickVersion));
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
        public void BookingsWaitingOnEachOtherAreShownAndUndoneByCancellingOne()
        {
            // いつも最初の◆（本線）を押す人：向かい合う 2 列車が互いの番線を予約し合う。立ち往生ではないので負けにはならず、案内で知らせる。
            var flow = Started();
            var run = flow.Run!;
            var mutual = (First: -1, Second: -1);
            for (var i = 0; i < 5000 && run.Status == RunStatus.Running && mutual.First < 0; i++)
            {
                for (var t = 0; t < run.TrainCount; t++)
                {
                    var view = run.TrainAt(t);
                    if (!Orders.NeedsOrder(run, t) || (view.AtStop && run.Tick + 1 < run.Schedule(t).Stops[view.NextStop].Depart)) { continue; }
                    if (view.HeadSection >= 0 && run.Layout.SectionAt(view.HeadSection).Kind == SectionKind.Platform && !view.AtStop) { continue; }
                    Click(flow, PickTarget.Train, t);
                    Click(flow, PickTarget.Destination, Orders.Destinations(run, t)[0]);
                    Assert.That(Last(flow).Accepted, Is.True, Last(flow).ToString());
                }

                mutual = Orders.MutualWait(run);
                flow.StepTick();
            }

            Assert.That(mutual.First, Is.GreaterThanOrEqualTo(0), "互いに待つ場面がない");
            Assert.That(run.Status, Is.EqualTo(RunStatus.Running), "立ち往生ではない");
            Assert.That(Orders.BlockedBy(run, mutual.First), Is.EqualTo(mutual.Second));
            Assert.That(Orders.BlockedBy(run, mutual.Second), Is.EqualTo(mutual.First));
            Assert.That(Texts.Hint(flow), Does.Contain("互いの番線を予約").And.Contain(Texts.Train(run, mutual.First)).And.Contain(Texts.Train(run, mutual.Second)));

            // 片方の予約を取り消して空いている番線へ向けると、両方とも動ける。
            Click(flow, PickTarget.Cancel, mutual.First);
            Assert.That(Last(flow).Cancel, Is.EqualTo(CancelResult.Booking));
            var clear = Orders.Destinations(run, mutual.First).Where(d => run.CheckItinerary(mutual.First, d).Result == RouteResult.Set).ToList();
            Assert.That(clear, Is.Not.Empty, "副線は空いている");
            Click(flow, PickTarget.Train, mutual.First);
            Click(flow, PickTarget.Destination, clear[0]);
            Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
            Assert.That(Orders.MutualWait(run).First, Is.EqualTo(-1));

            // 案内どおり、この後は緑の◆（今開通できる行き先）を選んで続ければ完走する。
            for (var i = 0; i < 5000 && run.Status == RunStatus.Running; i++)
            {
                for (var t = 0; t < run.TrainCount; t++)
                {
                    var view = run.TrainAt(t);
                    if (!Orders.NeedsOrder(run, t) || (view.AtStop && run.Tick + 1 < run.Schedule(t).Stops[view.NextStop].Depart)) { continue; }
                    if (view.HeadSection >= 0 && run.Layout.SectionAt(view.HeadSection).Kind == SectionKind.Platform && !view.AtStop) { continue; }
                    var green = Orders.Destinations(run, t).Where(d => run.CheckItinerary(t, d).Result == RouteResult.Set).ToList();
                    if (green.Count == 0) { continue; }
                    Click(flow, PickTarget.Train, t);
                    Click(flow, PickTarget.Destination, green[0]);
                }

                flow.StepTick();
            }

            Assert.That(run.Status, Is.EqualTo(RunStatus.Won));
        }

        [Test]
        public void TextsCoverEveryAnswer()
        {
            var flow = Started();
            var run = flow.Run!;
            var layout = flow.Layout;
            foreach (var result in new[] { RouteResult.Set, RouteResult.Booked, RouteResult.Advanced, RouteResult.NotRunning, RouteResult.UnknownItinerary, RouteResult.NotAhead })
            {
                Assert.That(Texts.DispatchAnswer(run, 0, 0, new RouteAnswer(result, 0, 1)), Is.Not.Empty, result.ToString());
            }

            // Enum.GetValues<T> は Unity の Mono にないので、最初から最後の値まで回す。
            for (var result = CancelResult.Booking; result <= CancelResult.Nothing; result++)
            {
                Assert.That(Texts.CancelAnswer(run, 0, result), Is.Not.Empty, result.ToString());
            }

            Assert.That(Texts.Destination(layout, Itinerary(flow, "W>", "A1")), Is.EqualTo("A 駅 1番線（本線）"));
            Assert.That(Texts.Destination(layout, Itinerary(flow, "W>", "A2")), Is.EqualTo("A 駅 2番線（副線）"));
            Assert.That(Texts.Destination(layout, Itinerary(flow, "A1W", "WP")), Is.EqualTo("西の出口"));
            Assert.That(Texts.DestinationTag(layout, Itinerary(flow, "A1W", "WP")), Is.EqualTo("出口"));
            Assert.That(Texts.DestinationTag(layout, Itinerary(flow, "W>", "A2")), Is.EqualTo("2番線"));

            Assert.That(Texts.Clock(125), Is.EqualTo("2:05"));
            Assert.That(Texts.Delay(0), Is.EqualTo("定時"));
            Assert.That(Texts.StarGuide(new RailConfig()), Does.Contain("1:00").And.Contain("4:00").And.Contain("10:00"));
        }

        [Test]
        public void RunningDelayShowsTheLatenessOfTrainsThatHaveNotLeftYet()
        {
            // 指示せずに 400 秒進める：誰も発っていないので確定の遅れは 0 でも、発の予定を過ぎた分が見込みに出る
            var run = new RailRun(new RailConfig { EntryDelayMax = 0, DwellExtraMax = 0 }, StandardLayout.Create(), 1);
            Assert.That(Texts.RunningDelay(run), Is.EqualTo("遅れの合計 定時"));
            while (run.Tick < 400) { run.Step(); }
            Assert.That(run.TotalDelay(), Is.EqualTo(0));
            Assert.That(run.PendingDelay(), Is.GreaterThanOrEqualTo(340), "列車 1 は A の発 60 を 340 秒過ぎた");
            Assert.That(Texts.RunningDelay(run), Is.EqualTo($"遅れの見込み {Texts.Delay(run.PendingDelay())}（確定 定時）"));
            Assert.That(Grade.StarsFor(run.TotalDelay() + run.PendingDelay(), run.Config), Is.LessThan(3), "星の見込みはもう 3 に届かない");
        }

        [Test]
        public void CrossingsAreReadFromTheTimetable()
        {
            var config = new RailConfig();
            var crossings = Texts.Crossings(config, StandardLayout.Create());
            foreach (var c in crossings) { TestContext.WriteLine(c); }
            Assert.That(crossings, Is.Not.Empty);

            // 予定の行き違いごとに、向きの違う 2 列車が同じ駅に同時に止まる。
            var schedules = config.Schedules;
            var expected = 0;
            for (var a = 0; a < schedules.Length; a++)
            {
                for (var b = a + 1; b < schedules.Length; b++)
                {
                    expected += schedules[a].Stops.Sum(sa => schedules[b].Stops.Count(sb =>
                        sa.Station == sb.Station && !sa.Reverse && !sb.Reverse && Math.Max(sa.Arrive, sb.Arrive) <= Math.Min(sa.Depart, sb.Depart)));
                }
            }

            Assert.That(crossings.Count, Is.EqualTo(expected));
            var howTo = Texts.HowTo(config, new ClockConfig(), StandardLayout.Create());
            Assert.That(howTo, Does.Contain(crossings[0]));
            Assert.That(howTo.Split('\n').Length, Is.EqualTo(9));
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
            Assert.That(first.Dispatched, Is.GreaterThan(0));
            Assert.That(first.Sent, Is.EqualTo(first.Dispatched * 2), "指示ごとに列車と行き先の 2 クリック");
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
            Assert.That(() => new ClockConfig { Speeds = _fastStart }.Validate(), Throws.ArgumentException, "最初の倍率は等速の 1");
            Assert.That(() => new ClockConfig { MaxTicksPerFrame = 0 }.Validate(), Throws.ArgumentException);
            Assert.That(Playability.Problems(new RailConfig(), new ClockConfig { TicksPerSecond = 0 }).Single(), Does.StartWith("設定"));
        }
    }
}
