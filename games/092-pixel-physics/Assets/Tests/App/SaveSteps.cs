using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う、実際の入力だけの操作と、目標の直前まで進んだ世界。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "別のプログラムが使用中です。";
        public const string Broken = "garbage";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "rubbish";

        public static SandFlow NewFlow(ISaveStore store, int seed = 42)
        {
            var flow = new SandFlow(new SandConfig(), new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        public static string Encode(SandRun run) => SaveCodec.Encode(run, new SandConfig());

        /// <summary>新しい世界のセーブ。</summary>
        public static string World(int seed) => Encode(new SandRun(new SandConfig(), seed));

        /// <summary>水をひと塗りすれば全ての目標がそろう世界。火はなく、水の数は塗るまで変わらない。</summary>
        public static string AlmostDone(int seed = 42)
        {
            var config = new SandConfig();
            var start = new SandRun(config, seed);
            var cells = start.World.CopyCells();
            var missing = config.WaterGoalCount - 1 - start.World.CountOf(Material.Water);
            for (var i = SandWorld.Width * 60; missing > 0; i++)
            {
                if (cells[i] != (byte)Material.Air) { continue; }
                cells[i] = (byte)Material.Water;
                missing--;
            }

            var world = SandWorld.Restore(config, seed, 100, cells, new short[cells.Length], 500, start.InitialWood);
            return Encode(SandRun.Restore(world, start.InitialWood, new GoalState(false, true, true), -1));
        }

        /// <summary>石の壁に挟まれた砂の柱（高さ 41）に、最後の 1 粒が落ちてくる世界。約 10 Tick 後の Step の中で達成する。</summary>
        public static string LastGrain()
        {
            var config = new SandConfig();
            var start = new SandRun(config, 7);
            var cells = new byte[SandWorld.CellCount];
            for (var y = 0; y < 70; y++)
            {
                cells[99 + (SandWorld.Width * y)] = cells[101 + (SandWorld.Width * y)] = (byte)Material.Stone;
                cells[100 + (SandWorld.Width * y)] = (byte)(y < config.SandGoalHeight - 1 || y == 51 ? Material.Sand : Material.Air);
            }

            var world = SandWorld.Restore(config, 7, 100, cells, new short[cells.Length], 0, start.InitialWood);
            return Encode(SandRun.Restore(world, start.InitialWood, new GoalState(true, true, false), -1));
        }

        public static void Press(SandFlow flow, FlowKey key, int source = -1, double after = 0.001)
        {
            var time = flow.TimeOf(flow.Tick) + after;
            flow.Key(time, key, true, source < 0 ? (int)key + 1 : source);
            flow.Key(time, key, false, source < 0 ? (int)key + 1 : source);
        }

        public static void Tap(SandFlow flow, FlowKey key)
        {
            Press(flow, key);
            flow.StepOneTick();
        }

        /// <summary>同じ Tick で押して離す（進めない）。</summary>
        public static void Brush(SandFlow flow, int x, int y, double after = 0.002)
        {
            var time = flow.TimeOf(flow.Tick) + after;
            flow.BrushPointer(time, x, y, 0, true);
            flow.BrushPointer(time, x, y, 0, false);
        }

        public static void Click(SandFlow flow, int version, int item) =>
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, version, item);

        public static void Wait(SandFlow flow, int ticks = SandFlow.GuardTicks + 1)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>メニューの項目を、連打とみなされない間を空けて選ぶ。</summary>
        public static void Pick(SandFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{item}」がない：{string.Join("・", flow.CurrentItems)}");
            Wait(flow);
            while (flow.Cursor > index) { Tap(flow, FlowKey.Up); }
            while (flow.Cursor < index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        public static void StartNew(SandFlow flow)
        {
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>遊んでいれば一時停止を開いて項目を選ぶ。</summary>
        public static void Pause(SandFlow flow, string item)
        {
            if (flow.Screen == FlowScreen.Play)
            {
                Wait(flow);
                Tap(flow, FlowKey.Back);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, item);
        }

        public static void Yes(SandFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, flow.CurrentItems[1]);
        }

        public static void No(SandFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, Texts.Cancel);
        }

        public static void AssertAsking(SandFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero, "最初に選ばれているのは「やめる」");
        }

        /// <summary>目標の直前の世界を続きから開く。</summary>
        public static SandFlow Continue(ISaveStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            return flow;
        }

        /// <summary>1 Tick の間に水を選んで塗り、達成する（結果の画面へ移る前で止まる）。</summary>
        public static void Achieve(SandFlow flow)
        {
            Assert.That(flow.Run!.Goal.All, Is.False);
            Press(flow, FlowKey.Digit2);
            Brush(flow, 20, 135);
            flow.StepOneTick();
            Assert.That(flow.Run!.Goal.All, Is.True);
        }

        public static void ToResult(SandFlow flow)
        {
            for (var i = 0; i < 60 && flow.Screen == FlowScreen.Play; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>目標の直前の世界から達成し、結果の画面まで進める。</summary>
        public static SandFlow Finished(ISaveStore store)
        {
            var flow = Continue(store);
            Achieve(flow);
            ToResult(flow);
            return flow;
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

            /// <summary>次に書けた直後に 1 回だけ行う（保存と読み直しの間の差し替え）。</summary>
            public Action? AfterWrite { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                Reads++;
                if (ThrowOnRead > 0 && --ThrowOnRead == 0) { throw new NotSupportedException("読む"); }
                return Memory.TryRead(out content, out failure);
            }

            public bool TryWrite(string content, out string failure)
            {
                Writes++;
                if (ThrowOnWrite > 0 && --ThrowOnWrite == 0) { throw new NotSupportedException("書く"); }
                if (!Memory.TryWrite(content, out failure)) { return false; }
                var after = AfterWrite;
                AfterWrite = null;
                after?.Invoke();
                return true;
            }

            public bool TryDelete(out string failure)
            {
                Deletes++;
                return Memory.TryDelete(out failure);
            }
        }
    }
}
