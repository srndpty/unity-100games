using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// コードレビューの指摘の回帰テスト（App）：CPU の判断の中の予約・受付の結果の反映・膠着からの脱出・行ける資源の選び方、
    /// 画面が替わる間の入力・予約の番号での取り消し・選択の版、操縦役の指示の照合。
    /// </summary>
    public sealed class ReviewFlowTests
    {
        private static readonly UnitKind[] _soldiers = { UnitKind.Infantry, UnitKind.Archer, UnitKind.Siege };
        private static readonly int[] _one = { 1 };

        private static int[] Pair(int value) => Enumerable.Repeat(value, 2).ToArray();
        private static readonly int[] _oneTwo = { 1, 2 };
        private static readonly int[] _oneTwoThree = { 1, 2, 3 };
        private static readonly int[] _threeOneTwo = { 3, 1, 2 };

        // ---- CPU（P2-1・P2-2・P3-1・P3-3・P2-9・P2-3） ----

        [Test]
        public void OneThinkNeverGivesTwoCommandsToOneUnitOrOverlappingSites([Values(1, 2)] int seed)
        {
            var m = Match.Create(AppLab.Rules, seed);
            var cpus = new[] { new CpuPlayer(0, new CpuSettings(), seed), new CpuPlayer(1, new CpuSettings(), seed) };
            var thinks = 0;
            while (!m.IsOver && m.Tick < 20000)
            {
                foreach (var cpu in cpus)
                {
                    var commands = cpu.Think(m).ToList();
                    if (commands.Count > 0) { thinks++; }
                    var ids = commands.SelectMany(c => c.Units).ToList();
                    Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Count), $"Tick {m.Tick}：同じユニットに 2 つの指示");
                    // 同じ判断の建設の予定どうしは、周り 1 マスの空きも含めて重ならない。
                    var sites = commands.Where(c => c.Kind == CommandKind.Build).Select(c => new CellRect(c.CellX, c.CellY, m.Rules.Size(c.Building), m.Rules.Size(c.Building))).ToList();
                    for (var i = 0; i < sites.Count; i++)
                    {
                        for (var j = 0; j < sites.Count; j++)
                        {
                            if (i == j) { continue; }
                            var margin = new CellRect(sites[i].X - 1, sites[i].Y - 1, sites[i].Width + 2, sites[i].Height + 2);
                            Assert.That(margin.Overlaps(sites[j]), Is.False, $"Tick {m.Tick}：重なる建設の予定");
                        }
                    }

                    foreach (var c in commands) { cpu.Report(c, m.Issue(cpu.Side, c)); }
                }

                m.Step();
            }

            Assert.That(thinks, Is.GreaterThan(100));
            Assert.That(cpus.Sum(c => c.Rejected), Is.Zero);
        }

        [Test]
        public void WithOneFreeWorkerTheDepotComesFirstAndTheBarracksWaits()
        {
            // 作業員 6 人のうち 5 人は別の基礎を建てている：補給所も兵舎も要るが、空いている作業員は 1 人。
            var m = AppLab.Scene(s =>
            {
                s.Buildings.Add((0, BuildingKind.Base, 14, 1, false));
                for (var i = 0; i < 6; i++) { s.Units.Add((0, UnitKind.Worker, AppLab.At(5 + i, 6))); }
            })(1);
            var busy = m.Units.Where(u => u.Side == 0).Take(5).Select(u => u.Id).ToArray();
            var extra = m.Buildings.Single(b => b.Side == 0 && !b.Complete);
            Assert.That(m.Issue(0, Command.Resume(busy, extra.Id)), Is.EqualTo(Rejection.None));
            var cpu = new CpuPlayer(0, new CpuSettings { SupplyMargin = 4 }, 1);
            Assert.That(m.SupplyCap(0) - m.SupplyUsed(0), Is.EqualTo(4));
            var commands = cpu.Think(m).ToList();
            var builds = commands.Where(c => c.Kind == CommandKind.Build).ToList();
            Assert.That(builds, Has.Count.EqualTo(1), "1 人の作業員に建設を 2 つ出さない");
            Assert.That(builds[0].Building, Is.EqualTo(BuildingKind.Depot));
            Assert.That(commands.Where(c => c.Kind == CommandKind.Gather).SelectMany(c => c.Units), Has.No.Member(builds[0].Units[0]), "建設に回した作業員を採掘にも回さない");
        }

        [Test]
        public void AtTheSupplyCapTheDepotCostIsKeptInsteadOfQueueingSoldiers()
        {
            var m = AppLab.Scene(s =>
            {
                s.Ore = Pair(60);
                s.Wood = Pair(0);
                s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
                for (var i = 0; i < 10; i++) { s.Units.Add((0, UnitKind.Worker, AppLab.At(4 + (i % 5), 8 + (i / 5)))); }
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings(), 1);
            var commands = cpu.Think(m);
            Assert.That(commands.Where(c => c.Kind == CommandKind.Train), Is.Empty, "人口が満ちていて補給所を払えないなら、生産できない兵を予約しない");
        }

        [Test]
        public void TheUnitMixAdvancesOnlyWhenTheTrainOrderIsAccepted()
        {
            var m = AppLab.Scene(s => s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true)))(1);
            var cpu = new CpuPlayer(0, new CpuSettings { ThinkTicks = 1 }, 1);
            Command NextTrain()
            {
                m.Step();
                return cpu.Think(m).Single(c => c.Kind == CommandKind.Train && _soldiers.Contains(c.Unit));
            }

            var c1 = NextTrain();
            Assert.That(c1.Unit, Is.EqualTo(UnitKind.Infantry));
            cpu.Report(c1, Rejection.QueueFull);
            var c2 = NextTrain();
            Assert.That(c2.Unit, Is.EqualTo(UnitKind.Infantry), "拒否された兵種は次も同じ");
            cpu.Report(c2, Rejection.None);
            var c3 = NextTrain();
            Assert.That(c3.Unit, Is.EqualTo(UnitKind.Archer), "受け付けられたら次の兵種へ");
            Assert.That(cpu.Rejected, Is.EqualTo(1));
        }

        [Test]
        public void TheWaveCountsOnlyAcceptedAttacks()
        {
            var m = AppLab.Scene(s =>
            {
                for (var i = 0; i < 6; i++) { s.Units.Add((0, UnitKind.Infantry, AppLab.At(5 + i, 6))); }
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings { FirstAttackTicks = 0, ThinkTicks = 1 }, 1);
            var attack = cpu.Think(m).Single(c => c.Kind == CommandKind.AttackMove);
            cpu.Report(attack, Rejection.InvalidValue);
            Assert.That(cpu.Waves, Is.Zero);
            Assert.That(cpu.WaveSize, Is.EqualTo(6), "拒否された攻撃では攻撃の数を増やさない");
            m.Step();
            attack = cpu.Think(m).Single(c => c.Kind == CommandKind.AttackMove);
            cpu.Report(attack, m.Issue(0, attack));
            Assert.That(cpu.Waves, Is.EqualTo(1));
            Assert.That(cpu.WaveSize, Is.GreaterThan(6));
        }

        [Test]
        public void WithoutReinforcementsTheRemainingSoldiersAttackAnyway()
        {
            // 兵舎も資源も無く、兵は 3 体：攻撃の数（6）に届かなくても攻める。
            var m = AppLab.Scene(s =>
            {
                s.Ore = Pair(0);
                s.Wood = Pair(0);
                for (var i = 0; i < 3; i++) { s.Units.Add((0, UnitKind.Infantry, AppLab.At(5 + i, 6))); }
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings { FirstAttackTicks = 0 }, 1);
            var attack = cpu.Think(m).Single(c => c.Kind == CommandKind.AttackMove);
            Assert.That(attack.Units, Has.Count.EqualTo(3));
            cpu.Report(attack, m.Issue(0, attack));
            Assert.That(cpu.Waves, Is.EqualTo(1));
        }

        [Test]
        public void ALongStallLaunchesTheWaitingSoldiers()
        {
            var m = AppLab.Scene(s =>
            {
                s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true));
                for (var i = 0; i < 2; i++) { s.Units.Add((0, UnitKind.Infantry, AppLab.At(5 + i, 6))); }
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings { FirstAttackTicks = 0, StallTicks = 200 }, 1);
            Assert.That(cpu.Think(m).Any(c => c.Kind == CommandKind.AttackMove), Is.False, "兵を補充できる間は、そろうまで待つ");
            while (m.Tick < 200) { m.Step(); }
            Assert.That(cpu.Think(m).Single(c => c.Kind == CommandKind.AttackMove).Units, Has.Count.EqualTo(2), "長く攻めていなければ攻める");
        }

        [Test]
        public void WithNoArmyNoBarracksAndNoIncomeTheWorkersAttack()
        {
            var m = AppLab.Scene(s =>
            {
                s.Ore = Pair(0);
                s.Wood = Pair(0);
                for (var i = 0; i < 3; i++) { s.Units.Add((0, UnitKind.Worker, AppLab.At(5 + i, 6))); }
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings(), 1);
            var attack = cpu.Think(m).Single(c => c.Kind == CommandKind.Attack);
            Assert.That(attack.Target, Is.EqualTo(AppLab.BuildingOf(m, 1, BuildingKind.Base).Id));
            cpu.Report(attack, m.Issue(0, attack));
            Assert.That(cpu.Desperate, Is.EqualTo(1));
        }

        [Test]
        public void TheCpuPicksAReachableNodeOverACloserEnclosedOne()
        {
            var m = AppLab.Scene(s =>
            {
                var lines = Enumerable.Range(0, 14).Select(_ => new string('.', 24).ToCharArray()).ToArray();
                void Put(int x, int y, char c) => lines[13 - y][x] = c;
                for (var x = 5; x <= 7; x++)
                {
                    Put(x, 1, '#');
                    Put(x, 3, '#');
                }

                Put(5, 2, '#');
                Put(7, 2, '#');
                Put(6, 2, 'o');
                Put(12, 8, 'o');
                s.Map = MapData.Parse(lines.Select(l => new string(l)).ToList());
                s.Units.Add((0, UnitKind.Worker, AppLab.At(4, 6)));
            })(1);
            var cpu = new CpuPlayer(0, new CpuSettings(), 1);
            var gather = cpu.Think(m).Single(c => c.Kind == CommandKind.Gather);
            Assert.That(m.NodeById(gather.Target)!.X, Is.EqualTo(12), "直線で近くても囲まれた資源は選ばない");
        }

        // ---- Flow（P2-6・P2-4・P3-7） ----

        [Test]
        public void AKeyPressedBeforeTheResultScreenIsNotTakenAsARematch()
        {
            var config = new GameConfig();
            config.Base.MaxHp = 90;
            var flow = AppLab.Start(AppLab.Scene(s => s.Units.Add((0, UnitKind.Siege, AppLab.At(15, 11))), config));
            var m = flow.Match!;
            AppLab.Click(flow, AppLab.UnitOf(m, 0, UnitKind.Siege).Position);
            AppLab.Right(flow, AppLab.BuildingOf(m, 1, BuildingKind.Base).Rect.CenterUnits);
            flow.Advance(100.0);
            flow.Advance(100.25);
            flow.Advance(100.5);
            Assert.That(m.IsOver, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "決着の後、結果の画面までの待ち");
            var serial = flow.MatchSerial;

            // 対戦の画面を見ながら押した Enter が、同じフレームの中で結果の画面へ替わった後に届く。
            flow.Press(InputButton.Confirm, 100.74);
            flow.Advance(100.75);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.MatchSerial, Is.EqualTo(serial), "結果の画面の「もう一度」にしない");
            flow.Press(InputButton.Confirm, 100.9);
            flow.Advance(100.95);
            Assert.That(flow.MatchSerial, Is.EqualTo(serial + 1), "結果の画面を見てから押せば再戦");
        }

        [Test]
        public void CancellingAnEntryThatCompletedIsRejectedAndKeepsTheOthers()
        {
            var flow = AppLab.Start(AppLab.Scene(s => s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true))));
            var m = flow.Match!;
            var b = AppLab.BuildingOf(m, 0, BuildingKind.Barracks);
            AppLab.Click(flow, b.Rect.CenterUnits);
            flow.Ui(UiAction.Train, UnitKind.Infantry);
            flow.Ui(UiAction.Train, UnitKind.Archer);
            flow.FlushIntents();
            var head = b.Queue.EntryId(0);
            flow.StepTicks(m.Rules.TrainTicks(UnitKind.Infantry));
            Assert.That(b.Queue.Count, Is.EqualTo(1));
            flow.Ui(UiAction.CancelTrain, index: head);
            flow.FlushIntents();
            Assert.That(flow.LastRejection, Is.EqualTo(Rejection.NoSuchEntry));
            Assert.That(b.Queue.Count, Is.EqualTo(1), "残った弓兵は取り消さない");
            Assert.That(b.Queue[0], Is.EqualTo(UnitKind.Archer));
        }

        /// <summary>HUD のボタンもクリックの時刻を持ち、その時刻を含む Tick に当てる：完成した後に押した取り消しは、完成した予約を返金しない。</summary>
        [Test]
        public void AHudClickLandsOnTheTickOfItsTime()
        {
            var flow = AppLab.Start(AppLab.Scene(s => s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true))));
            var m = flow.Match!;
            var b = AppLab.BuildingOf(m, 0, BuildingKind.Barracks);
            AppLab.Click(flow, b.Rect.CenterUnits);
            flow.Ui(UiAction.Train, UnitKind.Infantry);
            flow.FlushIntents();
            var head = b.Queue.EntryId(0);
            var ore = m.TreasuryOf(0).Ore;
            flow.Advance(100.0);
            for (var k = 1; k <= 59; k++) { flow.Advance(100.0 + (k * 0.25)); }
            Assert.That(b.Queue.Count, Is.EqualTo(1), "まだ完成していない");
            flow.Enqueue(Intent.Ui(UiAction.CancelTrain, flow.Version, index: head, selection: flow.SelectionVersion).AsMouse().At(115.2));
            flow.Advance(115.25);
            Assert.That(flow.LastRejection, Is.EqualTo(Rejection.NoSuchEntry), "押した時刻には完成していた");
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(ore), "完成した予約は返金しない");
            Assert.That(m.Units.Count(u => u.Kind == UnitKind.Infantry), Is.EqualTo(1));
        }

        [Test]
        public void APanelButtonPressedForAnotherSelectionIsDropped()
        {
            var flow = AppLab.Start(AppLab.Scene(s => s.Buildings.Add((0, BuildingKind.Barracks, 8, 1, true))));
            var m = flow.Match!;
            var barracks = AppLab.BuildingOf(m, 0, BuildingKind.Barracks);
            var hq = AppLab.BuildingOf(m, 0, BuildingKind.Base);
            AppLab.Click(flow, hq.Rect.CenterUnits);
            var pressed = Intent.Ui(UiAction.Train, flow.Version, UnitKind.Worker, selection: flow.SelectionVersion).AsMouse();
            AppLab.Click(flow, barracks.Rect.CenterUnits);
            flow.Enqueue(pressed);
            flow.FlushIntents();
            Assert.That(hq.Queue.Count + barracks.Queue.Count, Is.Zero, "本拠地で押した生産を兵舎に当てない");
        }

        [Test]
        public void AUnitDyingAdvancesTheSelectionVersion()
        {
            var flow = AppLab.Start(AppLab.Scene(s =>
            {
                s.Units.Add((0, UnitKind.Worker, AppLab.At(10, 6)));
                s.Units.Add((1, UnitKind.Siege, AppLab.At(12, 6)));
                s.Units.Add((1, UnitKind.Infantry, AppLab.At(11, 7)));
            }));
            var w = AppLab.UnitOf(flow.Match!, 0, UnitKind.Worker);
            AppLab.Click(flow, w.Position);
            var version = flow.SelectionVersion;
            for (var i = 0; i < 400 && flow.Match!.UnitById(w.Id) != null; i++) { flow.StepTicks(1); }
            Assert.That(flow.Selected, Is.Empty);
            Assert.That(flow.SelectionVersion, Is.GreaterThan(version));
        }

        // ---- 操縦役（P2-5） ----

        [Test]
        public void PilotComparesTheExecutedCommandWithTheBrainsCommand()
        {
            var p = new Vec2i(5000, 6000);
            Assert.That(Pilot.Same(Command.AttackMove(_threeOneTwo, p), Command.AttackMove(_oneTwoThree, p)), Is.True, "ユニットは集合として比べる");
            Assert.That(Pilot.Same(Command.AttackMove(_oneTwo, p), Command.AttackMove(_oneTwoThree, p)), Is.False, "全軍にしない");
            Assert.That(Pilot.Same(Command.Move(_one, p), Command.AttackMove(_one, p)), Is.False, "移動と攻撃移動を区別する");
            Assert.That(Pilot.Same(Command.AttackMove(_one, p), Command.AttackMove(_one, new Vec2i(5001, 6000))), Is.False);
            Assert.That(Pilot.Same(Command.Build(4, BuildingKind.Depot, 3, 4), Command.Build(4, BuildingKind.Depot, 3, 5)), Is.False);
            Assert.That(Pilot.Same(Command.Train(9, UnitKind.Archer), Command.Train(9, UnitKind.Infantry)), Is.False);
        }

        [Test]
        public void ThePilotSelectsExactlyTheBrainsUnits()
        {
            var (flow, pilot) = AppLab.PilotGame(2, 9000);
            Assert.That(pilot.Done, Is.GreaterThan(50));
            Assert.That(pilot.Mismatched, Is.Zero);
            Assert.That(pilot.Expired, Is.LessThanOrEqualTo(pilot.Done / 10));
            Assert.That(pilot.Brain!.Rejected, Is.EqualTo(pilot.Mismatched + pilot.Expired));
            _ = flow;
        }
    }
}
