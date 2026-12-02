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
        public void BottleneckFollowsTheBusiestStage()
        {
            // 組立を遅くした全工程は組立が詰まる：銅の採掘機 1 台・鉄 2 台・組立機 1 台
            var lab = Lab.Chain(c => c.AssembleTicks = 300);
            lab.Steps(3000);
            var r = lab.Run.Report();
            Assert.That(r.Reason, Is.EqualTo(BottleneckReason.Busiest));
            Assert.That(r.Bottleneck, Is.EqualTo(Stage.Assemble));
            Assert.That(r.Stages[(int)Stage.Assemble].Percent(r.Stages[(int)Stage.Assemble].Working), Is.EqualTo(100));

            // 精錬を遅くすると、製品 1 個に 2 枚要る鉄の精錬がボトルネックになり、組立機は原料待ちになる
            var slow = Lab.Chain(c => c.SmeltTicks = 400);
            slow.Steps(4000);
            var s = slow.Run.Report();
            Assert.That(s.Bottleneck, Is.EqualTo(Stage.SmeltIron));
            Assert.That(s.Stages[(int)Stage.Assemble].Starved, Is.GreaterThan(0));
        }
    }
}
