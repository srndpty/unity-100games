using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具。</summary>
    internal static class Lab
    {
        /// <summary>短い営業と、速い給仕・短い手間の設定（場面を早く進めるため）。</summary>
        public static DinerConfig Fast()
        {
            var c = new DinerConfig
            {
                OpenTicks = 600,
                OvertimeTicks = 6000,
                WaiterSpeed = 64,
                ActionTicks = 2,
            };
            foreach (var t in c.Types)
            {
                t.GraceTicks = 100;
                t.DrainIntervalTicks = 2;
                t.BrowseTicks = 10;
                t.EatTicks = 10;
                t.CookTicks = 10;
            }

            return c;
        }

        public static Day One(DinerConfig config, CustomerKind kind = CustomerKind.Couple, int size = 2) =>
            Day.Scripted(config, new[] { new Arrival(0, kind, size) });

        public static void Run(Day day, Func<Day, bool> until, int max = 20000)
        {
            for (var i = 0; i < max; i++)
            {
                if (until(day)) { return; }
                day.Step();
            }

            Assert.Fail($"{max} Tick で条件に届きませんでした（Tick {day.Tick}）。");
        }

        /// <summary>組 <paramref name="party"/> を次の Tick に怒らせる（満足度 1、待ち時間を猶予ちょうどにする）。待ち状態でなければ失敗。</summary>
        public static void Provoke(Day day, int party)
        {
            var p = day.Parties[party];
            Assert.That(p.IsWaiting, Is.True, $"組 {party} は待ち状態ではありません（{p.State}）");
            p.Satisfaction = 1;
            p.WaitedTicks = day.TypeOf(p.Kind).GraceTicks;
        }

        /// <summary>作業の列が空になるまで進める。</summary>
        public static void Drain(Day day) => Run(day, d => d.Tasks.Count == 0 && d.BusyTicks == 0);

        public static Reservation Must(Day day, TaskRequest r)
        {
            var res = day.Reserve(r);
            Assert.That(res.Refusal, Is.EqualTo(Refusal.None), r.ToString());
            return res;
        }

        /// <summary>組 0 を席 <paramref name="table"/> に座らせ、注文待ちまで進める。</summary>
        public static void SeatAndWaitOrder(Day day, int table = 3, int party = 0)
        {
            Run(day, d => d.Parties.Count > party);
            Must(day, Day.Seat(party, table));
            Run(day, d => d.Parties[party].State == PartyState.WaitingOrder);
        }

        /// <summary>注文を取り、料理が料理口に出るまで進める。</summary>
        public static void OrderAndCook(Day day, int table = 3, int party = 0)
        {
            SeatAndWaitOrder(day, table, party);
            Must(day, day.ForTable(table));
            Run(day, d => d.Parties[party].Dish == DishState.OnPass);
        }

        /// <summary>
        /// 素朴な給仕役：会計 → 配膳 → 注文 → 片付け → 案内の順に、列に空きがあれば 1 つ予約する。
        /// 案内は行列の先頭から、入る席の小さい順に。
        /// </summary>
        public static void Greedy(Day day)
        {
            if (day.IsClosed || day.Tasks.Count >= day.TaskCapacity) { return; }
            foreach (var kind in new[] { TaskKind.Checkout, TaskKind.Serve, TaskKind.TakeOrder, TaskKind.Clear })
            {
                for (var t = 0; t < day.Layout.Tables.Count; t++)
                {
                    var r = day.ForTable(t);
                    if (r.Kind == kind && day.Reserve(r).Accepted) { return; }
                }
            }

            foreach (var party in day.Queue)
            {
                var order = new List<int>();
                for (var t = 0; t < day.Layout.Tables.Count; t++) { order.Add(t); }
                order.Sort((a, b) => day.Layout.Tables[a].Seats.CompareTo(day.Layout.Tables[b].Seats));
                foreach (var t in order)
                {
                    if (day.Reserve(Day.Seat(party, t)).Accepted) { return; }
                }
            }
        }

        /// <summary>乱択の給仕役：候補の依頼（席・料理口・案内・取り消し）から 1 つを選んで送る。拒否されてもよい。</summary>
        public static void Random(Day day, RandomSeries rng)
        {
            if (!rng.Chance(20)) { return; }
            var tables = day.Layout.Tables.Count;
            switch (rng.Next(5))
            {
                case 0: day.Reserve(day.ForTable(rng.Next(tables))); break;
                case 1: day.Reserve(day.ForPass(rng.Next(day.PassCount))); break;
                case 2:
                    if (day.Queue.Count > 0) { day.Reserve(Day.Seat(day.Queue[rng.Next(day.Queue.Count)], rng.Next(tables))); }
                    break;
                case 3:
                    if (rng.Chance(30) && day.Tasks.Count > 0) { day.Cancel(day.Tasks[rng.Next(day.Tasks.Count)].Id); }
                    break;
                default: Greedy(day); break;
            }
        }

        /// <summary>毎 Tick 成り立つべき不変条件。</summary>
        public static void AssertInvariants(Day day)
        {
            long paid = 0;
            foreach (var p in day.Parties)
            {
                if (p.State == PartyState.Paid) { paid += p.Payment; } else { Assert.That(p.Payment, Is.EqualTo(0)); }
                Assert.That(p.Satisfaction, Is.InRange(0, DinerConfig.MaxSatisfaction));
            }

            Assert.That(day.Sales, Is.EqualTo(paid), "売上 ＝ 帳簿の支払いの合計");
            Assert.That(day.Parties.Count + day.TurnedAway, Is.EqualTo(day.NextArrival), "来た組 ＝ 入った ＋ 入れなかった");
            Assert.That(day.PaidCount + day.AngryCount + day.ClosedOutCount + day.InsideCount, Is.EqualTo(day.Parties.Count));

            bool Inside(int party) => party >= 0 && day.Parties[party].IsInside;
            foreach (var q in day.Queue) { Assert.That(day.Parties[q].State, Is.EqualTo(PartyState.Queued)); }
            foreach (var t in day.Tickets)
            {
                Assert.That(Inside(t), "注文票は店にいる組を指す");
                Assert.That(day.Parties[t].Dish, Is.EqualTo(DishState.Ticketed));
            }

            if (day.Cooking >= 0) { Assert.That(Inside(day.Cooking) && day.Parties[day.Cooking].Dish == DishState.Cooking); }
            for (var s = 0; s < day.PassCount; s++)
            {
                var p = day.PassAt(s);
                if (p >= 0) { Assert.That(Inside(p) && day.Parties[p].Dish == DishState.OnPass, "料理口の料理は店にいる組の物"); }
            }

            if (day.Hand == HandKind.Dish) { Assert.That(Inside(day.HandParty) && day.Parties[day.HandParty].Dish == DishState.Carried); }

            // 手の物と、その組・席の記録の組み合わせ
            switch (day.Hand)
            {
                case HandKind.None: Assert.That((day.HandParty, day.HandTable), Is.EqualTo((-1, -1)), "手が空"); break;
                case HandKind.Dish: Assert.That(day.HandTable, Is.EqualTo(-1), "料理を持つ"); break;
                default: Assert.That(day.HandParty == -1 && day.HandTable >= 0, Is.True, "食器を持つ"); break;
            }
            foreach (var task in day.Tasks)
            {
                if (task.Kind != TaskKind.Clear) { Assert.That(Inside(task.Party), $"作業 {task.Id} は店にいる組を指す"); }
            }

            for (var t = 0; t < day.Layout.Tables.Count; t++)
            {
                var p = day.PartyAt(t);
                Assert.That(p >= 0, Is.EqualTo(day.TableStateOf(t) == TableState.Occupied));
                if (p >= 0) { Assert.That(day.Parties[p].Table, Is.EqualTo(t)); }
            }

            Assert.That(day.Tasks.Count, Is.LessThanOrEqualTo(day.TaskCapacity));
            Assert.That(day.Queue.Count, Is.LessThanOrEqualTo(day.Config.QueueCapacity));
        }
    }
}
