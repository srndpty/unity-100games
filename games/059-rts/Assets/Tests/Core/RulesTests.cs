using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>地図・設定・生産・採掘・戦闘・勝敗・拒否・再現性。</summary>
    public sealed class RulesTests
    {
        // ---- 地図と設定 ----

        [Test]
        public void TheDefaultMapIsPointSymmetricAndBothBasesAreReachable()
        {
            var map = MapData.Default;
            Assert.That(map.Width, Is.EqualTo(40));
            Assert.That(map.Height, Is.EqualTo(22));
            Assert.That(map.IsPointSymmetric(), Is.True);
            var m = Match.Create(Lab.Rules, 1);
            var a = Lab.BuildingOf(m, 0, BuildingKind.Base);
            var b = Lab.BuildingOf(m, 1, BuildingKind.Base);
            var cells = new List<int>();
            var start = a.Rect;
            Assert.That(new PathFinder().Find(m.Grid, start.X - 1, start.Y, PathGoal.Beside(b.Rect), cells, out _), Is.True);
            Assert.That(m.Units.Count(u => u.Side == 0 && u.Kind == UnitKind.Worker), Is.EqualTo(4));
            Assert.That(m.Units.Count(u => u.Side == 1 && u.Kind == UnitKind.Worker), Is.EqualTo(4));
            Assert.That(m.Nodes.Count(n => n.Kind == ResourceKind.Ore), Is.EqualTo(16));
            Assert.That(m.Nodes.Count(n => n.Kind == ResourceKind.Wood), Is.EqualTo(30));
        }

        private static readonly string[] _ragged = { "....", "...", "....", "...." };
        private static readonly string[] _badChar = { "....", ".x..", "....", "...." };
        private static readonly string[] _baseOutside = { "....", "....", "....", "..A." };
        private static readonly string[] _baseOnRock = { ".....", ".#...", ".....", "A...." };
        private static readonly int[] _lastLoads = { 8, 5 };
        private static readonly int[] _noSuchUnit = { 9999 };

        [Test]
        public void MapParsingRejectsBadInput()
        {
            Assert.Throws<ArgumentException>(() => MapData.Parse(_ragged), "幅がそろわない");
            Assert.Throws<ArgumentException>(() => MapData.Parse(_badChar), "使えない文字");
            Assert.Throws<ArgumentException>(() => MapData.Parse(_baseOutside), "本拠地が地図の外");
            Assert.Throws<ArgumentException>(() => MapData.Parse(_baseOnRock), "本拠地のマスが岩");
            Assert.That(Lab.Field().IsPointSymmetric(), Is.False, "本拠地がなければ対称と言わない");
        }

        [Test]
        public void ConfigValidationRejectsOutOfRangeValues()
        {
            Assert.That(new GameConfig().Validate(), Is.Empty, "既定の値");
            Assert.That(Lab.Config().Validate(), Is.Empty);
            var c = Lab.Config();
            c.Infantry.Speed = c.Infantry.Radius + 1;
            Assert.That(c.Validate(), Has.Some.Contains("Infantry.Speed"), "1 Tick の移動は半径以下");
            c = Lab.Config();
            c.Siege.Radius = Space.Half;
            Assert.That(c.Validate(), Has.Some.Contains("Siege.Radius"), "半径はマスの半分より小さい");
            c = Lab.Config();
            c.Siege.Pop = 60;
            Assert.That(c.Validate(), Is.Not.Empty);
            c = Lab.Config();
            c.Archer = null!;
            Assert.That(c.Validate(), Has.Some.Contains("Archer"));
            c = Lab.Config();
            c.Base.Size = 2;
            Assert.That(c.Validate(), Has.Some.Contains("Base.Size"));
            Assert.Throws<ArgumentException>(() => GameRules.From(c));
        }

        [Test]
        public void RulesAreACopyOfTheConfig()
        {
            var c = Lab.Config();
            var rules = GameRules.From(c);
            c.Infantry.Damage = 99;
            rules.ToConfig().Infantry.Damage = 98;
            Assert.That(rules.Damage(UnitKind.Infantry), Is.EqualTo(10));
        }

        // ---- 生産 ----

        [Test]
        public void TrainingTakesTheConfiguredTicksAndSpawnsBesideTheBuilding()
        {
            var m = Lab.Make(Lab.Setup());
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            var ticks = m.Rules.TrainTicks(UnitKind.Worker);
            Lab.Run(m, ticks - 1);
            Assert.That(m.Units, Is.Empty);
            var events = Lab.Run(m, 1);
            Assert.That(Lab.Of(events, GameEventKind.Trained), Has.Count.EqualTo(1));
            var w = m.Units.Single();
            Assert.That(hq.Rect.Chebyshev(Space.CellOf(w.Position.X), Space.CellOf(w.Position.Y)), Is.EqualTo(1));
            Assert.That(hq.Queue.Count, Is.Zero);
        }

        [Test]
        public void QueueIsLimitedAndOnlyTheRightBuildingCanTrain()
        {
            var setup = Lab.Setup(ore: 10000);
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            setup.Buildings.Add((0, BuildingKind.Depot, 8, 6, true));
            setup.Buildings.Add((0, BuildingKind.Barracks, 12, 1, false));
            var m = Lab.Make(setup);
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            var barracks = m.Buildings.First(b => b.Kind == BuildingKind.Barracks && b.Complete);
            var unfinished = m.Buildings.First(b => b.Kind == BuildingKind.Barracks && !b.Complete);
            var depot = Lab.BuildingOf(m, 0, BuildingKind.Depot);
            for (var i = 0; i < 5; i++) { Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker)); }
            Assert.That(m.Issue(0, Command.Train(hq.Id, UnitKind.Worker)), Is.EqualTo(Rejection.QueueFull));
            Assert.That(m.Issue(0, Command.Train(hq.Id, UnitKind.Infantry)), Is.EqualTo(Rejection.CannotTrain));
            Assert.That(m.Issue(0, Command.Train(barracks.Id, UnitKind.Worker)), Is.EqualTo(Rejection.CannotTrain));
            Assert.That(m.Issue(0, Command.Train(depot.Id, UnitKind.Infantry)), Is.EqualTo(Rejection.CannotTrain));
            Assert.That(m.Issue(0, Command.Train(unfinished.Id, UnitKind.Infantry)), Is.EqualTo(Rejection.NotComplete));
            Assert.That(m.Issue(0, Command.Train(barracks.Id, (UnitKind)9)), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(m.Issue(1, Command.Train(barracks.Id, UnitKind.Infantry)), Is.EqualTo(Rejection.NotYours));
            Lab.Ok(m, 0, Command.Train(barracks.Id, UnitKind.Siege));
        }

        [Test]
        public void SupplyCapHoldsTheHeadOfTheQueueWithoutBankingProgress()
        {
            var setup = Lab.Setup(ore: 10000);
            for (var i = 0; i < 10; i++) { setup.Units.Add((0, UnitKind.Worker, Lab.At(6 + (i % 5), 8 + (i / 5)))); }
            var m = Lab.Make(setup);
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            Assert.That(m.SupplyUsed(0), Is.EqualTo(10));
            Assert.That(m.SupplyCap(0), Is.EqualTo(10));
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            Lab.Ok(m, 0, Command.Train(hq.Id, UnitKind.Worker));
            var events = Lab.Run(m, m.Rules.TrainTicks(UnitKind.Worker) + 200);
            Assert.That(Lab.Of(events, GameEventKind.QueueBlocked), Has.Count.EqualTo(1), "待ち始めだけ知らせる");
            Assert.That(Lab.Of(events, GameEventKind.Trained), Is.Empty);
            Assert.That(hq.Queue.Progress, Is.EqualTo(m.Rules.TrainTicks(UnitKind.Worker)), "進みを貯めない");
            Assert.That(hq.Queue.Blocked, Is.EqualTo(QueueBlock.Supply));

            // 補給所を建てると人口が増え、先頭が出て、2 つ目は最初から作る。
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Depot, 12, 8));
            var after = Lab.RunUntil(m, x => Lab.Of(x.Events, GameEventKind.Trained).Count > 0, 2000, "先頭が出る");
            Assert.That(m.SupplyCap(0), Is.EqualTo(18));
            Assert.That(hq.Queue.Count, Is.EqualTo(1));
            Assert.That(hq.Queue.Progress, Is.Zero);
            _ = after;
        }

        [Test]
        public void CancellingTheHeadRefundsAndResetsProgressAndOtherSlotsKeepOrder()
        {
            var setup = Lab.Setup(ore: 1000, wood: 1000);
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            var m = Lab.Make(setup);
            var b = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Infantry));
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Archer));
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Siege));
            Lab.Run(m, 50);
            Assert.That(b.Queue.Progress, Is.EqualTo(50));
            var first = b.Queue.EntryId(0);
            var archer = b.Queue.EntryId(1);
            Lab.Ok(m, 0, Command.CancelTrain(b.Id, archer));
            Assert.That(b.Queue.Progress, Is.EqualTo(50), "先頭でない取り消しは進みを変えない");
            Assert.That(b.Queue[1], Is.EqualTo(UnitKind.Siege));
            Lab.Ok(m, 0, Command.CancelTrain(b.Id, first));
            Assert.That(b.Queue.Progress, Is.Zero);
            Assert.That(b.Queue[0], Is.EqualTo(UnitKind.Siege));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(1000 - 100));
            Assert.That(m.TreasuryOf(0).Wood, Is.EqualTo(1000 - 100));
            Assert.That(m.Issue(0, Command.CancelTrain(b.Id, archer)), Is.EqualTo(Rejection.NoSuchEntry), "取り消した予約は二度と取り消せない");
            Assert.That(m.Issue(0, Command.CancelTrain(b.Id, -1)), Is.EqualTo(Rejection.NoSuchEntry));
        }

        // ---- 採掘 ----

        [Test]
        public void AWorkerLoopsMiningAndDeposits()
        {
            var setup = Lab.Setup(Lab.Field(24, 14, (8, 2, 'o')), ore: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(6, 2)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, m.Nodes[0].Id));
            var events = Lab.Run(m, 600);
            var deposits = Lab.Of(events, GameEventKind.Deposited);
            Assert.That(deposits.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(deposits.Count * 8));
            Assert.That(m.Nodes[0].Amount, Is.EqualTo(800 - (Lab.Of(events, GameEventKind.Mined).Count * 8)));
        }

        [Test]
        public void TheLastLoadTakesOnlyWhatIsLeftAndTheWorkerMovesToTheNextNode()
        {
            var config = Lab.Config();
            config.OrePerNode = 13;
            var setup = Lab.Setup(Lab.Field(24, 14, (8, 2, 'o'), (9, 4, 'o')), ore: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(7, 2)));
            var m = Lab.Make(setup, config);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var first = m.Nodes.Single(n => n.X == 8);
            var second = m.Nodes.Single(n => n.X == 9);
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, first.Id));
            var events = Lab.RunUntil(m, x => x.NodeById(first.Id) == null, 800, "尽きる");
            var mined = Lab.Of(events, GameEventKind.Mined).Select(e => e.Amount).ToArray();
            Assert.That(mined, Is.EqualTo(_lastLoads));
            Assert.That(m.Grid.Passable(8, 2), Is.True, "尽きたマスは通れる");
            Assert.That(Lab.Of(events, GameEventKind.Depleted), Has.Count.EqualTo(1));
            Lab.RunUntil(m, x => x.TreasuryOf(0).Ore == 13, 600, "最後の 5 を納める");
            Lab.RunUntil(m, x => w.Phase == JobPhase.Mining, 600, "次の資源で掘る");
            Assert.That(w.NodeId, Is.EqualTo(second.Id));
        }

        [Test]
        public void WithoutABaseTheCarrierWaits()
        {
            // 本拠地を壊されると試合が終わるので、納品先が無い場面は本拠地が未完成の陣営で作る。
            var setup2 = Lab.Setup(Lab.Field(24, 14, (8, 2, 'o')), ore: 0);
            setup2.Buildings.Clear();
            setup2.Buildings.Add((0, BuildingKind.Base, 1, 1, false));
            setup2.Buildings.Add((1, BuildingKind.Base, 20, 10, true));
            setup2.Units.Add((0, UnitKind.Worker, Lab.At(7, 2)));
            var m2 = Lab.Make(setup2);
            var w2 = Lab.UnitOf(m2, 0, UnitKind.Worker);
            Lab.Ok(m2, 0, Command.Gather(new[] { w2.Id }, m2.Nodes[0].Id));
            Lab.RunUntil(m2, x => w2.CarryAmount > 0, 200, "掘る");
            Lab.Run(m2, 30);
            Assert.That(w2.Phase, Is.EqualTo(JobPhase.WaitingDrop));
            Assert.That(m2.TreasuryOf(0).Ore, Is.Zero);
        }

        // ---- 戦闘 ----

        private static (Match M, Unit A, Unit T) Duel(UnitKind attacker, int gap, GameConfig? config = null)
        {
            var c = config ?? Lab.Config();
            var rules = GameRules.From(c);
            var setup = Lab.Setup();
            var a = Lab.At(6, 6);
            var dist = rules.Radius(attacker) + rules.Range(attacker) + rules.Radius(UnitKind.Worker) + gap;
            setup.Units.Add((0, attacker, a));
            setup.Units.Add((1, UnitKind.Worker, new Vec2i(a.X + dist, a.Y)));
            var m = Lab.Make(setup, c);
            return (m, Lab.UnitOf(m, 0, attacker), Lab.UnitOf(m, 1, UnitKind.Worker));
        }

        [TestCase(UnitKind.Archer)]
        [TestCase(UnitKind.Infantry)]
        [TestCase(UnitKind.Siege)]
        public void RangeBoundaryIsInclusive(UnitKind kind)
        {
            var (m, a, t) = Duel(kind, 0);
            Lab.Ok(m, 0, Command.Attack(new[] { a.Id }, t.Id));
            var first = Lab.Run(m, 1);
            Assert.That(Lab.Of(first, GameEventKind.Attacked), Has.Count.EqualTo(1), "射程ちょうどは届く");

            var (m2, a2, t2) = Duel(kind, 1);
            Lab.Ok(m2, 0, Command.Attack(new[] { a2.Id }, t2.Id));
            var miss = Lab.Run(m2, 1);
            Assert.That(Lab.Of(miss, GameEventKind.Attacked), Is.Empty, "1 単位外は届かず近づく");
            Assert.That(a2.Phase, Is.EqualTo(JobPhase.Chasing));
        }

        [Test]
        public void AttacksFollowTheCooldownAndKillTheTarget()
        {
            var (m, a, t) = Duel(UnitKind.Archer, 0);
            Lab.Ok(m, 0, Command.Attack(new[] { a.Id }, t.Id));
            var events = Lab.RunUntil(m, x => x.UnitById(t.Id) == null, 400, "倒す");
            var ticks = Lab.Of(events, GameEventKind.Attacked).Count;
            Assert.That(ticks, Is.EqualTo(5), "体力 40 に 8 ずつ");
            Assert.That(Lab.Of(events, GameEventKind.UnitKilled).Single().Unit, Is.EqualTo(t.Id));
            Assert.That(events.Count, Is.LessThanOrEqualTo(10));
            Lab.Run(m, 2);
            Assert.That(a.Order.Kind, Is.EqualTo(OrderKind.Idle), "相手が倒れたら待機");
        }

        [Test]
        public void SiegeDamagesBuildingsMuchMoreThanUnits()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Siege, Lab.At(15, 11)));
            var m = Lab.Make(setup);
            var s = Lab.UnitOf(m, 0, UnitKind.Siege);
            var hq = Lab.BuildingOf(m, 1, BuildingKind.Base);
            Lab.Ok(m, 0, Command.Attack(new[] { s.Id }, hq.Id));
            var events = Lab.RunUntil(m, x => Lab.Of(x.Events, GameEventKind.Attacked).Count > 0, 300, "撃つ");
            Assert.That(hq.Hp, Is.EqualTo(1500 - 90));
            _ = events;
        }

        [Test]
        public void SimultaneousBlowsKillBothRegardlessOfOrder()
        {
            var c = Lab.Config();
            c.Infantry.MaxHp = 10;
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(10, 6)));
            setup.Units.Add((1, UnitKind.Infantry, new Vec2i(Lab.At(10, 6).X + 448 + 96, Lab.At(10, 6).Y)));
            var m = Lab.Make(setup, c);
            var events = Lab.Run(m, 1);
            Assert.That(Lab.Of(events, GameEventKind.Attacked), Has.Count.EqualTo(2), "待機の兵は自分から狙う");
            Assert.That(Lab.Of(events, GameEventKind.UnitKilled), Has.Count.EqualTo(2), "同じ Tick の相討ち");
            Assert.That(m.Units, Is.Empty);
        }

        [Test]
        public void IdleWorkersDoNotFightBackAndIdleSoldiersDo()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Worker, Lab.At(10, 6)));
            setup.Units.Add((1, UnitKind.Infantry, Lab.At(12, 6)));
            var m = Lab.Make(setup);
            var events = Lab.RunUntil(m, x => !x.Units.Any(u => u.Side == 0), 600, "作業員が倒れる");
            Assert.That(Lab.Of(events, GameEventKind.Attacked).All(e => e.Side == 1), Is.True);
        }

        // ---- 勝敗 ----

        [Test]
        public void DestroyingTheBaseEndsTheMatchAndLaterCommandsAreRejected()
        {
            var c = Lab.Config();
            c.Base.MaxHp = 180;
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Siege, Lab.At(15, 11)));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(5, 5)));
            var m = Lab.Make(setup, c);
            var s = Lab.UnitOf(m, 0, UnitKind.Siege);
            Lab.Ok(m, 0, Command.Attack(new[] { s.Id }, Lab.BuildingOf(m, 1, BuildingKind.Base).Id));
            var events = Lab.RunUntil(m, x => x.IsOver, 600, "決着");
            Assert.That(m.Winner, Is.EqualTo(0));
            Assert.That(Lab.Of(events, GameEventKind.GameOver).Single().Side, Is.EqualTo(0));
            var hash = m.Hash();
            var tick = m.Tick;
            Assert.That(m.Issue(0, Command.Stop(new[] { s.Id })), Is.EqualTo(Rejection.GameOver));
            Assert.That(m.Issue(0, Command.Train(Lab.BuildingOf(m, 0, BuildingKind.Base).Id, UnitKind.Worker)), Is.EqualTo(Rejection.GameOver));
            m.Step();
            Assert.That(m.Events, Is.Empty, "決着の後の Tick は出来事を残さない");
            Assert.That(m.Tick, Is.EqualTo(tick));
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void BothBasesFallingInTheSameTickIsADraw()
        {
            var c = Lab.Config();
            c.Base.MaxHp = 90;
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Siege, Lab.At(15, 11)));
            setup.Units.Add((1, UnitKind.Siege, Lab.At(8, 2)));
            var m = Lab.Make(setup, c);
            Lab.Ok(m, 0, Command.Attack(new[] { Lab.UnitOf(m, 0, UnitKind.Siege).Id }, Lab.BuildingOf(m, 1, BuildingKind.Base).Id));
            Lab.Ok(m, 1, Command.Attack(new[] { Lab.UnitOf(m, 1, UnitKind.Siege).Id }, Lab.BuildingOf(m, 0, BuildingKind.Base).Id));
            Lab.RunUntil(m, x => x.IsOver, 600, "決着");
            Assert.That(m.Winner, Is.EqualTo(-1));
        }

        // ---- 拒否は状態を変えない ----

        [Test]
        public void EveryRejectionLeavesTheStateUnchanged()
        {
            var setup = Lab.Setup(Lab.Field(24, 14, (8, 8, 'o'), (5, 10, '#')), ore: 100, wood: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(6, 6)));
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(7, 6)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(16, 6)));
            setup.Buildings.Add((0, BuildingKind.Barracks, 12, 1, false));
            setup.Buildings.Add((1, BuildingKind.Depot, 16, 1, false));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var inf = Lab.UnitOf(m, 0, UnitKind.Infantry);
            var foe = Lab.UnitOf(m, 1, UnitKind.Worker);
            var hq = Lab.BuildingOf(m, 0, BuildingKind.Base);
            var foundation = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            var foeFoundation = Lab.BuildingOf(m, 1, BuildingKind.Depot);
            var node = m.Nodes[0];
            var cases = new (int Side, Command C, Rejection R)[]
            {
                (2, Command.Stop(new[] { w.Id }), Rejection.InvalidValue),
                (0, Command.Stop(Array.Empty<int>()), Rejection.NoUnits),
                (0, Command.Stop(Enumerable.Repeat(w.Id, 201)), Rejection.TooManyUnits),
                (0, Command.Stop(new[] { w.Id, w.Id }), Rejection.DuplicateUnit),
                (0, Command.Stop(_noSuchUnit), Rejection.NoSuchUnit),
                (0, Command.Stop(new[] { foe.Id }), Rejection.NotYours),
                (0, Command.Move(new[] { w.Id }, new Vec2i(-1, 5)), Rejection.OutOfMap),
                (0, Command.Move(new[] { w.Id }, new Vec2i(5, 24 * Space.Cell)), Rejection.OutOfMap),
                (0, Command.Attack(new[] { inf.Id }, w.Id), Rejection.InvalidTarget),
                (0, Command.Attack(new[] { inf.Id }, hq.Id), Rejection.InvalidTarget),
                (0, Command.Attack(new[] { inf.Id }, node.Id), Rejection.InvalidTarget),
                (0, Command.Attack(new[] { inf.Id }, 9999), Rejection.NoSuchTarget),
                (0, Command.Gather(new[] { inf.Id }, node.Id), Rejection.NotWorker),
                (0, Command.Gather(new[] { w.Id }, hq.Id), Rejection.InvalidTarget),
                (0, Command.Gather(new[] { w.Id }, 9999), Rejection.NoSuchTarget),
                (0, Command.Build(inf.Id, BuildingKind.Depot, 8, 4), Rejection.NotWorker),
                (0, Command.Build(w.Id, BuildingKind.Base, 8, 4), Rejection.CannotBuild),
                (0, Command.Build(w.Id, (BuildingKind)7, 8, 4), Rejection.InvalidValue),
                (0, Command.Build(w.Id, BuildingKind.Depot, 23, 4), Rejection.OutOfMap),
                (0, Command.Build(w.Id, BuildingKind.Depot, -1, 4), Rejection.OutOfMap),
                (0, Command.Build(w.Id, BuildingKind.Depot, 7, 7), Rejection.BadSite),
                (0, Command.Build(w.Id, BuildingKind.Depot, 4, 9), Rejection.BadSite),
                (0, Command.Build(w.Id, BuildingKind.Depot, 2, 2), Rejection.BadSite),
                (0, Command.Build(w.Id, BuildingKind.Barracks, 8, 4), Rejection.NotEnoughResources),
                (0, Command.Resume(new[] { inf.Id }, foundation.Id), Rejection.NotWorker),
                (0, Command.Resume(new[] { w.Id }, foeFoundation.Id), Rejection.NotYours),
                (0, Command.Resume(new[] { w.Id }, hq.Id), Rejection.AlreadyComplete),
                (0, Command.Resume(new[] { w.Id }, 9999), Rejection.NoSuchBuilding),
                (0, Command.Train(9999, UnitKind.Worker), Rejection.NoSuchBuilding),
                (0, Command.Train(foundation.Id, UnitKind.Infantry), Rejection.NotComplete),
                (0, Command.CancelTrain(hq.Id, 0), Rejection.NoSuchEntry),
                (1, Command.CancelTrain(hq.Id, 0), Rejection.NotYours),
                (0, Command.CancelFoundation(hq.Id), Rejection.AlreadyComplete),
                (0, Command.CancelFoundation(foeFoundation.Id), Rejection.NotYours),
                (0, Command.CancelFoundation(9999), Rejection.NoSuchBuilding),
            };
            m.Step();
            foreach (var (side, c, r) in cases)
            {
                var hash = m.Hash();
                var events = m.Events.Count;
                Assert.That(m.Issue(side, c), Is.EqualTo(r), c.ToString());
                Assert.That(m.Hash(), Is.EqualTo(hash), c.ToString());
                Assert.That(m.Events.Count, Is.EqualTo(events));
            }
        }

        // ---- 再現性と計測 ----

        private static uint ChaosRun(int seed, int ticks)
        {
            var m = Match.Create(Lab.Rules, seed);
            var chaos = new Chaos(seed);
            for (var t = 0; t < ticks && !m.IsOver; t++)
            {
                chaos.Act(m);
                m.Step();
            }

            return m.Hash();
        }

        [Test]
        public void TheSameCommandsGiveTheSameState()
        {
            Assert.That(ChaosRun(11, 3000), Is.EqualTo(ChaosRun(11, 3000)));
            Assert.That(ChaosRun(11, 3000), Is.Not.EqualTo(ChaosRun(12, 3000)));
        }

        /// <summary>整数だけで進むので、Mono と .NET で同じ最終ハッシュになる。</summary>
        [Test]
        public void TheFinalHashIsFixedAcrossRuntimes()
        {
            Assert.That(ChaosRun(21, 4000).ToString("X8", System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(FixedHash));
        }

        private const string FixedHash = "AA6DEDE6";

        [Test]
        public void StepTimeWithManyUnitsFightingIsMeasured([Values(100, 200)] int count)
        {
            var setup = Lab.Setup(Lab.Field(40, 22), ore: 0);
            setup.Buildings.Clear();
            setup.Buildings.Add((0, BuildingKind.Base, 1, 1, true));
            setup.Buildings.Add((1, BuildingKind.Base, 36, 18, true));
            for (var i = 0; i < count / 2; i++)
            {
                var kind = (UnitKind)(1 + (i % 3));
                setup.Units.Add((0, kind, Lab.At(6 + (i % 10), 5 + (i / 10))));
                setup.Units.Add((1, kind, Lab.At(33 - (i % 10), 16 - (i / 10))));
            }

            var m = Lab.Make(setup);
            var mine = m.Units.Where(u => u.Side == 0).Select(u => u.Id).ToArray();
            var theirs = m.Units.Where(u => u.Side == 1).Select(u => u.Id).ToArray();
            Lab.Ok(m, 0, Command.AttackMove(mine, Lab.At(30, 16)));
            Lab.Ok(m, 1, Command.AttackMove(theirs, Lab.At(9, 5)));
            var samples = new List<double>();
            var sw = new Stopwatch();
            for (var t = 0; t < 600 && !m.IsOver; t++)
            {
                sw.Restart();
                m.Step();
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }

            samples.Sort();
            var p50 = samples[samples.Count / 2];
            var p95 = samples[samples.Count * 95 / 100];
            TestContext.WriteLine($"ユニット {count}：Step p50 {p50:F3} ms・p95 {p95:F3} ms・最大 {samples[samples.Count - 1]:F3} ms（{samples.Count} Tick）");
            Assert.That(p95, Is.LessThan(50.0), "1 Tick の予算（50 ms）に収まる");
        }
    }
}
