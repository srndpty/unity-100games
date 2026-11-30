using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：未加工食材は完成品にできない／同じ台で工程が重ならない／時間切れ以降の納品は無効。</summary>
    public sealed class RuleTests
    {
        // ---- 未加工食材は完成品にできない ----

        /// <summary>拒否された押下が、押さなかった場合と同じ状態になる（状態もハッシュも変えない）。</summary>
        private static Refusal PressUnchanged(Shift s, int chef)
        {
            var control = s.Clone();
            Lab.Step(control, chef, ChefInput.None);
            var r = Lab.Press(s, chef);
            Assert.That(s.StateHash(), Is.EqualTo(control.StateHash()), "拒否は状態を変えない");
            return r;
        }

        [TestCase(DefaultMenu.Tomato)]
        [TestCase(DefaultMenu.Greens)]
        [TestCase(DefaultMenu.Meat)]
        [TestCase(DefaultMenu.Fish)]
        public void RawFoodCannotGoOnPlateOnCounter(string raw)
        {
            var s = Lab.Create();
            var counter = Lab.At(s, 6, 5);
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.Use(s, 0, counter);
            Lab.Use(s, 0, Lab.Crate(s, raw));
            Lab.GoTo(s, 0, counter);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart));
            Assert.That(s.Stations[counter].Item.Plate.Count, Is.Zero);
            Assert.That(s.Chefs[0].Hand.Node, Is.EqualTo(Lab.Node(s, raw)));
        }

        [TestCase(DefaultMenu.Tomato)]
        [TestCase(DefaultMenu.Meat)]
        [TestCase(DefaultMenu.Fish)]
        public void RawFoodCannotBeScoopedFromCrateOntoHeldPlate(string raw)
        {
            var s = Lab.Create();
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.GoTo(s, 0, Lab.Crate(s, raw));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart));
            Assert.That(s.Chefs[0].Hand.Plate.Count, Is.Zero);
        }

        [Test]
        public void RiceIsAPartStraightFromTheCrate()
        {
            var s = Lab.Create();
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Assert.That(s.Chefs[0].Hand.Plate.Contains(Lab.Node(s, DefaultMenu.Rice)), Is.True);
        }

        [Test]
        public void CutButNotGrilledMeatCannotBePlated()
        {
            var s = Lab.Create();
            var counter = Lab.At(s, 6, 5);
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.Use(s, 0, counter);
            Lab.TakeCut(s, 0, DefaultMenu.Meat, Lab.Station(s, StationKind.Board));
            Assert.That(s.Chefs[0].Hand.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatCut)));
            Lab.GoTo(s, 0, counter);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart));
        }

        [Test]
        public void BurntFishCannotBePlatedButCanBeTrashed()
        {
            var s = Lab.Create();
            var stove = Lab.Station(s, StationKind.Stove);
            Lab.TakeCut(s, 0, DefaultMenu.Fish, Lab.Station(s, StationKind.Board));
            Lab.Use(s, 0, stove);
            var c = Lab.Config();
            Lab.Wait(s, c.GrillTicks + c.BurnTicks);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.FishBurnt)));
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.GoTo(s, 0, stove);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart), "皿で焦げを取れない");
            Lab.Use(s, 0, Lab.At(s, 6, 5));
            Lab.Use(s, 0, stove);
            Lab.Use(s, 0, Lab.Station(s, StationKind.Trash));
            Assert.That(s.Chefs[0].Hand.IsEmpty, Is.True);
            Assert.That(s.FoodsTrashed, Is.EqualTo(1));
        }

        [Test]
        public void IncompletePlateIsNotAccepted()
        {
            var s = Lab.Create();
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NoRecipe));
            Assert.That(s.Score, Is.Zero);
            Assert.That(s.Chefs[0].Hand.IsPlate, Is.True, "皿は手に残る");
        }

        [Test]
        public void PlateRejectsPartsBeyondEveryRecipe()
        {
            var s = Lab.Create();
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Lab.GoTo(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.DoesNotFit), "ごはん 2 つのレシピはない");
        }

        [Test]
        public void ServingAFoodWithoutPlateIsRejected()
        {
            var s = Lab.Create();
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotPlate));
        }

        [Test]
        public void PartTableMatchesNaiveRecipeList()
        {
            var c = Lab.Config();
            var book = DefaultMenu.Build(c);
            var recipes = DefaultMenu.Recipes(c);
            for (var node = 0; node < book.NodeCount; node++)
            {
                var naive = false;
                foreach (var r in recipes)
                {
                    foreach (var p in r.Parts) { naive |= p == book.NodeId(node); }
                }

                Assert.That(book.IsPart(node), Is.EqualTo(naive), book.NodeId(node));
                Assert.That(book.FitsSomeRecipe(PlateItems.Empty.With(node)), Is.EqualTo(naive), book.NodeId(node));
            }
        }

        // ---- 同じ台で工程が重ならない ----

        [Test]
        public void TwoChefsOnOneBoardAdvanceItOncePerTick()
        {
            var s = Lab.Twin();
            var board = Lab.At(s, 7, 5);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Tomato));
            Lab.GoToCell(s, 0, new Vec(7, 6), board);
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.None));
            Lab.GoToCell(s, 1, new Vec(7, 4), board);

            var work = new ChefInput(0, 0, false, true);
            for (var i = 1; i <= 30; i++)
            {
                s.Step(work, work);
                Assert.That(s.Stations[board].Item.Progress, Is.EqualTo(i), "2 人でも進みは 1 Tick に 1");
                Assert.That(s.Stations[board].Worker, Is.EqualTo(0));
                Assert.That(s.Chefs[0].Work, Is.EqualTo(WorkState.Working));
                Assert.That(s.Chefs[1].Work, Is.EqualTo(WorkState.BoardBusy));
            }

            // 先に作業していた人が離れると、もう 1 人が引き継ぐ
            s.Step(ChefInput.None, work);
            Assert.That(s.Stations[board].Worker, Is.EqualTo(1));
            Assert.That(s.Stations[board].Item.Progress, Is.EqualTo(31));

            // 1P が戻っても 2P が続けている間は 2P
            s.Step(work, work);
            Assert.That(s.Stations[board].Worker, Is.EqualTo(1));
            Assert.That(s.Chefs[0].Work, Is.EqualTo(WorkState.BoardBusy));
            Assert.That(s.Stations[board].Item.Progress, Is.EqualTo(32));
        }

        [Test]
        public void SimultaneousStartGoesToTheLowerNumber()
        {
            var s = Lab.Twin();
            var board = Lab.At(s, 7, 5);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Greens));
            Lab.GoToCell(s, 0, new Vec(7, 6), board);
            Lab.Press(s, 0);
            Lab.GoToCell(s, 1, new Vec(7, 4), board);
            var work = new ChefInput(0, 0, false, true);
            s.Step(work, work);
            Assert.That(s.Stations[board].Worker, Is.EqualTo(0));
            Assert.That(s.Stations[board].Item.Progress, Is.EqualTo(1));
        }

        [Test]
        public void ChoppingFinishesExactlyAtChopTicks()
        {
            var s = Lab.Create();
            var board = Lab.Station(s, StationKind.Board);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Tomato));
            Lab.Use(s, 0, board);
            var work = new ChefInput(0, 0, false, true);
            var ticks = Lab.Config().ChopTicks;
            for (var i = 1; i < ticks; i++) { Lab.Step(s, 0, work); }
            Assert.That(s.Stations[board].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.Tomato)), "1 Tick 前はまだ");
            Lab.Step(s, 0, work);
            Assert.That(s.Stations[board].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.TomatoCut)));
            Assert.That(s.Stations[board].Worker, Is.EqualTo(-1));
            Lab.Step(s, 0, work);
            Assert.That(s.Chefs[0].Work, Is.EqualTo(WorkState.NothingToWork), "切った物はもう切れない");
        }

        [Test]
        public void ProgressStaysWithTheFoodWhenPickedUp()
        {
            var s = Lab.Create();
            var board = Lab.Station(s, StationKind.Board);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Tomato));
            Lab.Use(s, 0, board);
            for (var i = 0; i < 40; i++) { Lab.Step(s, 0, new ChefInput(0, 0, false, true)); }
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.None));
            Assert.That(s.Chefs[0].Hand.Progress, Is.EqualTo(40));
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.None));
            Lab.Step(s, 0, new ChefInput(0, 0, false, true));
            Assert.That(s.Stations[board].Item.Progress, Is.EqualTo(41));
        }

        [Test]
        public void StationsHoldOneThingAndOnlyAcceptMatchingProcesses()
        {
            var s = Lab.Create();
            var board = Lab.Station(s, StationKind.Board);
            var stove = Lab.Station(s, StationKind.Stove);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Tomato));
            Lab.Use(s, 0, board);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Greens));
            Lab.GoTo(s, 0, board);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.Occupied), "まな板に 2 つ目は置けない");
            Lab.GoTo(s, 0, stove);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAccepted), "生の菜っ葉は焼けない");
            Lab.Use(s, 0, Lab.Station(s, StationKind.Trash));

            Lab.TakeCut(s, 0, DefaultMenu.Meat, Lab.Station(s, StationKind.Board, 1));
            Lab.Use(s, 0, stove);
            Lab.TakeCut(s, 0, DefaultMenu.Fish, Lab.Station(s, StationKind.Board, 1));
            Lab.GoTo(s, 0, stove);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.Occupied), "コンロに 2 つ目は置けない");
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Board, 1));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAccepted), "切った魚はもう切れない");
            Lab.Use(s, 0, Lab.At(s, 6, 5));
            Lab.Use(s, 0, Lab.Station(s, StationKind.PlateRack));
            Lab.GoTo(s, 0, board);
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart), "皿で生のトマトは取れない");
            Lab.GoTo(s, 0, Lab.At(s, 6, 5));
            Assert.That(PressUnchanged(s, 0), Is.EqualTo(Refusal.NotAPart), "台の切った魚は皿に取れない（焼いていない）");
        }

        [Test]
        public void StoveAdvancesOneTickAtATime()
        {
            var s = Lab.Create();
            var stove = Lab.Station(s, StationKind.Stove);
            Lab.TakeCut(s, 0, DefaultMenu.Meat, Lab.Station(s, StationKind.Board));
            Lab.Use(s, 0, stove);
            var start = s.Stations[stove].Item.Progress;
            Lab.Wait(s, 100);
            Assert.That(s.Stations[stove].Item.Progress, Is.EqualTo(start + 100));
            var c = Lab.Config();
            Lab.Wait(s, c.GrillTicks - start - 100 - 1);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatCut)));
            Lab.Wait(s, 1);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatGrilled)));
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.Cooked));
            Lab.Wait(s, c.BurnTicks - 1);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatGrilled)), "焦げる 1 Tick 前");
            Lab.Wait(s, 1);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatBurnt)));
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.Burnt));
            Lab.Wait(s, 500);
            Assert.That(s.Stations[stove].Item.Node, Is.EqualTo(Lab.Node(s, DefaultMenu.MeatBurnt)), "焦げの先はない");
        }

        [Test]
        public void TwoChefsGrabbingTheSameCounterInOneTickTakeItOnce()
        {
            var s = Lab.Twin();
            var counter = Lab.At(s, 6, 5);
            Lab.Use(s, 0, Lab.Crate(s, DefaultMenu.Rice));
            Lab.GoToCell(s, 0, new Vec(6, 6), counter);
            Lab.Press(s, 0);
            Lab.GoToCell(s, 1, new Vec(6, 4), counter);
            var grab = new ChefInput(0, 0, true, false);
            s.Step(grab, grab);
            Assert.That(s.Chefs[0].Hand.IsFood, Is.True);
            Assert.That(s.Chefs[1].Hand.IsEmpty, Is.True);
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.Refused && e.Chef == 1 && e.Refusal == Refusal.NothingToTake));
            Lab.CheckInvariants(s);

            // 同じ Tick に 1P が置き 2P が取ると、2P は置いた後の状態で判定する
            s.Step(grab, grab);
            Assert.That(s.Chefs[0].Hand.IsEmpty, Is.True);
            Assert.That(s.Chefs[1].Hand.IsFood, Is.True);
            Lab.CheckInvariants(s);
        }

        // ---- 時間切れ以降の納品は無効 ----

        private static ShiftConfig OneOrderConfig(int duration)
        {
            var c = Lab.Config();
            c.DurationTicks = duration;
            c.OrderIntervalTicks = 10 * 60 * ShiftConfig.TickRate;
            c.OrderLifetimeTicks = 10 * 60 * ShiftConfig.TickRate;
            return c;
        }

        [Test]
        public void ServingOnTheLastTickCountsAndAfterTheEndDoesNot()
        {
            var c = OneOrderConfig(3000);
            var s = Lab.Create(3, c);
            var recipe = s.RecipeOfOrder(0);
            Lab.MakeDish(s, 0, recipe, Lab.At(s, 6, 5));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            Lab.Wait(s, c.DurationTicks - 1 - s.Tick);
            Assert.That(s.RemainingTicks, Is.EqualTo(1));
            var served = s.Clone();
            Assert.That(Lab.Press(served, 0), Is.EqualTo(Refusal.None), "残り 1 Tick は受け付ける");
            Assert.That(served.Score, Is.GreaterThan(0));
            Assert.That(served.IsOver, Is.True);

            Lab.Wait(s, 1);
            Assert.That(s.IsOver, Is.True);
            var hash = s.StateHash();
            Assert.That(s.CheckGrab(0), Is.EqualTo(Refusal.Finished));
            Assert.That(s.Step(new ChefInput(1, 1, true, true), new ChefInput(-1, 0, true, true)), Is.False);
            Assert.That(s.StateHash(), Is.EqualTo(hash), "終わった後の入力は何も変えない");
            Assert.That(s.Score, Is.Zero);
            Assert.That(s.Chefs[0].Hand.IsPlate, Is.True);
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Unserved));
            Assert.That(s.History[0].Points, Is.Zero);
            Assert.That(s.Events, Is.Empty, "終わった後の Step でも出来事は消える");
        }

        [Test]
        public void OrderCanBeServedUntilTheTickBeforeItsDeadline()
        {
            var c = OneOrderConfig(10_000);
            c.OrderLifetimeTicks = 3000;
            var s = Lab.Create(5, c);
            Lab.MakeDish(s, 0, s.RecipeOfOrder(0), Lab.At(s, 6, 5));
            Lab.GoTo(s, 0, Lab.Station(s, StationKind.Serve));
            var deadline = s.History[0].DeadlineTick;
            Lab.Wait(s, deadline - 1 - s.Tick);
            var late = s.Clone();
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.None));
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Served));
            Assert.That(s.History[0].Points, Is.EqualTo(s.Book.RecipePoints(s.History[0].Recipe)), "期限の 1 Tick 前のチップは 0");

            Lab.Wait(late, 1);
            Assert.That(late.Tick, Is.EqualTo(deadline));
            var r = Lab.Press(late, 0);
            Assert.That(r, Is.EqualTo(Refusal.NoOrder), "期限の Tick からは出せない（次の注文は別のレシピ）");
            Assert.That(late.History[0].Outcome, Is.EqualTo(OrderOutcome.Expired));
            Assert.That(late.Score, Is.EqualTo(-c.ExpirePenalty));
            Assert.That(late.Chefs[0].Hand.IsPlate, Is.True);
        }

        [Test]
        public void TwoChefsServingOneOrderInTheSameTickScoreOnce()
        {
            var c = OneOrderConfig(10_800);
            var s = Lab.Twin(c, 7);
            var recipe = s.RecipeOfOrder(0);
            Lab.MakeDish(s, 0, recipe, Lab.At(s, 10, 5));
            Lab.GoToCell(s, 0, new Vec(8, 6), Lab.At(s, 8, 5));
            Lab.MakeDish(s, 1, recipe, Lab.At(s, 6, 5));
            Lab.GoToCell(s, 1, new Vec(8, 4), Lab.At(s, 8, 5));
            var pending = s.PendingOrders();
            Assert.That(pending.Count, Is.EqualTo(1));

            var grab = new ChefInput(0, 0, true, false);
            s.Step(grab, grab);
            Assert.That(s.History[0].Outcome, Is.EqualTo(OrderOutcome.Served));
            Assert.That(s.History[0].Chef, Is.EqualTo(0));
            Assert.That(s.Events, Has.Some.Matches<ShiftEvent>(e => e.Kind == ShiftEventKind.Refused && e.Chef == 1 && e.Refusal == Refusal.NoOrder));
            Assert.That(s.Chefs[1].Hand.IsPlate, Is.True, "2 人目の皿は手に残る");
            Lab.CheckInvariants(s);
        }
    }
}
