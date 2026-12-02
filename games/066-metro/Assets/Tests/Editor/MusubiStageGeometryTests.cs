#nullable enable
using System.Linq;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Unity.EditorTests
{
    /// <summary>
    /// 路線の描画位置（<see cref="MusubiStage.OffsetPoint"/>）の性質。PlayMode の照合は描画が OffsetPoint と一致するかを見るだけなので、
    /// OffsetPoint 自体の誤り（逆順の 2 本が重なる）を見逃す。ここでは駅の座標から独立に求めた向きで、同じ区間の路線が離れて描かれることを確かめる。
    /// </summary>
    public sealed class MusubiStageGeometryTests
    {
        private const int A = 0;
        private const int B = 5;
        private const int C = 4;

        [Test]
        public void ReversedLinesOnSameSegmentAreDrawnApart()
        {
            // 赤 A→B・黄 B→A・青 A→B が同じ区間を通る
            var run = Run(MetroCommand.Open(A, B, 0), MetroCommand.Open(B, A, 2), MetroCommand.Open(A, B, 1));
            AssertApart(run, A, B, 0, 1, 2);
        }

        [Test]
        public void SameDirectionLinesOnSameSegmentAreDrawnApart()
        {
            var run = Run(MetroCommand.Open(A, B, 0), MetroCommand.Open(A, B, 2));
            AssertApart(run, A, B, 0, 2);
        }

        [Test]
        public void ReversingStopOrderKeepsEachColorOnItsSide([Values(0, 2)] int slot)
        {
            // A→B→C と C→B→A は同じ路線の形なので、描く折れ線も（向きを逆にたどれば）同じ。B は番号の並びが折り返す駅
            var forward = Run(MetroCommand.Open(A, B, slot), MetroCommand.Extend(slot, B, C)).Lines[slot]!;
            var backward = Run(MetroCommand.Open(C, B, slot), MetroCommand.Extend(slot, B, A)).Lines[slot]!;
            var f = new Vector3[2 * MetroConfig.MaxStations];
            var b = new Vector3[2 * MetroConfig.MaxStations];
            var count = MusubiStage.LinePoints(MetroRules.Default, forward, f);
            Assert.That(MusubiStage.LinePoints(MetroRules.Default, backward, b), Is.EqualTo(count));
            Assert.That(count, Is.EqualTo(4), "折り返す駅 B では隣の側へ渡る 2 点");
            for (var i = 0; i < count; i++) { Assert.That((f[i] - b[count - 1 - i]).magnitude, Is.LessThan(1e-4f), $"点 {i}"); }
        }

        [Test]
        public void EverySegmentOfALineRunsAtItsColorSide([Values(0, 2)] int slot, [Values(0, 1)] int shape)
        {
            // 番号が単調な路線と、番号の並びが折り返す路線（1 → 0 → 5 → 4 → 3 → 2：駅 0 と 5 でずれの側が入れ替わる）
            var stops = shape == 0 ? new[] { 0, 1, 2, 3, 4, 5 } : new[] { 1, 0, 5, 4, 3, 2 };
            var commands = new MetroCommand[stops.Length - 1];
            commands[0] = MetroCommand.Open(stops[0], stops[1], slot);
            for (var i = 2; i < stops.Length; i++) { commands[i - 1] = MetroCommand.Extend(slot, stops[i - 1], stops[i]); }
            var run = Run(commands);
            var line = run.Lines[slot]!;
            var points = new Vector3[2 * MetroConfig.MaxStations];
            var count = MusubiStage.LinePoints(run.Rules, line, points);
            var expected = (slot - 1) * MusubiStage.LineGap;
            for (var i = 0; i + 1 < stops.Length; i++)
            {
                // 区間の中ほどを色の側へ LineGap だけずらした点が、描いた折れ線の上にある
                var lo = Mathf.Min(stops[i], stops[i + 1]);
                var hi = Mathf.Max(stops[i], stops[i + 1]);
                var p = (Vector2)MusubiLayout.ToWorld(run.Rules.Position(lo));
                var q = (Vector2)MusubiLayout.ToWorld(run.Rules.Position(hi));
                var u = (q - p).normalized;
                var target = ((p + q) / 2f) + (new Vector2(-u.y, u.x) * expected);
                var nearest = float.MaxValue;
                for (var j = 0; j + 1 < count; j++) { nearest = Mathf.Min(nearest, DistanceToSegment(target, points[j], points[j + 1])); }
                Assert.That(nearest, Is.LessThan(0.01f), $"区間 {stops[i]}–{stops[i + 1]}");
            }
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + (ab * t))).magnitude;
        }

        private static MetroRun Run(params MetroCommand[] commands)
        {
            var run = new MetroRun(MetroRules.Default, 1);
            foreach (var c in commands) { Assert.That(run.Apply(c).Accepted, Is.True, c.ToString()); }
            return run;
        }

        /// <summary>同じ区間 a–b を通る路線どうしの描画の中点が、区間の法線の向きに LineGap の 0.9 倍以上離れている。</summary>
        private static void AssertApart(MetroRun run, int a, int b, params int[] slots)
        {
            var offsets = slots.Select(k =>
            {
                var line = run.Lines[k]!;
                var i = Mathf.Min(line.Stops.ToList().IndexOf(a), line.Stops.ToList().IndexOf(b));
                return SignedOffset(run, line, i);
            }).ToArray();
            for (var x = 0; x < offsets.Length; x++)
            {
                for (var y = x + 1; y < offsets.Length; y++)
                {
                    Assert.That(Mathf.Abs(offsets[x] - offsets[y]), Is.GreaterThan(0.9f * MusubiStage.LineGap), $"路線 {slots[x]}（{offsets[x]}）と路線 {slots[y]}（{offsets[y]}）");
                }
            }
        }

        /// <summary>
        /// 路線の i 番目の区間の描画の中点が、駅どうしを結ぶ線からどれだけ離れているか。向きはテストの側で、番号の小さい駅から大きい駅への左手を正とする。
        /// </summary>
        private static float SignedOffset(MetroRun run, MetroLine line, int i)
        {
            var mid = (MusubiStage.OffsetPoint(run.Rules, line, i) + MusubiStage.OffsetPoint(run.Rules, line, i + 1)) / 2f;
            var lo = Mathf.Min(line.Stops[i], line.Stops[i + 1]);
            var hi = Mathf.Max(line.Stops[i], line.Stops[i + 1]);
            var p = MusubiLayout.ToWorld(run.Rules.Position(lo));
            var q = MusubiLayout.ToWorld(run.Rules.Position(hi));
            var u = ((Vector2)(q - p)).normalized;
            var left = new Vector2(-u.y, u.x);
            return Vector2.Dot((Vector2)(mid - p), left);
        }
    }
}
