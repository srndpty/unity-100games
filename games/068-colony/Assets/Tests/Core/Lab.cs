using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具と、不変条件の検査。座標は (x, y)、y は上が正。</summary>
    internal sealed class Lab
    {
        /// <summary>
        /// 小さな地図（12 × 8）。上の行が y = 7。木 (0,7)(1,7)(0,6)、住民 (2,5)(2,4)(2,3)、肥沃な土 (6..9, 1..2)、岩 (11,7)。
        /// </summary>
        public static readonly string[] SmallMap =
        {
            "TT.........#",
            "T...........",
            "..@.........",
            "..@.........",
            "..@.........",
            "......,,,,..",
            "......,,,,..",
            "............",
        };

        public Lab(Action<ColonyConfig>? tweak = null, int seed = 1, string[]? rows = null)
        {
            Run = new ColonyRun(Rules(tweak, rows), seed);
        }

        public ColonyRun Run { get; }

        public ColonyMap Map => Run.Rules.Map;

        /// <summary>
        /// 場面用の規則：小さな地図、欲求のぶれなし、優先度は全て 0（テストが必要な住民にだけ付ける）。
        /// </summary>
        public static ColonyRules Rules(Action<ColonyConfig>? tweak = null, string[]? rows = null)
        {
            var c = new ColonyConfig
            {
                MapRows = rows ?? SmallMap,
                InitialNeedJitter = 0,
                InitialPriorities = new int[ColonyConfig.ColonistCount * Kinds.JobCount],
            };
            tweak?.Invoke(c);
            return ColonyRules.Create(c);
        }

        public int C(int x, int y) => Map.CellOf(x, y);

        public Colonist Col(int id) => Run.ColonistAt(id);

        public void Prio(int colonist, JobKind job, int value)
        {
            var o = Run.Apply(ColonyCommand.Priority(colonist, job, value));
            Assert.That(o.Accepted, Is.True, $"優先度の命令が拒否された：{o}");
        }

        public void Place(StructureKind kind, int x0, int y0, int x1, int y1)
        {
            var o = Run.Apply(ColonyCommand.Place(kind, C(x0, y0), C(x1, y1)));
            Assert.That(o.Accepted, Is.True, $"置く命令が拒否された：{o}");
        }

        public void Place(StructureKind kind, int x, int y) => Place(kind, x, y, x, y);

        /// <summary>1 Tick 進めて不変条件を確かめる。</summary>
        public void Step()
        {
            Run.Step();
            AssertSound();
        }

        public void AssertSound()
        {
            var v = Run.Violations();
            Assert.That(v, Is.Empty, $"Tick {Run.Tick}：" + string.Join(" / ", v));
        }

        /// <summary>条件が成り立つまで進める（上限を超えたら失敗）。毎 Tick 不変条件を確かめる。</summary>
        public void Until(Func<bool> done, int limit, string what)
        {
            for (var i = 0; i < limit; i++)
            {
                if (done()) { return; }
                Step();
            }

            Assert.That(done(), Is.True, $"{limit} Tick で「{what}」にならなかった（Tick {Run.Tick}）");
        }

        public void Steps(int n)
        {
            for (var i = 0; i < n; i++) { Step(); }
        }

        /// <summary>住民の記録の最後の n 件（古い順）。</summary>
        public static List<LogEntry> Last(Colonist c, int n)
        {
            var list = new List<LogEntry>();
            for (var i = Math.Max(0, c.Log.Count - n); i < c.Log.Count; i++) { list.Add(c.Log[i]); }
            return list;
        }

        /// <summary>住民の記録に、条件に合う記録がある。</summary>
        public static bool Logged(Colonist c, bool isEnd, ActionKind action, ReasonKind reason)
        {
            foreach (var e in c.Log)
            {
                if (e.IsEnd == isEnd && e.Action == action && e.Reason == reason) { return true; }
            }

            return false;
        }
    }
}
