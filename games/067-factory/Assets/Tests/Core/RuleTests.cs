using System;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>命令の受付・勝敗・再現性・設定の検証。</summary>
    public sealed class RuleTests
    {
        private static void Rejected(FactoryRun run, FactoryCommand c, Reject reason)
        {
            var before = run.StateHash();
            Assert.That(run.Check(c), Is.EqualTo(Outcome.Fail(reason)), $"{c} の確認");
            Assert.That(run.Apply(c), Is.EqualTo(Outcome.Fail(reason)), $"{c}");
            Assert.That(run.StateHash(), Is.EqualTo(before), "拒否は状態を変えない");
        }

        [Test]
        public void PlacementRejectsWithReasonsAndKeepsState()
        {
            var lab = new Lab();
            var run = lab.Run;
            lab.Place(BuildingKind.Belt, 5, 5, Dir.Right);
            Rejected(run, FactoryCommand.Place(BuildingKind.Belt, -1, Dir.Up), Reject.OutOfMap);
            Rejected(run, FactoryCommand.Place(BuildingKind.Belt, lab.Map.CellCount, Dir.Up), Reject.OutOfMap);
            Rejected(run, FactoryCommand.Place(BuildingKind.Belt, lab.C(15, 0), Dir.Up), Reject.Blocked);
            Rejected(run, FactoryCommand.Place(BuildingKind.Smelter, lab.C(15, 7), Dir.Up), Reject.Blocked);
            Rejected(run, FactoryCommand.Place(BuildingKind.Miner, lab.C(3, 3), Dir.Up), Reject.NotOre);
            Rejected(run, FactoryCommand.Place(BuildingKind.Smelter, lab.C(5, 5), Dir.Up), Reject.Occupied);
            Rejected(run, FactoryCommand.Place(BuildingKind.Belt, lab.C(5, 5), Dir.Right), Reject.NoChange);
            Rejected(run, FactoryCommand.Place(BuildingKind.None, lab.C(6, 5), Dir.Up), Reject.BadCommand);
            Rejected(run, FactoryCommand.Place((BuildingKind)9, lab.C(6, 5), Dir.Up), Reject.BadCommand);
            Rejected(run, FactoryCommand.Place(BuildingKind.Belt, lab.C(6, 5), (Dir)7), Reject.BadCommand);
            Rejected(run, FactoryCommand.Remove(lab.C(9, 1), lab.C(12, 3)), Reject.Empty);
            Rejected(run, FactoryCommand.PlaceBelts(lab.C(10, 0), lab.C(15, 0), true, Dir.Right), Reject.Blocked);
            Rejected(run, FactoryCommand.PlaceBelts(lab.C(5, 5), lab.C(5, 5), true, Dir.Right), Reject.NoChange);
        }

        [Test]
        public void PlacingTheSameKindOnlyRotatesAndKeepsItems()
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Belt, 5, 5, Dir.Right);
            var item = lab.Put(5, 5, ItemKind.IronOre, 100);
            lab.Place(BuildingKind.Belt, 5, 5, Dir.Up);
            Assert.That(lab.At(5, 5).Dir, Is.EqualTo(Dir.Up));
            Assert.That(lab.IdsOn(5, 5), Is.EqualTo(new[] { item.Id }));
            Assert.That(lab.Run.CountOf(BuildingKind.Belt), Is.EqualTo(1));
        }

        [TestCase(BuildingKind.Miner)]
        [TestCase(BuildingKind.Smelter)]
        [TestCase(BuildingKind.Assembler)]
        public void MachineLimitIsExactAndRemovalGivesItBack(BuildingKind kind)
        {
            var lab = new Lab(Lab.OpenMap, c => { c.MaxMiners = 3; c.MaxSmelters = 3; c.MaxAssemblers = 3; });
            int Cell(int i) => kind == BuildingKind.Miner ? lab.C(i % 2, 7 - (i / 2)) : lab.C(4 + i, 3);
            for (var i = 0; i < 3; i++) { Assert.That(lab.Run.Apply(FactoryCommand.Place(kind, Cell(i), Dir.Right)).Accepted, Is.True); }
            Assert.That(lab.Run.Remaining(kind), Is.Zero);
            Rejected(lab.Run, FactoryCommand.Place(kind, Cell(3), Dir.Right), Reject.LimitReached);
            Assert.That(lab.Run.Apply(FactoryCommand.Remove(Cell(0), Cell(0))).Accepted, Is.True);
            Assert.That(lab.Run.Apply(FactoryCommand.Place(kind, Cell(3), Dir.Right)).Accepted, Is.True);
        }

        [Test]
        public void BeltsAndSplittersAreUnlimited()
        {
            var lab = new Lab();
            for (var y = 0; y < 6; y++) { lab.Belts(2, y, 14, y); }
            Assert.That(lab.Run.Remaining(BuildingKind.Belt), Is.EqualTo(int.MaxValue));
            Assert.That(lab.Run.CountOf(BuildingKind.Belt), Is.EqualTo(13 * 6));
        }

        [Test]
        public void BeltPathIsLShapedAndPointsAlongTheDrag()
        {
            var map = Lab.Rules(Lab.OpenMap).Map;
            var path = BeltPath.Cells(map, map.CellOf(2, 1), map.CellOf(5, 3), true, Dir.Up);
            Assert.That(path.Select(p => (map.XOf(p.Cell), map.YOf(p.Cell))), Is.EqualTo(new[] { (2, 1), (3, 1), (4, 1), (5, 1), (5, 2), (5, 3) }));
            Assert.That(path.Select(p => p.Dir), Is.EqualTo(new[] { Dir.Right, Dir.Right, Dir.Right, Dir.Up, Dir.Up, Dir.Up }));
            var vertical = BeltPath.Cells(map, map.CellOf(5, 3), map.CellOf(2, 1), false, Dir.Up);
            Assert.That(vertical.Select(p => p.Dir), Is.EqualTo(new[] { Dir.Down, Dir.Down, Dir.Left, Dir.Left, Dir.Left, Dir.Left }));
            var lone = BeltPath.Cells(map, map.CellOf(4, 4), map.CellOf(4, 4), true, Dir.Left);
            Assert.That(lone.Single().Dir, Is.EqualTo(Dir.Left));
        }

        [Test]
        public void PlaceBeltsIsAtomicWhenAnyCellIsOccupied()
        {
            var lab = new Lab();
            lab.Place(BuildingKind.Smelter, 6, 2, Dir.Right);
            Rejected(lab.Run, FactoryCommand.PlaceBelts(lab.C(3, 2), lab.C(9, 2), true, Dir.Right), Reject.Occupied);
            Assert.That(lab.Run.CountOf(BuildingKind.Belt), Is.Zero);
        }

        [Test]
        public void WinsAtExactlyTheTargetAndRejectsEverythingAfter()
        {
            var lab = Lab.Chain(c => c.Target = 3);
            lab.Until(r => r.Delivered == 2);
            lab.Until(r => r.Result != FactoryOutcome.Playing);
            var run = lab.Run;
            Assert.That(run.Result, Is.EqualTo(FactoryOutcome.Won));
            Assert.That(run.Delivered, Is.EqualTo(3));
            Assert.That(run.WonAt, Is.EqualTo(run.Ticks));
            Assert.That(run.Events.Any(e => e.Kind == FactoryEventKind.Won), Is.True);
            var hash = run.StateHash();
            Assert.That(run.Step(), Is.False);
            Assert.That(run.Events, Is.Empty, "決着後の Tick は出来事を消す");
            Assert.That(run.Apply(FactoryCommand.Place(BuildingKind.Belt, lab.C(6, 0), Dir.Right)), Is.EqualTo(Outcome.Fail(Reject.Finished)));
            Assert.That(run.Apply(FactoryCommand.Remove(lab.C(0, 0), lab.C(11, 4))), Is.EqualTo(Outcome.Fail(Reject.Finished)));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void TimeUpAtTheLimitTick()
        {
            var lab = new Lab(Lab.OpenMap, c => { c.TimeLimit = 100; c.TwoStarTicks = 80; c.ThreeStarTicks = 50; });
            lab.Steps(99);
            Assert.That(lab.Run.Result, Is.EqualTo(FactoryOutcome.Playing), "上限の 1 Tick 前");
            lab.Steps(1);
            Assert.That(lab.Run.Result, Is.EqualTo(FactoryOutcome.TimeUp));
            Assert.That(lab.Run.Stars, Is.Zero);
        }

        [Test]
        public void WinningOnTheLastTickIsAWin()
        {
            var probe = Lab.Chain(c => c.Target = 2);
            probe.Until(r => r.Result == FactoryOutcome.Won);
            var at = (int)probe.Run.WonAt;
            var lab = Lab.Chain(c => { c.Target = 2; c.TimeLimit = at; c.TwoStarTicks = at; c.ThreeStarTicks = at; });
            lab.Until(r => r.Result != FactoryOutcome.Playing);
            Assert.That(lab.Run.Result, Is.EqualTo(FactoryOutcome.Won));
            Assert.That(lab.Run.Stars, Is.EqualTo(3));
        }

        [Test]
        public void StarsByWinningTick()
        {
            var r = FactoryRules.Default;
            Assert.That(r.StarsFor(r.ThreeStarTicks), Is.EqualTo(3));
            Assert.That(r.StarsFor(r.ThreeStarTicks + 1), Is.EqualTo(2));
            Assert.That(r.StarsFor(r.TwoStarTicks), Is.EqualTo(2));
            Assert.That(r.StarsFor(r.TwoStarTicks + 1), Is.EqualTo(1));
        }

        [Test]
        public void SameCommandsGiveTheSameHashAndCloneContinuesIdentically()
        {
            uint Play(int split)
            {
                var lab = Lab.Chain();
                lab.Steps(split);
                var run = lab.Run.Clone();
                Assert.That(run.StateHash(), Is.EqualTo(lab.Run.StateHash()), "複製は同じハッシュ");
                for (var i = 0; i < 2000 - split; i++) { run.Step(); }
                return run.StateHash();
            }

            Assert.That(Play(0), Is.EqualTo(Play(700)));
            Assert.That(Play(1), Is.EqualTo(Play(1999)));
        }

        /// <summary>整数と Tick だけの規則なので、全工程の通しの最終ハッシュは .NET と Mono で同じ固定値になる（013）。</summary>
        [Test]
        public void ChainRunHashIsFixed()
        {
            var lab = Lab.Chain();
            lab.Until(r => r.Result != FactoryOutcome.Playing, 10_000);
            Assert.That(lab.Run.WonAt, Is.EqualTo(ChainWonAt));
            Assert.That(lab.Run.StateHash(), Is.EqualTo(ChainHash), $"0x{lab.Run.StateHash():X8}");
        }

        private const long ChainWonAt = 1554;
        private const uint ChainHash = 0x4C94F0CF;

        [Test]
        public void CloneIsIndependent()
        {
            var lab = Lab.Chain();
            lab.Steps(500);
            var copy = lab.Run.Clone();
            var hash = copy.StateHash();
            lab.Steps(500);
            Assert.That(lab.Run.Apply(FactoryCommand.Remove(lab.C(0, 0), lab.C(11, 4))).Accepted, Is.True);
            Assert.That(copy.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void HashSeesTurnsAndSplitterSide()
        {
            var a = new Lab();
            a.Place(BuildingKind.Splitter, 5, 5, Dir.Right);
            var b = new Lab();
            b.Place(BuildingKind.Splitter, 5, 5, Dir.Right);
            b.At(5, 5).NextSide = 1;
            Assert.That(a.Run.StateHash(), Is.Not.EqualTo(b.Run.StateHash()));
            b.At(5, 5).NextSide = 0;
            b.At(5, 5).Turn = 0;
            Assert.That(a.Run.StateHash(), Is.Not.EqualTo(b.Run.StateHash()));
        }

        [Test]
        public void DefaultConfigIsValidAndBrokenValuesAreRejected()
        {
            Assert.That(new FactoryConfig().Validate(), Is.Empty);
            void Bad(Action<FactoryConfig> tweak, string word)
            {
                var c = new FactoryConfig();
                tweak(c);
                var e = c.Validate();
                Assert.That(e.Any(m => m.Contains(word, StringComparison.Ordinal)), Is.True, $"{word}：{string.Join(" / ", e)}");
                Assert.Throws<ArgumentException>(() => FactoryRules.Create(c));
            }

            Bad(c => c.MineTicks = 0, nameof(FactoryConfig.MineTicks));
            Bad(c => c.BeltSpeed = FactoryConfig.Spacing + 1, nameof(FactoryConfig.BeltSpeed));
            Bad(c => c.BeltSpeed = 0, nameof(FactoryConfig.BeltSpeed));
            Bad(c => c.InputCap = 1, nameof(FactoryConfig.InputCap));
            Bad(c => c.ThreeStarTicks = c.TwoStarTicks + 1, nameof(FactoryConfig.ThreeStarTicks));
            Bad(c => c.TwoStarTicks = c.TimeLimit + 1, nameof(FactoryConfig.TwoStarTicks));
            Bad(c => c.MeterWindow = 29, nameof(FactoryConfig.MeterWindow));
            Bad(c => c.Target = 0, nameof(FactoryConfig.Target));
            Bad(c => c.MapRows = Array.Empty<string>(), "地図がありません");
            Bad(c => c.MapRows = Rows("iiii", "cccc", "....", "...x"), "文字が不明");
            Bad(c => c.MapRows = Rows("iiii", "cccc", "....", "..."), "幅");
            Bad(c => c.MapRows = Rows("iiii", "....", "....", "...D"), "銅鉱石");
            Bad(c => c.MapRows = Rows("cccc", "....", "....", "...D"), "鉄鉱石");
            Bad(c => c.MapRows = Rows("iiii", "cccc", "....", "...."), "納品口");
            Bad(c => c.MapRows = Rows("iiic", "...D", "...."), "高さ");
            Assert.Throws<ArgumentNullException>(() => FactoryRules.Create(null!));
        }

        private static string[] Rows(params string[] rows) => rows;

        [Test]
        public void FingerprintFollowsRulesAndMap()
        {
            var a = Lab.Rules(Lab.OpenMap);
            var b = Lab.Rules(Lab.OpenMap, c => c.AssembleTicks++);
            var m = (string[])Lab.OpenMap.Clone();
            m[3] = "...#............";
            var d = Lab.Rules(m);
            Assert.That(a.Fingerprint, Is.Not.EqualTo(b.Fingerprint));
            Assert.That(a.Fingerprint, Is.Not.EqualTo(d.Fingerprint));
            Assert.That(Lab.Rules(Lab.OpenMap).Fingerprint, Is.EqualTo(a.Fingerprint));
        }

        [Test]
        public void ConfigCopyIsDeep()
        {
            var c = new FactoryConfig();
            var copy = c.Copy();
            copy.MapRows[0] = "x";
            Assert.That(c.MapRows[0], Is.Not.EqualTo("x"));
        }
    }
}
