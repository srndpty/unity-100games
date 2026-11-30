using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>予約の列・接客の一巡・閉店と売上の確定・再現性。</summary>
    public sealed class DayTests
    {
        [Test]
        public void OnePartyGoesThroughTheWholeService()
        {
            var c = Lab.Fast();
            var day = Lab.One(c);
            Lab.OrderAndCook(day);
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck);
            var bill = day.PaymentOf(0);
            Lab.Must(day, day.ForTable(3));
            var clear = Lab.Must(day, day.ForTable(3));
            Assert.That(day.Tasks.Single(t => t.Id == clear.TaskId).Kind, Is.EqualTo(TaskKind.Clear));
            Lab.Run(day, d => d.Parties[0].State == PartyState.Paid);
            Assert.That(day.Sales, Is.EqualTo(bill));
            Lab.Drain(day);
            Assert.That(day.TableStateOf(3), Is.EqualTo(TableState.Clean));
            Assert.That(day.Hand, Is.EqualTo(HandKind.None));
            Lab.Run(day, d => d.IsClosed);
            Assert.That(day.Events.Any(e => e.Kind == DayEventKind.DayClosed && e.Value == bill));
        }

        [Test]
        public void WaiterWalksTheShortestRouteAtTheConfiguredSpeed()
        {
            var c = Lab.Fast();
            c.WaiterSpeed = 10;
            var day = Lab.One(c);
            Lab.SeatAndWaitOrder(day, 2);
            var layout = day.Layout;
            Lab.Must(day, day.ForTable(2));
            Lab.Drain(day);
            Assert.That(day.WaiterPosition, Is.EqualTo(layout.Nodes[layout.Tables[2].Node]));
            Lab.Run(day, d => d.Parties[0].Dish == DishState.OnPass);
            Lab.Must(day, day.ForTable(2));
            var ticks = 0;
            while (day.Hand != HandKind.Dish)
            {
                day.Step();
                ticks++;
            }

            var distance = layout.Distance(layout.Tables[2].Node, DinerLayout.PassNode);
            Assert.That(ticks, Is.EqualTo((distance + 9) / 10), "経路の長さ ÷ 速さ（切り上げ）の Tick で着いて受け取る");
        }

        // ---- 予約の受付 ----

        [Test]
        public void ReservationRefusalsDoNotChangeState()
        {
            var c = Lab.Fast();
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Family, 4), new Arrival(0, CustomerKind.Couple, 2) });
            day.Step();
            var hash = day.StateHash();
            Assert.That(day.Reserve(Day.Seat(0, 3)).Refusal, Is.EqualTo(Refusal.TooLarge), "4 人を 2 人席へ");
            Assert.That(day.Reserve(Day.Seat(7, 0)).Refusal, Is.EqualTo(Refusal.NoSuchParty));
            Assert.That(day.Reserve(Day.Seat(0, 9)).Refusal, Is.EqualTo(Refusal.NoSuchTable));
            Assert.That(day.Reserve(Day.Seat(0, -1)).Refusal, Is.EqualTo(Refusal.NoSuchTable));
            Assert.That(day.Reserve(day.ForTable(0)).Refusal, Is.EqualTo(Refusal.NotDirty), "誰もいないきれいな席");
            Assert.That(day.Reserve(day.ForPass(0)).Refusal, Is.EqualTo(Refusal.NothingToDo), "空の料理口");
            Assert.That(day.Reserve(new TaskRequest(TaskKind.TakeOrder, 1, 0)).Refusal, Is.EqualTo(Refusal.NotWaitingOrder));
            Assert.That(day.Reserve(new TaskRequest(TaskKind.Checkout, 1, 0)).Refusal, Is.EqualTo(Refusal.NotWaitingCheck));
            Assert.That(day.Cancel(99), Is.EqualTo(Refusal.NoSuchTask));
            Assert.That(day.StateHash(), Is.EqualTo(hash));

            Lab.Must(day, Day.Seat(0, 0));
            Assert.That(day.Reserve(Day.Seat(1, 0)).Refusal, Is.EqualTo(Refusal.TableNotClean), "予約済みの席");
            Assert.That(day.Reserve(Day.Seat(0, 1)).Refusal, Is.EqualTo(Refusal.AlreadyReserved), "予約済みの組");
        }

        [Test]
        public void QueueOfTasksHasACapacity()
        {
            var c = Lab.Fast();
            c.TaskCapacity = 2;
            var arrivals = Enumerable.Range(0, 3).Select(_ => new Arrival(0, CustomerKind.Student, 1)).ToArray();
            var day = Day.Scripted(c, arrivals);
            day.Step();
            Lab.Must(day, Day.Seat(0, 3));
            Lab.Must(day, Day.Seat(1, 4));
            var hash = day.StateHash();
            Assert.That(day.Reserve(Day.Seat(2, 5)).Refusal, Is.EqualTo(Refusal.QueueFull));
            Assert.That(day.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void TableCycleCanBeReservedInAdvanceAndCancelCascades()
        {
            var c = Lab.Fast();
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(1, CustomerKind.Couple, 2) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.OrderAndCook(day);
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck);

            // 席 3 が空く前に、会計 → 片付け → 案内を予約できる
            Assert.That(day.Reserve(Day.Seat(1, 3)).Refusal, Is.EqualTo(Refusal.TableNotClean));
            var checkout = Lab.Must(day, day.ForTable(3)).TaskId;
            Assert.That(day.Reserve(Day.Seat(1, 3)).Refusal, Is.EqualTo(Refusal.TableNotClean), "会計の後は片付けが要る");
            var clear = Lab.Must(day, day.ForTable(3)).TaskId;
            var seat = Lab.Must(day, Day.Seat(1, 3)).TaskId;

            // 片付けを取り消すと、後ろの案内は成り立たないので失効する
            Assert.That(day.Cancel(clear), Is.EqualTo(Refusal.None));
            Assert.That(day.Tasks.Select(t => t.Id), Is.EqualTo(new[] { checkout }));
            Assert.That(day.Events.Any(e => e.Kind == DayEventKind.TaskExpired && e.Task == seat && e.Refusal == Refusal.TableNotClean));
            Assert.That(day.Cancel(clear), Is.EqualTo(Refusal.NoSuchTask), "取り消し済み");
        }

        [Test]
        public void StartedTaskCannotBeCanceled()
        {
            var day = Lab.One(Lab.Fast());
            Lab.OrderAndCook(day);
            var serve = Lab.Must(day, day.ForTable(3)).TaskId;
            Assert.That(day.LastCancelableTask(), Is.EqualTo(serve));
            Lab.Run(day, d => d.Hand == HandKind.Dish);
            Assert.That(day.Cancel(serve), Is.EqualTo(Refusal.TaskLocked), "料理を受け取った後");
            Assert.That(day.LastCancelableTask(), Is.EqualTo(-1));
        }

        [Test]
        public void CancelingTheWalkingTaskLeavesTheWaiterOnANode()
        {
            var c = Lab.Fast();
            c.WaiterSpeed = 5;
            foreach (var t in c.Types) { t.GraceTicks = 30000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Student, 1) });
            day.Step();
            Lab.Must(day, Day.Seat(0, 2));
            Lab.Run(day, d => d.Parties[0].State == PartyState.Escorted && d.BusyTicks == 0);
            day.Step();
            day.Step();
            Assert.That(day.Path.Count, Is.GreaterThan(0), "席へ歩いている");
            Assert.That(day.Cancel(day.Tasks[0].Id), Is.EqualTo(Refusal.TaskLocked), "連れ出した後の案内は取り消せない");
            Lab.Drain(day);
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Browsing));

            // 歩き始めただけの作業は取り消せ、給仕は向かっていた節点で止まる
            var seat = Lab.Must(day, Day.Seat(1, 3)).TaskId;
            day.Step();
            day.Step();
            Assert.That(day.Path.Count, Is.GreaterThan(0));
            Assert.That(day.Cancel(seat), Is.EqualTo(Refusal.None));
            Assert.That(day.Parties[1].State, Is.EqualTo(PartyState.Queued));
            Lab.Run(day, d => d.Path.Count == 0);
            Assert.That(day.WaiterPosition, Is.EqualTo(day.Layout.Nodes[day.WaiterNode]), "節点で止まる");
        }

        [Test]
        public void TurnedAwayWhenQueueIsFull()
        {
            var c = Lab.Fast();
            c.QueueCapacity = 2;
            var arrivals = Enumerable.Range(0, 4).Select(i => new Arrival(i, CustomerKind.Student, 1)).ToArray();
            var day = Day.Scripted(c, arrivals);
            for (var i = 0; i < 4; i++) { day.Step(); }
            Assert.That(day.Parties.Count, Is.EqualTo(2));
            Assert.That(day.TurnedAway, Is.EqualTo(2));
            Lab.AssertInvariants(day);
        }

        // ---- 閉店と売上の確定 ----

        [Test]
        public void SalesAreFinalAfterTheDayCloses()
        {
            var day = Day.Create(Lab.Fast(), 3);
            Lab.Run(day, d =>
            {
                Lab.Greedy(d);
                return d.IsClosed;
            });
            Assert.That(day.Tick, Is.GreaterThanOrEqualTo(day.OpenTicks));
            Assert.That(day.InsideCount, Is.EqualTo(0));
            Assert.That(day.Tasks, Is.Empty);
            Assert.That(day.Sales, Is.GreaterThan(0));
            var sales = day.Sales;
            var hash = day.StateHash();
            Assert.That(day.Reserve(day.ForTable(0)).Refusal, Is.EqualTo(Refusal.Closed));
            Assert.That(day.Reserve(Day.Seat(0, 0)).Refusal, Is.EqualTo(Refusal.Closed));
            Assert.That(day.Cancel(1), Is.EqualTo(Refusal.Closed));
            for (var i = 0; i < 100; i++) { day.Step(); }
            Assert.That(day.Sales, Is.EqualTo(sales));
            Assert.That(day.StateHash(), Is.EqualTo(hash));
            Assert.That(day.Events, Is.Empty);
        }

        [Test]
        public void PartiesStillInsideAtTheLimitLeaveWithoutPaying()
        {
            var c = Lab.Fast();
            c.OpenTicks = 100;
            c.OvertimeTicks = 50;
            foreach (var t in c.Types) { t.GraceTicks = 1000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(10, CustomerKind.Student, 1) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.Must(day, Day.Seat(0, 3));
            Lab.Run(day, d => d.IsClosed);
            Assert.That(day.Tick, Is.EqualTo(150));
            Assert.That(day.ClosedOutCount, Is.EqualTo(2));
            Assert.That(day.Sales, Is.EqualTo(0));
            Assert.That(day.Events.Count(e => e.Kind == DayEventKind.LeftAtClose), Is.EqualTo(2));
            Lab.AssertInvariants(day);
        }

        [Test]
        public void DayClosesOnlyAfterOpeningHoursAndWhenEmpty()
        {
            var c = Lab.Fast();
            c.OpenTicks = 100;
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2) });
            Lab.Run(day, d =>
            {
                Lab.Greedy(d);
                return d.Parties.Count > 0 && d.Parties[0].State == PartyState.Paid;
            });
            Assert.That(day.Tick, Is.GreaterThan(100), "最後の客が払ったのは営業時間の後");
            Assert.That(day.IsClosed, Is.True, "閉店後で、店に誰もいない");

            var empty = Day.Scripted(c, System.Array.Empty<Arrival>());
            for (var i = 0; i < 99; i++) { empty.Step(); }
            Assert.That(empty.IsClosed, Is.False);
            empty.Step();
            Assert.That(empty.IsClosed, Is.True);
        }

        // ---- 混雑・通しの不変条件・再現性 ----

        [Test]
        public void RushHourCreatesAQueueWithDefaultSettings([Range(1, 20)] int seed)
        {
            var day = Day.Create(new DinerConfig(), seed);
            var maxQueue = 0;
            var queueDrops = 0;
            while (!day.IsClosed)
            {
                Lab.Greedy(day);
                day.Step();
                maxQueue = System.Math.Max(maxQueue, day.Queue.Count);
                queueDrops += day.Events.Count(e => e.Kind == DayEventKind.SatisfactionDropped && day.Parties[e.Party].State == PartyState.Queued);
            }

            Assert.That(maxQueue, Is.GreaterThanOrEqualTo(2), "昼の山に行列ができる");
            Assert.That(queueDrops, Is.GreaterThan(0), "行列で待って満足度が下がる組が出る");
        }

        [Test]
        public void RandomPlayKeepsInvariantsEveryTick([Range(1, 10)] int seed)
        {
            var day = Day.Create(new DinerConfig(), seed);
            var rng = new RandomSeries(seed);
            while (!day.IsClosed)
            {
                Lab.Random(day, rng);
                day.Step();
                Lab.AssertInvariants(day);
            }
        }

        [Test]
        public void SameSeedAndCommandsGiveTheSameHashAndCloneContinuesIdentically()
        {
            uint Run(int seed, int cloneAt, out uint clonedFinal)
            {
                var day = Day.Create(new DinerConfig(), seed);
                var rng = new RandomSeries(seed * 7);
                Day? clone = null;
                RandomSeries? cloneRng = null;
                while (!day.IsClosed)
                {
                    if (day.Tick == cloneAt)
                    {
                        clone = day.Clone();
                        cloneRng = rng.Clone();
                        Assert.That(clone.StateHash(), Is.EqualTo(day.StateHash()));
                    }

                    Lab.Random(day, rng);
                    day.Step();
                }

                while (!clone!.IsClosed)
                {
                    Lab.Random(clone, cloneRng!);
                    clone.Step();
                }

                clonedFinal = clone.StateHash();
                return day.StateHash();
            }

            var a = Run(5, 3000, out var ac);
            var b = Run(5, 6000, out var bc);
            Assert.That(b, Is.EqualTo(a));
            Assert.That(ac, Is.EqualTo(a));
            Assert.That(bc, Is.EqualTo(a));
            Assert.That(Run(6, 3000, out _), Is.Not.EqualTo(a), "シードで変わる");
        }

        [Test]
        public void GreedyRunFinalHashIsFixedOnMonoAndDotNet()
        {
            var day = Day.Create(new DinerConfig(), 42);
            while (!day.IsClosed)
            {
                Lab.Greedy(day);
                day.Step();
            }

            TestContext.WriteLine($"売上 {day.Sales}・払った {day.PaidCount}・怒った {day.AngryCount}・入れなかった {day.TurnedAway}・Tick {day.Tick}・ハッシュ 0x{day.StateHash():X8}");
            Assert.That(day.StateHash(), Is.EqualTo(0x1099B34Au));
        }

        [Test]
        public void HashDistinguishesStatesThatDivergeLater()
        {
            var a = Lab.One(Lab.Fast());
            a.Step();
            var b = a.Clone();
            Lab.Must(b, Day.Seat(0, 3));
            Assert.That(b.StateHash(), Is.Not.EqualTo(a.StateHash()), "予約の有無");
            var c = a.Clone();
            Lab.Must(c, Day.Seat(0, 4));
            Assert.That(c.StateHash(), Is.Not.EqualTo(b.StateHash()), "予約した席");
        }
    }
}
