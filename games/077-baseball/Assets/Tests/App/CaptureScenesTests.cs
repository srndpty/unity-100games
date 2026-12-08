using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>撮影の試合で全ての場面が起き、操縦役の照合が通り、結果まで着く（撮影台本と同じ手順）。</summary>
    public sealed class CaptureScenesTests
    {
        /// <summary>撮影台本と同じ手順で通し、撮った場面の名前（順に）を返す。</summary>
        public static List<string> Run(int seed, out BallFlow flow, out Pilot pilot)
        {
            flow = new BallFlow(new BallConfig(), new FlowConfig(), seed);
            foreach (var _ in new[] { 0, 1 })
            {
                flow.Enqueue(Intent.Press(InputKey.Confirm, flow.InputVersion));
                flow.Advance(double.NaN);
            }

            pilot = new Pilot(flow);
            var shot = new HashSet<string>();
            var order = new List<string>();
            void Check(BallFlow f)
            {
                var scene = CaptureScenes.Match(f, shot);
                if (scene == null) { return; }
                shot.Add(scene.Name);
                order.Add(scene.Name);
            }

            for (var ticks = 0; flow.Screen == FlowScreen.Playing && ticks < CaptureScenes.MaxTicks; ticks++)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                Check(flow);
                flow.StepTick();
                Check(flow);
            }

            pilot.Finish();
            return order;
        }

        [Test]
        public void CaptureMatchHasEveryScene()
        {
            var order = Run(CaptureScenes.MatchSeed, out var flow, out var pilot);
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(order, Is.EquivalentTo(CaptureScenes.InPlay.Select(s => s.Name)));
        }

        [Test]
        [Explicit("撮影のシードを探す")]
        public void FindSeed()
        {
            for (var seed = 7701; seed < 7800; seed++)
            {
                var order = Run(seed, out var flow, out var pilot);
                var missing = CaptureScenes.InPlay.Select(s => s.Name).Except(order).ToList();
                TestContext.WriteLine($"{seed}: 足りない {string.Join(",", missing)}");
                if (missing.Count == 0 && pilot.Clean && flow.Screen == FlowScreen.Result) { TestContext.WriteLine("見つかった " + seed); }
            }
        }
    }
}
