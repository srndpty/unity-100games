using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：原料なしで製品が生まれない／搬送先満杯でアイテム消失なし／生産カウントが保存則に合う。</summary>
    public sealed class SubjectTests
    {
        // ---- 原料なしで製品が生まれない ----

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 0)]
        [TestCase(0, 4)]
        [TestCase(1, 4)]
        public void AssemblerWithoutEnoughInputsNeverMakes(int iron, int copper)
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Assembler, 5, 3, Dir.Right);
            lab.Feed(5, 3, ItemKind.IronPlate, iron);
            lab.Feed(5, 3, ItemKind.CopperPlate, copper);
            lab.Steps(3000);
            var a = lab.At(5, 3);
            Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.Zero);
            Assert.That(a.Making, Is.Null);
            Assert.That(a.Status, Is.EqualTo(MachineStatus.Starved));
            Assert.That(a.InputA.Count, Is.EqualTo(iron));
            Assert.That(a.InputB.Count, Is.EqualTo(copper));
        }

        [Test]
        public void AssemblerMakesExactlyOnceFromOneSetAfterItsDuration()
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Assembler, 5, 3, Dir.Right);
            lab.Feed(5, 3, ItemKind.IronPlate, 2);
            lab.Feed(5, 3, ItemKind.CopperPlate, 1);
            lab.Steps(lab.Run.Rules.AssembleTicks - 1);
            Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.Zero, "所要の 1 Tick 前");
            Assert.That(lab.Run.Ledger.Consumed(ItemKind.IronPlate), Is.EqualTo(2), "作り始めた時点で消費");
            lab.Steps(1);
            Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.EqualTo(1));
            lab.Steps(2000);
            Assert.That(lab.Run.Ledger.Made(ItemKind.Product), Is.EqualTo(1), "材料 1 組からは 1 個だけ");
        }

        [Test]
        public void SmelterWithoutOreMakesNoPlateAndRejectsPlatesAndProducts()
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Smelter, 6, 3, Dir.Right);
            lab.Belts(3, 3, 5, 3);
            var plate = lab.Put(5, 3, ItemKind.IronPlate, FactoryConfig.CellLength - 1);
            lab.Steps(2000);
            Assert.That(lab.Run.Ledger.Made(ItemKind.IronPlate), Is.EqualTo(1), "置いた板の 1 枚だけ");
            Assert.That(lab.IdsOn(5, 3), Is.EqualTo(new[] { plate.Id }), "板は精錬炉に入らずコンベヤの終わりで待つ");
            Assert.That(lab.At(6, 3).Status, Is.EqualTo(MachineStatus.Starved));
        }

        [Test]
        public void MinerOnlyOnOreAndMakesOnePerDuration()
        {
            var lab = new Lab();
            Assert.That(lab.Run.Apply(FactoryCommand.Place(BuildingKind.Miner, lab.C(5, 5), Dir.Right)).Reason, Is.EqualTo(Reject.NotOre));
            lab.Place(BuildingKind.Miner, 0, 7, Dir.Down);
            lab.Steps(lab.Run.Rules.MineTicks);
            Assert.That(lab.Run.Ledger.Made(ItemKind.IronOre), Is.EqualTo(1));
            Assert.That(lab.At(0, 7).Output.Count, Is.EqualTo(1), "前が空なので出力の置き場に残る");
        }

        [Test]
        public void FullChainDeliversTargetOnlyFromMinedOre()
        {
            var lab = Lab.Chain();
            lab.Until(r => r.Result == FactoryOutcome.Won, lab.Run.Rules.TimeLimit);
            var l = lab.Run.Ledger;
            Assert.That(lab.Run.Delivered, Is.EqualTo(lab.Run.Rules.Target));
            Assert.That(l.Made(ItemKind.Product), Is.LessThanOrEqualTo(l.Consumed(ItemKind.CopperPlate)));
            Assert.That(l.Made(ItemKind.IronPlate), Is.LessThanOrEqualTo(l.Consumed(ItemKind.IronOre)), "板は鉱石を消費した数まで");
            Assert.That(l.Made(ItemKind.CopperPlate), Is.LessThanOrEqualTo(l.Consumed(ItemKind.CopperOre)));
        }

        // ---- 搬送先満杯でアイテム消失なし ----

        [Test]
        public void BeltIntoWallStopsAtEndWithoutLoss()
        {
            var lab = new Lab();
            lab.Belts(10, 0, 14, 0); // (15,0) は壁
            for (var i = 0; i < 5; i++) { lab.Put(10, 0, ItemKind.IronOre, 0); lab.Steps(10); }
            lab.Steps(500);
            var count = 0;
            for (var x = 10; x <= 14; x++) { count += lab.At(x, 0).BeltItems.Count; }
            Assert.That(count, Is.EqualTo(5));
            Assert.That(lab.At(14, 0).BeltItems[0].Position, Is.EqualTo(FactoryConfig.CellLength - 1));
            Assert.That(lab.At(14, 0).Stall, Is.GreaterThan(Building.StallScale / 2), "止まった先頭は滞留として数える");
        }

        [Test]
        public void FullBeltLineBacksUpAndKeepsEveryItemInOrder()
        {
            // 鉄の採掘機 2 台 → 3 マスのコンベヤ → 行き止まり。満杯になっても数は作った数と同じで、番号の順も保つ
            var lab = new Lab();
            lab.Place(BuildingKind.Miner, 0, 7, Dir.Down);
            lab.Place(BuildingKind.Miner, 1, 7, Dir.Down);
            lab.Belts(0, 5, 2, 5);
            lab.Place(BuildingKind.Belt, 0, 6, Dir.Down);
            lab.Place(BuildingKind.Belt, 1, 6, Dir.Down);
            lab.Steps(6000);
            var made = lab.Run.Ledger.Made(ItemKind.IronOre);
            var exist = lab.Run.CountExisting()[(int)ItemKind.IronOre];
            Assert.That(exist, Is.EqualTo(made));
            Assert.That(lab.At(0, 7).Status, Is.EqualTo(MachineStatus.Blocked), "出口が詰まった採掘機は止まる");
            Assert.That(lab.At(0, 7).Output.Count, Is.EqualTo(lab.Run.Rules.OutputCap));
            Assert.That(lab.At(2, 5).BeltItems.Count, Is.EqualTo(4), "1 マスに最大 4 個");
        }

        [Test]
        public void BlockedOutputResumesWithTheSameItemsInOrder()
        {
            var lab = new Lab();
            lab.Belts(3, 3, 6, 3);
            lab.Place(BuildingKind.Assembler, 7, 3, Dir.Right); // 鉱石は受け取らない
            var put = new List<int>();
            for (var i = 0; i < 8; i++)
            {
                put.Add(lab.Put(3, 3, ItemKind.IronOre, 0).Id);
                lab.Steps(10);
            }

            lab.Steps(400);
            var before = new List<int>();
            for (var x = 6; x >= 3; x--) { before.AddRange(lab.IdsOn(x, 3)); }
            Assert.That(before, Is.EqualTo(put), "詰まっても全て残り、順序も同じ");

            // 組立機を外して精錬炉を置くと、詰まっていた順に流れ込む
            Assert.That(lab.Run.Apply(FactoryCommand.Remove(lab.C(7, 3), lab.C(7, 3))).Accepted, Is.True);
            lab.Place(BuildingKind.Smelter, 7, 3, Dir.Right);
            lab.Place(BuildingKind.Belt, 8, 3, Dir.Right);
            var taken = new List<int>();
            for (var t = 0; t < 4000 && taken.Count < put.Count; t++)
            {
                lab.Steps(1);
                foreach (var i in lab.At(7, 3).InputA)
                {
                    if (!taken.Contains(i.Id)) { taken.Add(i.Id); }
                }
            }

            Assert.That(taken, Is.EqualTo(put), "精錬炉に入る順は置いた順");
        }

        [Test]
        public void SmelterLockedToOneOreBlocksTheOtherOreOnTheBelt()
        {
            var lab = new Lab();
            lab.Belts(3, 3, 6, 3);
            lab.Place(BuildingKind.Smelter, 7, 3, Dir.Right);
            lab.Put(6, 3, ItemKind.IronOre, 230);
            lab.Put(6, 3, ItemKind.IronOre, 160);
            var copper = lab.Put(6, 3, ItemKind.CopperOre, 90);
            lab.Steps(40);
            var s = lab.At(7, 3);
            Assert.That(s.Making, Is.EqualTo(ItemKind.IronPlate));
            Assert.That(s.InputA.Count, Is.EqualTo(1), "2 つ目の鉄鉱石が置き場にある");
            Assert.That(lab.IdsOn(6, 3), Is.EqualTo(new[] { copper.Id }), "置き場に鉄鉱石がある間、銅鉱石はコンベヤで待つ");
            lab.Steps(lab.Run.Rules.SmeltTicks);
            Assert.That(s.InputA.Count, Is.EqualTo(1));
            Assert.That(s.InputA[0].Kind, Is.EqualTo(ItemKind.CopperOre), "置き場が空になったら別の鉱石も受け取る");
        }

        [Test]
        public void DeliveryAcceptsOnlyProducts()
        {
            var lab = new Lab();
            lab.Belts(10, 7, 14, 7); // (15,7) は納品口
            lab.Put(14, 7, ItemKind.IronPlate, 100);
            lab.Put(14, 7, ItemKind.Product, 30);
            lab.Steps(200);
            Assert.That(lab.Run.Delivered, Is.Zero, "先頭の板が詰まっているので後ろの製品も届かない");
            Assert.That(lab.At(14, 7).BeltItems.Count, Is.EqualTo(2));
        }

        [Test]
        public void SplitterAlternatesAndFallsBackWhenOneSideIsFull()
        {
            var lab = new Lab();
            lab.Belts(2, 4, 4, 4);
            lab.Place(BuildingKind.Splitter, 5, 4, Dir.Right); // 左（上）は (5,5)、右（下）は (5,3)
            lab.Belts(5, 5, 5, 6, false, Dir.Up);
            lab.Belts(5, 3, 5, 1, false, Dir.Down);
            for (var i = 0; i < 6; i++)
            {
                lab.Put(2, 4, ItemKind.IronOre, 0);
                lab.Steps(12);
            }

            lab.Steps(300);
            var up = lab.At(5, 5).BeltItems.Count + lab.At(5, 6).BeltItems.Count;
            var down = lab.At(5, 3).BeltItems.Count + lab.At(5, 2).BeltItems.Count + lab.At(5, 1).BeltItems.Count;
            Assert.That(up, Is.EqualTo(3));
            Assert.That(down, Is.EqualTo(3));

            // 上は (5,6) の先が (5,7) の空きで行き止まり（コンベヤを延ばさない）。上が満杯になったら全て下へ
            for (var i = 0; i < 20; i++)
            {
                lab.Put(2, 4, ItemKind.IronOre, 0);
                lab.Steps(12);
            }

            lab.Steps(300);
            up = lab.At(5, 5).BeltItems.Count + lab.At(5, 6).BeltItems.Count;
            down = lab.At(5, 3).BeltItems.Count + lab.At(5, 2).BeltItems.Count + lab.At(5, 1).BeltItems.Count;
            Assert.That(up, Is.EqualTo(8), "上の 2 マスは満杯");
            Assert.That(down, Is.EqualTo(12), "下の 3 マスも満杯");
            Assert.That(lab.Run.CountExisting()[(int)ItemKind.IronOre], Is.EqualTo(26), "1 つも消えない");
        }

        [Test]
        public void MergeTakesFromBothSidesInTurn()
        {
            // 上 (6,6) から下向き、右 (7,5) から左向きに (6,5) へ合流。どちらも詰めておくと、受け取る順は交互になる
            var lab = new Lab();
            lab.Belts(4, 6, 6, 6);
            lab.Place(BuildingKind.Belt, 6, 6, Dir.Down);
            lab.Belts(8, 5, 7, 5);
            lab.Place(BuildingKind.Belt, 6, 5, Dir.Down);
            lab.Belts(6, 4, 6, 1, false, Dir.Down);
            var fromTop = new HashSet<int>();
            foreach (var x in new[] { 6, 5, 4 })
            {
                foreach (var p in new[] { 255, 191, 127, 63 }) { fromTop.Add(lab.Put(x, 6, ItemKind.IronOre, p).Id); }
            }

            foreach (var x in new[] { 7, 8 })
            {
                foreach (var p in new[] { 255, 191, 127, 63 }) { lab.Put(x, 5, ItemKind.CopperOre, p); }
            }

            var order = new List<int>();
            for (var t = 0; t < 400; t++)
            {
                lab.Steps(1);
                foreach (var b in lab.At(6, 5).BeltItems)
                {
                    if (!order.Contains(b.Item.Id)) { order.Add(b.Item.Id); }
                }
            }

            Assert.That(order.Count, Is.EqualTo(20));
            for (var i = 1; i < 16; i++)
            {
                Assert.That(fromTop.Contains(order[i]), Is.Not.EqualTo(fromTop.Contains(order[i - 1])), $"合流は交互（{i}）");
            }
        }

        [Test]
        public void LoopCirculatesWithoutLossOrOverlap()
        {
            var lab = new Lab();
            lab.Belts(4, 2, 8, 2, true);
            lab.Belts(8, 3, 8, 5, false, Dir.Up);
            lab.Place(BuildingKind.Belt, 8, 2, Dir.Up);
            lab.Belts(7, 5, 4, 5);
            lab.Place(BuildingKind.Belt, 8, 5, Dir.Left);
            lab.Place(BuildingKind.Belt, 4, 5, Dir.Down);
            lab.Belts(4, 4, 4, 3, false, Dir.Down);
            for (var i = 0; i < 14; i++) { lab.Put(4, 2, ItemKind.IronOre, 0); lab.Steps(9); }
            lab.Steps(3000);
            Assert.That(lab.Run.CountExisting()[(int)ItemKind.IronOre], Is.EqualTo(14));
        }

        [Test]
        public void HeadOnBeltsDoNotSwapItems()
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Belt, 5, 3, Dir.Right);
            lab.Place(BuildingKind.Belt, 6, 3, Dir.Left);
            var a = lab.Put(5, 3, ItemKind.IronOre, 0);
            var b = lab.Put(6, 3, ItemKind.CopperOre, 0);
            lab.Steps(300);
            Assert.That(lab.IdsOn(5, 3), Is.EqualTo(new[] { a.Id }));
            Assert.That(lab.IdsOn(6, 3), Is.EqualTo(new[] { b.Id }));
        }

        // ---- 生産カウントが保存則に合う ----

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void RandomBuildingAndRemovalKeepsConservationEveryTick(int seed)
        {
            var lab = new Lab(Lab.OpenMap, c => { c.TimeLimit = 1_000_000; c.TwoStarTicks = 1_000_000; c.ThreeStarTicks = 1_000_000; });
            var rng = new IntGeometry.SeededRandom(seed);
            var map = lab.Map;
            for (var step = 0; step < 1500; step++)
            {
                var roll = rng.Next(100);
                var a = rng.Next(map.CellCount);
                var dir = (Dir)rng.Next(4);
                if (roll < 45)
                {
                    var kind = (BuildingKind)(1 + rng.Next(5));
                    if (kind == BuildingKind.Miner) { a = lab.C(rng.Next(2), 6 + rng.Next(2)); }
                    _ = lab.Run.Apply(FactoryCommand.Place(kind, a, dir));
                }
                else if (roll < 65)
                {
                    _ = lab.Run.Apply(FactoryCommand.PlaceBelts(a, rng.Next(map.CellCount), rng.Next(2) == 0, dir));
                }
                else if (roll < 72)
                {
                    _ = lab.Run.Apply(FactoryCommand.Remove(a, a));
                }

                lab.Steps(1 + rng.Next(20));
            }

            var l = lab.Run.Ledger;
            Assert.That(l.Made(ItemKind.IronOre) + l.Made(ItemKind.CopperOre), Is.GreaterThan(0), "物が作られた通しで確かめる");
            Assert.That(l.Salvaged(ItemKind.IronOre) + l.Salvaged(ItemKind.CopperOre) + l.Salvaged(ItemKind.IronPlate), Is.GreaterThan(0), "撤去で回収した物も含める");
        }

        [Test]
        public void RemovingLoadedBuildingsCountsSalvage()
        {
            var lab = Lab.Chain();
            lab.Steps(1500);
            var before = lab.Run.CountExisting();
            Assert.That(lab.Run.Apply(FactoryCommand.Remove(lab.C(0, 0), lab.C(11, 4))).Accepted, Is.True);
            var after = lab.Run.CountExisting();
            for (var k = 0; k < Items.Count; k++)
            {
                Assert.That(after[k], Is.Zero);
                Assert.That(lab.Run.Ledger.Salvaged((ItemKind)k), Is.EqualTo(before[k]));
            }

            Lab.Check(lab.Run);
            Assert.That(lab.Run.CountOf(BuildingKind.Miner), Is.Zero, "撤去で台数が戻る");
        }
    }
}
