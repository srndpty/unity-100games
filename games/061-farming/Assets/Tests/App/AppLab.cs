using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    internal static class AppLab
    {
        public static FarmFlow NewFlow(int seed = 7, FarmConfig? config = null, ISaveStore? store = null) =>
            new(config ?? new FarmConfig(), store ?? new MemorySaveStore(), seed);

        /// <summary>操縦役で結果の画面まで進める（Tick の上限つき）。</summary>
        public static FarmState RunToResult(FarmFlow flow, Autopilot? pilot = null, int maxTicks = 200_000)
        {
            pilot ??= new Autopilot();
            for (int t = 0; t < maxTicks; t++)
            {
                if (flow.Screen == FlowScreen.Result) { return flow.State!; }
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            throw new InvalidOperationException($"結果に届かない（{flow.Screen}、{flow.State?.Day} 日目）");
        }

        /// <summary>条件が成り立つまで操縦役で進める。</summary>
        public static void RunUntil(FarmFlow flow, Func<FarmFlow, bool> done, Autopilot? pilot = null, int maxTicks = 200_000)
        {
            pilot ??= new Autopilot();
            for (int t = 0; t < maxTicks; t++)
            {
                if (done(flow)) { return; }
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            throw new InvalidOperationException($"条件に届かない（{flow.Screen}）");
        }

        public static void Tap(FarmFlow flow, InputButton button)
        {
            flow.Press(button);
            flow.Release(button);
            flow.StepTicks(1);
        }

        /// <summary>キーを押したまま・離して人物を (x, y) まで歩かせ、dir を向かせる。</summary>
        public static void GoFace(FarmFlow flow, int x, int y, Dir dir)
        {
            InputButton? held = null;
            void Hold(InputButton? b)
            {
                if (held == b) { return; }
                if (held != null) { flow.Release(held.Value); }
                if (b != null) { flow.Press(b.Value); }
                held = b;
            }

            for (int guard = 0; guard < 5000; guard++)
            {
                var f = flow.State!.Farmer;
                if (f.StepLeft > 1) { }
                else if (f.StepLeft == 1) { Hold(f.X == x && f.Y == y ? null : Button(Next(f.X, f.Y, x, y))); }
                else if (f.X == x && f.Y == y)
                {
                    if (held != null) { Hold(null); }
                    else if (f.Facing == dir) { flow.StepTicks(0); return; }
                    else { Hold(Button(dir)); }
                }
                else { Hold(Button(Next(f.X, f.Y, x, y))); }

                flow.StepTicks(1);
            }

            throw new InvalidOperationException($"({x}, {y}) に着かない");
        }

        public static InputButton Button(Dir d) => d switch
        {
            Dir.Up => InputButton.Up,
            Dir.Right => InputButton.Right,
            Dir.Down => InputButton.Down,
            _ => InputButton.Left,
        };

        /// <summary>行き先から BFS して、今の位置から距離が減る方向。</summary>
        public static Dir Next(int fx, int fy, int tx, int ty)
        {
            var dist = new int[FarmMap.Width * FarmMap.Height];
            for (int i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var q = new System.Collections.Generic.Queue<(int x, int y)>();
            dist[FarmMap.Index(tx, ty)] = 0;
            q.Enqueue((tx, ty));
            while (q.Count > 0)
            {
                var (x, y) = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + FarmMap.Dx((Dir)d), ny = y + FarmMap.Dy((Dir)d);
                    if (!FarmMap.Walkable(nx, ny) || dist[FarmMap.Index(nx, ny)] >= 0) { continue; }
                    dist[FarmMap.Index(nx, ny)] = dist[FarmMap.Index(x, y)] + 1;
                    q.Enqueue((nx, ny));
                }
            }

            int here = dist[FarmMap.Index(fx, fy)];
            for (int d = 0; d < 4; d++)
            {
                int nx = fx + FarmMap.Dx((Dir)d), ny = fy + FarmMap.Dy((Dir)d);
                if (FarmMap.Walkable(nx, ny) && dist[FarmMap.Index(nx, ny)] == here - 1) { return (Dir)d; }
            }

            throw new InvalidOperationException("道がない");
        }

        public static void OpenShop(FarmFlow flow)
        {
            GoFace(flow, 16, 3, Dir.Right);
            Tap(flow, InputButton.Use);
        }

        public static void Sleep(FarmFlow flow)
        {
            GoFace(flow, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            Tap(flow, InputButton.Use);
        }

        /// <summary>「はじめから」で出た確認に「はい」と答えて始める。</summary>
        public static void StartOver(FarmFlow flow)
        {
            StartFarm(flow);
            Assert.That((flow.Screen, flow.Confirming, flow.MenuCursor), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.StartNew, FarmFlow.ConfirmNo)));
            AnswerYes(flow);
        }

        public static void AnswerYes(FarmFlow flow)
        {
            Tap(flow, InputButton.Down);
            Tap(flow, InputButton.Confirm);
        }

        public static void StartFarm(FarmFlow flow)
        {
            while (flow.MenuCursor != FarmFlow.TitleStart) { Tap(flow, InputButton.Up); }
            Tap(flow, InputButton.Confirm);
        }
    }
}
