using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う、実際の入力だけの操作と、ゴールの直前まで進んだ探索。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "別のプログラムが使用中です。";
        public const string Broken = "garbage";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "rubbish";

        /// <summary>3 問で終わる設定（既定の 5 問と同じ迷路の、始めの 3 問）。</summary>
        public static readonly EchoConfig Rules = new() { StageCount = 3 };

        public static EchoFlow NewFlow(ISaveStore store, int seed = 42, FlowSettings? settings = null)
        {
            var flow = new EchoFlow(Rules, settings ?? new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        public static string Encode(EchoRun run) => SaveCodec.Encode(run, Rules);

        /// <summary>新しい探索のセーブ。</summary>
        public static string Fresh(int seed) => Encode(new EchoRun(Rules, seed));

        /// <summary>第 <paramref name="stage"/> + 1 問のゴールの 1 歩手前。W を 1 Tick 押すとクリアする。</summary>
        public static string AlmostClear(int stage = 0, int seed = 42)
        {
            var maze = Maze.Generate(seed, stage);
            for (var heading = 0; heading < 4; heading++)
            {
                var (dx, dz) = Direction(heading);
                if (maze.IsWall(maze.GoalX - dx, maze.GoalZ - dz)) { continue; }
                var back = (Maze.CellUnits / 2) + (Rules.WalkSpeed / 120);
                return Encode(EchoRun.Restore(
                    Rules, seed, stage, Maze.CenterOf(maze.GoalX) - (dx * back), Maze.CenterOf(maze.GoalZ) - (dz * back),
                    heading * 16384, (stage + 1) * 600, 300, 0, 4, (stage + 1) * 600, false, 0, -1));
            }

            throw new InvalidOperationException("ゴールに入れない");
        }

        /// <summary>全問クリア済みのセーブ。</summary>
        public static string AllCleared()
        {
            Assert.That(SaveCodec.TryDecode(AlmostClear(2), Rules, out var run, out var reason), Is.True, reason);
            run!.Step(new MoveIntent(1, 0, 0, false, false));
            Assert.That(run.Finished, Is.True);
            return Encode(run);
        }

        public static (int X, int Z) Direction(int heading) => heading switch { 0 => (0, 1), 1 => (1, 0), 2 => (0, -1), _ => (-1, 0) };

        public static void Press(EchoFlow flow, FlowKey key, double after = 0.001)
        {
            var time = flow.TimeOf(flow.Tick) + after;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
        }

        public static void Tap(EchoFlow flow, FlowKey key)
        {
            Press(flow, key);
            flow.StepOneTick();
        }

        public static void Click(EchoFlow flow, int version, int item) =>
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, version, item);

        public static void Wait(EchoFlow flow, int ticks = EchoFlow.GuardTicks + 1)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>メニューの項目を、連打とみなされない間を空けて選ぶ。</summary>
        public static void Pick(EchoFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{item}」がない：{string.Join("・", flow.CurrentItems)}");
            Wait(flow);
            while (flow.Cursor > index) { Tap(flow, FlowKey.Up); }
            while (flow.Cursor < index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        public static void StartNew(EchoFlow flow)
        {
            Pick(flow, Texts.NewRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>遊んでいれば一時停止を開いて項目を選ぶ。</summary>
        public static void Pause(EchoFlow flow, string item)
        {
            if (flow.Screen == FlowScreen.Play)
            {
                Wait(flow);
                Tap(flow, FlowKey.Back);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, item);
        }

        public static void Yes(EchoFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, flow.CurrentItems[1]);
        }

        public static void No(EchoFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, Texts.Cancel);
        }

        public static void AssertAsking(EchoFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero, "最初に選ばれているのは「やめる」");
        }

        public static EchoFlow Continue(ISaveStore store, FlowSettings? settings = null)
        {
            var flow = NewFlow(store, settings: settings);
            Pick(flow, Texts.Continue);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            return flow;
        }

        /// <summary>ゴールの 1 歩手前から、クリアする Tick だけを進める（クリアの画面へ移る前で止まる）。</summary>
        public static void StepIntoTheGoal(EchoFlow flow)
        {
            var stage = flow.Run!.Stage;
            Hold(flow, FlowKey.Up, true);
            try
            {
                flow.StepOneTick();
            }
            finally
            {
                Hold(flow, FlowKey.Up, false);
            }

            Assert.That(flow.Run!.Stage, Is.EqualTo(stage + 1));
        }

        public static void Hold(EchoFlow flow, FlowKey key, bool down, double after = 0.001) =>
            flow.Key(flow.TimeOf(flow.Tick) + after, key, down, 90 + (int)key);

        /// <summary>クリアの待ちを終えて、クリアか結果の画面まで進める。</summary>
        public static void ToClearScreen(EchoFlow flow)
        {
            for (var i = 0; i < 60 && flow.Screen == FlowScreen.Play; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(flow.Run!.Finished ? FlowScreen.Result : FlowScreen.StageClear));
        }

        /// <summary>今の問を、最短の道を歩いて解く。迷路の形は見るが、進めるのは視点と W だけ。</summary>
        public static void SolveStage(EchoFlow flow, Action? step = null) => Walk(flow, step, intoTheGoal: true);

        /// <summary>W を 1 Tick 押せばクリアする所まで歩く。</summary>
        public static void WalkBeforeTheGoal(EchoFlow flow) => Walk(flow, null, intoTheGoal: false);

        private static void Walk(EchoFlow flow, Action? step, bool intoTheGoal)
        {
            step ??= flow.StepOneTick;
            var run = flow.Run!;
            var stage = run.Stage;
            var guard = 0;
            while (run.Stage == stage)
            {
                var (x, z) = (Maze.CellOf(run.PlayerX), Maze.CellOf(run.PlayerZ));
                var heading = NextHeading(run.Maze, x, z);
                var (dx, dz) = Direction(heading);
                var (targetX, targetZ) = (Maze.CenterOf(x + dx), Maze.CenterOf(z + dz));
                while (run.Stage == stage && ((targetX - run.PlayerX) * dx) + ((targetZ - run.PlayerZ) * dz) > Rules.WalkSpeed / 120)
                {
                    Assert.That(++guard, Is.LessThan(20000), $"解けない：シード {run.Seed} の第 {stage + 1} 問、{run.PlayerX},{run.PlayerZ}");
                    if (!intoTheGoal)
                    {
                        var ahead = run.Clone();
                        ahead.Step(new MoveIntent(1, 0, 0, false, false));
                        if (ahead.JustClearedStage) { return; }
                    }

                    flow.Look(flow.TimeOf(flow.Tick) + 0.001, (heading * 16384) - run.Yaw);
                    Hold(flow, FlowKey.Up, true);
                    step();
                    Hold(flow, FlowKey.Up, false);
                }
            }
        }

        private static int NextHeading(Maze maze, int x, int z)
        {
            var distance = new Dictionary<(int, int), int> { [(maze.GoalX, maze.GoalZ)] = 0 };
            var queue = new Queue<(int X, int Z)>();
            queue.Enqueue((maze.GoalX, maze.GoalZ));
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                for (var heading = 0; heading < 4; heading++)
                {
                    var (dx, dz) = Direction(heading);
                    var next = (cell.X + dx, cell.Z + dz);
                    if (maze.IsWall(next.Item1, next.Item2) || distance.ContainsKey(next)) { continue; }
                    distance[next] = distance[(cell.X, cell.Z)] + 1;
                    queue.Enqueue(next);
                }
            }

            for (var heading = 0; heading < 4; heading++)
            {
                var (dx, dz) = Direction(heading);
                if (distance.TryGetValue((x + dx, z + dz), out var d) && d < distance[(x, z)]) { return heading; }
            }

            throw new InvalidOperationException("道がない");
        }

        /// <summary>読み書きの回数を数え、決めた回の呼び出しで例外を投げる保存先。</summary>
        public sealed class ProbeStore : ISaveStore
        {
            public ProbeStore(string? content = null) => Memory = new MemorySaveStore { Content = content };

            public MemorySaveStore Memory { get; }

            public int Reads { get; private set; }

            public int Writes { get; private set; }

            public int Deletes { get; private set; }

            /// <summary>あと何回目の呼び出しで投げるか（0 なら投げない）。</summary>
            public int ThrowOnRead { get; set; }

            public int ThrowOnWrite { get; set; }

            /// <summary>書くたびに投げる。</summary>
            public bool ThrowEveryWrite { get; set; }

            /// <summary>書く直前に 1 回だけ呼ぶ。</summary>
            public Action? BeforeWrite { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                Reads++;
                if (ThrowOnRead > 0 && --ThrowOnRead == 0) { throw new NotSupportedException("読む"); }
                return Memory.TryRead(out content, out failure);
            }

            public bool TryWrite(string content, out string failure)
            {
                Writes++;
                var before = BeforeWrite;
                BeforeWrite = null;
                before?.Invoke();
                if (ThrowEveryWrite || (ThrowOnWrite > 0 && --ThrowOnWrite == 0)) { throw new NotSupportedException($"書く {Writes}"); }
                return Memory.TryWrite(content, out failure);
            }

            public bool TryDelete(out string failure)
            {
                Deletes++;
                return Memory.TryDelete(out failure);
            }
        }
    }
}
