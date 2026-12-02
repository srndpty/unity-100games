using System;
using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具と、通しの方針・不変条件の検査。</summary>
    internal static class Lab
    {
        /// <summary>既定の地図の駅（○ 3・△ 2・□ 1）。</summary>
        public const int C0 = 0;
        public const int T1 = 1;
        public const int C2 = 2;
        public const int S3 = 3;
        public const int T4 = 4;
        public const int C5 = 5;

        /// <summary>
        /// 方針「3 本」：上の横線 ○△○□、下の横線 ○△□、左の縦線 ○○。全ての形を結び、列車が 3 本。
        /// </summary>
        public static readonly int[][] ThreeLines =
        {
            new[] { C0, T1, C2, S3 },
            new[] { C5, T4, S3 },
            new[] { C0, C5 },
        };

        /// <summary>方針「1 本」：全ての駅を 1 本で結ぶ（列車が 1 本）。</summary>
        public static readonly int[][] OneLine =
        {
            new[] { C0, T1, C2, S3, T4, C5 },
        };

        public static MetroRules Rules(Action<MetroConfig>? tweak = null)
        {
            var c = new MetroConfig();
            tweak?.Invoke(c);
            return MetroRules.Create(c);
        }

        /// <summary>乗客が出ない場面（乗客は <see cref="MetroRun.PlaceRider"/> で置く）。</summary>
        public static MetroRun Quiet(MetroRules? rules = null, int seed = 7)
        {
            var run = new MetroRun(rules ?? MetroRules.Default, seed);
            run.HoldSpawns(long.MaxValue);
            return run;
        }

        public static void Ok(Outcome o, string what = "")
        {
            Assert.That(o.Accepted, Is.True, $"{what}：{o}");
        }

        /// <summary>駅の列で路線を作る（新設と延長）。</summary>
        public static void Build(MetroRun run, IReadOnlyList<int> stops)
        {
            Ok(run.Apply(MetroCommand.Open(stops[0], stops[1])), "新設");
            var slot = run.Lines.Last(l => l != null && l.Stops[0] == stops[0] && l.Stops[1] == stops[1] && l.Stops.Count == 2)!.Slot;
            for (var i = 2; i < stops.Count; i++) { Ok(run.Apply(MetroCommand.Extend(slot, stops[i - 1], stops[i])), "延長"); }
        }

        public static void Build(MetroRun run, int[][] plan)
        {
            foreach (var stops in plan) { Build(run, stops); }
        }

        /// <summary>不変条件を確かめながら Tick を進める。</summary>
        public static void Ticks(MetroRun run, int ticks)
        {
            for (var i = 0; i < ticks && run.Tick(); i++) { Clean(run); }
        }

        /// <summary>条件が成り立つまで進める（上限を超えたら失敗）。</summary>
        public static void Until(MetroRun run, Func<MetroRun, bool> done, int max = 20_000)
        {
            for (var i = 0; i < max; i++)
            {
                if (done(run)) { return; }
                Assert.That(run.Tick(), Is.True, "試合が先に終わった");
                Clean(run);
            }

            Assert.Fail($"{max} Tick で条件が成り立たなかった");
        }

        public static void Clean(MetroRun run)
        {
            var v = run.Violations();
            Assert.That(v, Is.Empty, $"Tick {run.Ticks}：{string.Join(" / ", v)}");
        }

        /// <summary>決着するまで進める（上限で打ち切って失敗）。</summary>
        public static void ToEnd(MetroRun run, long maxTicks = 200_000, bool check = false)
        {
            while (run.Tick())
            {
                if (check) { Clean(run); }
                if (run.Ticks > maxTicks) { Assert.Fail($"{maxTicks} Tick で決着しなかった"); }
            }
        }

        public static int Riding(MetroRun run) => run.Lines.Where(l => l != null).Sum(l => l!.Train.Riders.Count);

        /// <summary>経路表の参照実装：有効な路線の隣り合う駅を辺にした Floyd–Warshall で、各駅から形までの停車数を求める。</summary>
        public static int[,] Reference(MetroRun run)
        {
            var n = run.Rules.StationCount;
            const int Inf = int.MaxValue / 4;
            var d = new int[n, n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++) { d[i, j] = i == j ? 0 : Inf; }
            }

            foreach (var line in run.Lines)
            {
                if (line == null || line.Retiring) { continue; }
                for (var i = 0; i + 1 < line.Stops.Count; i++)
                {
                    d[line.Stops[i], line.Stops[i + 1]] = 1;
                    d[line.Stops[i + 1], line.Stops[i]] = 1;
                }
            }

            for (var k = 0; k < n; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        if (d[i, k] + d[k, j] < d[i, j]) { d[i, j] = d[i, k] + d[k, j]; }
                    }
                }
            }

            var result = new int[MetroConfig.Shapes, n];
            for (var shape = 0; shape < MetroConfig.Shapes; shape++)
            {
                for (var s = 0; s < n; s++)
                {
                    var best = Inf;
                    for (var t = 0; t < n; t++)
                    {
                        if ((int)run.Rules.ShapeOf(t) == shape && d[s, t] < best) { best = d[s, t]; }
                    }

                    result[shape, s] = best >= Inf ? RouteTable.Unreachable : best;
                }
            }

            return result;
        }

        public static void MatchesReference(MetroRun run, string what)
        {
            var r = Reference(run);
            for (var shape = 0; shape < MetroConfig.Shapes; shape++)
            {
                for (var s = 0; s < run.Rules.StationCount; s++)
                {
                    Assert.That(run.Routes.Distance((StationShape)shape, s), Is.EqualTo(r[shape, s]), $"{what}：形 {(StationShape)shape} 駅 {s}");
                }
            }
        }

        /// <summary>乱数の編集の命令（受け付けられるとは限らない）。</summary>
        public static MetroCommand RandomCommand(RandomSeries rng, MetroRun run)
        {
            var n = run.Rules.StationCount;
            var kind = rng.Next(10);
            var slot = rng.Next(MetroConfig.MaxLines);
            var line = run.Lines[slot];
            if (kind < 3 || line == null) { return MetroCommand.Open(rng.Next(n), rng.Next(n)); }
            if (kind < 7) { return MetroCommand.Extend(slot, rng.Next(2) == 0 ? line.First : line.Last, rng.Next(n)); }
            if (kind < 9) { return MetroCommand.Trim(slot, rng.Next(2) == 0 ? line.First : line.Last); }
            return MetroCommand.Remove(slot);
        }

        /// <summary>方針ごとの通し：始める前に路線を作り（一時停止中の編集と同じ）、混雑で終わるまで進めた結果。</summary>
        public static (int Delivered, long Ticks) Play(int[][] plan, int seed, MetroRules? rules = null)
        {
            var run = new MetroRun(rules ?? MetroRules.Default, seed);
            Build(run, plan);
            ToEnd(run);
            return (run.Delivered, run.Ticks);
        }
    }
}
