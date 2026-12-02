using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>中心課題：機械レシピと搬送を独立 Tick。重点：処理量・滞留の計測。</summary>
    public sealed class PhaseTests
    {
        private static Lab Busy()
        {
            var lab = Lab.Chain();
            lab.Steps(1200);
            return lab;
        }

        [Test]
        public void MachineStepDoesNotTouchConveyors()
        {
            var lab = Busy();
            for (var i = 0; i < 200; i++)
            {
                var conveyors = lab.Run.ConveyorHash();
                lab.Run.Meter.Begin(lab.Run.Ticks);
                MachineStep.Run(lab.Run, lab.Run.Ticks);
                Assert.That(lab.Run.ConveyorHash(), Is.EqualTo(conveyors));
                Handoff.Run(lab.Run);
                BeltStep.Run(lab.Run);
            }
        }

        [Test]
        public void BeltStepDoesNotTouchMachines()
        {
            var lab = Busy();
            for (var i = 0; i < 200; i++)
            {
                lab.Run.Meter.Begin(lab.Run.Ticks);
                MachineStep.Run(lab.Run, lab.Run.Ticks);
                Handoff.Run(lab.Run);
                var machines = lab.Run.MachineHash();
                BeltStep.Run(lab.Run);
                Assert.That(lab.Run.MachineHash(), Is.EqualTo(machines));
            }
        }

        [Test]
        public void RecipeTimeDoesNotChangeHowBeltsMove()
        {
            // 採掘とコンベヤだけの網（精錬炉・組立機なし）は、精錬・組立の時間を変えても毎 Tick 同じ
            static Lab Mine(int smelt, int assemble)
            {
                var lab = new Lab(Lab.OpenMap, c => { c.SmeltTicks = smelt; c.AssembleTicks = assemble; });
                lab.Place(BuildingKind.Miner, 0, 7, Dir.Down);
                lab.Place(BuildingKind.Miner, 1, 6, Dir.Right);
                lab.Belts(0, 6 - 1, 9, 5);
                lab.Place(BuildingKind.Belt, 0, 6, Dir.Down);
                lab.Belts(2, 6, 3, 6);
                lab.Place(BuildingKind.Belt, 3, 6, Dir.Down);
                return lab;
            }

            var a = Mine(60, 150);
            var b = Mine(7, 999);
            for (var i = 0; i < 1500; i++)
            {
                a.Run.Step();
                b.Run.Step();
                Assert.That(b.Run.ConveyorHash(), Is.EqualTo(a.Run.ConveyorHash()), $"Tick {i}");
            }
        }

        [Test]
        public void BeltSpeedDoesNotChangeTheRecipeCycle()
        {
            // 機械の 1 回の生産の Tick は搬送の速さに依らない（入力を直接置いた組立機）
            foreach (var speed in new[] { 1, 8, 64 })
            {
                var lab = new Lab(Lab.OpenMap, c => c.BeltSpeed = speed);
                lab.Place(BuildingKind.Assembler, 5, 3, Dir.Right);
                lab.Place(BuildingKind.Belt, 6, 3, Dir.Right);
                lab.Feed(5, 3, ItemKind.IronPlate, 2);
                lab.Feed(5, 3, ItemKind.CopperPlate, 1);
                lab.Steps(lab.Run.Rules.AssembleTicks);
                Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.EqualTo(1), $"速さ {speed}");
            }
        }

        [Test]
        public void HandoffDoesNotDependOnCellOrder()
        {
            var forward = Lab.Chain();
            var backward = Lab.Chain();
            AddMerge(forward);
            AddMerge(backward);
            for (var i = 0; i < 3000; i++)
            {
                forward.Run.Step(false);
                backward.Run.Step(true);
                Assert.That(backward.Run.StateHash(), Is.EqualTo(forward.Run.StateHash()), $"Tick {i}");
            }
        }

        private static void AddMerge(Lab lab)
        {
            // 分岐と合流を足す：(5,0) からの鉄鉱石を分岐で上下に分け、上は組立機の出口の列へ合流させる
            lab.Belts(4, 0, 5, 0);
            lab.Place(BuildingKind.Splitter, 6, 0, Dir.Right);
            lab.Place(BuildingKind.Belt, 6, 1, Dir.Up);
            lab.Belts(4, 1, 5, 1);
            lab.Put(4, 0, ItemKind.Product, 0);
            lab.Put(4, 0, ItemKind.Product, 100);
            lab.Put(4, 1, ItemKind.Product, 10);
        }

        [Test]
        public void BeltAdvanceMatchesAUnitStepReference()
        {
            var rng = new IntGeometry.SeededRandom(5);
            for (var trial = 0; trial < 2000; trial++)
            {
                var items = new List<BeltItem>();
                var p = FactoryConfig.CellLength - 1 - rng.Next(40);
                while (p >= 0 && items.Count < 4)
                {
                    items.Add(new BeltItem(new Item(items.Count + 1, ItemKind.IronOre), p));
                    p -= FactoryConfig.Spacing + rng.Next(80);
                }

                var speed = 1 + rng.Next(FactoryConfig.Spacing);
                var fast = new List<BeltItem>(items);
                BeltStep.Advance(fast, speed);

                // 参照：1 単位ずつ、先頭から順に、前の物と間隔を保てるなら進める
                var slow = new List<BeltItem>(items);
                for (var i = 0; i < slow.Count; i++)
                {
                    for (var u = 0; u < speed; u++)
                    {
                        var to = slow[i].Position + 1;
                        var ok = i == 0 ? to <= FactoryConfig.CellLength - 1 : slow[i - 1].Position - to >= FactoryConfig.Spacing;
                        if (ok) { slow[i] = slow[i].At(to); }
                    }
                }

                Assert.That(fast, Is.EqualTo(slow), $"試行 {trial}");
            }
        }

        [Test]
        public void StatusCountsAlwaysSumToTheWindow()
        {
            var lab = Lab.Chain(c => c.MeterWindow = 60);
            for (var t = 0; t < 900; t++)
            {
                lab.Steps(1);
                foreach (var b in lab.Run.Grid)
                {
                    if (b == null || !b.IsMachine) { continue; }
                    Assert.That(b.CountOf(MachineStatus.Working) + b.CountOf(MachineStatus.Starved) + b.CountOf(MachineStatus.Blocked), Is.EqualTo(b.Samples));
                    Assert.That(b.Samples, Is.EqualTo(System.Math.Min(60, lab.Run.Ticks)));
                }
            }
        }

        [Test]
        public void WindowForgetsOldTicks()
        {
            var lab = new Lab(Lab.OpenMap, c => c.MeterWindow = 30);
            lab.Place(BuildingKind.Assembler, 5, 3, Dir.Right);
            lab.Feed(5, 3, ItemKind.IronPlate, 2);
            lab.Feed(5, 3, ItemKind.CopperPlate, 1);
            lab.Steps(30);
            var a = lab.At(5, 3);
            Assert.That(a.CountOf(MachineStatus.Working), Is.EqualTo(30), "窓がちょうど満ちた");
            lab.Steps(lab.Run.Rules.AssembleTicks - 30);
            Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.EqualTo(1));
            lab.Steps(1);
            Assert.That(a.CountOf(MachineStatus.Working), Is.EqualTo(29), "1 つあふれた");
            Assert.That(a.CountOf(MachineStatus.Starved), Is.EqualTo(1));
            lab.Steps(29);
            Assert.That(a.CountOf(MachineStatus.Working), Is.Zero);
            var report = lab.Run.Report().Stages[(int)Stage.Assemble];
            Assert.That(report.Made, Is.Zero, "作った数も窓から消える");
        }

        [Test]
        public void StageMadeCountsAndRatePerMinute()
        {
            var lab = new Lab(Lab.OpenMap, c => c.MeterWindow = 900);
            lab.Place(BuildingKind.Miner, 0, 7, Dir.Down);
            lab.Belts(0, 6, 9, 6, false, Dir.Down);
            lab.Steps(900);
            var s = lab.Run.Report().Stages[(int)Stage.MineIron];
            Assert.That(s.Made, Is.EqualTo(900 / lab.Run.Rules.MineTicks));
            Assert.That(s.PerMinuteX10, Is.EqualTo((long)s.Made * 30 * 60 * 10 / (900 * lab.Run.Rules.IronPerProduct)));
        }

        [Test]
        public void BottleneckIsAMissingStageFirst()
        {
            var lab = new Lab();
            Assert.That(lab.Run.Report().Reason, Is.EqualTo(BottleneckReason.None));
            lab.Place(BuildingKind.Miner, 0, 7, Dir.Down);
            lab.Steps(1);
            var r = lab.Run.Report();
            Assert.That(r.Reason, Is.EqualTo(BottleneckReason.Missing));
            Assert.That(r.Bottleneck, Is.EqualTo(Stage.MineCopper));
        }

        [Test]
        public void BottleneckIsTheSmallestCapacityAmongBusyStages()
        {
            // 組立を遅くした全工程は組立が詰まる：銅の採掘機 1 台・鉄 2 台・組立機 1 台
            var lab = Lab.Chain(c => c.AssembleTicks = 300);
            lab.Steps(3000);
            var r = lab.Run.Report();
            Assert.That(r.Reason, Is.EqualTo(BottleneckReason.CapacityLimited));
            Assert.That(r.Bottleneck, Is.EqualTo(Stage.Assemble));
            Assert.That(r.Stages[(int)Stage.Assemble].Percent(r.Stages[(int)Stage.Assemble].Working), Is.EqualTo(100));

            // 精錬を遅くすると、製品 1 個に 2 枚要る鉄の精錬がボトルネックになり、組立機は原料待ちになる
            var slow = Lab.Chain(c => c.SmeltTicks = 400);
            slow.Steps(4000);
            var s = slow.Run.Report();
            Assert.That(s.Bottleneck, Is.EqualTo(Stage.SmeltIron));
            Assert.That(s.Stages[(int)Stage.Assemble].Starved, Is.GreaterThan(0));
        }

        [Test]
        public void SmelterTicksStayWithTheStageTheyWereRecordedIn()
        {
            // 窓 120：鉄を 1 つ精錬（60 Tick 稼働）→ 10 Tick 原料待ち → 銅を 1 つ精錬（60 Tick 稼働）→ 原料待ち
            var lab = new Lab(Lab.OpenMap, c => c.MeterWindow = 120);
            lab.Place(BuildingKind.Smelter, 5, 3, Dir.Right);
            var f = lab.At(5, 3);
            var smelt = lab.Run.Rules.SmeltTicks;
            Assert.That(smelt, Is.EqualTo(60), "この場面は既定の所要で組んでいる");
            lab.Feed(5, 3, ItemKind.IronOre, 1);
            lab.Steps(smelt + 10);
            lab.Feed(5, 3, ItemKind.CopperOre, 1);
            lab.Steps(50);

            // 銅に替えた後も、替える前の鉄の Tick は鉄の精錬のまま（銅の精錬に移らない）
            Assert.That(f.CountOf(Stage.SmeltIron, MachineStatus.Working), Is.EqualTo(60));
            Assert.That(f.CountOf(Stage.SmeltIron, MachineStatus.Starved), Is.EqualTo(10));
            Assert.That(f.CountOf(Stage.SmeltCopper, MachineStatus.Working), Is.EqualTo(50));
            Assert.That(f.SamplesOf(Stage.SmeltCopper), Is.EqualTo(50));
            Assert.That(f.Samples, Is.EqualTo(120));
            var r = lab.Run.Report();
            var iron = r.Stages[(int)Stage.SmeltIron];
            var copper = r.Stages[(int)Stage.SmeltCopper];
            Assert.That(iron.Machines, Is.Zero, "台数（能力）は今の工程で数える");
            Assert.That(copper.Machines, Is.EqualTo(1));
            Assert.That((iron.Working, iron.Starved, iron.Samples), Is.EqualTo((60L, 10L, 70L)));
            Assert.That((copper.Working, copper.Samples), Is.EqualTo((50L, 50L)));
            Assert.That(copper.Percent(copper.Working), Is.EqualTo(100), "鉄の実績を混ぜないので、銅の稼働率は銅の Tick だけで決まる");

            // 複製は工程ごとの窓まで写す（以後も同じ結果・同じハッシュ）
            var clone = lab.Run.Clone();
            Assert.That(clone.StateHash(), Is.EqualTo(lab.Run.StateHash()));

            // 窓から出るときも記録した工程から引く：さらに 60 Tick で鉄の稼働 60 Tick が窓から出る
            lab.Steps(60);
            for (var i = 0; i < 60; i++) { clone.Step(); }
            Assert.That(f.CountOf(Stage.SmeltIron, MachineStatus.Working), Is.Zero);
            Assert.That(f.CountOf(Stage.SmeltIron, MachineStatus.Starved), Is.EqualTo(10));
            Assert.That(f.CountOf(Stage.SmeltCopper, MachineStatus.Working), Is.EqualTo(60));
            Assert.That(f.CountOf(Stage.SmeltCopper, MachineStatus.Starved), Is.EqualTo(50));
            Assert.That(f.CountOf(MachineStatus.Working), Is.EqualTo(60), "工程を問わない数は和");
            Assert.That(clone.StateHash(), Is.EqualTo(lab.Run.StateHash()));
            Assert.That(clone.Report().Stages, Is.EqualTo(lab.Run.Report().Stages));
        }

        [Test]
        public void StallMovesAtLeastOneTowardItsTargetWithoutOvershoot()
        {
            for (var v = 0; v <= Building.StallScale; v++)
            {
                var up = Building.StallToward(v, true);
                var down = Building.StallToward(v, false);
                if (v < Building.StallScale) { Assert.That(up, Is.InRange(v + 1, Building.StallScale), $"増える {v}"); }
                else { Assert.That(up, Is.EqualTo(v)); }
                if (v > 0) { Assert.That(down, Is.InRange(0, v - 1), $"減る {v}"); }
                else { Assert.That(down, Is.Zero); }
            }

            // 止まり続ければ上限に届き、流れ続ければ 0 に戻る（途中は単調）
            var s = 0;
            var ticks = 0;
            while (s < Building.StallScale && ticks < 10_000)
            {
                var next = Building.StallToward(s, true);
                Assert.That(next, Is.GreaterThan(s));
                s = next;
                ticks++;
            }

            Assert.That(s, Is.EqualTo(Building.StallScale), "止まり続ければ上限に届く");
            Assert.That(Building.StallToward(s, true), Is.EqualTo(Building.StallScale), "上限で止まる");
            ticks = 0;
            while (s > 0 && ticks < 10_000)
            {
                var next = Building.StallToward(s, false);
                Assert.That(next, Is.LessThan(s));
                s = next;
                ticks++;
            }

            Assert.That(s, Is.Zero, "流れ続ければ 0 に戻る");
        }

        [Test]
        public void StuckBeltStallReachesTheScale()
        {
            // 壁に向いたコンベヤの先頭は渡せずに止まり続ける
            var lab = new Lab();
            lab.Place(BuildingKind.Belt, 14, 0, Dir.Right);
            lab.Put(14, 0, ItemKind.IronOre, 0);
            lab.Steps(1000);
            Assert.That(lab.At(14, 0).Stall, Is.EqualTo(Building.StallScale));
        }

        [Test]
        public void IdleFactoryIsFlowLimitedNotACapacityProblem()
        {
            // 納品口へのコンベヤを外すと、組立機の出口が詰まり、上流も順に詰まって全工程がほぼ止まる
            var lab = Lab.Chain();
            lab.Steps(600);
            Assert.That(lab.Run.Report().Reason, Is.EqualTo(BottleneckReason.CapacityLimited));
            Assert.That(lab.Run.Apply(FactoryCommand.Remove(lab.C(4, 2), lab.C(10, 2))).Accepted, Is.True);
            lab.Steps(3000);
            var r = lab.Run.Report();
            foreach (var s in r.Stages) { Assert.That(s.Percent(s.Working), Is.LessThan(FactoryReport.FlowPercent), $"{s.Stage}"); }
            Assert.That(r.Reason, Is.EqualTo(BottleneckReason.FlowLimited));
            Assert.That(r.Bottleneck, Is.Null, "台数を足す工程として名指ししない");
        }

        [Test]
        public void JudgeNamesNoStageWhenEveryStageIsIdle()
        {
            static StageReport Stage5(Stage s, long working, long starved, long blocked)
                => new(s, 1, working + starved + blocked, working, starved, blocked, 0, 100, 1, 60);

            // 全工程が 0%（上流は出力詰まり、組立は原料待ち）
            var idle = new[]
            {
                Stage5(Stage.MineIron, 0, 0, 100), Stage5(Stage.MineCopper, 0, 0, 100), Stage5(Stage.SmeltIron, 0, 0, 100),
                Stage5(Stage.SmeltCopper, 0, 0, 100), Stage5(Stage.Assemble, 0, 100, 0),
            };
            Assert.That(FactoryReport.Judge(idle, 100), Is.EqualTo(((Stage?)null, BottleneckReason.FlowLimited)));

            // 境界：一番高い稼働率がちょうど閾値なら能力で選び、1 下なら名指ししない
            StageReport[] With(int top) => new[]
            {
                Stage5(Stage.MineIron, top, 100 - top, 0), Stage5(Stage.MineCopper, 0, 100, 0), Stage5(Stage.SmeltIron, 0, 100, 0),
                Stage5(Stage.SmeltCopper, 0, 100, 0), Stage5(Stage.Assemble, 0, 100, 0),
            };
            Assert.That(FactoryReport.Judge(With(FactoryReport.FlowPercent), 100), Is.EqualTo(((Stage?)Stage.MineIron, BottleneckReason.CapacityLimited)));
            Assert.That(FactoryReport.Judge(With(FactoryReport.FlowPercent - 1), 100), Is.EqualTo(((Stage?)null, BottleneckReason.FlowLimited)));
        }
    }
}
