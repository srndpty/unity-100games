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
            var reserved = new System.Collections.Generic.HashSet<int>();
            var ended = new System.Collections.Generic.Dictionary<int, DayEventKind>();
            var left = new System.Collections.Generic.HashSet<int>();
            void Read()
            {
                foreach (var e in day.Events)
                {
                    if (e.Party >= 0) { Assert.That(left, Has.No.Member(e.Party), $"帰った組 {e.Party} を指す {e}"); }
                    switch (e.Kind)
                    {
                        case DayEventKind.TaskReserved:
                            Assert.That(reserved.Add(e.Task), Is.True);
                            break;
                        case DayEventKind.TaskDone:
                        case DayEventKind.TaskCanceled:
                        case DayEventKind.TaskExpired:
                            Assert.That(reserved, Has.Member(e.Task));
                            Assert.That(ended.ContainsKey(e.Task), Is.False, $"作業 {e.Task} の終わりは 1 回（{e.Kind}）");
                            ended[e.Task] = e.Kind;
                            break;
                        case DayEventKind.LeftAngry:
                        case DayEventKind.LeftAtClose:
                            left.Add(e.Party);
                            break;
                        default:
                            break;
                    }
                }
            }

            while (!day.IsClosed)
            {
                Lab.Random(day, rng);
                Read();
                day.Step();
                Lab.AssertInvariants(day);
            }

            Read();
            Assert.That(ended.Keys, Is.EquivalentTo(reserved), "予約した作業は全て、済んだ・取り消した・失効したのどれか 1 つで終わる");
            Assert.That(ended.Values.Count(k => k == DayEventKind.TaskExpired), Is.GreaterThan(0));
        }

        [Test]
        public void TasksOfALeavingPartyExpireBeforeTheLeaveEvent()
        {
            // 組 0 は遠い席 2、組 1 は席 3。給仕が席 3 から席 2 へ注文を取りに歩く間に組 0 が帰る
            var c = Lab.Fast();
            foreach (var t in c.Types) { t.GraceTicks = 30000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Couple, 2) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.Must(day, Day.Seat(0, 2));
            Lab.Must(day, Day.Seat(1, 3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingOrder && d.Tasks.Count == 0 && d.BusyTicks == 0);
            var task = Lab.Must(day, day.ForTable(2)).TaskId;
            Lab.Provoke(day, 0);
            day.Step();
            var events = day.Events.ToList();
            var expired = events.FindIndex(e => e.Kind == DayEventKind.TaskExpired && e.Task == task);
            var leftAt = events.FindIndex(e => e.Kind == DayEventKind.LeftAngry);
            Assert.That(expired, Is.GreaterThanOrEqualTo(0), "帰った組の作業も失効の出来事を出す");
            Assert.That(events[expired].Refusal, Is.EqualTo(Refusal.PartyLeft));
            Assert.That(expired, Is.LessThan(leftAt), "帰った出来事より前");
            Assert.That(day.Tasks, Is.Empty);
        }

        [Test]
        public void ClosingWhileCarryingDishesEmptiesTheHand()
        {
            // 閉店後に組 0 が払って席 3 が片付け待ち、組 1 は会計待ち。食器を運んでいる間に組 1 が怒って帰り、1 日が終わる
            var c = Lab.Fast();
            foreach (var t in c.Types) { t.GraceTicks = 30000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Couple, 2) });
            Lab.SeatAndWaitOrder(day, 3, 0);
            Lab.SeatAndWaitOrder(day, 4, 1);
            Lab.Must(day, day.ForTable(3));
            Lab.Must(day, day.ForTable(4));
            Lab.Run(day, d => d.Parties[0].Dish == DishState.OnPass && d.Parties[1].Dish == DishState.OnPass);
            Lab.Must(day, day.ForPass(day.PassSlotOf(0)));
            Lab.Must(day, day.ForPass(day.PassSlotOf(1)));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck && d.Parties[1].State == PartyState.WaitingCheck && d.IsAfterHours);
            Lab.Must(day, day.ForTable(3));
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Hand == HandKind.Dishes);
            Assert.That(day.HandTable, Is.EqualTo(3));
            Lab.Provoke(day, 1);
            day.Step();
            Assert.That(day.IsClosed, Is.True);
            Assert.That((day.Hand, day.HandParty, day.HandTable), Is.EqualTo((HandKind.None, -1, -1)));
            Assert.That(day.Events.Any(e => e.Kind == DayEventKind.TaskExpired && e.Refusal == Refusal.Closed), Is.True, "運んでいた片付けは閉店で失効");
            Lab.AssertInvariants(day);
        }

        [Test]
        public void CancelingTheLastTaskStopsTheWaiterAtTheNextNode([Values(false, true)] bool onNode, [Values(false, true)] bool byLeaving)
        {
            // 組 0 は席 2（節点 6）、組 1 は席 3（節点 2）。給仕は節点 2 から節点 6 へ注文を取りに歩く（2 → 3 → 4 → 5 → 6）
            var c = Lab.Fast();
            c.WaiterSpeed = 16;
            foreach (var t in c.Types) { t.GraceTicks = 30000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Couple, 2) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.Must(day, Day.Seat(0, 2));
            Lab.Must(day, Day.Seat(1, 3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingOrder && d.Tasks.Count == 0 && d.BusyTicks == 0);
            Assert.That(day.WaiterNode, Is.EqualTo(2));
            var task = Lab.Must(day, day.ForTable(2)).TaskId;

            // 節点 3 を過ぎて 4 へ向かう辺の途中（または節点 3 に着いた Tick）で、最後の作業が無くなる
            var node3 = day.Layout.Nodes[3];
            if (onNode) { Lab.Run(day, d => d.WaiterPosition == node3); }
            else { Lab.Run(day, d => d.WaiterNode == 3 && d.WaiterPosition != node3); }
            Assert.That(day.Path[0], Is.EqualTo(4));
            var at = day.WaiterPosition;
            if (byLeaving)
            {
                Lab.Provoke(day, 0);
                day.Step();
                Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
            }
            else
            {
                Assert.That(day.Cancel(task), Is.EqualTo(Refusal.None));
            }

            Assert.That(day.Tasks, Is.Empty);

            // 怒って帰る Tick は、給仕が動いた後に作業が消える（その Tick の移動は作業があったときのまま）
            var stop = byLeaving ? (day.WaiterPosition == day.Layout.Nodes[day.WaiterNode] ? day.WaiterNode : day.Path[0]) : onNode ? 3 : 4;
            if (byLeaving) { Assert.That(stop, Is.EqualTo(4)); }
            Lab.Run(day, d => d.Path.Count == 0);
            for (var i = 0; i < 100; i++) { day.Step(); }
            Assert.That(day.WaiterNode, Is.EqualTo(stop), "向かっていた次の節点（節点の上ならその場）で止まる");
            Assert.That(day.WaiterPosition, Is.EqualTo(day.Layout.Nodes[stop]));
            Assert.That(DinerLayout.Manhattan(at, day.WaiterPosition), Is.LessThanOrEqualTo(DinerLayout.Manhattan(node3, day.Layout.Nodes[4])), "取り消した後に歩くのは 1 辺まで");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ANewTaskAfterCancelingRoutesFromTheNextNode(bool onNode)
        {
            var c = Lab.Fast();
            c.WaiterSpeed = 16;
            foreach (var t in c.Types) { t.GraceTicks = 30000; }
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(0, CustomerKind.Couple, 2) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.Must(day, Day.Seat(0, 2));
            Lab.Must(day, Day.Seat(1, 3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingOrder && d.Parties[1].State == PartyState.WaitingOrder && d.Tasks.Count == 0 && d.BusyTicks == 0);
            var task = Lab.Must(day, day.ForTable(2)).TaskId;
            var node3 = day.Layout.Nodes[3];
            Lab.Run(day, d => d.WaiterNode == 3 && (d.WaiterPosition == node3) == onNode);
            Assert.That(day.Cancel(task), Is.EqualTo(Refusal.None));

            // 戻って席 3（節点 2）の注文を取る：辺の途中なら向かっていた節点 4 を経てから引き返し、節点 3 の上なら節点 3 から引き直す
            Lab.Must(day, day.ForTable(3));
            day.Step();
            if (onNode)
            {
                Assert.That(day.Path, Has.No.Member(4), "節点 4 を経ない");
                Assert.That(day.Path.Count, Is.EqualTo(day.Layout.Route(3, 2).Count) | Is.EqualTo(day.Layout.Route(3, 2).Count - 1), "節点 3 からの最短経路");
            }
            else
            {
                Assert.That(day.Path.First(), Is.EqualTo(4));
            }

            Assert.That(day.Path.Last(), Is.EqualTo(2));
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
            Assert.That(day.StateHash(), Is.EqualTo(0xA9563593u));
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

        [Test]
        public void HashDistinguishesArrivalsKindsSizesAndRules()
        {
            uint Hash(DinerConfig config, params Arrival[] arrivals)
            {
                var day = Day.Scripted(config, arrivals);
                var before = day.StateHash();
                day.Step();
                return before ^ (day.StateHash() * 31);
            }

            var c = Lab.Fast();
            var basis = Hash(c, new Arrival(0, CustomerKind.Student, 1), new Arrival(100, CustomerKind.Couple, 2));
            Assert.That(Hash(c, new Arrival(0, CustomerKind.Worker, 1), new Arrival(100, CustomerKind.Couple, 2)), Is.Not.EqualTo(basis), "客のタイプだけが違う");
            Assert.That(Hash(c, new Arrival(0, CustomerKind.Student, 2), new Arrival(100, CustomerKind.Couple, 2)), Is.Not.EqualTo(basis), "人数だけが違う");
            Assert.That(Hash(c, new Arrival(0, CustomerKind.Student, 1), new Arrival(200, CustomerKind.Couple, 2)), Is.Not.EqualTo(basis), "まだ来ていない組の時刻だけが違う");
            Assert.That(Hash(c, new Arrival(0, CustomerKind.Student, 1), new Arrival(100, CustomerKind.Family, 4)), Is.Not.EqualTo(basis), "まだ来ていない組のタイプと人数だけが違う");

            void Rule(string name, System.Action<DinerConfig> change)
            {
                var d = Lab.Fast();
                change(d);
                Assert.That(Hash(d, new Arrival(0, CustomerKind.Student, 1), new Arrival(100, CustomerKind.Couple, 2)), Is.Not.EqualTo(basis), name);
            }

            Rule("閉店の上限", d => d.OvertimeTicks++);
            Rule("行列の上限", d => d.QueueCapacity--);
            Rule("予約の列の上限", d => d.TaskCapacity--);
            Rule("料理口の枠", d => d.PassCapacity--);
            Rule("目標", d => d.TargetSales++);
            Rule("星 3", d => d.ThreeStarSales++);
            Rule("人数の上限", d => d.Type(CustomerKind.Family).MaxSize--);
        }
    }
}
