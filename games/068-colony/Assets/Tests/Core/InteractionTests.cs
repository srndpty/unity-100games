using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 仕組みどうしが互いの前提を変える場面（予約が食べ物の有無を変える・中断が予約を返す・壁が経路を変える・置き場所が容量を変える）。
    /// コードレビューの指摘ごとの回帰テスト。
    /// </summary>
    public sealed class InteractionTests
    {
        // ---- 割り込みの判定は、食べる計画と同じ「届く・予約されていない」食べ物で決める ----

        /// <summary>壁で囲った食事を置いた場面（住民 0 は飢餓、木材を置き場へ運ぶ仕事）。</summary>
        private static Lab WalledMeal()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(10, 6), ItemKind.Meal, 1);
            foreach (var (x, y) in new[] { (9, 6), (11, 6), (10, 7), (10, 5) }) { run.BuildNow(lab.C(x, y), StructureKind.Wall); }
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            lab.Place(StructureKind.Stockpile, 8, 3);
            lab.Prio(0, JobKind.Haul, 1);
            lab.Col(0).Hunger = run.Rules.StarvingBelow - 1;
            return lab;
        }

        [Test]
        public void UnreachableFoodDoesNotInterruptWork()
        {
            var lab = WalledMeal();
            var run = lab.Run;
            var c = lab.Col(0);
            lab.Until(() => run.PileAt(lab.C(8, 3)).Count == 10, 600, "木材を置き場へ運び終える");
            Assert.That(Lab.Logged(c, true, ActionKind.Haul, ReasonKind.StarvingInterrupt), Is.False, "届かない食事のために中断しない");
            Assert.That(Lab.Logged(c, true, ActionKind.Haul, ReasonKind.Completed), Is.True);
            Assert.That(c.LastCandidates, Has.Some.Matches<Candidate>(x => x.Action == ActionKind.Eat && !x.Available));
        }

        [Test]
        public void UnreachableFoodDoesNotKeepAnExhaustedColonistAwake()
        {
            var lab = WalledMeal();
            var c = lab.Col(0);
            lab.Until(() => c.Action == ActionKind.Haul && c.CarryCount > 0, 600, "運び始める");
            c.Rest = 0;
            lab.Step();
            Assert.That(Lab.Logged(c, true, ActionKind.Haul, ReasonKind.ExhaustedInterrupt), Is.True, "休息 0 で中断する");
            Assert.That(Lab.Logged(c, true, ActionKind.Haul, ReasonKind.StarvingInterrupt), Is.False);
            lab.Until(() => c.Sleeping, lab.Run.Rules.MoveTicks + 1, "歩いている途中なら次のマスに着いてから眠る");
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.Exhausted));
        }

        /// <summary>飢餓・休息 0 で、最後の 1 つの食事を食べ切ってから眠る（休息 0 にした時点：0 = 選ぶ前・1 = 歩く途中・2 = 手に取った後）。</summary>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void StarvingAndExhaustedColonistFinishesTheLastMeal(int when)
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(8, 5), ItemKind.Meal, 1);
            var c = lab.Col(0);
            c.Hunger = run.Rules.StarvingBelow - 1;
            if (when == 0) { c.Rest = 0; }
            if (when == 1) { lab.Until(() => c.Action == ActionKind.Eat && c.Moving, 50, "食べに歩き出す"); }
            if (when == 2) { lab.Until(() => c.Action == ActionKind.Eat && c.CarryCount > 0, 200, "食事を手に取る"); }
            c.Rest = 0;

            lab.Until(() => run.Ledger.MealsEaten == 1, 400, "最後の食事を食べる");
            Assert.That(Lab.Logged(c, true, ActionKind.Eat, ReasonKind.ExhaustedInterrupt), Is.False, "食べるのを休息 0 で止めない");
            Assert.That(Lab.Logged(c, true, ActionKind.Eat, ReasonKind.Completed), Is.True);
            lab.Until(() => c.Sleeping, 5, "食べ終えたらその場で眠る");
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.Exhausted));
        }

        // ---- 置く物は分けて置き、地図に置き切れない分も消さない ----

        [Test]
        public void CancellingAStoveWithMoreWoodThanOnePileRefundsAllOfIt()
        {
            var lab = new Lab();
            var run = lab.Run;
            var stove = lab.C(8, 3);
            lab.Place(StructureKind.Stove, 8, 3);
            Assume.That(run.Rules.CostOf(StructureKind.Stove), Is.GreaterThan(run.Rules.PileCap));
            run.DeliverNow(stove);
            lab.AssertSound();

            Assert.That(run.Apply(ColonyCommand.Cancel(stove, stove)).Accepted, Is.True);
            lab.AssertSound();
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(run.Rules.CostOf(StructureKind.Stove)), "納めた木材を全て地面に戻す");
            Assert.That(run.PileAt(stove).Count, Is.EqualTo(run.Rules.PileCap), "1 つの山の上限を超えた分は隣へ分ける");
        }

        [Test]
        public void DropSplitsAcrossCellsAndBeyondWallsInsteadOfFailing()
        {
            var lab = new Lab();
            var run = lab.Run;
            var cell = lab.C(8, 6);
            foreach (var (x, y) in new[] { (7, 6), (9, 6), (8, 7), (8, 5) }) { run.BuildNow(lab.C(x, y), StructureKind.Wall); }
            var count = run.Rules.PileCap + 1;
            run.Ledger.Produce(ItemKind.Wood, count);
            run.DropNear(cell, ItemKind.Wood, count);

            lab.AssertSound();
            Assert.That(run.PileAt(cell), Is.EqualTo((ItemKind.Wood, run.Rules.PileCap)));
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(count), "壁の中に置き切れない分は壁の向こうへ");
            Assert.That(run.Held(ItemKind.Wood), Is.EqualTo(0));
        }

        [Test]
        public void WhatTheMapCannotHoldIsKeptAndPlacedOnceThereIsRoom()
        {
            var lab = new Lab();
            var run = lab.Run;

            // 置ける全てのマスに食事を 1 つずつ（木材は置けない）
            for (var i = 0; i < run.CellCount; i++)
            {
                if (run.CapacityAt(i) > 0) { run.PutPile(i, ItemKind.Meal, 1); }
            }

            run.Ledger.Produce(ItemKind.Wood, 5);
            run.DropNear(lab.C(5, 5), ItemKind.Wood, 5);
            lab.AssertSound();
            Assert.That(run.Held(ItemKind.Wood), Is.EqualTo(5), "置き切れない分は持っておく（保存則に数える）");
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(0));

            // 誰かが食事を食べて山が空くと、次の Tick の始めにそこへ置く
            var c = lab.Col(0);
            c.Hunger = run.Rules.HungryBelow - 1;
            lab.Until(() => run.Ledger.MealsEaten == 1, 400, "食事を食べる");
            lab.Step();
            Assert.That(run.Held(ItemKind.Wood), Is.EqualTo(0));
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(5));

            var copy = run.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
        }

        // ---- 壁の完成：退く先は隣だけ、入ろうとしていた住民は留まる、逃げ場がなければ完成を見合わせる ----

        [Test]
        public void WallFinishedInFrontOfAWalkerKeepsThemOnTheirCell()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(9, 5), ItemKind.Wood, 10);
            lab.Place(StructureKind.Stockpile, 11, 3);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            var start = c.Cell;
            lab.Until(() => c.Moving && c.Cell != start, 200, "1 マス歩いて次のマスへ歩き出す");
            var from = c.Cell;
            var wall = c.Next;
            lab.Place(StructureKind.Wall, lab.Map.XOf(wall), lab.Map.YOf(wall));

            Assert.That(run.FinishNow(wall), Is.True);
            lab.AssertSound();
            Assert.That(c.Cell, Is.EqualTo(from), "壁のマスへ入ろうとしていた住民は今のマスに留まる");
            Assert.That(c.Moving, Is.False);
            Assert.That(c.Action, Is.EqualTo(ActionKind.Haul), "歩く段なので行動は続け、経路を作り直す");

            lab.Until(() => run.PileAt(lab.C(11, 3)).Count == 10, 600, "回り込んで運び終える");
        }

        [Test]
        public void WallIsNotFinishedWhenTheBuilderWouldBeTrapped()
        {
            var lab = new Lab();
            var run = lab.Run;
            var cell = lab.C(6, 5);
            var c = lab.Col(0);
            c.Cell = cell;
            lab.Place(StructureKind.Wall, 6, 5);
            run.DeliverNow(cell);
            lab.Prio(0, JobKind.Build, 1);
            lab.Until(() => c.Action == ActionKind.Build && run.WorkAt(cell) > 0, 50, "建て始める");

            // 建てている間に周りが全て壁になった
            foreach (var (x, y) in new[] { (5, 5), (7, 5), (6, 6), (6, 4) }) { run.BuildNow(lab.C(x, y), StructureKind.Wall); }
            lab.Until(() => c.Action != ActionKind.Build, 2000, "建設が終わる");

            Assert.That(Lab.Logged(c, true, ActionKind.Build, ReasonKind.WouldTrap), Is.True);
            Assert.That(run.IsBuilt(cell), Is.False, "壁や岩を越えて逃がさず、完成を見合わせる");
            Assert.That(c.Cell, Is.EqualTo(cell));

            // 逃げ場がない間は建てに行かない（見合わせと選び直しを繰り返さない）
            lab.Steps(300);
            Assert.That(CountStarts(c, ActionKind.Build), Is.EqualTo(1));
            Assert.That(run.FinishNow(cell), Is.False);
        }

        [Test]
        public void DisplacedChopperDropsTheJobAndReleasesTheTree()
        {
            var lab = new Lab();
            var run = lab.Run;
            var tree = lab.C(1, 7);
            Assert.That(run.Apply(ColonyCommand.Chop(tree, tree)).Accepted, Is.True);
            lab.Prio(0, JobKind.Chop, 1);
            var c = lab.Col(0);
            lab.Until(() => c.Action == ActionKind.Chop && run.WorkAt(tree) > 0, 600, "切り始める");
            var stand = c.Cell;
            lab.Place(StructureKind.Wall, lab.Map.XOf(stand), lab.Map.YOf(stand));

            Assert.That(run.FinishNow(stand), Is.True);
            lab.AssertSound();
            Assert.That(c.Cell, Is.Not.EqualTo(stand));
            Assert.That(Lab.Logged(c, true, ActionKind.Chop, ReasonKind.Displaced), Is.True, "木の隣から押し出されたら伐採を中断する");
            Assert.That(run.Reservations.TargetOwner(tree), Is.EqualTo(-1), "木の予約を返す");

            lab.Until(() => run.Ledger.TreesChopped == 1, 3000, "別の隣から切り直す");
        }

        // ---- 効用の距離は歩く全ての区間 ----

        [Test]
        public void HaulUtilityCountsTheWalkToTheStockpile()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(3, 5), ItemKind.Wood, 10);
            lab.Place(StructureKind.Stockpile, 11, 0);
            lab.Prio(0, JobKind.Haul, 1);
            lab.Step();

            // 住民 0 (2,3) → 山 (3,5) が 3 マス、山 → 置き場 (11,0) が 13 マス
            var expected = run.Rules.WorkUtility(1, 16 * run.Rules.MoveTicks);
            Assert.That(UtilityOf(lab.Col(0), ActionKind.Haul), Is.EqualTo(expected));
        }

        [Test]
        public void CookUtilityCountsTheWalkToTheStove()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(3, 5), ItemKind.Crop, run.Rules.CropsPerMeal);
            run.BuildNow(lab.C(11, 1), StructureKind.Stove);
            lab.Prio(0, JobKind.Cook, 1);
            lab.Step();

            // 住民 0 (2,3) → 山 (3,5) が 3 マス、山 → 調理台 (11,1) が 12 マス
            var expected = run.Rules.WorkUtility(1, 15 * run.Rules.MoveTicks);
            Assert.That(UtilityOf(lab.Col(0), ActionKind.Cook), Is.EqualTo(expected));
        }

        // ---- 一括予約の空きは品目もそろえる ----

        [Test]
        public void ReservingSpaceForTwoItemsOnOneCellIsRejectedAtomically()
        {
            var lab = new Lab();
            var run = lab.Run;
            var cell = lab.C(6, 5);
            var mixed = new List<Reservation>
            {
                new(0, ReserveKind.Space, cell, ItemKind.Wood, 5),
                new(0, ReserveKind.Space, cell, ItemKind.Crop, 5),
            };
            Assert.That(run.Reservations.TryReserveAll(run, mixed), Is.False);
            Assert.That(run.Reservations.Count, Is.EqualTo(0), "1 件も取らない");

            var same = new List<Reservation>
            {
                new(0, ReserveKind.Space, cell, ItemKind.Wood, 5),
                new(0, ReserveKind.Space, cell, ItemKind.Wood, 5),
            };
            Assert.That(run.Reservations.TryReserveAll(run, same), Is.True);
            Assert.That(run.Reservations.Count, Is.EqualTo(2));
        }

        private static int UtilityOf(Colonist c, ActionKind action)
        {
            foreach (var x in c.LastCandidates)
            {
                if (x.Action == action && x.Available) { return x.Utility; }
            }

            Assert.Fail($"{action} の候補がない");
            return 0;
        }

        private static int CountStarts(Colonist c, ActionKind action)
        {
            var n = 0;
            foreach (var e in c.Log)
            {
                if (!e.IsEnd && e.Action == action) { n++; }
            }

            return n;
        }
    }
}
