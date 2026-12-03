using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>中断（休息 0・経路の喪失・倒れる）と、行動理由の記録、勝敗。</summary>
    public sealed class InterruptTests
    {
        [Test]
        public void ExhaustionInterruptsWorkAndSleepsOnTheSpotUntilRested()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            var wall = lab.C(8, 3);
            lab.Place(StructureKind.Wall, 8, 3);
            lab.Prio(0, JobKind.Build, 1);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            lab.Until(() => c.Action == ActionKind.Build && run.WorkAt(wall) > 0, 600, "建設が始まる");
            var cell = c.Cell;
            c.Rest = 0;

            lab.Step();
            Assert.That(Lab.Logged(c, true, ActionKind.Build, ReasonKind.ExhaustedInterrupt), Is.True);
            Assert.That(c.Action, Is.EqualTo(ActionKind.Sleep));
            Assert.That(c.LastReason, Is.EqualTo(ReasonKind.Exhausted));
            Assert.That(c.Sleeping, Is.True, "その場で眠る（ベッドへ歩かない）");
            Assert.That(c.Cell, Is.EqualTo(cell));

            lab.Until(() => c.Rest == run.Rules.NeedMax, 5000, "休息が満ちる");
            lab.Until(() => run.IsBuilt(wall), 1000, "起きて建設に戻る");
            Assert.That(Lab.Logged(c, true, ActionKind.Sleep, ReasonKind.Completed), Is.True);
        }

        [Test]
        public void StarvingWakesASleeperToEat()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(5, 3), ItemKind.Meal, 1);
            var c = lab.Col(0);
            c.Rest = run.Rules.TiredBelow - 1;
            lab.Step();
            Assert.That(c.Sleeping, Is.True, "疲れて床で眠る");

            c.Hunger = run.Rules.StarvingBelow - 1;
            lab.Step();
            Assert.That(Lab.Logged(c, true, ActionKind.Sleep, ReasonKind.StarvingInterrupt), Is.True);
            Assert.That(c.Action, Is.EqualTo(ActionKind.Eat));
        }

        [Test]
        public void PrefersABedToTheGround()
        {
            var lab = new Lab();
            var run = lab.Run;
            var bed = lab.C(6, 4);
            run.BuildNow(bed, StructureKind.Bed);
            var c = lab.Col(0);
            c.Rest = run.Rules.TiredBelow - 1;
            lab.Step();
            Assert.That(c.Action, Is.EqualTo(ActionKind.Sleep));
            Assert.That(c.ActionTarget, Is.EqualTo(bed));
            Assert.That(run.Reservations.TargetOwner(bed), Is.EqualTo(0));

            // 2 人目はベッドが予約済みなので床で寝る（待つ行動を終えた次の選び直しで）
            var d = lab.Col(1);
            d.Rest = run.Rules.TiredBelow - 1;
            lab.Until(() => d.Sleeping, run.Rules.IdleTicks + 5, "2 人目が眠る");
            Assert.That(d.ActionTarget, Is.EqualTo(-1));
        }

        [Test]
        public void WallingOffTheDestinationEndsTheJobWithNoPath()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            lab.Place(StructureKind.Bed, 10, 1);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            lab.Until(() => c.CarryCount > 0, 600, "運び始める");

            foreach (var (x, y) in new[] { (9, 1), (11, 1), (10, 2), (10, 0) }) { run.BuildNow(lab.C(x, y), StructureKind.Wall); }
            lab.Until(() => !c.HasActivity || c.Action != ActionKind.Haul, 400, "運搬が終わる");

            Assert.That(Lab.Logged(c, true, ActionKind.Haul, ReasonKind.NoPath), Is.True);
            Assert.That(c.CarryCount, Is.EqualTo(0));
            Assert.That(run.Reservations.TargetOwner(lab.C(10, 1)), Is.EqualTo(-1));
        }

        [Test]
        public void TreesNeedAReachableNeighbor()
        {
            var lab = new Lab();
            var run = lab.Run;
            lab.Prio(0, JobKind.Chop, 1);
            Assert.That(run.Apply(ColonyCommand.Chop(lab.C(0, 7), lab.C(0, 7))).Accepted, Is.True);
            lab.Step();
            Assert.That(lab.Col(0).Action, Is.EqualTo(ActionKind.Idle), "(0,7) の隣は木なので届かない");
            Assert.That(lab.Col(0).LastCandidates, Has.Some.Matches<Candidate>(x => x.Action == ActionKind.Chop && !x.Available));

            Assert.That(run.Apply(ColonyCommand.Chop(lab.C(1, 7), lab.C(1, 7))).Accepted, Is.True);
            lab.Until(() => run.Ledger.TreesChopped == 2, 3000, "手前の木から 2 本切る");
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(2 * run.Rules.ChopYield));
        }

        [Test]
        public void ColonistsCollapseAfterStarvingAndAllCollapsedLoses()
        {
            var lab = new Lab(c => c.StarveTicks = 30);
            var run = lab.Run;
            for (var i = 0; i < 3; i++) { lab.Col(i).Hunger = 1; }

            lab.Until(() => run.Finished, 200, "全員倒れる");
            Assert.That(run.Result, Is.EqualTo(ColonyOutcome.Lost));
            Assert.That(run.AliveCount, Is.EqualTo(0));
            Assert.That(lab.Col(0).CollapsedAt, Is.EqualTo(29), "空腹 0 が 30 Tick 続いた Tick（0 始まり）");

            // 決着後の命令は拒否し、Tick は進まず出来事は消える
            var hash = run.StateHash();
            var tick = run.Tick;
            Assert.That(run.Apply(ColonyCommand.Place(StructureKind.Stockpile, lab.C(5, 5), lab.C(5, 5))).Reason, Is.EqualTo(Reject.Finished));
            run.Step();
            Assert.That(run.Tick, Is.EqualTo(tick));
            Assert.That(run.Events, Is.Empty);
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void CollapseReleasesReservationsAndDropsCarriedItems()
        {
            var lab = new Lab(c => c.StarveTicks = 1);
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            lab.Place(StructureKind.Bed, 10, 1);
            lab.Prio(0, JobKind.Haul, 1);
            var c = lab.Col(0);
            lab.Until(() => c.CarryCount > 0, 600, "運び始める");
            c.Hunger = 0;
            lab.Step();
            Assert.That(c.Alive, Is.False);
            Assert.That(run.Reservations.HasAny(0), Is.False);
            Assert.That(run.Stock(ItemKind.Wood), Is.EqualTo(10));
            Assert.That(Lab.Last(c, 1)[0].Reason, Is.EqualTo(ReasonKind.Collapsed));
        }

        [Test]
        public void SurvivingTheLastDayWins()
        {
            var lab = new Lab(c =>
            {
                c.Days = 1;
                c.DayTicks = 300;
                c.NightStart = 200;
            });
            var run = lab.Run;
            lab.Until(() => run.Finished, 400, "1 日が終わる");
            Assert.That(run.Result, Is.EqualTo(ColonyOutcome.Won));
            Assert.That(run.Tick, Is.EqualTo(300));
            Assert.That(run.Events, Has.Some.Matches<ColonyEvent>(e => e.Kind == ColonyEventKind.Won));
            Assert.That(run.Day, Is.EqualTo(1));
        }

        [Test]
        public void DarknessHalvesWorkUnlessATorchLightsIt()
        {
            var lab = new Lab(c =>
            {
                c.DayTicks = 300;
                c.NightStart = 1;
            });
            var run = lab.Run;
            run.Step();
            Assert.That(run.IsNight, Is.True);
            var cell = lab.C(8, 3);
            Assert.That(run.IsLit(cell), Is.False);
            run.BuildNow(lab.C(9, 3), StructureKind.Torch);
            Assert.That(run.IsLit(cell), Is.True);
            Assert.That(run.IsLit(lab.C(5, 3)), Is.False, "明かりの外（4 マス）");
        }

        [Test]
        public void EveryDecisionIsLoggedWithItsCandidates()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 10);
            lab.Place(StructureKind.Wall, 8, 3);
            lab.Prio(0, JobKind.Haul, 2);
            lab.Prio(0, JobKind.Build, 1);
            var c = lab.Col(0);
            lab.Step();

            var start = Lab.Last(c, 1)[0];
            Assert.That(start.IsEnd, Is.False);
            Assert.That(start.Action, Is.EqualTo(ActionKind.Haul));
            Assert.That(start.Reason, Is.EqualTo(ReasonKind.Priority));
            Assert.That(start.Tick, Is.EqualTo(0));

            // 比べた候補：建設（材料がまだ → 対象なし）と運搬（効用 ＝ 優先度 2 の値 − 歩く全ての区間：山 (4,3) まで 2 マス・設計図 (8,3) まで 4 マス）
            var cands = c.LastCandidates;
            Assert.That(cands[0].Action, Is.EqualTo(ActionKind.Haul));
            Assert.That(cands[0].Available, Is.True);
            Assert.That(cands[0].Utility, Is.EqualTo(run.Rules.WorkUtility(2, 6 * run.Rules.MoveTicks)));
            Assert.That(cands, Has.Some.Matches<Candidate>(x => x.Action == ActionKind.Build && !x.Available));

            // 記録は上限で古いものから捨てる
            lab.Steps(3000);
            Assert.That(c.Log.Count, Is.LessThanOrEqualTo(Colonist.LogCapacity));
        }
    }
}
