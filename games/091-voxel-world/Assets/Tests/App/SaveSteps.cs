using System;
using System.Collections.Generic;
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

        public const string PauseTitle = Texts.LeaveWithoutSaving;

        public static VoxelFlow NewFlow(ISaveStore store, int seed = 42)
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        public static string Encode(VoxelRun run) => SaveCodec.Encode(run, new VoxelConfig());

        /// <summary>新しい世界のセーブ。</summary>
        public static string World(int seed) => Encode(new VoxelRun(new VoxelConfig(), seed));

        /// <summary>足元の 1 種だけを掘れば全ての目標がそろう世界。空の一番上から <paramref name="edits"/> 個を石で埋めておく。</summary>
        public static string AlmostDone(int seed = 42, int edits = 0)
        {
            var config = new VoxelConfig();
            var world = TerrainGenerator.Generate(seed);
            Assert.That(TerrainGenerator.TryFindSafeSpawn(world, out var x, out var y, out var z), Is.True);
            var unit = VoxelConfig.UnitsPerBlock;
            var below = (int)world.Get(x / unit, (y / unit) - 1, z / unit);
            var kinds = new bool[BlockTiles.KindCount + 1];
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++) { kinds[kind] = kind != below; }
            var filled = new Dictionary<int, BlockKind>();
            for (var i = 1; i <= edits; i++) { filled[VoxelWorld.BlockCount - i] = BlockKind.Stone; }
            var run = VoxelRun.Restore(
                config, seed, filled, x, y, z, 0, 0, BlockKind.Grass, BlockTiles.KindCount, config.PlaceGoalCount, true, kinds, 100, -1);
            Assert.That(run.Edits.Count, Is.EqualTo(edits));
            return Encode(run);
        }

        public static void Tap(VoxelFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            flow.StepOneTick();
        }

        public static void Wait(VoxelFlow flow, int ticks = VoxelFlow.GuardTicks + 1)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>メニューの項目を、連打とみなされない間を空けて選ぶ。</summary>
        public static void Pick(VoxelFlow flow, string item)
        {
            var index = new List<string>(flow.Items).IndexOf(item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{item}」がない：{string.Join("・", flow.Items)}");
            Wait(flow);
            while (flow.Cursor > index) { Tap(flow, FlowKey.Up); }
            while (flow.Cursor < index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        public static void StartNew(VoxelFlow flow)
        {
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>遊んでいれば一時停止を開いて項目を選ぶ。</summary>
        public static void Pause(VoxelFlow flow, string item)
        {
            if (flow.Screen == FlowScreen.Play)
            {
                Wait(flow);
                Tap(flow, FlowKey.Back);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, item);
        }

        public static void Yes(VoxelFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, flow.Items[1]);
        }

        public static void No(VoxelFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, Texts.Cancel);
        }

        public static void AssertAsking(VoxelFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero, "最初に選ばれているのは「やめる」");
        }

        /// <summary>目標の直前の世界を続きから開き、真下を向く。</summary>
        public static VoxelFlow Continue(ISaveStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            LookDown(flow);
            return flow;
        }

        public static void LookDown(VoxelFlow flow)
        {
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 0, -600);
            flow.StepOneTick();
        }

        /// <summary>最後の 1 種を掘って達成する（結果の画面へ移る前で止まる）。</summary>
        public static void Achieve(VoxelFlow flow)
        {
            Tap(flow, FlowKey.Mine);
            Assert.That(flow.Run!.Goal.All, Is.True);
        }

        public static void ToResult(VoxelFlow flow)
        {
            for (var i = 0; i < flow.Settings.GoalDelayTicks && flow.Screen == FlowScreen.Play; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>目標の直前の世界から達成し、結果の画面まで進める。</summary>
        public static VoxelFlow Finished(ISaveStore store)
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
