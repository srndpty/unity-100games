using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>注文の出方・期限・照合・得点と注文履歴の一致。</summary>
    public sealed class OrderTests
    {
        [Test]
        public void EveryBagOfThreeOrdersHasEachRecipeOnce()
        {
            var firstBags = new HashSet<string>();
            for (var seed = 1; seed <= 60; seed++)
            {
                var s = Lab.Create(seed);
                for (var bag = 0; bag < 5; bag++)
                {
                    var seen = new bool[s.Book.RecipeCount];
                    for (var i = 0; i < s.Book.RecipeCount; i++) { seen[s.RecipeOfOrder((bag * s.Book.RecipeCount) + i)] = true; }
                    Assert.That(seen, Is.All.True, $"シード {seed} の袋 {bag}");
                }

                firstBags.Add($"{s.RecipeOfOrder(0)}{s.RecipeOfOrder(1)}{s.RecipeOfOrder(2)}");
            }

            Assert.That(firstBags.Count, Is.EqualTo(6), "シードで袋の並びが変わる（3! 通り全てが出る）");
        }

        [Test]
        public void OrdersArriveOnScheduleUpToTheLimit()
        {
            var c = Lab.Config();
            var s = Lab.Create(1, c);
            Lab.Wait(s, 1);
            Assert.That(s.History.Count, Is.EqualTo(1), "始めに 1 つ");
            Assert.That(s.History[0].IssuedTick, Is.Zero);
            Lab.Wait(s, c.OrderIntervalTicks - 1);
            Assert.That(s.History.Count, Is.EqualTo(1), "間隔の 1 Tick 前");
            Lab.Wait(s, 1);
            Assert.That(s.History.Count, Is.EqualTo(2));
            Assert.That(s.History[1].IssuedTick, Is.EqualTo(c.OrderIntervalTicks));
            Assert.That(s.History[1].DeadlineTick, Is.EqualTo(c.OrderIntervalTicks + c.OrderLifetimeTicks));
            for (var i = 0; i < 20_000 && !s.IsOver; i++)
            {
                Lab.Wait(s, 1);
                Assert.That(s.PendingOrders().Count, Is.LessThanOrEqualTo(c.MaxOrders));
                Lab.CheckInvariants(s);
            }
        }

        [Test]
        public void EmptyBoardGetsAnOrderImmediately()
        {
            var c = Lab.Config();
            c.OrderIntervalTicks = 10 * 60 * ShiftConfig.TickRate;
            c.OrderLifetimeTicks = 600;
            var s = Lab.Create(1, c);
            Lab.Wait(s, 600);
            Assert.That(s.History.Count, Is.EqualTo(1));
            Lab.Wait(s, 1);
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Expired));
            Assert.That(s.History.Count, Is.EqualTo(2), "期限切れで空になった Tick に次の注文");
            Assert.That(s.History[1].IssuedTick, Is.EqualTo(600));
        }

        [Test]
        public void ExpiryDeductsThePenaltyOnTheDeadlineTick()
        {
            var c = Lab.Config();
            var s = Lab.Create(1, c);
            Lab.Wait(s, c.OrderLifetimeTicks);
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Pending), "期限の Tick の前");
            Lab.Wait(s, 1);
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Expired));
            Assert.That(s.History[0].ResolvedTick, Is.EqualTo(c.OrderLifetimeTicks));
            Assert.That(s.History[0].Points, Is.EqualTo(-c.ExpirePenalty));
            Assert.That(s.Score, Is.EqualTo(-c.ExpirePenalty));
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.OrderExpired && e.Order == 0));
        }

        [Test]
        public void TipIsFullRightAfterTheOrderAndShrinksWithTime()
        {
            var c = Lab.Config();
            c.OrderIntervalTicks = 10 * 60 * ShiftConfig.TickRate;
            var s = Lab.Create(2, c);
            var recipe = s.RecipeOfOrder(0);
            Lab.MakeDish(s, 0, recipe, Lab.At(s, 6, 5));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            var t = s.Tick;
            var order = s.History[0];
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.None));
            var expected = s.Book.RecipePoints(recipe) + ((long)c.TipMax * (order.DeadlineTick - t) / c.OrderLifetimeTicks);
            Assert.That(order.Points, Is.EqualTo(expected));
            Assert.That(s.Score, Is.EqualTo(expected));
            Assert.That(order.Chef, Is.EqualTo(0));
            Assert.That(order.ResolvedTick, Is.EqualTo(t));
            Assert.That(s.FoodsServed, Is.EqualTo(s.Book.RecipeParts(recipe).Count));
            Lab.CheckInvariants(s);
        }

        [Test]
        public void ServingMatchesTheOldestOrderOfTheRecipe()
        {
            var c = Lab.Config();
            c.OrderIntervalTicks = 60;
            c.OrderLifetimeTicks = 10 * 60 * ShiftConfig.TickRate;
            c.MaxOrders = 6;
            var s = Lab.Create(4, c);
            Lab.Wait(s, 61 * 5);
            var recipe = s.RecipeOfOrder(0);
            var same = new List<int>();
            foreach (var r in s.History)
            {
                if (r.Recipe == recipe) { same.Add(r.Id); }
            }

            Assert.That(same.Count, Is.GreaterThanOrEqualTo(2));
            Lab.MakeDish(s, 0, recipe, Lab.At(s, 6, 5));
            Lab.Use(s, 0, Lab.Station(s, StationKind.Serve));
            Assert.That(s.History[same[0]].Outcome, Is.EqualTo(OrderOutcome.Served));
            Assert.That(s.History[same[1]].Outcome, Is.EqualTo(OrderOutcome.Pending));
        }

        [Test]
        public void DishWithoutAnOrderIsRefusedAndKept()
        {
            var c = Lab.Config();
            c.OrderIntervalTicks = 10 * 60 * ShiftConfig.TickRate;
            c.OrderLifetimeTicks = 10 * 60 * ShiftConfig.TickRate;
            var s = Lab.Create(9, c);
            var other = (s.RecipeOfOrder(0) + 1) % s.Book.RecipeCount;
            Lab.MakeDish(s, 0, other, Lab.At(s, 6, 5));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.NoOrder));
            Assert.That(s.Chefs[0].Hand.IsPlate, Is.True);
            Assert.That(s.Score, Is.Zero);
        }

        [Test]
        public void OrdersAreNotBoundedByTheIntervalAlone()
        {
            // 待ち時間 1 Tick：期限切れで待つ注文が 0 になった Tick ごとに次が出る。注文の数の上界は間隔ではなく営業の Tick 数
            var c = Lab.Config();
            c.DurationTicks = 600;
            c.OrderLifetimeTicks = 1;
            Assert.That(c.Validate(), Is.Empty);
            var s = Lab.Create(1, c);
            Lab.Wait(s, c.DurationTicks);
            Assert.That(s.History.Count, Is.EqualTo(c.DurationTicks));
            Assert.That(s.History.Count, Is.GreaterThan((c.DurationTicks / c.OrderIntervalTicks) + c.MaxOrders + 1));
            Lab.CheckInvariants(s);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ScoreEqualsTheHistoryUnderRandomPlay(int seed)
        {
            var s = Lab.Create(seed);
            var r = new RandomSeries(seed * 31);
            while (!s.IsOver)
            {
                s.Step(Lab.RandomInput(r), Lab.RandomInput(r));
                Lab.CheckInvariants(s);
            }

            foreach (var o in s.History) { Assert.That(o.Outcome, Is.Not.EqualTo(OrderOutcome.Pending)); }
        }
    }
}
