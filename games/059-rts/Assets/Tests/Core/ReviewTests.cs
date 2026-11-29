using System.Collections.Generic;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// コードレビューの指摘の回帰テスト：予約の番号での取り消し・待ちの理由・行けない採掘と建設・移動の終わり方・敵がいる場所の建設・
    /// 狭い所の押し出し・世界全体の資源の保存・地形を含む状態のハッシュ。
    /// </summary>
    public sealed class ReviewTests
    {
        // ---- 生産の予約の番号（P2-4） ----

        [Test]
        public void CancellingByEntryIdHitsTheSameEntryAfterTheHeadCompletes()
        {
            var setup = Lab.Setup(ore: 1000, wood: 1000);
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
            var m = Lab.Make(setup);
            var b = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Infantry));
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Archer));
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Siege));
            var infantry = b.Queue.EntryId(0);
            var archer = b.Queue.EntryId(1);

            // 画面に出ていた並び（歩兵・弓兵・攻城）のまま、取り消す前に歩兵が完成して並びがずれる。
            Lab.Run(m, m.Rules.TrainTicks(UnitKind.Infantry));
            Assert.That(b.Queue[0], Is.EqualTo(UnitKind.Archer));
            Lab.Ok(m, 0, Command.CancelTrain(b.Id, archer));
            Assert.That(b.Queue.Count, Is.EqualTo(1));
            Assert.That(b.Queue[0], Is.EqualTo(UnitKind.Siege), "弓兵を取り消し、攻城は残る");
            Assert.That(m.TreasuryOf(0).RefundOre, Is.EqualTo(40));
            var hash = m.Hash();
            Assert.That(m.Issue(0, Command.CancelTrain(b.Id, infantry)), Is.EqualTo(Rejection.NoSuchEntry), "完成した予約は取り消せない");
            Assert.That(m.Issue(0, Command.CancelTrain(b.Id, archer)), Is.EqualTo(Rejection.NoSuchEntry), "同じ予約を二度は取り消せない");
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void AQueueWithNowhereToSpawnWaitsWithItsOwnReason()
        {
            // 兵舎の周り 1 マスを全て岩で囲む。
            var marks = new List<(int, int, char)>();
            for (var x = 7; x <= 11; x++)
            {
                marks.Add((x, 4, '#'));
                marks.Add((x, 8, '#'));
            }

            for (var y = 5; y <= 7; y++)
            {
                marks.Add((7, y, '#'));
                marks.Add((11, y, '#'));
            }

            var setup = Lab.Setup(Lab.Field(24, 14, marks.ToArray()));
            setup.Buildings.Add((0, BuildingKind.Barracks, 8, 5, true));
            var m = Lab.Make(setup);
            var b = Lab.BuildingOf(m, 0, BuildingKind.Barracks);
            Lab.Ok(m, 0, Command.Train(b.Id, UnitKind.Infantry));
            var events = Lab.Run(m, m.Rules.TrainTicks(UnitKind.Infantry) + 20);
            var blocked = Lab.Of(events, GameEventKind.QueueBlocked).Single();
            Assert.That((QueueBlock)blocked.Other, Is.EqualTo(QueueBlock.NoSpace), "人口ではなく出る所が無い");
            Assert.That(b.Queue.Blocked, Is.EqualTo(QueueBlock.NoSpace));
        }

        // ---- 行けない採掘・建設（P2-3） ----

        /// <summary>(15〜17, 4〜6) を岩の輪で囲んだ面（中は空き）。<paramref name="extra"/> で文字を足す。</summary>
        private static MapData Enclosure(params (int X, int Y, char C)[] extra)
        {
            var marks = new List<(int, int, char)>();
            for (var x = 14; x <= 18; x++)
            {
                marks.Add((x, 3, '#'));
                marks.Add((x, 7, '#'));
            }

            for (var y = 4; y <= 6; y++)
            {
                marks.Add((14, y, '#'));
                marks.Add((18, y, '#'));
            }

            marks.AddRange(extra);
            return Lab.Field(24, 14, marks.ToArray());
        }

        [Test]
        public void GatheringAnUnreachableNodeSwitchesToAReachableOne()
        {
            var setup = Lab.Setup(Enclosure((16, 5, 'o'), (10, 8, 'o')), ore: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 4)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var inside = m.Nodes.Single(n => n.X == 16);
            var outside = m.Nodes.Single(n => n.X == 10);
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, inside.Id));
            Lab.Run(m, 2);
            Assert.That(w.NodeId, Is.EqualTo(outside.Id), "囲まれた資源から、行ける資源へ替える");
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Gather));
            Lab.RunUntil(m, x => x.TreasuryOf(0).Ore > 0, 600, "行ける資源で掘って納める");
        }

        [Test]
        public void GatheringWithNoReachableNodeFailsBackToIdle()
        {
            var setup = Lab.Setup(Enclosure((16, 5, 'o')), ore: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 4)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, m.Nodes[0].Id));
            var events = Lab.Run(m, 5);
            var failed = Lab.Of(events, GameEventKind.JobFailed).Single();
            Assert.That(failed.Rejection, Is.EqualTo(Rejection.Unreachable));
            Assert.That((OrderKind)failed.Amount, Is.EqualTo(OrderKind.Gather));
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Idle), "待機に戻り、割り振り直せる");
        }

        [Test]
        public void BuildingAtAnUnreachableSiteFailsWithoutPaying()
        {
            var setup = Lab.Setup(Enclosure());
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 4)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Depot, 15, 4));
            var events = Lab.Run(m, 5);
            var failed = Lab.Of(events, GameEventKind.BuildFailed).Single();
            Assert.That(failed.Rejection, Is.EqualTo(Rejection.Unreachable));
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Idle));
            Assert.That(m.TreasuryOf(0).Payments, Is.Zero);
        }

        [Test]
        public void ResumingAnUnreachableFoundationKeepsTheFoundationAndFreesTheWorker()
        {
            var setup = Lab.Setup(Enclosure());
            setup.Buildings.Add((0, BuildingKind.Depot, 15, 4, false));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 4)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var site = Lab.BuildingOf(m, 0, BuildingKind.Depot);
            Lab.Ok(m, 0, Command.Resume(new[] { w.Id }, site.Id));
            var events = Lab.Run(m, 5);
            Assert.That(Lab.Of(events, GameEventKind.JobFailed).Single().Rejection, Is.EqualTo(Rejection.Unreachable));
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Idle));
            Assert.That(m.BuildingById(site.Id), Is.Not.Null, "基礎は残る");
        }

        [Test]
        public void AnUnreachableDropKeepsTheCargoAndRetries()
        {
            // 本拠地を岩で囲む（作業員は外で資源を掘る）。納め先へ行けなくても運んだ資源は捨てず、指示も終えない。
            var marks = new List<(int, int, char)>();
            for (var x = 0; x <= 4; x++) { marks.Add((x, 4, '#')); }
            for (var y = 0; y <= 4; y++) { marks.Add((4, y, '#')); }
            var setup = Lab.Setup(Lab.Field(24, 14, marks.Concat(new[] { (8, 8, 'o') }).ToArray()), ore: 0);
            setup.Units.Add((0, UnitKind.Worker, Lab.At(7, 8)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Gather(new[] { w.Id }, m.Nodes[0].Id));
            Lab.RunUntil(m, x => w.CarryAmount > 0, 200, "掘る");
            var searches = 0;
            for (var t = 0; t < 600; t++)
            {
                m.Step();
                searches += m.PathSearches;
            }

            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Gather));
            Assert.That(w.CarryAmount, Is.EqualTo(m.Rules.CarryAmount), "運んだ資源は捨てない");
            Assert.That(m.TreasuryOf(0).Ore, Is.Zero);
            Assert.That(searches, Is.InRange(1, 600 / m.Rules.StuckTicks + 2), "毎 Tick 引き直さず、詰まりの間隔で引き直す");
        }

        // ---- 移動の終わり方（P2-7） ----

        private static ArrivalReason ArrivalOf(List<GameEvent> events, int unit) => (ArrivalReason)Lab.Of(events, GameEventKind.Arrived).Single(e => e.Unit == unit).Other;

        [Test]
        public void ArrivalReasonsSeparateReachedNearestReachableAndBlocked()
        {
            // 着いた。
            var open = Lab.Setup(Enclosure());
            open.Units.Add((0, UnitKind.Infantry, Lab.At(6, 10)));
            var m1 = Lab.Make(open);
            var u1 = Lab.UnitOf(m1, 0, UnitKind.Infantry);
            Lab.Ok(m1, 0, Command.Move(new[] { u1.Id }, Lab.At(11, 10)));
            Assert.That(ArrivalOf(Lab.RunUntil(m1, x => u1.Order.Kind == OrderKind.Idle, 400, "到着"), u1.Id), Is.EqualTo(ArrivalReason.Reached));

            // 囲まれた所へ：行ける中で最も近い所で止まる。
            var closed = Lab.Setup(Enclosure());
            closed.Units.Add((0, UnitKind.Infantry, Lab.At(8, 5)));
            var m2 = Lab.Make(closed);
            var u2 = Lab.UnitOf(m2, 0, UnitKind.Infantry);
            Lab.Ok(m2, 0, Command.Move(new[] { u2.Id }, Lab.At(16, 5)));
            Assert.That(ArrivalOf(Lab.RunUntil(m2, x => u2.Order.Kind == OrderKind.Idle, 600, "止まる"), u2.Id), Is.EqualTo(ArrivalReason.NearestReachable));

            // 行き止まりの通路の奥を、止まっている味方の攻城 2 体（幅 1 マスの通路ではすれ違えない）がふさぐ：経路はあるが阻まれる。
            var marks = new List<(int, int, char)>();
            for (var x = 10; x <= 16; x++)
            {
                marks.Add((x, 5, '#'));
                marks.Add((x, 7, '#'));
            }

            marks.Add((16, 6, '#'));
            var lane = Lab.Setup(Lab.Field(24, 14, marks.ToArray()));
            lane.Units.Add((0, UnitKind.Siege, Lab.At(14, 6)));
            lane.Units.Add((0, UnitKind.Siege, Lab.At(15, 6)));
            lane.Units.Add((0, UnitKind.Archer, Lab.At(7, 6)));
            var m3 = Lab.Make(lane);
            var u3 = Lab.UnitOf(m3, 0, UnitKind.Archer);
            Lab.Ok(m3, 0, Command.Move(new[] { u3.Id }, Lab.At(15, 6)));
            Assert.That(ArrivalOf(Lab.RunUntil(m3, x => u3.Order.Kind == OrderKind.Idle, 1200, "止まる"), u3.Id), Is.EqualTo(ArrivalReason.Blocked));
            Assert.That(Lab.WallViolations(m3), Is.Empty);
        }

        // ---- 建設と押し出し（P2-8） ----

        [Test]
        public void AnEnemyOnTheSiteBlocksTheFoundation()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 6)));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(2, 11)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(12, 7)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var far = Lab.UnitOf(m, 0, UnitKind.Worker, 1);
            Assert.That(m.CheckSite(0, BuildingKind.Depot, 12, 6), Is.EqualTo(Rejection.Occupied));
            var hash = m.Hash();
            Assert.That(m.Issue(0, Command.Build(w.Id, BuildingKind.Depot, 12, 6)), Is.EqualTo(Rejection.Occupied));
            Assert.That(m.Hash(), Is.EqualTo(hash));

            // 受け付けた後、着く前に敵が入ってきた：基礎を置かず、払わない。
            var foe = Lab.UnitOf(m, 1, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Build(far.Id, BuildingKind.Depot, 12, 10));
            Lab.Ok(m, 1, Command.Move(new[] { foe.Id }, Lab.At(13, 11)));
            var events = Lab.RunUntil(m, x => far.Order.Kind == OrderKind.Idle, 400, "建設の終わり");
            Assert.That(Lab.Of(events, GameEventKind.BuildFailed).Single().Rejection, Is.EqualTo(Rejection.Occupied));
            Assert.That(m.TreasuryOf(0).Payments, Is.Zero);
            Assert.That(m.Buildings.Count(b => b.Kind == BuildingKind.Depot), Is.Zero);
        }

        [Test]
        public void OwnUnitsOnTheSiteAreMovedToAnOpenCellEvenInANarrowSpot()
        {
            // 左は岩の列、右は岩の列：補給所（11〜12 列）を置くと、左右へは押し出せない。
            var marks = new List<(int, int, char)>();
            for (var y = 2; y <= 9; y++)
            {
                marks.Add((10, y, '#'));
                marks.Add((13, y, '#'));
            }

            var setup = Lab.Setup(Lab.Field(24, 14, marks.ToArray()));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(11, 9)));
            setup.Units.Add((0, UnitKind.Infantry, new Vec2i(12 * Space.Cell, 6 * Space.Cell)));
            var m = Lab.Make(setup);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            var inf = Lab.UnitOf(m, 0, UnitKind.Infantry);
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Depot, 11, 5));
            Lab.RunUntil(m, x => x.Buildings.Any(b => b.Kind == BuildingKind.Depot), 200, "基礎");
            var rect = new CellRect(11, 5, 2, 2);
            long r = m.Rules.Radius(UnitKind.Infantry);
            Assert.That(rect.DistanceSquared(inf.Position), Is.GreaterThanOrEqualTo(r * r), "基礎の外へ出る");
            Assert.That(m.Grid.Passable(Space.CellOf(inf.Position.X), Space.CellOf(inf.Position.Y)), Is.True, "通れるマスへ");
            Lab.Run(m, 20);
            Assert.That(Lab.WallViolations(m), Is.Empty);
        }

        [Test]
        public void TwoSidesPlacingOnTheSameSiteInOneTickChargeOnlyTheFirst()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Worker, Lab.At(11, 6)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(14, 7)));
            var m = Lab.Make(setup);
            Lab.Ok(m, 0, Command.Build(Lab.UnitOf(m, 0, UnitKind.Worker).Id, BuildingKind.Depot, 12, 6));
            Lab.Ok(m, 1, Command.Build(Lab.UnitOf(m, 1, UnitKind.Worker).Id, BuildingKind.Depot, 12, 6));
            var events = Lab.Run(m, 3);
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Has.Count.EqualTo(1));
            Assert.That(Lab.Of(events, GameEventKind.BuildFailed).Single().Rejection, Is.EqualTo(Rejection.BadSite));
            Assert.That(m.TreasuryOf(0).Payments + m.TreasuryOf(1).Payments, Is.EqualTo(1));
        }

        // ---- PR のレビュー：追跡の終点・建物の数の上限 ----

        [Test]
        public void AChaserRepathsWhenTheTargetStopsJustOutOfRangeNearTheOldGoal()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(5, 6)));
            setup.Units.Add((1, UnitKind.Worker, Lab.At(10, 6)));
            var m = Lab.Make(setup);
            var inf = Lab.UnitOf(m, 0, UnitKind.Infantry);
            var foe = Lab.UnitOf(m, 1, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Attack(new[] { inf.Id }, foe.Id));
            m.Step();

            // 相手は 1 マスより少しだけ（900）動いて止まる：追う経路の目標は引き直しの条件（1 マス）の内側のまま。
            Lab.Ok(m, 1, Command.Move(new[] { foe.Id }, new Vec2i(foe.Position.X + 900, foe.Position.Y)));
            var events = Lab.RunUntil(m, x => Lab.Of(x.Events, GameEventKind.Attacked).Any(e => e.Unit == inf.Id), 300, "追いついて攻撃");
            Assert.That(inf.Phase, Is.EqualTo(JobPhase.Attacking));
            _ = events;
        }

        [Test]
        public void TheBuildingLimitIsCheckedWhenIssuingAndWhenPlacing()
        {
            var c = Lab.Config();
            c.MaxBuildings = 3;
            var setup = Lab.Setup();
            setup.Buildings.Add((0, BuildingKind.Depot, 12, 1, true));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 6)));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(8, 9)));
            var m = Lab.Make(setup, c);
            var w0 = Lab.UnitOf(m, 0, UnitKind.Worker, 0);
            var w1 = Lab.UnitOf(m, 0, UnitKind.Worker, 1);
            Assert.That(m.BuildingCount(0), Is.EqualTo(2));

            // 受付の時点では 2 つなので両方受け付け、先に置いた 1 つで上限に達し、後の 1 つは置かない。
            Lab.Ok(m, 0, Command.Build(w0.Id, BuildingKind.Depot, 10, 6));
            Lab.Ok(m, 0, Command.Build(w1.Id, BuildingKind.Depot, 10, 10));
            var events = Lab.RunUntil(m, x => w0.Order.Kind != OrderKind.Build && w1.Order.Kind != OrderKind.Build, 400, "両方の建設の結果");
            Assert.That(Lab.Of(events, GameEventKind.FoundationPlaced), Has.Count.EqualTo(1));
            Assert.That(Lab.Of(events, GameEventKind.BuildFailed).Single().Rejection, Is.EqualTo(Rejection.BuildingLimit));
            Assert.That(m.TreasuryOf(0).Payments, Is.EqualTo(1));
            Assert.That(m.CheckSite(0, BuildingKind.Depot, 14, 10), Is.EqualTo(Rejection.BuildingLimit));
            var hash = m.Hash();
            Assert.That(m.Issue(0, Command.Build(w1.Id, BuildingKind.Depot, 14, 10)), Is.EqualTo(Rejection.BuildingLimit));
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }

        // ---- 世界全体の資源の保存と状態のハッシュ（7.2・P3-6） ----

        [Test]
        public void WorldResourcesAreConservedEveryTick([Values(4, 5)] int seed)
        {
            var m = Match.Create(Lab.Rules, seed);
            var ore0 = m.Nodes.Where(n => n.Kind == ResourceKind.Ore).Sum(n => (long)n.Amount);
            var wood0 = m.Nodes.Where(n => n.Kind == ResourceKind.Wood).Sum(n => (long)n.Amount);
            var chaos = new Chaos(seed);
            for (var t = 0; t < 4000 && !m.IsOver; t++)
            {
                chaos.Act(m);
                m.Step();
                long Left(ResourceKind k) => m.Nodes.Where(n => n.Kind == k).Sum(n => (long)n.Amount);
                long Carried(ResourceKind k) => m.Units.Where(u => u.CarryKind == k).Sum(u => (long)u.CarryAmount);
                var income = m.TreasuryOf(0).IncomeOre + m.TreasuryOf(1).IncomeOre;
                var incomeWood = m.TreasuryOf(0).IncomeWood + m.TreasuryOf(1).IncomeWood;
                Assert.That(Left(ResourceKind.Ore) + Carried(ResourceKind.Ore) + income + m.LostOre, Is.EqualTo(ore0), $"鉱石 Tick {m.Tick}");
                Assert.That(Left(ResourceKind.Wood) + Carried(ResourceKind.Wood) + incomeWood + m.LostWood, Is.EqualTo(wood0), $"木材 Tick {m.Tick}");
            }
        }

        [Test]
        public void TheHashDistinguishesDifferentTerrain()
        {
            var a = Lab.Make(Lab.Setup(Lab.Field(24, 14, (12, 12, '#'))));
            var b = Lab.Make(Lab.Setup(Lab.Field(24, 14, (12, 11, '#'))));
            Assert.That(a.Grid.Version, Is.EqualTo(b.Grid.Version));
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()));
        }
    }
}
