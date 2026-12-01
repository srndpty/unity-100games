using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有テスト：未精算の消去・二重配膳の防止・待ち時間超過で満足度変化。</summary>
    public sealed class SubjectTests
    {
        // ---- 退店客の未精算イベントを消去 ----

        /// <summary>怒らせる場面ごとの準備。準備の後、組 0 は待ち状態にいる。</summary>
        public enum Scene
        {
            QueuedWithSeatReserved,
            WaitingOrderWithTakeReserved,
            TicketInLine,
            Cooking,
            OnPass,
            OnPassWithServeReserved,
            Carried,
            WaitingCheckWithCheckoutReserved,
        }

        [Test]
        public void AngryLeaveErasesEverythingTiedToTheParty([Values] Scene scene)
        {
            var c = Lab.Fast();
            foreach (var t in c.Types) { t.GraceTicks = 1000; }
            if (scene == Scene.Cooking) { c.Types[(int)CustomerKind.Couple].CookTicks = 400; }
            if (scene == Scene.TicketInLine) { c.Types[(int)CustomerKind.Student].CookTicks = 400; }

            // 組 1 は給仕を先に動かす相手。組 0 の作業は組 1 の案内の後ろに予約するので、怒るまで実行されない。
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(1, CustomerKind.Student, 1) });
            Lab.Run(day, d => d.Parties.Count == 2);
            switch (scene)
            {
                case Scene.QueuedWithSeatReserved:
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Must(day, Day.Seat(0, 3));
                    break;
                case Scene.WaitingOrderWithTakeReserved:
                    Lab.SeatAndWaitOrder(day);
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Must(day, day.ForTable(3));
                    break;
                case Scene.TicketInLine:
                    // 組 1 の注文票を先に出し、組 0 の注文票を後ろに並ばせる
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Run(day, d => d.Parties[1].State == PartyState.WaitingOrder);
                    Lab.Must(day, day.ForTable(5));
                    Lab.Must(day, Day.Seat(0, 3));
                    Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingOrder);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Run(day, d => d.Tickets.Contains(0));
                    Assert.That(day.Cooking, Is.EqualTo(1));
                    break;
                case Scene.Cooking:
                    Lab.SeatAndWaitOrder(day);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Run(day, d => d.Parties[1].State == PartyState.WaitingOrder);
                    Lab.Must(day, day.ForTable(5));
                    Lab.Run(day, d => d.Cooking == 0 && d.Tickets.Contains(1));
                    break;
                case Scene.OnPass:
                    Lab.OrderAndCook(day);
                    break;
                case Scene.OnPassWithServeReserved:
                    Lab.OrderAndCook(day);
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Must(day, day.ForTable(3));
                    break;
                case Scene.Carried:
                    Lab.OrderAndCook(day);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Run(day, d => d.Hand == HandKind.Dish);
                    break;
                case Scene.WaitingCheckWithCheckoutReserved:
                    Lab.OrderAndCook(day);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck);
                    Lab.Must(day, Day.Seat(1, 5));
                    Lab.Must(day, day.ForTable(3));
                    break;
            }

            Assert.That(day.Parties[0].IsWaiting, Is.True, scene.ToString());
            var sales = day.Sales;
            Lab.Provoke(day, 0);
            day.Step();
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
            Assert.That(day.Events.Any(e => e.Kind == DayEventKind.LeftAngry && e.Party == 0));

            // 同じ Tick に結び付いた物が全て消える
            Assert.That(day.Queue, Has.No.Member(0));
            Assert.That(day.Tickets, Has.No.Member(0));
            Assert.That(day.Cooking, Is.Not.EqualTo(0));
            Assert.That(Enumerable.Range(0, day.PassCount).Select(day.PassAt), Has.No.Member(0));
            Assert.That(day.Hand == HandKind.Dish && day.HandParty == 0, Is.False);
            Assert.That(day.Tasks.Where(t => t.Party == 0), Is.Empty);
            Assert.That(day.Sales, Is.EqualTo(sales), "帳簿に載らない");
            Assert.That(day.Parties[0].Payment, Is.EqualTo(0));
            if (day.Parties[0].Table >= 0) { Assert.That(day.TableStateOf(day.Parties[0].Table), Is.EqualTo(TableState.Dirty)); }
            Lab.AssertInvariants(day);

            // 以後、組 0 を指す出来事は出ない。料理人は次の注文票へ進む。
            for (var i = 0; i < 3000 && !day.IsClosed; i++)
            {
                Lab.Greedy(day);
                day.Step();
                Assert.That(day.Events.Where(e => e.Party == 0), Is.Empty, $"Tick {day.Tick}");
                Lab.AssertInvariants(day);
            }

            Assert.That(day.Parties[1].State, Is.EqualTo(PartyState.Paid), "残った組は最後まで対応できる");
        }

        [Test]
        public void ChefMovesToNextTicketWhenCookingPartyLeaves()
        {
            var c = Lab.Fast();
            c.Types[(int)CustomerKind.Couple].CookTicks = 400;
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(1, CustomerKind.Student, 1) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.SeatAndWaitOrder(day);
            Lab.Must(day, day.ForTable(3));
            Lab.Must(day, Day.Seat(1, 5));
            Lab.Run(day, d => d.Parties[1].State == PartyState.WaitingOrder);
            Lab.Must(day, day.ForTable(5));
            Lab.Run(day, d => d.Cooking == 0 && d.Tickets.Contains(1));
            Lab.Provoke(day, 0);
            day.Step();
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
            day.Step();
            Assert.That(day.Cooking, Is.EqualTo(1), "次の Tick に次の注文票を作り始める");
        }

        [Test]
        public void ReservationsAfterTheLeaverStayValidOrExpire()
        {
            // 会計 → 片付け → 案内の予約の途中で、会計の組が怒って帰る。片付けと案内は成り立つので残る。
            var c = Lab.Fast();
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(1, CustomerKind.Student, 1) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.OrderAndCook(day);
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck);
            Lab.Must(day, Day.Seat(1, 5));
            var checkout = Lab.Must(day, day.ForTable(3)).TaskId;
            var clear = Lab.Must(day, day.ForTable(3)).TaskId;
            Assert.That(day.Tasks.Last().Kind, Is.EqualTo(TaskKind.Clear), "会計を予約した席の次のクリックは片付け");
            Assert.That(day.Reserve(Day.Seat(1, 3)).Accepted, Is.False, "組 1 の案内は予約済み");
            Lab.Provoke(day, 0);
            day.Step();
            var ids = day.Tasks.Select(t => t.Id).ToList();
            Assert.That(ids, Has.No.Member(checkout));
            Assert.That(ids, Has.Member(clear), "席は片付けが要るので片付けは残る");
        }

        // ---- 同じ注文を二重配膳しない ----

        [Test]
        public void SecondServeReservationIsRefusedWithoutChangingState()
        {
            var day = Lab.One(Lab.Fast());
            Lab.OrderAndCook(day);
            var slot = day.PassSlotOf(0);
            Lab.Must(day, day.ForPass(slot));
            var hash = day.StateHash();
            var tasks = day.Tasks.Count;
            Assert.That(day.Reserve(day.ForPass(slot)).Refusal, Is.EqualTo(Refusal.AlreadyReserved), "料理口から");
            Assert.That(day.Reserve(new TaskRequest(TaskKind.Serve, 0, 3)).Refusal, Is.EqualTo(Refusal.AlreadyReserved), "席から");
            Assert.That(day.ForTable(3).Kind, Is.EqualTo(TaskKind.Serve), "席のクリックも配膳（予約済み）");
            Assert.That(day.Reserve(day.ForTable(3)).Refusal, Is.EqualTo(Refusal.AlreadyReserved));
            Assert.That(day.StateHash(), Is.EqualTo(hash));
            Assert.That(day.Tasks.Count, Is.EqualTo(tasks));
        }

        [Test]
        public void ServedOrderCannotBeServedAgain()
        {
            var day = Lab.One(Lab.Fast());
            Lab.OrderAndCook(day);
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.Eating);
            var hash = day.StateHash();
            Assert.That(day.Reserve(new TaskRequest(TaskKind.Serve, 0, 3)).Refusal, Is.EqualTo(Refusal.NotWaitingFood));
            Assert.That(day.ForTable(3).Kind, Is.Not.EqualTo(TaskKind.Serve));
            Assert.That(day.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void DishCannotBeServedToAnotherTable()
        {
            var c = Lab.Fast();
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 2), new Arrival(1, CustomerKind.Couple, 2) });
            Lab.Run(day, d => d.Parties.Count == 2);
            Lab.Must(day, Day.Seat(1, 4));
            Lab.OrderAndCook(day);
            Lab.Run(day, d => d.Parties[1].State == PartyState.WaitingOrder);
            Assert.That(day.Reserve(new TaskRequest(TaskKind.Serve, 0, 4)).Refusal, Is.EqualTo(Refusal.NotWaitingFood), "組 0 の料理を席 4 へ");
            Lab.Must(day, day.ForTable(4));
            Lab.Run(day, d => d.Parties[1].State == PartyState.WaitingFood);
            Assert.That(day.Parties[1].Dish, Is.Not.EqualTo(DishState.OnPass));
            Assert.That(day.Reserve(new TaskRequest(TaskKind.Serve, 1, 4)).Refusal, Is.EqualTo(Refusal.NotReady), "まだできていない料理");
            Assert.That(day.ForTable(4).Kind, Is.EqualTo(TaskKind.Serve));
        }

        [Test]
        public void ServeExpiresWhenThePartyIsAlreadyServed()
        {
            // 実行時の再確認：予約の後に状態を直接変える手段はないので、列の整合が保たれることを乱択で確かめる（下の通し）。
            // ここでは同じ Tick の重複クリックが 2 件にならないことを確かめる。
            var day = Lab.One(Lab.Fast());
            Lab.OrderAndCook(day);
            var first = day.Reserve(day.ForTable(3));
            var second = day.Reserve(day.ForTable(3));
            Assert.That(first.Accepted, Is.True);
            Assert.That(second.Accepted, Is.False);
            Assert.That(day.Tasks.Count(t => t.Kind == TaskKind.Serve), Is.EqualTo(1));
        }

        [Test]
        public void RandomPlayServesAndPaysEachPartyAtMostOnce([Range(1, 12)] int seed)
        {
            var day = Day.Create(Lab.Fast(), seed);
            var rng = new IntGeometry.RandomSeries(seed * 31);
            var served = new Dictionary<int, int>();
            var paid = new Dictionary<int, int>();
            while (!day.IsClosed)
            {
                Lab.Random(day, rng);
                day.Step();
                foreach (var e in day.Events)
                {
                    if (e.Kind == DayEventKind.Served) { served[e.Party] = served.TryGetValue(e.Party, out var n) ? n + 1 : 1; }
                    if (e.Kind == DayEventKind.Paid) { paid[e.Party] = paid.TryGetValue(e.Party, out var n) ? n + 1 : 1; }
                }

                Lab.AssertInvariants(day);
            }

            Assert.That(served.Values, Is.All.EqualTo(1));
            Assert.That(paid.Values, Is.All.EqualTo(1));
            Assert.That(paid.Count, Is.EqualTo(day.PaidCount));
        }

        // ---- 待ち時間超過で満足度変化 ----

        [Test]
        public void SatisfactionDropsOnlyAfterGraceInEveryWaitingState([Values(PartyState.Queued, PartyState.WaitingOrder, PartyState.WaitingFood, PartyState.WaitingCheck)] PartyState state)
        {
            var c = Lab.Fast();
            var type = c.Types[(int)CustomerKind.Couple];
            type.GraceTicks = 50;
            type.DrainIntervalTicks = 3;
            type.CookTicks = state == PartyState.WaitingFood ? 1000 : 10; // 料理待ちを長くする
            var day = Lab.One(c);
            switch (state)
            {
                case PartyState.Queued: day.Step(); break;
                case PartyState.WaitingOrder: Lab.SeatAndWaitOrder(day); break;
                case PartyState.WaitingFood:
                    Lab.SeatAndWaitOrder(day);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingFood);
                    break;
                case PartyState.WaitingCheck:
                    Lab.OrderAndCook(day);
                    Lab.Must(day, day.ForTable(3));
                    Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingCheck);
                    break;
            }

            var p = day.Parties[0];
            Assert.That(p.State, Is.EqualTo(state));
            var start = p.Satisfaction;
            Lab.Drain(day);
            Lab.Run(day, d => d.Parties[0].WaitedTicks == 50);
            Assert.That(p.Satisfaction, Is.EqualTo(start), "猶予ちょうどでは下がらない");
            day.Step();
            Assert.That(p.WaitedTicks, Is.EqualTo(51));
            Assert.That(p.Satisfaction, Is.EqualTo(start - 1), "1 Tick 超えで下がる");
            Assert.That(day.Events.Any(e => e.Kind == DayEventKind.SatisfactionDropped && e.Party == 0));
            day.Step();
            day.Step();
            Assert.That(p.Satisfaction, Is.EqualTo(start - 1), "間隔の間は変わらない");
            day.Step();
            Assert.That(p.Satisfaction, Is.EqualTo(start - 2));
        }

        [Test]
        public void BrowsingAndEatingDoNotDrainAndWaitResetsPerState()
        {
            var c = Lab.Fast();
            var type = c.Types[(int)CustomerKind.Couple];
            type.GraceTicks = 300;
            type.DrainIntervalTicks = 1;
            type.BrowseTicks = 200;
            type.EatTicks = 200;
            var day = Lab.One(c);
            day.Step();
            Lab.Must(day, Day.Seat(0, 3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.Browsing);
            var before = day.Parties[0].Satisfaction;
            for (var i = 0; i < 150; i++) { day.Step(); }
            Assert.That(day.Parties[0].Satisfaction, Is.EqualTo(before), "検討中は変わらない");
            Lab.Run(day, d => d.Parties[0].State == PartyState.WaitingOrder);
            Assert.That(day.Parties[0].WaitedTicks, Is.EqualTo(0), "待ち状態ごとに数え直す");
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].Dish == DishState.OnPass);
            Lab.Must(day, day.ForTable(3));
            Lab.Run(day, d => d.Parties[0].State == PartyState.Eating);
            before = day.Parties[0].Satisfaction;
            for (var i = 0; i < 150; i++) { day.Step(); }
            Assert.That(day.Parties[0].Satisfaction, Is.EqualTo(before), "食事中は変わらない");
        }

        [Test]
        public void ImpatientTypeDrainsFasterThanPatientType()
        {
            var c = new DinerConfig();
            var day = Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Worker, 1), new Arrival(0, CustomerKind.Family, 4) });
            for (var i = 0; i < 20 * DinerConfig.TickRate; i++) { day.Step(); }
            Assert.That(day.Parties[0].Satisfaction, Is.LessThan(day.Parties[1].Satisfaction));
        }

        [Test]
        public void PartyLeavesOnTheTickSatisfactionReachesZero()
        {
            var c = Lab.Fast();
            var type = c.Types[(int)CustomerKind.Couple];
            type.GraceTicks = 0;
            type.DrainIntervalTicks = 1;
            var day = Lab.One(c);
            for (var i = 0; i < 99; i++) { day.Step(); }
            Assert.That(day.Parties[0].Satisfaction, Is.EqualTo(1));
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Queued));
            day.Step();
            Assert.That(day.Parties[0].Satisfaction, Is.EqualTo(0));
            Assert.That(day.Parties[0].State, Is.EqualTo(PartyState.Angry));
        }

        [Test]
        public void TipIsProportionalToSatisfaction()
        {
            var c = Lab.Fast();
            var type = c.Types[(int)CustomerKind.Couple];
            type.Price = 25;
            type.TipPercent = 20;
            var day = Lab.One(c);
            day.Step();
            Assert.That(day.PaymentOf(0), Is.EqualTo(50 + 10), "満足度 100：代金 50 ＋ チップ 10");

            // 満足度 99 では 50 × 20 × 99 / 10000 = 9.9 → 9
            type.GraceTicks = 0;
            type.DrainIntervalTicks = 600;
            day = Lab.One(c);
            day.Step();
            day.Step();
            Assert.That(day.Parties[0].Satisfaction, Is.EqualTo(99));
            Assert.That(day.PaymentOf(0), Is.EqualTo(59));
        }
    }
}
