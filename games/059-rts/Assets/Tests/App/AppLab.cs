using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>App のテストの補助。</summary>
    internal static class AppLab
    {
        public static GameRules Rules => GameRules.Default;

        public static FlowSettings Flow() => new() { MaxTicksPerFrame = 6, FinishTicks = 10, LogLines = 5, AlertTicks = 160, DragThreshold = 256 };

        /// <summary>操縦役の頭（人間の陣営）。</summary>
        public static CpuSettings PilotBrain() => new();

        public static RtsFlow Make(Func<int, Match>? factory = null, CpuSettings? cpu = null, bool cpuOn = true)
        {
            var flow = new RtsFlow(Rules, cpu ?? new CpuSettings(), 7, Flow()) { MatchFactory = factory, CpuEnabled = cpuOn };
            return flow;
        }

        /// <summary>タイトルから対戦を始める。</summary>
        public static RtsFlow Start(Func<int, Match>? factory = null, bool cpuOn = false)
        {
            var flow = Make(factory, cpuOn: cpuOn);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            return flow;
        }

        /// <summary>全て草地の面（本拠地 2 つ）に、ユニットと建物を置いた試合。</summary>
        public static Func<int, Match> Scene(Action<MatchSetup> fill, GameConfig? config = null) => seed =>
        {
            var lines = new List<string>();
            for (var i = 0; i < 14; i++) { lines.Add(new string('.', 24)); }
            var setup = new MatchSetup { Map = MapData.Parse(lines), StartingWorkers = false, Ore = new[] { 2000, 2000 }, Wood = new[] { 2000, 2000 } };
            setup.Buildings.Add((0, BuildingKind.Base, 1, 1, true));
            setup.Buildings.Add((1, BuildingKind.Base, 20, 10, true));
            fill(setup);
            return Match.Custom(config == null ? Rules : GameRules.From(config), setup, seed);
        };

        public static Vec2i At(int x, int y) => Space.Center(x, y);

        public static void Click(RtsFlow flow, Vec2i p, bool shift = false)
        {
            flow.Enqueue(Intent.Down(p, shift, flow.Version));
            flow.Enqueue(Intent.Up(p, shift, flow.Version));
            flow.FlushIntents();
        }

        public static void Box(RtsFlow flow, Vec2i a, Vec2i b, bool shift = false)
        {
            flow.Enqueue(Intent.Down(a, shift, flow.Version));
            flow.Enqueue(Intent.Up(b, shift, flow.Version));
            flow.FlushIntents();
        }

        public static void Right(RtsFlow flow, Vec2i p)
        {
            flow.Enqueue(Intent.Right(p, flow.Version));
            flow.FlushIntents();
        }

        public static Unit UnitOf(Match m, int side, UnitKind kind, int nth = 0)
        {
            foreach (var u in m.Units)
            {
                if (u.Side == side && u.Kind == kind && nth-- == 0) { return u; }
            }

            throw new InvalidOperationException($"陣営 {side} の {kind} がいない");
        }

        public static Building BuildingOf(Match m, int side, BuildingKind kind)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == side && b.Kind == kind) { return b; }
            }

            throw new InvalidOperationException($"陣営 {side} の {kind} がない");
        }

        /// <summary>CPU どうしの試合を決着まで（または上限まで）進める。</summary>
        public static (Match M, CpuPlayer A, CpuPlayer B, int Rejected) CpuDuel(int seed, int limit, CpuSettings? a = null, CpuSettings? b = null, Action<Match>? each = null)
        {
            var m = Match.Create(Rules, seed);
            var p0 = new CpuPlayer(0, a ?? new CpuSettings(), seed);
            var p1 = new CpuPlayer(1, b ?? new CpuSettings(), seed);
            var rejected = 0;
            while (!m.IsOver && m.Tick < limit)
            {
                foreach (var c in p0.Think(m))
                {
                    var r = m.Issue(0, c);
                    p0.Report(c, r);
                    if (r != Rejection.None) { rejected++; }
                }

                foreach (var c in p1.Think(m))
                {
                    var r = m.Issue(1, c);
                    p1.Report(c, r);
                    if (r != Rejection.None) { rejected++; }
                }

                m.Step();
                each?.Invoke(m);
            }

            return (m, p0, p1, rejected);
        }

        /// <summary>操縦役（人間の陣営、実際の入力の経路）と CPU の試合を、決着の結果の画面まで（または上限まで）進める。</summary>
        public static (RtsFlow Flow, Pilot Pilot) PilotGame(int seed, int limit, CpuSettings? brain = null, CpuSettings? cpu = null)
        {
            var flow = new RtsFlow(Rules, cpu ?? new CpuSettings(), seed, Flow());
            var pilot = new Pilot(brain ?? PilotBrain());
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            for (var t = 0; t < limit && flow.Screen == FlowScreen.Playing; t++)
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            return (flow, pilot);
        }
    }
}
