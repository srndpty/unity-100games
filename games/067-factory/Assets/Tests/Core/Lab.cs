using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具と、不変条件の検査。座標は (x, y)、y は上が正。</summary>
    internal sealed class Lab
    {
        /// <summary>
        /// 全工程の小さな地図（12 × 5）。上の行が y = 4。鉄鉱石 (0,4)(1,4)、銅鉱石 (0,2)、納品口 (11,2)。
        /// </summary>
        public static readonly string[] ChainMap =
        {
            "ii..........",
            "............",
            "c..........D",
            "............",
            "............",
        };

        /// <summary>壁と納品口と鉱床だけの広い地図（16 × 8）。上の行が y = 7。鉄 (0,7)(1,7)、銅 (0,6)(1,6)、壁 (15,0)、納品口 (15,7)。</summary>
        public static readonly string[] OpenMap =
        {
            "ii.............D",
            "cc..............",
            "................",
            "................",
            "................",
            "................",
            "................",
            "...............#",
        };

        public Lab(string[]? rows = null, Action<FactoryConfig>? tweak = null)
        {
            Run = new FactoryRun(Rules(rows ?? OpenMap, tweak));
        }

        public FactoryRun Run { get; }

        /// <summary>テストが直接置いた製品の数（組立機が作った数ではない）。</summary>
        public long InjectedProducts { get; private set; }

        public FactoryMap Map => Run.Rules.Map;

        public static FactoryRules Rules(string[] rows, Action<FactoryConfig>? tweak = null)
        {
            var c = new FactoryConfig { MapRows = rows };
            tweak?.Invoke(c);
            return FactoryRules.Create(c);
        }

        public int C(int x, int y) => Map.CellOf(x, y);

        public Building At(int x, int y) => Run.BuildingAt(C(x, y)) ?? throw new AssertionException($"({x},{y}) に建物がない");

        public void Place(BuildingKind kind, int x, int y, Dir dir)
        {
            var o = Run.Apply(FactoryCommand.Place(kind, C(x, y), dir));
            Assert.That(o.Accepted, Is.True, $"{kind} を ({x},{y}) に：{o}");
        }

        /// <summary>(x0,y0) から (x1,y1) へ L 字のコンベヤ（横が先）。</summary>
        public void Belts(int x0, int y0, int x1, int y1, bool horizontalFirst = true, Dir lone = Dir.Right)
        {
            var o = Run.Apply(FactoryCommand.PlaceBelts(C(x0, y0), C(x1, y1), horizontalFirst, lone));
            Assert.That(o.Accepted, Is.True, $"コンベヤ ({x0},{y0})→({x1},{y1})：{o}");
        }

        /// <summary>コンベヤに物を直接置く（テストの場面作り。作った数にも数えて保存則を保つ）。</summary>
        public Item Put(int x, int y, ItemKind kind, int position)
        {
            var list = At(x, y).BeltList;
            foreach (var b in list) { Assert.That(Math.Abs(b.Position - position), Is.GreaterThanOrEqualTo(FactoryConfig.Spacing), "置く所が詰まっている"); }
            var item = Run.NewItem(kind);
            if (kind == ItemKind.Product) { InjectedProducts++; }
            var i = 0;
            while (i < list.Count && list[i].Position > position) { i++; }
            list.Insert(i, new BeltItem(item, position));
            return item;
        }

        /// <summary>機械の入力の置き場に物を直接入れる（作った数にも数える）。</summary>
        public void Feed(int x, int y, ItemKind kind, int count)
        {
            var b = At(x, y);
            for (var i = 0; i < count; i++)
            {
                var item = Run.NewItem(kind);
                if (b.Kind == BuildingKind.Assembler && kind == ItemKind.CopperPlate) { b.InB.Add(item); }
                else { b.InA.Add(item); }
            }
        }

        /// <summary>不変条件を確かめながら進める。</summary>
        public void Steps(int ticks)
        {
            for (var i = 0; i < ticks && Run.Step(); i++) { Check(Run, InjectedProducts); }
        }

        /// <summary>条件が成り立つまで進める（上限を超えたら失敗）。</summary>
        public void Until(Func<FactoryRun, bool> done, int max = 20_000)
        {
            for (var i = 0; i < max; i++)
            {
                if (done(Run)) { return; }
                Assert.That(Run.Step(), Is.True, "試合が終わった");
                Check(Run, InjectedProducts);
            }

            Assert.Fail($"{max} Tick で条件が成り立たない");
        }

        /// <summary>品目の通し番号の一覧（コンベヤの先頭から）。</summary>
        public List<int> IdsOn(int x, int y)
        {
            var ids = new List<int>();
            foreach (var b in At(x, y).BeltItems) { ids.Add(b.Item.Id); }
            return ids;
        }

        /// <summary>
        /// 毎 Tick の不変条件：品目ごとの保存則、組立の消費と完成の関係、コンベヤの物の並び・間隔・範囲、置き場の上限、物の番号の一意。
        /// </summary>
        public static void Check(FactoryRun run, long injectedProducts = 0)
        {
            var rules = run.Rules;
            var exist = run.CountExisting();
            var l = run.Ledger;
            for (var k = 0; k < Items.Count; k++)
            {
                var kind = (ItemKind)k;
                Assert.That(l.Made(kind), Is.EqualTo(l.Consumed(kind) + exist[k] + l.Delivered(kind) + l.Salvaged(kind)), $"{kind} の保存則（Tick {run.Ticks}）");
            }

            var making = 0;
            var ids = new HashSet<int>();
            foreach (var b in run.Grid)
            {
                if (b == null) { continue; }
                if (b.Kind == BuildingKind.Assembler && b.Making != null) { making++; }
                var items = b.BeltItems;
                for (var i = 0; i < items.Count; i++)
                {
                    Assert.That(items[i].Position, Is.InRange(0, FactoryConfig.CellLength - 1));
                    if (i > 0) { Assert.That(items[i - 1].Position - items[i].Position, Is.GreaterThanOrEqualTo(FactoryConfig.Spacing), $"間隔 @{b.Cell}"); }
                    Assert.That(ids.Add(items[i].Item.Id), Is.True, "物の番号の重複");
                }

                Assert.That(b.InputA.Count, Is.LessThanOrEqualTo(rules.InputCap));
                Assert.That(b.InputB.Count, Is.LessThanOrEqualTo(rules.InputCap));
                Assert.That(b.Output.Count, Is.LessThanOrEqualTo(rules.OutputCap));
                foreach (var i in b.InputA) { Assert.That(ids.Add(i.Id), Is.True); }
                foreach (var i in b.InputB) { Assert.That(ids.Add(i.Id), Is.True); }
                foreach (var i in b.Output) { Assert.That(ids.Add(i.Id), Is.True); }
                if (b.Held is { } h) { Assert.That(ids.Add(h.Id), Is.True); }
            }

            Assert.That(l.Consumed(ItemKind.IronPlate), Is.EqualTo(l.AssemblyStarts * rules.IronPerProduct), "鉄板の消費 ＝ 組立の開始 × 2");
            Assert.That(l.Consumed(ItemKind.CopperPlate), Is.EqualTo(l.AssemblyStarts * rules.CopperPerProduct), "銅板の消費 ＝ 組立の開始 × 1");
            Assert.That(l.Made(ItemKind.Product) - injectedProducts, Is.EqualTo(l.AssemblyStarts - making - l.AssemblyAbandoned), "製品 ＝ 組立の開始 − 作りかけ − 作りかけで撤去");
        }

        /// <summary>
        /// <see cref="ChainMap"/> に全工程を組む：鉄の採掘機 2 → コンベヤ → 鉄の精錬炉 → 組立機（上から）、銅の採掘機 → 銅の精錬炉 → 組立機（左から）、
        /// 組立機 → コンベヤ → 納品口。
        /// </summary>
        public static Lab Chain(Action<FactoryConfig>? tweak = null)
        {
            var lab = new Lab(ChainMap, tweak);
            lab.Place(BuildingKind.Miner, 0, 4, Dir.Down);
            lab.Place(BuildingKind.Miner, 1, 4, Dir.Down);
            lab.Belts(0, 3, 2, 3);
            lab.Place(BuildingKind.Smelter, 3, 3, Dir.Down);
            lab.Place(BuildingKind.Miner, 0, 2, Dir.Right);
            lab.Place(BuildingKind.Smelter, 1, 2, Dir.Right);
            lab.Place(BuildingKind.Belt, 2, 2, Dir.Right);
            lab.Place(BuildingKind.Assembler, 3, 2, Dir.Right);
            lab.Belts(4, 2, 10, 2);
            return lab;
        }
    }
}
