using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・クリックから予約・時刻付きの入力・一時停止とフォーカス。</summary>
    public sealed class FlowTests
    {
        private static DinerFlow Flow(FlowSettings? settings = null) => new(new DinerConfig(), 7, settings);

        private static Intent At(Vec2i p, double time = double.NaN) => Intent.Select(p.X, p.Y, time);

        /// <summary>組が 2 組並ぶまで進めた営業。</summary>
        private static DinerFlow InService(int parties = 2)
        {
            var c = new DinerConfig();
            var flow = new DinerFlow(c, 1);
            var arrivals = Enumerable.Range(0, parties).Select(i => new Arrival(i, i == 0 ? CustomerKind.Couple : CustomerKind.Family, i == 0 ? 2 : 4)).ToArray();
            flow.StartScripted(Day.Scripted(c, arrivals));
            flow.StepTicks(parties + 1);
            return flow;
        }

        [Test]
        public void TitleHowToServiceResultAgainOrder()
        {
            var flow = Flow(new FlowSettings { ClosingTicks = 3 });
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.MenuCursor, Is.EqualTo(DinerFlow.TitleStart));

            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service));
            var first = flow.Day!;
            var seed = first.Seed;

            // 操縦役で 1 日を終える
            var hostess = new Hostess();
            while (flow.Screen == FlowScreen.Service)
            {
                foreach (var i in hostess.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Closing));
            Assert.That(first.IsClosed, Is.True);
            var sales = first.Sales;

            // 営業終了の間のクリックは何もしない
            flow.Enqueue(At(first.Layout.Tables[0].Center));
            flow.Enqueue(Intent.Back());
            flow.StepTicks(3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(first.Sales, Is.EqualTo(sales), "売上は確定したまま");
            Assert.That(flow.Cues.Success + flow.Cues.Failure, Is.EqualTo(1));

            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service));
            Assert.That(flow.Day, Is.Not.SameAs(first));
            Assert.That(flow.Day!.Seed, Is.Not.EqualTo(seed), "再戦は新しいシード");
            Assert.That(flow.Serial, Is.EqualTo(2));
        }

        [Test]
        public void QuitFromTitle()
        {
            var flow = Flow();
            flow.Enqueue(Intent.Press(InputKey.Up));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void MenuPickWithStaleVersionIsDropped()
        {
            var flow = Flow();
            var stale = flow.Version;
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.FlushIntents();
            flow.Enqueue(Intent.MenuPick(DinerFlow.TitleStart, stale));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "前の版で押した項目");
            flow.Enqueue(Intent.MenuPick(DinerFlow.TitleStart, flow.Version));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service));
        }

        [Test]
        public void QueueThenTableReservesSeating()
        {
            var flow = InService();
            var day = flow.Day!;
            var l = day.Layout;
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(0));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            Assert.That(flow.LastRequest, Is.EqualTo(Day.Seat(0, 3)));
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.None));
            Assert.That(day.Tasks.Single().Request, Is.EqualTo(Day.Seat(0, 3)));
            Assert.That(flow.SelectedParty, Is.EqualTo(-1), "受け付けたら選択を外す");
            Assert.That(flow.Cues.Reserve, Is.EqualTo(1));
        }

        [Test]
        public void RefusedSeatingKeepsSelectionAndShowsReason()
        {
            var flow = InService();
            var day = flow.Day!;
            var l = day.Layout;
            flow.Enqueue(At(l.QueueSlots[1])); // 4 人の家族
            flow.Enqueue(At(l.Tables[3].Center)); // 2 人席
            flow.FlushIntents();
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.TooLarge));
            Assert.That(flow.Notice, Is.EqualTo(DinerFlow.RefusalText(Refusal.TooLarge)));
            Assert.That(flow.SelectedParty, Is.EqualTo(1));
            Assert.That(day.Tasks, Is.Empty);

            // 別の組をクリックすると選び直し、同じ組をもう一度クリックすると外す
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(0));
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(-1));

            // 何もない所のクリックも選択を外す
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(Intent.Select(DinerLayout.Cell * 8, DinerLayout.Cell * 3));
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(-1));
        }

        [Test]
        public void RightClickDeselectsThenCancelsTheLastReservation()
        {
            var flow = InService();
            var day = flow.Day!;
            var l = day.Layout;
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.Enqueue(At(l.QueueSlots[1]));
            flow.Enqueue(At(l.Tables[0].Center));
            flow.FlushIntents();
            Assert.That(day.Tasks.Count, Is.EqualTo(2));
            var second = day.Tasks[1].Id;

            flow.Enqueue(At(l.QueueSlots[0])); // 案内済みの組（行列の先頭は組 0 のまま）
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(0));
            flow.Enqueue(Intent.Back());
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.EqualTo(-1), "1 回目は選択を外す");
            Assert.That(day.Tasks.Count, Is.EqualTo(2));
            flow.Enqueue(Intent.Back());
            flow.FlushIntents();
            Assert.That(day.Tasks.Select(t => t.Id), Has.No.Member(second), "2 回目は最後の予約を取り消す");
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.None));
        }

        [Test]
        public void TaskCardCancelsByIdAndUnknownIdIsRefused()
        {
            var flow = InService();
            var day = flow.Day!;
            var l = day.Layout;
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.Enqueue(At(l.QueueSlots[1]));
            flow.Enqueue(At(l.Tables[0].Center));
            flow.FlushIntents();
            var first = day.Tasks[0].Id;
            var second = day.Tasks[1].Id;
            flow.Enqueue(Intent.CancelTask(second));
            flow.FlushIntents();
            Assert.That(day.Tasks.Select(t => t.Id), Is.EqualTo(new[] { first }));
            flow.Enqueue(Intent.CancelTask(second));
            flow.FlushIntents();
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.NoSuchTask), "取り消し済みの番号");
            Assert.That(flow.Notice, Is.Not.Empty);
        }

        /// <summary>時計で 1 フレーム 1 Tick ずつ、時計の Tick <paramref name="to"/> まで進める。</summary>
        private static void Frames(DinerFlow flow, int from, int to)
        {
            for (var k = from + 1; k <= to; k++) { flow.Advance(k / 60.0); }
        }

        /// <summary>行列の組 A（会社員 1 人、すぐ怒る）と B（家族 4 人）。A が帰る Tick を返す。</summary>
        private static DinerFlow QueueOfTwo(out int leaveTick)
        {
            var c = new DinerConfig();
            c.Type(CustomerKind.Worker).GraceTicks = 30;
            c.Type(CustomerKind.Worker).DrainIntervalTicks = 1;
            var flow = new DinerFlow(c, 1, new FlowSettings { MaxTicksPerFrame = 60 });
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Worker, 1), new Arrival(0, CustomerKind.Family, 4) });
            var probe = day.Clone();
            while (probe.Parties.Count == 0 || probe.Parties[0].State != PartyState.Angry) { probe.Step(); }
            leaveTick = probe.Tick;
            flow.StartScripted(day);
            flow.Advance(0);
            return flow;
        }

        [Test]
        public void QueueClickSelectsThePartyThatWasShownEvenAfterItLeaves()
        {
            var flow = QueueOfTwo(out var leave);
            var day = flow.Day!;
            var l = day.Layout;

            // 押した時（描いた 1 日）は枠 0 に A。当てる時刻までに A が帰って枠 0 が B になっても、B を選ばない
            Frames(flow, 0, leave - 3);
            Assert.That(day.Queue[0], Is.EqualTo(0));
            flow.Enqueue(At(l.QueueSlots[0], (leave + 1.5) / 60.0));
            flow.Advance((leave + 2) / 60.0);
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
            Assert.That(day.Queue[0], Is.EqualTo(1), "枠 0 は B");
            Assert.That(flow.SelectedParty, Is.EqualTo(-1), "別の組へ読み替えない");
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.TargetChanged));
            Assert.That(flow.Notice, Is.EqualTo(DinerFlow.RefusalText(Refusal.TargetChanged)));

            // 続く席のクリックも B の案内にならない
            flow.Enqueue(At(l.Tables[0].Center, (leave + 2.5) / 60.0));
            flow.Advance((leave + 3) / 60.0);
            Assert.That(day.Tasks, Is.Empty);
        }

        [Test]
        public void QueueClickFollowsThePartyWhenTheQueueMovesUp()
        {
            var c = new DinerConfig();
            var flow = new DinerFlow(c, 1, new FlowSettings { MaxTicksPerFrame = 60 });
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Family, 4) });
            flow.StartScripted(day);
            flow.Advance(0);
            flow.Advance(2 / 60.0);
            var l = day.Layout;

            // 組 0 を席へ案内する予約。給仕は案内の位置にいるので次の Tick に連れ出し、組 1 が枠 0 へ進む
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();

            // 押した時は枠 1 に組 1。当てる前に組 0 が連れ出されて組 1 は枠 0 へ動くが、押した組 1 を選ぶ
            flow.Enqueue(At(l.QueueSlots[1], 3.5 / 60.0));
            flow.Advance(4 / 60.0);
            Assert.That(day.Queue[0], Is.EqualTo(1));
            Assert.That(flow.SelectedParty, Is.EqualTo(1));
        }

        [Test]
        public void TableClickIsRefusedWhenItsWorkChangedBeforeItLands()
        {
            var c = new DinerConfig();
            c.Type(CustomerKind.Couple).BrowseTicks = 1;
            c.Type(CustomerKind.Couple).EatTicks = 1;
            c.Type(CustomerKind.Couple).CookTicks = 1;
            var flow = new DinerFlow(c, 1, new FlowSettings { MaxTicksPerFrame = 60 });
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) });
            flow.StartScripted(day);
            var l = day.Layout;
            flow.StepTicks(1);
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            while (day.Parties[0].State != PartyState.WaitingOrder) { flow.StepTicks(1); }
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            while (day.Parties[0].Dish != DishState.OnPass) { flow.StepTicks(1); }
            flow.Enqueue(At(l.PassSlots[day.PassSlotOf(0)]));
            flow.FlushIntents();
            while (day.Parties[0].State != PartyState.WaitingCheck || day.BusyTicks > 0) { flow.StepTicks(1); }

            // 会計を待つ組の席を押す（押した時は会計）。当てるまでに待ちきれずに帰ると、席は片付けに変わるが、片付けを予約しない
            var p = day.Parties[0];
            p.Satisfaction = 1;
            p.WaitedTicks = c.Type(CustomerKind.Couple).GraceTicks - 6;
            var probe = day.Clone();
            while (probe.Parties[0].State == PartyState.WaitingCheck) { probe.Step(); }
            var leave = probe.Tick;
            flow.Advance(0);
            var origin = day.Tick;
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.WaitingCheck));
            flow.Enqueue(At(l.Tables[3].Center, (leave - origin + 1.5) / 60.0));
            flow.Advance((leave - origin + 2) / 60.0);
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
            Assert.That(day.TableStateOf(3), Is.EqualTo(TableState.Dirty));
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.TargetChanged));
            Assert.That(flow.LastRequest, Is.EqualTo(new TaskRequest(TaskKind.Checkout, 0, 3)), "押した時の作業");
            Assert.That(day.Tasks, Is.Empty);
        }

        [Test]
        public void TwoClicksOnATableInOneFrameReserveCheckoutThenClear()
        {
            var c = new DinerConfig();
            c.Type(CustomerKind.Couple).BrowseTicks = 1;
            c.Type(CustomerKind.Couple).EatTicks = 1;
            c.Type(CustomerKind.Couple).CookTicks = 1;
            var flow = new DinerFlow(c, 1);
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) });
            flow.StartScripted(day);
            var l = day.Layout;
            flow.StepTicks(1);
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            while (day.Parties[0].State != PartyState.WaitingOrder) { flow.StepTicks(1); }
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            while (day.Parties[0].Dish != DishState.OnPass) { flow.StepTicks(1); }
            flow.Enqueue(At(l.PassSlots[day.PassSlotOf(0)]));
            flow.FlushIntents();
            while (day.Parties[0].State != PartyState.WaitingCheck || day.Tasks.Count > 0) { flow.StepTicks(1); }

            // 同じ時点に描いた 1 日で 2 回押す：2 回目は 1 回目の会計の予約の後の作業（片付け）になる
            flow.Enqueue(At(l.Tables[3].Center));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            Assert.That(day.Tasks.Select(t => t.Kind), Is.EqualTo(new[] { TaskKind.Checkout, TaskKind.Clear }));
        }

        [Test]
        public void CancelRecordsTheCanceledTaskId()
        {
            var flow = InService();
            var day = flow.Day!;
            var l = day.Layout;
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            Assert.That(flow.LastCanceledTask, Is.EqualTo(-1));
            var id = day.Tasks[0].Id;
            flow.Enqueue(Intent.CancelTask(id));
            flow.FlushIntents();
            Assert.That(flow.LastCanceledTask, Is.EqualTo(id));
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.None));
        }

        [Test]
        public void ZeroClosingTicksGoesToTheResultOnTheClosingTick()
        {
            var c = new DinerConfig { OpenTicks = 60, OvertimeTicks = 0 };
            var flow = new DinerFlow(c, 1, new FlowSettings { ClosingTicks = 0 });
            flow.StartScripted(Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) }));
            flow.StepTicks(59);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service));
            flow.StepTicks(1);
            Assert.That(flow.Day!.IsClosed, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void PassClickReservesServeAndExpiryShowsNotice()
        {
            var c = new DinerConfig();
            var flow = new DinerFlow(c, 1);
            flow.StartScripted(Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) }));
            var day = flow.Day!;
            var l = day.Layout;
            flow.StepTicks(1);
            flow.Enqueue(At(l.QueueSlots[0]));
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            while (day.Parties[0].State != PartyState.WaitingOrder) { flow.StepTicks(1); }
            flow.Enqueue(At(l.Tables[3].Center));
            flow.FlushIntents();
            Assert.That(flow.LastRequest.Kind, Is.EqualTo(TaskKind.TakeOrder));
            while (day.Parties[0].Dish != DishState.OnPass) { flow.StepTicks(1); }
            flow.Enqueue(At(l.PassSlots[day.PassSlotOf(0)]));
            flow.FlushIntents();
            Assert.That(flow.LastRequest, Is.EqualTo(new TaskRequest(TaskKind.Serve, 0, 3)));
            Assert.That(flow.LastResult, Is.EqualTo(Refusal.None));
            Assert.That(flow.Cues.Order, Is.EqualTo(1));
            Assert.That(flow.Cues.Cooked, Is.EqualTo(1));
        }

        [Test]
        public void PauseStopsTicksAndFocusLossPauses()
        {
            var flow = Flow();
            flow.StartNew();
            flow.Advance(0);
            flow.Advance(1);
            var tick = flow.Day!.Tick;
            Assert.That(tick, Is.EqualTo(8), "1 フレームの上限");
            flow.Advance(1.1);
            tick = flow.Day.Tick;
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1.1));
            flow.Advance(1.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Advance(5);
            Assert.That(flow.Day.Tick, Is.EqualTo(tick), "一時停止の間は Tick が止まる");
            flow.Enqueue(Intent.Press(InputKey.Cancel, 5));
            flow.Advance(5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service));
            flow.Advance(5.125);
            Assert.That(flow.Day.Tick, Is.EqualTo(tick + 7), "再開した時刻から数え直す");

            flow.Enqueue(At(flow.Day.Layout.Tables[0].Center, 5.06));
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスを失うと一時停止");
            flow.Enqueue(Intent.Press(InputKey.Cancel, 5.1));
            flow.Advance(6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "喪失中の入力は捨てる");
            flow.OnFocusChanged(true, 7);
            flow.Enqueue(Intent.MenuPick(DinerFlow.PauseResume, flow.Version, 7.05));
            flow.Advance(7.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスを戻したクリックは捨てる");
            flow.Enqueue(Intent.MenuPick(DinerFlow.PauseResume, flow.Version, 8));
            flow.Advance(8);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Service), "次のクリックは効く");
        }

        [Test]
        public void ClickJustBeforeRegainedFocusIsAlsoDropped()
        {
            // クリックの通知がフォーカスの通知より先に届く順序
            var flow = Flow();
            flow.StartNew();
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true, 3.0);
            flow.Enqueue(Intent.MenuPick(DinerFlow.PauseTitle, flow.Version, 2.95));
            flow.Advance(3.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void PauseToTitleAndBackLooksLikeAFreshTitle()
        {
            var flow = Flow();
            var fresh = (flow.Screen, flow.MenuCursor, flow.SelectedParty, flow.Notice, flow.Day);
            flow.StartNew();
            flow.StepTicks(30);
            flow.Enqueue(At(flow.Day!.Layout.QueueSlots[0]));
            flow.FlushIntents();
            Assert.That(flow.SelectedParty, Is.GreaterThanOrEqualTo(0));
            foreach (var key in new[] { InputKey.Cancel, InputKey.Down, InputKey.Confirm })
            {
                flow.Enqueue(Intent.Press(key));
                flow.FlushIntents();
            }

            Assert.That((flow.Screen, flow.MenuCursor, flow.SelectedParty, flow.Notice, flow.Day), Is.EqualTo(fresh));
        }

        [Test]
        public void InputAtAClosedDayIsDroppedWithTheRest()
        {
            var c = new DinerConfig { OpenTicks = 60, OvertimeTicks = 0 };
            var flow = new DinerFlow(c, 1, new FlowSettings { MaxTicksPerFrame = 60 });
            flow.StartScripted(Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) }));
            flow.Advance(0);
            var l = flow.Day!.Layout;

            // 1.5 秒のクリック：その時刻までに閉店（上限 1 秒）して営業終了の画面に移るので、当てない
            flow.Enqueue(At(l.QueueSlots[0], 1.5));
            flow.Enqueue(At(l.Tables[3].Center, 1.5));
            flow.Advance(1.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Closing));
            Assert.That(flow.Submitted, Is.EqualTo(0));
            Assert.That(flow.SelectedParty, Is.EqualTo(-1));
        }

        [Test]
        public void SameClicksAtDifferentFrameRatesGiveTheSameDay([Values(30, 60, 144, 240)] int fps)
        {
            Assert.That(PlayWithClock(fps), Is.EqualTo(PlayWithClock(60)));
        }

        /// <summary>操縦役のクリックに時刻を付けて記録し、別のフレームの刻みで届け直した最終ハッシュ。</summary>
        private static uint PlayWithClock(int fps)
        {
            // 1 回目：Tick ごとに操縦役のクリックを記録する（時刻 = その Tick の始め）
            var c = new DinerConfig { OpenTicks = 40 * 60 };
            var record = new System.Collections.Generic.List<Intent>();
            {
                var flow = new DinerFlow(c, 3, new FlowSettings { ClosingTicks = 1 });
                flow.StartNew();
                var hostess = new Hostess();
                while (flow.Screen == FlowScreen.Service)
                {
                    var t = (flow.Day!.Tick + 0.5) / 60.0;
                    foreach (var i in hostess.Next(flow))
                    {
                        // 押した時に見えていた対象も記録する（フレームの刻みに依らず同じ組・作業を指す）
                        var timed = flow.Aimed(i.Kind == IntentKind.Select ? Intent.Select(i.X, i.Y, t) : Intent.Back(t));
                        record.Add(timed);
                        flow.Enqueue(timed);
                    }

                    flow.StepTicks(1);
                }
            }

            // 2 回目：同じクリックを fps の刻みのフレームで届ける（不規則な間隔も混ぜる）
            var replay = new DinerFlow(c, 3, new FlowSettings { ClosingTicks = 1, MaxTicksPerFrame = 60 });
            replay.StartNew();
            replay.Advance(0);
            var next = 0;
            var now = 0.0;
            var frame = 0;
            while (replay.Screen == FlowScreen.Service)
            {
                now += (frame++ % 7 == 3 ? 2.5 : 1.0) / fps;
                while (next < record.Count && record[next].Time <= now) { replay.Enqueue(record[next++]); }
                replay.Advance(now);
            }

            return replay.Day!.StateHash();
        }
    }
}
