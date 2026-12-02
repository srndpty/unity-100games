using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：二重予約しない・飢餓で優先度が切り替わる・取消で資材を解放する。</summary>
    public sealed class SubjectTests
    {
        // ---- 同じ資材を二重予約しない ----

        [Test]
        public void PileIsReservedByCountNeverBeyondItsSize()
        {
            var lab = new Lab();
            var run = lab.Run;
            var cell = lab.C(5, 5);
            run.PutPile(cell, ItemKind.Wood, 3);
            var r = run.Reservations;

            Assert.That(r.TryReserveAll(run, new[] { new Reservation(0, ReserveKind.Pile, cell, ItemKind.Wood, 2) }), Is.True);
            Assert.That(r.TryReserveAll(run, new[] { new Reservation(1, ReserveKind.Pile, cell, ItemKind.Wood, 2) }), Is.False, "残り 1 に 2 は取れない");
            Assert.That(r.TryReserveAll(run, new[] { new Reservation(1, ReserveKind.Pile, cell, ItemKind.Wood, 1) }), Is.True, "ちょうど残り全部は取れる");
            Assert.That(r.TryReserveAll(run, new[] { new Reservation(2, ReserveKind.Pile, cell, ItemKind.Wood, 1) }), Is.False, "全て予約済み");
            Assert.That(r.AvailableAt(run, cell), Is.EqualTo(0));

            // 返すとその分だけ取れる。返すのを 2 回呼んでも状態は変わらない
            Assert.That(r.ReleaseOwner(0), Is.EqualTo(1));
            Assert.That(r.ReleaseOwner(0), Is.EqualTo(0));
            Assert.That(r.AvailableAt(run, cell), Is.EqualTo(2));

            // 同じ要求の中の重なりも数える（2 ＋ 1 は残り 2 を超える）
            var count = r.Count;
            Assert.That(r.TryReserveAll(run, new[]
            {
                new Reservation(2, ReserveKind.Pile, cell, ItemKind.Wood, 2),
                new Reservation(2, ReserveKind.Pile, cell, ItemKind.Wood, 1),
            }), Is.False);
            Assert.That(r.Count, Is.EqualTo(count), "取れなかった要求は何も残さない");
            Assert.That(r.Violations(run), Is.Empty);
        }

        [Test]
        public void TargetIsReservedByOneAndRequestsAreAtomic()
        {
            var lab = new Lab();
            var run = lab.Run;
            var pile = lab.C(5, 5);
            var target = lab.C(8, 5);
            run.PutPile(pile, ItemKind.Wood, 10);
            var r = run.Reservations;

            Assert.That(r.TryReserveAll(run, new[] { new Reservation(0, ReserveKind.Target, target, ItemKind.None, 1) }), Is.True);
            Assert.That(r.TargetOwner(target), Is.EqualTo(0));

            // 山は取れるが対象が取れない → 山も取らない
            Assert.That(r.TryReserveAll(run, new[]
            {
                new Reservation(1, ReserveKind.Pile, pile, ItemKind.Wood, 5),
                new Reservation(1, ReserveKind.Target, target, ItemKind.None, 1),
            }), Is.False);
            Assert.That(r.AvailableAt(run, pile), Is.EqualTo(10));
            Assert.That(r.HasAny(1), Is.False);

            // 品目の違う山の予約は取れない
            Assert.That(r.TryReserveAll(run, new[] { new Reservation(1, ReserveKind.Pile, pile, ItemKind.Meal, 1) }), Is.False);
        }

        [Test]
        public void ThreeHungryColonistsDoNotShareOneMeal()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(5, 4), ItemKind.Meal, 1);
            for (var i = 0; i < 3; i++) { lab.Col(i).Hunger = run.Rules.HungryBelow - 1; }

            lab.Step();

            var eaters = 0;
            for (var i = 0; i < 3; i++)
            {
                var c = lab.Col(i);
                if (c.Action == ActionKind.Eat) { eaters++; }
                else
                {
                    Assert.That(c.LastCandidates, Has.Some.Matches<Candidate>(x => x.Action == ActionKind.Eat && !x.Available),
                        $"{c.Name} は食べる候補を「対象なし」として比べた");
                }
            }

            Assert.That(eaters, Is.EqualTo(1));
            lab.Until(() => run.Ledger.MealsEaten == 1, 600, "1 人が食べ終える");
            Assert.That(run.Ledger.MealsEaten, Is.EqualTo(1));
        }

        [Test]
        public void HaulersSplitAPileWithoutExceedingIt()
        {
            var lab = new Lab();
            var run = lab.Run;
            var pile = lab.C(5, 5);
            run.PutPile(pile, ItemKind.Wood, 3);
            lab.Place(StructureKind.Bed, 8, 5, 10, 5);
            for (var i = 0; i < 3; i++) { lab.Prio(i, JobKind.Haul, 1); }

            lab.Step();
            var reserved = 0;
            for (var i = 0; i < 3; i++) { reserved += run.Reservations.CountOf(i, ReserveKind.Pile, pile); }
            Assert.That(reserved, Is.EqualTo(3), "3 個の山の予約は合わせて 3");

            // 以後も毎 Tick「山の予約の合計 ≤ 数」（Lab.Step が検査する）。運び終えると 3 個がどれかの設計図に入る
            lab.Until(() => run.DeliveredAt(lab.C(8, 5)) + run.DeliveredAt(lab.C(9, 5)) + run.DeliveredAt(lab.C(10, 5)) == 3, 600, "3 個を納める");
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(0));
        }

        // ---- 飢餓時に優先度が切り替わる ----

        private static (Lab Lab, int Wall) BuildingScene()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            run.PutPile(lab.C(3, 1), ItemKind.Meal, 2);
            var wall = lab.C(8, 3);
            lab.Place(StructureKind.Wall, 8, 3);
            lab.Prio(0, JobKind.Build, 1);
            lab.Prio(0, JobKind.Haul, 1);
            lab.Until(() => lab.Col(0).Action == ActionKind.Build && run.WorkAt(wall) > 0, 600, "壁の建設が始まる");
            return (lab, wall);
        }

        [Test]
        public void StarvingInterruptsWorkAtOnceAndResumesWithProgressKept()
        {
            var (lab, wall) = BuildingScene();
            var run = lab.Run;
            var c = lab.Col(0);
            var progress = run.WorkAt(wall);
            c.Hunger = run.Rules.StarvingBelow - 1;

            lab.Step();

            var last = Lab.Last(c, 2);
            Assert.That(last[0].IsEnd && last[0].Action == ActionKind.Build && last[0].Reason == ReasonKind.StarvingInterrupt, Is.True, $"{last[0]}");
            Assert.That(!last[1].IsEnd && last[1].Action == ActionKind.Eat && last[1].Reason == ReasonKind.Starving, Is.True, $"{last[1]}");
            Assert.That(c.Action, Is.EqualTo(ActionKind.Eat));
            Assert.That(run.WorkAt(wall), Is.EqualTo(progress), "作業の進みは壁の側に残る");
            Assert.That(run.Reservations.TargetOwner(wall), Is.EqualTo(-1), "中断で壁の予約は返した");

            lab.Until(() => run.IsBuilt(wall), 2000, "食べてから壁を建て終える");
            Assert.That(Lab.Logged(c, true, ActionKind.Eat, ReasonKind.Completed), Is.True);
        }

        [Test]
        public void HungryFinishesTheJobFirstThenEats()
        {
            var (lab, wall) = BuildingScene();
            var run = lab.Run;
            var c = lab.Col(0);
            c.Hunger = run.Rules.HungryBelow - 1;

            lab.Step();
            Assert.That(c.Action, Is.EqualTo(ActionKind.Build), "空腹（飢餓でない）では今の仕事を続ける");

            lab.Until(() => run.IsBuilt(wall), 2000, "壁を建て終える");
            lab.Until(() => c.Action == ActionKind.Eat, 10, "次の選び直しで食べる");
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.Hungry));
            Assert.That(Lab.Logged(c, true, ActionKind.Build, ReasonKind.Completed), Is.True);
            Assert.That(Lab.Logged(c, true, ActionKind.Build, ReasonKind.StarvingInterrupt), Is.False);
        }

        [Test]
        public void StarvingSwitchesToRawCropsButHungryDoesNot()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(5, 3), ItemKind.Crop, 4);
            var c = lab.Col(0);
            c.Hunger = run.Rules.HungryBelow - 1;

            lab.Step();
            Assert.That(c.Action, Is.EqualTo(ActionKind.Idle), "空腹では作物をそのまま食べない");
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.NothingToDo));
            Assert.That(c.LastCandidates, Has.Some.Matches<Candidate>(x => x.Action == ActionKind.Eat && !x.Available));

            c.Hunger = run.Rules.StarvingBelow - 1;
            lab.Step();
            Assert.That(Lab.Logged(c, true, ActionKind.Idle, ReasonKind.StarvingInterrupt), Is.True, "待つのを中断した");
            Assert.That(c.Action, Is.EqualTo(ActionKind.Eat));
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.Starving));

            lab.Until(() => run.Ledger.CropsEaten == 1, 600, "作物を食べる");
            Assert.That(c.Hunger, Is.GreaterThan(run.Rules.StarvingBelow));
        }

        [Test]
        public void EatUtilityBeatsEveryJobOnceHungry()
        {
            var r = Lab.Rules();
            Assert.That(r.EatUtility(r.HungryBelow), Is.EqualTo(0), "空腹の閾値ちょうどは候補にしない");
            Assert.That(r.EatUtility(r.HungryBelow - 1), Is.GreaterThan(r.PriorityUtility(1)), "1 下で優先度 1 の仕事に勝つ");
            Assert.That(r.EatUtility(r.StarvingBelow), Is.EqualTo(r.EatStarvingUtility));
            Assert.That(r.EatUtility(0), Is.EqualTo(r.EatMaxUtility));
            Assert.That(r.EatUtility(r.StarvingBelow - 1), Is.GreaterThan(r.SleepUtility(0)), "飢餓は休息 0 の寝るにも勝つ");
            var prev = 0;
            for (var h = r.NeedMax; h >= 0; h -= 7)
            {
                var u = r.EatUtility(h);
                Assert.That(u, Is.GreaterThanOrEqualTo(prev), $"空腹 {h} で効用が下がった");
                prev = u;
            }

            Assert.That(r.SleepUtility(r.TiredBelow), Is.EqualTo(0));
            Assert.That(r.SleepUtility(0), Is.EqualTo(r.SleepMaxUtility));
            Assert.That(r.WorkUtility(4, 1_000_000), Is.EqualTo(1), "遠くても効用は 1 以上");
            Assert.That(r.WorkUtility(1, 0), Is.EqualTo(r.PriorityUtility(1)));
        }

        // ---- ジョブ取消で資材解放 ----

        [Test]
        public void CancellingWhileCarryingReleasesAndDropsTheWood()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            lab.Place(StructureKind.Bed, 10, 1);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            lab.Until(() => c.CarryCount > 0, 600, "木材を運び始める");

            Assert.That(run.Apply(ColonyCommand.Cancel(lab.C(10, 1), lab.C(10, 1))).Accepted, Is.True);
            lab.AssertSound();

            Assert.That(run.Reservations.HasAny(0), Is.False, "予約を全て返した");
            Assert.That(c.CarryCount, Is.EqualTo(0), "運んでいた木材は置いた");
            Assert.That(Lab.Last(c, 1)[0].Reason, Is.EqualTo(ReasonKind.CancelledByPlayer));
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(10));
            Assert.That(run.StructureAt(lab.C(10, 1)), Is.EqualTo(StructureKind.None));

            // 置いた木材はすぐ別の住民が予約できる
            var dropped = FindPile(run, ItemKind.Wood);
            Assert.That(run.Reservations.TryReserveAll(run, new[] { new Reservation(1, ReserveKind.Pile, dropped, ItemKind.Wood, 10) }), Is.True);
            run.Reservations.ReleaseOwner(1);
        }

        [Test]
        public void CancellingAPartlyFedBlueprintReturnsTheDeliveredWood()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            var bed = lab.C(10, 1);
            lab.Place(StructureKind.Bed, 10, 1);
            lab.Prio(0, JobKind.Haul, 1);
            lab.Until(() => run.DeliveredAt(bed) == 10 && !lab.Col(0).HasActivity, 1000, "10 本を納め終える");

            Assert.That(run.Apply(ColonyCommand.Cancel(bed, bed)).Accepted, Is.True);
            lab.AssertSound();
            Assert.That(run.DeliveredAt(bed), Is.EqualTo(0));
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(10), "納めた木材は地面に戻る（消えない）");
            Assert.That(run.Ledger.Consumed(ItemKind.Wood), Is.EqualTo(0));
        }

        [Test]
        public void CancellingDuringConstructionEndsTheBuilderAndRefunds()
        {
            var (lab, wall) = BuildingScene();
            var run = lab.Run;
            var c = lab.Col(0);

            Assert.That(run.Apply(ColonyCommand.Cancel(wall, wall)).Accepted, Is.True);
            lab.AssertSound();
            Assert.That(Lab.Last(c, 1)[0].Action, Is.EqualTo(ActionKind.Build));
            Assert.That(Lab.Last(c, 1)[0].Reason, Is.EqualTo(ReasonKind.CancelledByPlayer));
            Assert.That(run.Reservations.HasAny(0), Is.False);
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(10), "残り 5 ＋ 戻した 5");
            Assert.That(run.WorkAt(wall), Is.EqualTo(0));
        }

        [Test]
        public void CancellingAStockpileEndsHaulersHeadingThere()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            var zone = lab.C(10, 6);
            lab.Place(StructureKind.Stockpile, 10, 6);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            lab.Until(() => c.CarryCount > 0, 600, "置き場へ運び始める");

            Assert.That(run.Apply(ColonyCommand.Cancel(zone, zone)).Accepted, Is.True);
            lab.AssertSound();
            Assert.That(run.Reservations.HasAny(0), Is.False);
            Assert.That(c.CarryCount, Is.EqualTo(0));
            Assert.That(Lab.Last(c, 1)[0].Reason, Is.EqualTo(ReasonKind.CancelledByPlayer));
        }

        private static int FindPile(ColonyRun run, ItemKind item)
        {
            for (var i = 0; i < run.CellCount; i++)
            {
                if (run.PileAt(i).Item == item) { return i; }
            }

            Assert.Fail($"{item} の山がない");
            return -1;
        }

        internal static List<int> Piles(ColonyRun run, ItemKind item)
        {
            var list = new List<int>();
            for (var i = 0; i < run.CellCount; i++)
            {
                if (run.PileAt(i).Item == item) { list.Add(i); }
            }

            return list;
        }
    }
}
