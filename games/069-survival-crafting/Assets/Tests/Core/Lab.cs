using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テスト用の場面。小さい地図（12 × 8）の座標は y が上。</summary>
    internal static class Lab
    {
        /// <summary>
        /// 枝の茂み (2,5)・草むら (4,5)・小石 (6,5)・木 (8,5)・大岩 (2,3)・実の茂み (4,3)・開始 (5,4)。周りは水。
        /// </summary>
        public static readonly string[] SmallMap =
        {
            "~~~~~~~~~~~~",
            "~..........~",
            "~.b.g.s.T..~",
            "~....@.....~",
            "~.R.e......~",
            "~..........~",
            "~..........~",
            "~~~~~~~~~~~~",
        };

        public static SurvivalConfig Config()
        {
            var c = new SurvivalConfig();
            c.MapRows = (string[])SmallMap.Clone();
            return c;
        }

        public static SurvivalRun Run(int seed = 1) => new(SurvivalRules.Create(Config()), seed);

        public static SurvivalRun Run(SurvivalConfig config, int seed = 1) => new(SurvivalRules.Create(config), seed);

        public static int Cell(SurvivalRun run, int x, int y) => run.Rules.Map.Cell(x, y);

        /// <summary>所持品の中身（枠ごとの品目と数）の写し。</summary>
        public static List<(ItemKind, int)> Slots(SurvivalRun run)
        {
            var list = new List<(ItemKind, int)>();
            for (var i = 0; i < run.Inventory.SlotCount; i++) { list.Add((run.Inventory.ItemAt(i), run.Inventory.CountAt(i))); }
            return list;
        }

        /// <summary>品目が入っている最初の枠（なければ -1）。</summary>
        public static int SlotOf(SurvivalRun run, ItemKind item)
        {
            for (var i = 0; i < run.Inventory.SlotCount; i++)
            {
                if (run.Inventory.ItemAt(i) == item) { return i; }
            }

            return -1;
        }

        /// <summary>拒否が状態を変えないこと：所持品・ハッシュ・保存則が前と同じ。</summary>
        public static void AssertRejectedUnchanged(SurvivalRun run, SurvivalCommand command, Reject reason)
        {
            var slots = Slots(run);
            var hash = run.StateHash();
            var version = run.Inventory.Version;
            var outcome = run.Apply(command);
            Assert.That(outcome, Is.EqualTo(Outcome.Fail(reason)), command.ToString());
            Assert.That(Slots(run), Is.EqualTo(slots));
            Assert.That(run.Inventory.Version, Is.EqualTo(version));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
            Assert.That(run.Violations(), Is.Empty);
        }

        public static void Steps(SurvivalRun run, int n)
        {
            for (var i = 0; i < n; i++) { run.Step(); }
        }
    }
}
