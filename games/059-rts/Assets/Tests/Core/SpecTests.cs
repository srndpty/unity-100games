using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>仕様の題材固有のテスト：資源を負数にしない・同一建設費の二重徴収なし・指示上書き時の古いジョブを破棄。</summary>
    public sealed class SpecTests
    {
        // ================================================================
        // 資源を負数にしない
        // ================================================================

        [Test]
        public void TrainingWithExactlyEnoughLeavesZeroAndTheNextIsRejectedWithoutChange()
        {
            var m = Lab.Make(Lab.Setup(ore: 50, wood: 0));
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(0));
            var hash = m.Hash();
            Assert.That(m.Issue(0, Command.Train(hq.Id, UnitKind.Worker)), Is.EqualTo(Rejection.NotEnoughResources));
            Assert.That(m.Hash(), Is.EqualTo(hash));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(0));
        }

        [Test]
        public void OneShortOfEitherResourceTakesNeither()
        {
            var setup = Lab.Setup(ore: 1000, wood: 39);
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            var m = Lab.Make(setup);
            var barracks = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            var hash = m.Hash();
            Assert.That(m.Issue(0, Command.Train(barracks.Id, UnitKind.Archer)), Is.EqualTo(Rejection.NotEnoughResources));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000));
            Assert.That(m.TreasuryOf(0).Wood, Is.EqualTo(39));
            Assert.That(m.Hash(), Is.EqualTo(hash));

            var setup2 = Lab.Setup(ore: 39, wood: 1000);
            setup2.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            var m2 = Lab.Make(setup2);
            Assert.That(m2.Issue(0, Command.Train(Lab.BuildingOf(m2, 0, BuildingKind.Barracks).Id, UnitKind.Archer)), Is.EqualTo(Rejection.NotEnoughResources));
            Assert.That(m2.TreasuryOf(0).Ore, Is.EqualTo(39));
            Assert.That(m2.TreasuryOf(0).Wood, Is.EqualTo(1000));
        }

        [Test]
        public void SpendingBetweenTheBuildOrderAndArrivalFailsTheFoundationWithoutGoingNegative()
        {
            var setup = Lab.Setup(ore: 160, wood: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(6, 6)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));

            // 歩いている間に、生産の予約で鉱石を使う（150 → 足りなくなる）。
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(110));
            var events = Lab.RunUntil(m, x => x.UnitById(w.Id)!.Order.Kind == OrderKind.Idle, 400, "建設の失敗");
            var failed = Lab.Of(events, GameEventKind.BuildFailed);
            Assert.That(failed, Has.Count.EqualTo(1));
            Assert.That(failed[0].Rejection, Is.EqualTo(Rejection.NotEnoughResources));
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Is.Empty);
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(110));
            Assert.That(m.Buildings.Count(b => b.Kind == BuildingKind.Barracks), Is.Zero);
        }

        [Test]
        public void SeveralTrainOrdersInOneTickNeverOverdraw()
        {
            var setup = Lab.Setup(ore: 130, wood: 0);
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            var m = Lab.Make(setup);
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            var barracks = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            Lab.Ok(m, 0, Command.Train(barracks.Id, UnitKind.Infantry));
            Assert.That(m.Issue(0, Command.Train(hq.Id, UnitKind.Worker)), Is.EqualTo(Rejection.NotEnoughResources));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(20));
            Assert.That(m.TreasuryOf(0).Balanced, Is.True);
        }

        [Test]
        public void ResourcesStayNonNegativeAndTheLedgerBalancesEveryTickOfARandomMatch([Values(1, 2, 3)] int seed)
        {
            var m = Match.Create(Lab.Rules, seed);
            var chaos = new Chaos(seed);
            for (var t = 0; t < 4000 && !m.IsOver; t++)
            {
                chaos.Act(m);
                m.Step();
                for (var s = 0; s < Match.Sides; s++)
                {
                    var tr = m.TreasuryOf(s);
                    Assert.That(tr.Ore, Is.GreaterThanOrEqualTo(0), $"Tick {m.Tick}");
                    Assert.That(tr.Wood, Is.GreaterThanOrEqualTo(0), $"Tick {m.Tick}");
                    Assert.That(tr.Balanced, Is.True, $"Tick {m.Tick}");
                }
            }

            Assert.That(chaos.Accepted, Is.GreaterThan(100), "乱択の指示がほとんど受け付けられていない");
        }

        // ================================================================
        // 同一建設費の二重徴収なし
        // ================================================================

        private static (Match M, Unit W, Unit W2) BuildScene(int ore = 1000)
        {
            var setup = Lab.Setup(ore: ore, wood: 1000);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(6, 6)));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(6, 8)));
            var m = Lab.Make(setup);
            return (m, Lab.UnitOf(m, 0, UnitKind.Worker, 0), Lab.UnitOf(m, 0, UnitKind.Worker, 1));
        }

        private static int Barracks(Match m) => m.Buildings.Count(b => b.Kind == BuildingKind.Barracks);

        [Test]
        public void IssuingTheSameBuildTwiceBeforeArrivalChargesOnce()
        {
            var (m, w, _) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Lab.Run(m, 5);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            var events = Lab.RunUntil(m, x => Barracks(x) == 1 && Lab.BuildingOf(x, 0, BuildingKind.Barracks).Complete, 2000, "兵舎の完成");
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Has.Count.EqualTo(1));
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000 - 150));
        }

        [Test]
        public void IssuingTheSameBuildAfterPlacementResumesWithoutPaying()
        {
            var (m, w, _) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Lab.RunUntil(m, x => Barracks(x) == 1, 400, "基礎");
            var foundation = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Assert.That(m.UnitById(w.Id)!.Order.Kind, Is.EqualTo(OrderKind.Resume), "同じ基礎の建設は続きを建てる指示になる");
            Assert.That(m.UnitById(w.Id)!.Order.Target, Is.EqualTo(foundation.Id));
            var events = Lab.RunUntil(m, x => foundation.Complete, 2000, "兵舎の完成");
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Is.Empty);
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
        }

        [Test]
        public void TwoWorkersSentToTheSameSiteShareOneFoundation()
        {
            var (m, w, w2) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Lab.Ok(m, 0, Command.Build(w2.Id, BuildingKind.Barracks, 12, 6));
            var events = Lab.RunUntil(m, x => Barracks(x) == 1 && Lab.BuildingOf(x, 0, BuildingKind.Barracks).Builders == 2, 400, "2 人で建設");
            events.AddRange(Lab.RunUntil(m, x => Lab.BuildingOf(x, 0, BuildingKind.Barracks).Complete, 2000, "兵舎の完成"));
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Has.Count.EqualTo(1));
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000 - 150));
        }

        [Test]
        public void LeavingAFoundationAndResumingWithAnotherWorkerChargesOnce()
        {
            var (m, w, w2) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Lab.RunUntil(m, x => Barracks(x) == 1, 400, "基礎");
            var foundation = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Run(m, 50);
            var progress = foundation.Progress;
            Assert.That(progress, Is.GreaterThan(0));

            // 作業員を離す：基礎は未完成のまま残り、進まない。
            Lab.Ok(m, 0, Command.Move(new[] { w.Id }, Lab.At(5, 12)));
            Lab.Run(m, 40);
            Assert.That(foundation.Complete, Is.False);
            Assert.That(foundation.Progress, Is.InRange(progress, progress + 2));
            var stalled = foundation.Progress;

            // 別の作業員が続きを建てる。
            Lab.Ok(m, 0, Command.Resume(new[] { w2.Id }, foundation.Id));
            var events = Lab.RunUntil(m, x => foundation.Complete, 2000, "兵舎の完成");
            Assert.That(foundation.Progress, Is.EqualTo(m.Rules.BuildTicks(BuildingKind.Barracks)));
            Assert.That(stalled, Is.LessThan(foundation.Progress));
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Is.Empty);
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
            Assert.That(foundation.Hp, Is.EqualTo(m.Rules.MaxHp(BuildingKind.Barracks)));
        }

        [Test]
        public void CancellingAFoundationRefundsTheWholeCostOnce()
        {
            var (m, w, _) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Depot, 12, 6));
            Lab.RunUntil(m, x => x.Buildings.Any(b => b.Kind == BuildingKind.Depot), 400, "基礎");
            var depot = Lab.BuildingOf(m, 0, BuildingKind.Depot);
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000 - 75));
            Assert.That(m.TreasuryOf(0).Wood, Is.EqualTo(1000 - 25));
            Lab.Ok(m, 0, Command.CancelFoundation(depot.Id));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000));
            Assert.That(m.TreasuryOf(0).Wood, Is.EqualTo(1000));
            Assert.That(m.Issue(0, Command.CancelFoundation(depot.Id)), Is.EqualTo(Rejection.NoSuchBuilding), "二度は返さない");
            Assert.That(m.Grid.Passable(12, 6), Is.True, "基礎のマスが空く");
            Lab.Run(m, 2);
            Assert.That(m.UnitById(w.Id)!.Order.Kind, Is.EqualTo(OrderKind.Idle));
            Assert.That(m.TreasuryOf(0).Balanced, Is.True);
        }

        [Test]
        public void AnotherWorkersBuildOnAPlacedFoundationBecomesResume()
        {
            var (m, w, w2) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 12, 6));
            Lab.RunUntil(m, x => Barracks(x) == 1, 400, "基礎");
            Assert.That(m.CheckSite(0, BuildingKind.Barracks, 12, 6), Is.EqualTo(Rejection.None));
            Assert.That(m.CheckSite(0, BuildingKind.Barracks, 13, 6), Is.EqualTo(Rejection.BadSite), "ずらした場所は重なる");
            Lab.Ok(m, 0, Command.Build(w2.Id, BuildingKind.Barracks, 12, 6));
            Assert.That(m.UnitById(w2.Id)!.Order.Kind, Is.EqualTo(OrderKind.Resume));
            Lab.RunUntil(m, x => Lab.BuildingOf(x, 0, BuildingKind.Barracks).Complete, 2000, "兵舎の完成");
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
        }

        // ================================================================
        // 指示上書き時の古いジョブを破棄
        // ================================================================

        [Test]
        public void ASecondMoveReplacesTheFirstAndOnlyTheNewJobArrives()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(6, 6)));
            var m = Lab.Make(setup);
            var u = Lab.UnitOf(m, 0, UnitKind.Infantry);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(16, 2)));
            var first = u.JobId;
            Lab.Run(m, 10);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(6, 12)));
            var second = u.JobId;
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(u.Waypoints, Is.Empty, "古い経路を捨てる");
            var events = Lab.RunUntil(m, x => u.Order.Kind == OrderKind.Idle, 400, "到着");
            var arrived = Lab.Of(events, GameEventKind.Arrived);
            Assert.That(arrived, Has.Count.EqualTo(1));
            Assert.That(arrived[0].Job, Is.EqualTo(second));
            Assert.That(Space.Distance(u.Position, Lab.At(6, 12)), Is.LessThan(Space.Cell));
            Assert.That(events.Any(e => e.Job == first), Is.False);
        }

        [Test]
        public void TwoOrdersInTheSameTickOnlyTheLaterOneTakesEffect()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(6, 6)));
            var m = Lab.Make(setup);
            var u = Lab.UnitOf(m, 0, UnitKind.Infantry);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(16, 2)));
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(6, 12)));
            Lab.RunUntil(m, x => u.Order.Kind == OrderKind.Idle, 400, "到着");
            Assert.That(Space.Distance(u.Position, Lab.At(6, 12)), Is.LessThan(Space.Cell));
        }

        private static (Match M, Unit W, ResourceNode Node) GatherScene()
        {
            var setup = Lab.Setup(Lab.Field(24, 14, (8, 2, 'o')));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(7, 2)));
            var m = Lab.Make(setup);
            return (m, Lab.UnitOf(m, 0, UnitKind.Worker), m.Nodes[0]);
        }

        [Test]
        public void MovingAMiningWorkerDropsTheMiningAndNothingIsTaken()
        {
            var (m, w, node) = GatherScene();
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, node.Id));
            Lab.RunUntil(m, x => w.Phase == JobPhase.Mining, 100, "採掘");
            Lab.Run(m, m.Rules.GatherTicks - 5);
            Lab.Ok(m, 0, Command.Move(new[] { w.Id }, Lab.At(12, 10)));
            var events = Lab.Run(m, 200);
            Assert.That(Lab.Of(events, GameEventKind.Mined), Is.Empty, "途中の採掘は実らない");
            Assert.That(node.Amount, Is.EqualTo(m.Rules.OrePerNode));
            Assert.That(w.CarryAmount, Is.Zero);
            Assert.That(w.Timer, Is.Zero);
            Assert.That(w.NodeId, Is.EqualTo(-1));
        }

        [Test]
        public void CargoSurvivesAMoveAndIsDepositedOnTheNextGather()
        {
            var (m, w, node) = GatherScene();
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, node.Id));
            Lab.RunUntil(m, x => w.CarryAmount > 0, 200, "掘り終わる");
            Lab.Ok(m, 0, Command.Move(new[] { w.Id }, Lab.At(12, 10)));
            var events = Lab.RunUntil(m, x => w.Order.Kind == OrderKind.Idle, 400, "到着");
            Assert.That(Lab.Of(events, GameEventKind.Deposited), Is.Empty, "移動の間は納めない");
            Assert.That(w.CarryAmount, Is.EqualTo(m.Rules.CarryAmount), "運んでいる資源は捨てない");
            var ore = m.TreasuryOf(0).Ore;
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, node.Id));
            Assert.That(w.Phase, Is.EqualTo(JobPhase.ToDrop), "運んでいれば先に納める");
            Lab.RunUntil(m, x => x.TreasuryOf(0).Ore > ore, 400, "納品");
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(ore + m.Rules.CarryAmount));
        }

        [Test]
        public void MovingAWorkerBeforeItReachesTheSiteNeverPlacesOrCharges()
        {
            var (m, w, _) = BuildScene();
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 16, 6));
            Lab.Run(m, 10);
            Lab.Ok(m, 0, Command.Move(new[] { w.Id }, Lab.At(5, 12)));
            var events = Lab.Run(m, 600);
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Is.Empty);
            Assert.That(m.TreasuryOf(0).Payments, Is.Zero);
            Assert.That(Barracks(m), Is.Zero);
        }

        [Test]
        public void StoppingAnAttackingWorkerEndsItsAttacks()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Worker, Lab.At(10, 6)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(11, 6)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var foe = Lab.UnitOf(m, 1, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Attack(new[] { w.Id }, foe.Id));
            var events = Lab.Run(m, 30);
            Assert.That(Lab.Of(events, GameEventKind.Attacked).Count(e => e.Unit == w.Id), Is.GreaterThan(0));
            Lab.Ok(m, 0, Command.Stop(new[] { w.Id }));
            var after = Lab.Run(m, 100);
            Assert.That(Lab.Of(after, GameEventKind.Attacked).Where(e => e.Unit == w.Id), Is.Empty);
            Assert.That(w.TargetId, Is.EqualTo(-1));
        }

        [Test]
        public void MovingAnAttackingSoldierAwayStopsItsAttacksWhileMoving()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(10, 6)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(11, 6)));
            var m = Lab.Make(setup);
            var u = Lab.UnitOf(m, 0, UnitKind.Infantry);
            var foe = Lab.UnitOf(m, 1, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Attack(new[] { u.Id }, foe.Id));
            Lab.Run(m, 3);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(2, 12)));
            var moving = u.JobId;
            var events = Lab.RunUntil(m, x => u.Order.Kind == OrderKind.Idle, 400, "到着");
            Assert.That(Lab.Of(events, GameEventKind.Attacked).Where(e => e.Unit == u.Id), Is.Empty, "移動の指示の間は戦わない");
            Assert.That(Lab.Of(events, GameEventKind.Arrived).Single(e => e.Unit == u.Id).Job, Is.EqualTo(moving));
        }
    }
}
