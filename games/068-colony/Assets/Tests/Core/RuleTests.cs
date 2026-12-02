using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>命令の境界・設定の検証・再現性・乱択の長い通しの不変条件。</summary>
    public sealed class RuleTests
    {
        private static readonly int[] _flatPriorities = { 400, 400, 300, 200 };
        private static readonly string[] _oneName = { "a" };
        private static readonly string[] _emptyMap = { "....", "....", "....", "...." };
        private static readonly string[] _unknownCharMap = { "@@@T", "#,..", "....", "...?" };
        private static readonly string[] _cutOffSoilMap = { "@@@T", "####", ",...", "...." };

        private static void AssertRejected(Lab lab, ColonyCommand command, Reject reason)
        {
            var hash = lab.Run.StateHash();
            var events = lab.Run.Events.Count;
            var o = lab.Run.Apply(command);
            Assert.That(o.Accepted, Is.False, command.ToString());
            Assert.That(o.Reason, Is.EqualTo(reason), command.ToString());
            Assert.That(lab.Run.StateHash(), Is.EqualTo(hash), $"拒否が状態を変えた：{command}");
            Assert.That(lab.Run.Events.Count, Is.EqualTo(events), "拒否は出来事を足さない");
        }

        [Test]
        public void IllegalCommandsAreRejectedWithoutChangingState()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(5, 5), ItemKind.Wood, 3);
            lab.Place(StructureKind.Bed, 7, 5);

            AssertRejected(lab, ColonyCommand.Place(StructureKind.Bed, -1, lab.C(1, 1)), Reject.OutOfMap);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Bed, lab.C(1, 1), run.CellCount), Reject.OutOfMap);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Wall, lab.C(11, 7), lab.C(11, 7)), Reject.Blocked);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Wall, lab.C(0, 7), lab.C(0, 7)), Reject.Blocked);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Field, lab.C(3, 3), lab.C(3, 3)), Reject.NotSoil);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Wall, lab.C(5, 5), lab.C(5, 5)), Reject.PileThere);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Table, lab.C(7, 5), lab.C(7, 5)), Reject.Occupied);
            AssertRejected(lab, ColonyCommand.Place(StructureKind.None, lab.C(3, 3), lab.C(3, 3)), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Place((StructureKind)11, lab.C(3, 3), lab.C(3, 3)), Reject.BadCommand);

            // 矩形の 1 マスでも置けなければ全体を拒否（(9,7)〜(11,7) の右端は岩）
            AssertRejected(lab, ColonyCommand.Place(StructureKind.Floor, lab.C(9, 7), lab.C(11, 7)), Reject.Blocked);
            Assert.That(run.StructureAt(lab.C(9, 7)), Is.EqualTo(StructureKind.None));

            AssertRejected(lab, ColonyCommand.Chop(lab.C(4, 4), lab.C(6, 6)), Reject.NoChange);
            AssertRejected(lab, ColonyCommand.Cancel(lab.C(3, 3), lab.C(4, 4)), Reject.NoChange);
            AssertRejected(lab, ColonyCommand.Priority(3, JobKind.Build, 1), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Priority(-1, JobKind.Build, 1), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Priority(0, JobKind.Build, 5), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Priority(0, JobKind.Build, -1), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Priority(0, (JobKind)5, 1), Reject.BadCommand);
            AssertRejected(lab, ColonyCommand.Priority(0, JobKind.Build, 0), Reject.NoChange);

            // 同じ印をもう一度付けるのは何も変わらない
            Assert.That(run.Apply(ColonyCommand.Chop(lab.C(0, 7), lab.C(1, 7))).Accepted, Is.True);
            AssertRejected(lab, ColonyCommand.Chop(lab.C(0, 7), lab.C(1, 7)), Reject.NoChange);
        }

        [Test]
        public void ZonesAreReadyAtOnceAndBlueprintsWaitForWork()
        {
            var lab = new Lab();
            var run = lab.Run;
            lab.Place(StructureKind.Field, 6, 1, 9, 2);
            lab.Place(StructureKind.Stockpile, 4, 6, 5, 6);
            lab.Place(StructureKind.Bed, 10, 3);
            Assert.That(run.IsBuilt(lab.C(6, 1)), Is.True);
            Assert.That(run.IsStorage(lab.C(4, 6)), Is.True);
            Assert.That(run.IsBuilt(lab.C(10, 3)), Is.False);
            Assert.That(run.CapacityAt(lab.C(10, 3)), Is.EqualTo(0), "設計図の上には物を置けない");
            Assert.That(run.Walkable(lab.C(10, 3)), Is.True);

            // 完成した設備は取り消せない
            run.BuildNow(lab.C(10, 5), StructureKind.Table);
            AssertRejected(lab, ColonyCommand.Cancel(lab.C(10, 5), lab.C(10, 5)), Reject.NoChange);
        }

        [Test]
        public void CompletedWallPushesAColonistStandingOnIt()
        {
            var lab = new Lab();
            var run = lab.Run;
            var c = lab.Col(0);
            var cell = c.Cell;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 5);
            lab.Place(StructureKind.Wall, lab.Map.XOf(cell), lab.Map.YOf(cell));
            lab.Prio(1, JobKind.Haul, 1);
            lab.Prio(1, JobKind.Build, 1);
            lab.Until(() => run.IsBuilt(cell), 2000, "住民 0 の立つマスに壁ができる");
            Assert.That(c.Cell, Is.Not.EqualTo(cell));
            Assert.That(run.Walkable(c.Cell), Is.True);
        }

        [Test]
        public void HarvestedCropsGetCookedIntoMealsOnTheStove()
        {
            var lab = new Lab(c => c.GrowJitter = 0);
            var run = lab.Run;
            lab.Place(StructureKind.Field, 6, 1, 7, 1);
            run.BuildNow(lab.C(5, 4), StructureKind.Stove);
            lab.Prio(0, JobKind.Grow, 1);
            lab.Prio(1, JobKind.Cook, 1);
            lab.Until(() => run.Planted(lab.C(6, 1)) && run.Planted(lab.C(7, 1)), 600, "2 マスに植える");
            Assert.That(run.ReadyAt(lab.C(6, 1)) - run.Tick, Is.LessThanOrEqualTo(run.Rules.GrowTicks));
            lab.Until(() => run.Ledger.Harvests == 2, run.Rules.GrowTicks + 1000, "2 マスを収穫する");
            lab.Until(() => run.Ledger.MealsCooked >= 1, 2000, "調理台で食事を作る");
            Assert.That(run.Ledger.Consumed(ItemKind.Crop), Is.EqualTo((run.Rules.CropsPerMeal * run.Ledger.MealsCooked) + run.Ledger.CropsEaten),
                "作物は調理か（飢えた住民が）そのまま食べた分だけ減る");
        }

        [Test]
        public void HaulingFillsStorageWithoutMixingItems()
        {
            var lab = new Lab();
            var run = lab.Run;
            run.PutPile(lab.C(4, 3), ItemKind.Wood, 12);
            run.PutPile(lab.C(4, 5), ItemKind.Meal, 5);
            lab.Place(StructureKind.Stockpile, 8, 6, 9, 6);
            for (var i = 0; i < 3; i++) { lab.Prio(i, JobKind.Haul, 1); }
            lab.Until(() => run.PileAt(lab.C(4, 3)).Count == 0 && run.PileAt(lab.C(4, 5)).Count == 0
                && lab.Col(0).CarryCount + lab.Col(1).CarryCount + lab.Col(2).CarryCount == 0, 2000, "全て置き場へ");
            var wood = run.PileAt(lab.C(8, 6));
            var meal = run.PileAt(lab.C(9, 6));
            Assert.That(wood.Item, Is.Not.EqualTo(meal.Item), "1 マスに 1 品目");
            Assert.That(wood.Count + meal.Count, Is.EqualTo(17));
        }

        [Test]
        public void DefaultRulesValidateAndTheMapHasThreeStarts()
        {
            Assert.That(new ColonyConfig().Validate(), Is.Empty);
            var map = ColonyRules.Default.Map;
            Assert.That(map.Starts.Count, Is.EqualTo(3));
            Assert.That(map.Width, Is.EqualTo(40));
            Assert.That(map.Height, Is.EqualTo(24));
        }

        [Test]
        public void ValidationRejectsBrokenConfigs()
        {
            static IReadOnlyList<string> Errors(Action<ColonyConfig> tweak)
            {
                var c = new ColonyConfig();
                tweak(c);
                return c.Validate();
            }

            Assert.That(Errors(c => c.StarvingBelow = c.HungryBelow), Is.Not.Empty, "飢餓 < 空腹");
            Assert.That(Errors(c => c.PriorityUtility = _flatPriorities), Is.Not.Empty, "優先度の効用は高い順");
            Assert.That(Errors(c => c.EatHungryUtility = c.PriorityUtility[0]), Is.Not.Empty, "空腹は優先度 1 に勝つ");
            Assert.That(Errors(c => c.EatStarvingUtility = c.SleepMaxUtility), Is.Not.Empty, "飢餓は寝るに勝つ");
            Assert.That(Errors(c => c.StructureCost[(int)StructureKind.Field - 1] = 5), Is.Not.Empty, "区画の費用は 0");
            Assert.That(Errors(c => c.StructureWork[(int)StructureKind.Bed - 1] = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.InitialPriorities = new int[14]), Is.Not.Empty);
            Assert.That(Errors(c => c.InitialPriorities[0] = 5), Is.Not.Empty);
            Assert.That(Errors(c => c.Names = _oneName), Is.Not.Empty);
            Assert.That(Errors(c => c.DayTicks = 1_000_000), Is.Empty, "上限ちょうど");
            Assert.That(Errors(c => { c.DayTicks = 1_000_000; c.Days = 100; c.NightStart = 10; }), Is.Empty, "積 1 億ちょうど");
            Assert.That(Errors(c => { c.DayTicks = 1_000_000; c.Days = 101; }), Is.Not.Empty);
            Assert.That(Errors(c => c.PileCap = c.CarryCap - 1), Is.Not.Empty, "運ぶ数は 1 マスに置ける");
            Assert.That(Errors(c => c.CropsPerMeal = c.CarryCap + 1), Is.Not.Empty);
            Assert.That(Errors(c => c.MapRows = _emptyMap), Is.Not.Empty, "開始位置・土・木がない");
            Assert.That(Errors(c => c.MapRows = _unknownCharMap), Is.Not.Empty, "不明な文字");
            Assert.That(Errors(c => c.MapRows = _cutOffSoilMap), Is.Not.Empty, "土へ届かない");
            Assert.Throws<ArgumentException>(() => ColonyRules.Create(new ColonyConfig { Days = 0 }));
        }

        // ---- 再現性 ----

        private static void Script(ColonyRun run, long tick)
        {
            var map = run.Rules.Map;
            switch (tick)
            {
                case 0:
                    run.Apply(ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(10, 13), map.CellOf(13, 14)));
                    run.Apply(ColonyCommand.Place(StructureKind.Field, map.CellOf(6, 6), map.CellOf(13, 9)));
                    run.Apply(ColonyCommand.Chop(map.CellOf(5, 21), map.CellOf(10, 23)));
                    break;
                case 400:
                    run.Apply(ColonyCommand.Place(StructureKind.Stove, map.CellOf(15, 12), map.CellOf(15, 12)));
                    run.Apply(ColonyCommand.Place(StructureKind.Bed, map.CellOf(6, 14), map.CellOf(8, 14)));
                    break;
                case 1500:
                    run.Apply(ColonyCommand.Priority(2, JobKind.Haul, 1));
                    run.Apply(ColonyCommand.Place(StructureKind.Torch, map.CellOf(12, 11), map.CellOf(12, 11)));
                    break;
            }
        }

        private static ColonyRun Play(int seed, int ticks)
        {
            var run = new ColonyRun(ColonyRules.Default, seed);
            for (var t = 0; t < ticks; t++)
            {
                Script(run, run.Tick);
                run.Step();
            }

            return run;
        }

        [Test]
        public void SameSeedAndCommandsGiveTheSameStateAndCloneContinuesIdentically()
        {
            var a = Play(7, 3000);
            var b = Play(7, 3000);
            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
            Assert.That(a.Violations(), Is.Empty);

            var clone = a.Clone();
            Assert.That(clone.StateHash(), Is.EqualTo(a.StateHash()));
            for (var i = 0; i < 1500; i++)
            {
                a.Step();
                clone.Step();
            }

            Assert.That(clone.StateHash(), Is.EqualTo(a.StateHash()));
            Assert.That(new ColonyRun(ColonyRules.Default, 8).StateHash(), Is.Not.EqualTo(new ColonyRun(ColonyRules.Default, 7).StateHash()), "シードで初期の欲求が変わる");
        }

        [Test]
        public void RandomCommandsKeepEveryInvariantEachTick([Values(1, 2, 3)] int seed)
        {
            var run = new ColonyRun(ColonyRules.Default, seed);
            var rng = new RandomSeries(seed * 977);
            var map = run.Rules.Map;
            var accepted = 0;
            for (var t = 0; t < 6000 && !run.Finished; t++)
            {
                if (rng.Next(25) == 0)
                {
                    var a = map.CellOf(rng.Next(map.Width), rng.Next(map.Height));
                    var b = map.CellOf(Math.Min(map.Width - 1, map.XOf(a) + rng.Next(4)), Math.Min(map.Height - 1, map.YOf(a) + rng.Next(3)));
                    var command = rng.Next(5) switch
                    {
                        0 => ColonyCommand.Place((StructureKind)(1 + rng.Next(Kinds.StructureCount)), a, b),
                        1 => ColonyCommand.Chop(a, b),
                        2 => ColonyCommand.Cancel(a, b),
                        3 => ColonyCommand.Place(rng.Next(2) == 0 ? StructureKind.Stockpile : StructureKind.Field, a, b),
                        _ => ColonyCommand.Priority(rng.Next(3), (JobKind)rng.Next(Kinds.JobCount), rng.Next(5)),
                    };
                    var hash = run.StateHash();
                    var o = run.Apply(command);
                    if (o.Accepted) { accepted++; }
                    else { Assert.That(run.StateHash(), Is.EqualTo(hash), $"拒否が状態を変えた：{command}"); }
                    Assert.That(run.Violations(), Is.Empty, $"命令 {command} の後（Tick {run.Tick}）");
                }

                run.Step();
                var v = run.Violations();
                Assert.That(v, Is.Empty, $"Tick {run.Tick}：" + string.Join(" / ", v));
            }

            Assert.That(accepted, Is.GreaterThan(20), "命令が十分に受理された");
            Assert.That(run.Ledger.Produced(ItemKind.Wood), Is.GreaterThan(run.Rules.InitialWood * 2), "伐採も起きた");
        }
    }
}
