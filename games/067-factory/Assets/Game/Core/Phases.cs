using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 1 Tick の最初の段：機械（採掘・精錬・組立）の生産を進める。書くのは機械の状態（作っている物・進み・入力と出力の置き場・計測の窓）と
    /// 生産の記録（作った数・消費した数・工程の窓）だけで、コンベヤ・分岐・納品には触れない。
    /// </summary>
    internal static class MachineStep
    {
        public static void Run(FactoryRun run, long tick)
        {
            var grid = run.Grid;
            for (var cell = 0; cell < grid.Length; cell++)
            {
                var b = grid[cell];
                if (b == null || !b.IsMachine) { continue; }
                // 工程は作り始めた後の状態で決める（鉱石を替えた精錬炉は、替えた Tick から新しい工程に数える）
                var status = Step(run, b, tick);
                b.Record(status, run.StageOf(b), tick);
            }
        }

        private static MachineStatus Step(FactoryRun run, Building b, long tick)
        {
            var rules = run.Rules;
            var duration = rules.DurationOf(b.Kind);
            if (b.Making == null)
            {
                if (!TryStart(run, b)) { return MachineStatus.Starved; }
                b.Progress = 0;
            }

            var progressed = false;
            if (b.Progress < duration)
            {
                b.Progress++;
                progressed = true;
            }

            if (b.Progress < duration) { return MachineStatus.Working; }
            if (b.Out.Count >= rules.OutputCap) { return progressed ? MachineStatus.Working : MachineStatus.Blocked; }

            var kind = b.Making!.Value;
            b.Out.Add(run.NewItem(kind));
            b.Making = null;
            b.Progress = 0;
            run.Meter.RecordMade(FactoryRun.StageOf(b, kind), tick);
            run.AddEvent(new FactoryEvent(FactoryEventKind.Made, b.Cell, kind));
            return MachineStatus.Working;
        }

        /// <summary>材料が揃っていれば消費して作り始める。材料は作り始めた時点で消費する（作りかけの中身は物として数えない）。</summary>
        private static bool TryStart(FactoryRun run, Building b)
        {
            var rules = run.Rules;
            switch (b.Kind)
            {
                case BuildingKind.Miner:
                    b.Making = rules.Map.OreAt(b.Cell);
                    return b.Making != null;
                case BuildingKind.Smelter:
                    if (b.InA.Count == 0) { return false; }
                    var ore = b.InA[0];
                    b.InA.RemoveAt(0);
                    run.Ledger.Consume(ore.Kind, 1);
                    b.Making = Items.PlateOf(ore.Kind);
                    b.Recipe = ore.Kind;
                    return true;
                case BuildingKind.Assembler:
                    if (b.InA.Count < rules.IronPerProduct || b.InB.Count < rules.CopperPerProduct) { return false; }
                    b.InA.RemoveRange(0, rules.IronPerProduct);
                    b.InB.RemoveRange(0, rules.CopperPerProduct);
                    run.Ledger.Consume(ItemKind.IronPlate, rules.IronPerProduct);
                    run.Ledger.Consume(ItemKind.CopperPlate, rules.CopperPerProduct);
                    run.Ledger.AssemblyStarts++;
                    b.Making = ItemKind.Product;
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>受け渡しの段で決めた 1 つの受け渡し。</summary>
    internal readonly struct HandoffTransfer
    {
        public HandoffTransfer(int receiver, int feeder, Item item, Dir from)
        {
            Receiver = receiver;
            Feeder = feeder;
            Item = item;
            From = from;
        }

        public int Receiver { get; }
        public int Feeder { get; }
        public Item Item { get; }
        public Dir From { get; }
    }

    /// <summary>
    /// 2 番目の段：マスの境目の受け渡し。渡す側（コンベヤの終わりに着いた物・分岐の物・機械の出力）は 1 つの受け手にだけ差し出し、
    /// 受け手（コンベヤの入口・分岐・機械の入力・納品口）は 1 Tick に 1 つだけ、隣の向きの番（最後に受け取った向きの次から）で選んで受け取る。
    /// 差し出しと受け取りの判断は全てこの段の始めの状態で行ってから一度に動かすので、マスの処理の順序に依らない。
    /// </summary>
    internal static class Handoff
    {
        public static void Run(FactoryRun run, bool reverse = false)
        {
            var map = run.Rules.Map;
            var grid = run.Grid;
            var n = grid.Length;

            // 分岐の行き先：次の番の側が受け取れればその側、受け取れなければ反対側（始めの状態で決める）
            var target = run.SplitterTargets;
            for (var cell = 0; cell < n; cell++)
            {
                target[cell] = -1;
                var b = grid[cell];
                if (b == null || b.Kind != BuildingKind.Splitter || b.Held is not { } held) { continue; }
                var first = SideCell(map, b, b.NextSide);
                var second = SideCell(map, b, 1 - b.NextSide);
                target[cell] = first >= 0 && Accepts(run, first, held, cell) ? first
                    : second >= 0 && Accepts(run, second, held, cell) ? second
                    : first;
            }

            var transfers = run.Transfers;
            transfers.Clear();
            for (var i = 0; i < n; i++)
            {
                var r = reverse ? n - 1 - i : i;
                if (!IsReceiver(run, r)) { continue; }
                var turn = TurnOf(run, r);
                for (var k = 1; k <= Dirs.Count; k++)
                {
                    var d = (Dir)((turn + k) % Dirs.Count);
                    var feeder = map.Neighbor(r, d);
                    if (feeder < 0 || Offer(run, feeder, r) is not { } item) { continue; }
                    if (!Accepts(run, r, item, feeder)) { continue; }
                    transfers.Add(new HandoffTransfer(r, feeder, item, d));
                    break;
                }
            }

            foreach (var t in transfers)
            {
                Take(run, t.Feeder, t.Receiver);
                Give(run, t.Receiver, t.Item, t.From);
            }
        }

        /// <summary>分岐の左右のマス（0 ＝ 左、1 ＝ 右。地図の外なら −1）。</summary>
        public static int SideCell(FactoryMap map, Building splitter, int side) =>
            map.Neighbor(splitter.Cell, side == 0 ? Dirs.CounterClockwise(splitter.Dir) : Dirs.Clockwise(splitter.Dir));

        private static bool IsReceiver(FactoryRun run, int cell)
        {
            var b = run.Grid[cell];
            if (b == null) { return run.Rules.Map.TerrainAt(cell) == Terrain.Delivery; }
            return b.Kind != BuildingKind.Miner;
        }

        private static int TurnOf(FactoryRun run, int cell) => run.Grid[cell]?.Turn ?? run.DeliveryTurn[cell];

        /// <summary>マス feeder が受け手 receiver へ差し出す物。</summary>
        private static Item? Offer(FactoryRun run, int feeder, int receiver)
        {
            var b = run.Grid[feeder];
            if (b == null) { return null; }
            var map = run.Rules.Map;
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    if (b.BeltList.Count == 0 || b.BeltList[0].Position != FactoryConfig.CellLength - 1) { return null; }
                    return map.Neighbor(feeder, b.Dir) == receiver ? b.BeltList[0].Item : null;
                case BuildingKind.Splitter:
                    return run.SplitterTargets[feeder] == receiver ? b.Held : null;
                default:
                    return b.Out.Count > 0 && map.Neighbor(feeder, b.Dir) == receiver ? b.Out[0] : null;
            }
        }

        /// <summary>受け手 receiver が隣のマス feeder からの物を受け取れるか。自分の出口（正面）のマスからは受け取らない。</summary>
        internal static bool Accepts(FactoryRun run, int receiver, Item item, int feeder)
        {
            var map = run.Rules.Map;
            var b = run.Grid[receiver];
            if (b == null) { return map.TerrainAt(receiver) == Terrain.Delivery && item.Kind == ItemKind.Product; }
            if (b.Kind == BuildingKind.Splitter)
            {
                return b.Held == null && map.Neighbor(receiver, Dirs.Opposite(b.Dir)) == feeder;
            }

            if (map.Neighbor(receiver, b.Dir) == feeder) { return false; }
            var cap = run.Rules.InputCap;
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    return b.BeltList.Count == 0 || b.BeltList[b.BeltList.Count - 1].Position >= FactoryConfig.Spacing;
                case BuildingKind.Smelter:
                    return Items.IsOre(item.Kind) && b.InA.Count < cap && (b.InA.Count == 0 || b.InA[0].Kind == item.Kind);
                case BuildingKind.Assembler:
                    return item.Kind == ItemKind.IronPlate ? b.InA.Count < cap
                        : item.Kind == ItemKind.CopperPlate && b.InB.Count < cap;
                default:
                    return false;
            }
        }

        private static void Take(FactoryRun run, int feeder, int receiver)
        {
            var b = run.Grid[feeder]!;
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    b.BeltList.RemoveAt(0);
                    break;
                case BuildingKind.Splitter:
                    b.Held = null;
                    b.NextSide = SideCell(run.Rules.Map, b, 0) == receiver ? 1 : 0;
                    break;
                default:
                    b.Out.RemoveAt(0);
                    break;
            }
        }

        private static void Give(FactoryRun run, int receiver, Item item, Dir from)
        {
            var b = run.Grid[receiver];
            if (b == null)
            {
                run.DeliveryTurn[receiver] = (int)from;
                run.Ledger.Deliver(item.Kind);
                run.AddEvent(new FactoryEvent(FactoryEventKind.Delivered, receiver, item.Kind));
                return;
            }

            b.Turn = (int)from;
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    b.BeltList.Add(new BeltItem(item, 0));
                    break;
                case BuildingKind.Splitter:
                    b.Held = item;
                    break;
                case BuildingKind.Assembler when item.Kind == ItemKind.CopperPlate:
                    b.InB.Add(item);
                    break;
                default:
                    b.InA.Add(item);
                    break;
            }
        }
    }

    /// <summary>
    /// 3 番目の段：コンベヤの物をマスの中で進める。先頭は終わり（<see cref="FactoryConfig.CellLength"/> − 1）まで、後ろの物は前の物と
    /// <see cref="FactoryConfig.Spacing"/> の間隔を保てる所まで。マスをまたぐ移動は受け渡しの段だけが行う。書くのはコンベヤの物と滞留だけ。
    /// </summary>
    internal static class BeltStep
    {
        public static void Run(FactoryRun run)
        {
            var speed = run.Rules.BeltSpeed;
            foreach (var b in run.Grid)
            {
                if (b == null || b.Kind != BuildingKind.Belt) { continue; }
                // 止まっていたと数えるのは、受け渡しの後もまだ終わりにいる（渡せなかった）先頭
                var stuck = b.BeltList.Count > 0 && b.BeltList[0].Position == FactoryConfig.CellLength - 1;
                Advance(b.BeltList, speed);
                b.Stall = Building.StallToward(b.Stall, stuck);
            }
        }

        /// <summary>マスの中の物を進める（先頭から順に、前の物との間隔を保つ）。</summary>
        internal static void Advance(List<BeltItem> items, int speed)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var cap = i == 0 ? FactoryConfig.CellLength - 1 : items[i - 1].Position - FactoryConfig.Spacing;
                var p = items[i].Position;
                var next = p + speed < cap ? p + speed : cap;
                if (next > p) { items[i] = items[i].At(next); }
            }
        }
    }
}
