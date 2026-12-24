using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う、実際の入力だけの操作と、見本の機械を組んだセーブ。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "別のプログラムが使用中です。";
        public const string Broken = "garbage";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "rubbish";
        public const string Full = "容量が足りません";

        public static readonly ContraptionConfig Rules = new();

        public static ContraptionFlow NewFlow(ISaveStore store)
        {
            var flow = new ContraptionFlow(Rules, new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        /// <summary>全課題に見本の機械があるセーブ。再開する課題は、最初の未達成。</summary>
        public static string Saved(bool first, bool second, bool third, long runTicks = 600)
        {
            var cleared = new[] { first, second, third };
            return SaveCodec.Encode(
                Rules, new[] { SampleDesigns.For(0), SampleDesigns.For(1), SampleDesigns.For(2) },
                cleared, Math.Max(0, Array.IndexOf(cleared, false)), runTicks);
        }

        /// <summary>始めたばかりの中身。</summary>
        public static string Fresh()
        {
            var machines = new[] { new Machine(), new Machine(), new Machine() };
            foreach (var machine in machines) { machine.Place(4, 2, Part.Core); }
            return SaveCodec.Encode(Rules, machines, new bool[3], 0, 0);
        }

        /// <summary>Flow の公開の値から作った、保存されるはずの中身。達成の演出の待ちの間は、次の未達成の課題から再開する。</summary>
        public static string Encode(ContraptionFlow flow)
        {
            var cleared = Enumerable.Range(0, 3).Select(flow.IsCleared).ToArray();
            var challenge = flow.Challenge;
            if (flow.GoalPending)
            {
                var next = new[] { (challenge + 1) % 3, (challenge + 2) % 3 }.Where(x => !cleared[x]).ToArray();
                if (next.Length > 0) { challenge = next[0]; }
            }

            return SaveCodec.Encode(
                Rules, Enumerable.Range(0, 3).Select(x => Machine.FromBytes(flow.MachineBytes(x))).ToArray(),
                cleared, challenge, flow.TotalRunTicks);
        }

        public static void Press(ContraptionFlow flow, FlowKey key, double after = 0.001)
        {
            var time = flow.TimeOf(flow.Tick) + after;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
        }

        public static void Tap(ContraptionFlow flow, FlowKey key)
        {
            Press(flow, key);
            flow.StepOneTick();
        }

        public static void Hold(ContraptionFlow flow, FlowKey key, bool down) =>
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, key, down, 90 + (int)key);

        public static void Click(ContraptionFlow flow, int item) => flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, item);

        public static void Cell(ContraptionFlow flow, int x, int y, bool erase = false) =>
            flow.CellClick(flow.TimeOf(flow.Tick) + 0.001, x, y, erase);

        public static void Place(ContraptionFlow flow, int x, int y, Part part)
        {
            flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, part);
            Cell(flow, x, y);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(x, y), Is.EqualTo(part));
        }

        public static void Wait(ContraptionFlow flow, int ticks = ContraptionFlow.GuardTicks + 1)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>メニューの項目を、連打とみなされない間を空けて選ぶ。</summary>
        public static void Pick(ContraptionFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{item}」がない：{string.Join("・", flow.CurrentItems)}");
            Wait(flow);
            while (flow.Cursor > index) { Tap(flow, FlowKey.Up); }
            while (flow.Cursor < index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        public static void StartNew(ContraptionFlow flow)
        {
            Pick(flow, Texts.NewRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Wait(flow);
        }

        /// <summary>編集か実行の画面なら一時停止を開いて、項目を選ぶ。</summary>
        public static void Pause(ContraptionFlow flow, string item)
        {
            if (flow.Screen is FlowScreen.Edit or FlowScreen.Run) { Tap(flow, FlowKey.Back); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, item);
        }

        public static void Yes(ContraptionFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, flow.CurrentItems[1]);
        }

        public static void No(ContraptionFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, Texts.Cancel);
        }

        public static void AssertAsking(ContraptionFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero, "最初に選ばれているのは「やめる」");
        }

        public static ContraptionFlow Continue(ISaveStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            return flow;
        }

        /// <summary>今の機械を走らせ、→ を押し続けて、次の 1 Tick で達成するところで止める（→ は押したまま）。</summary>
        public static void RunBeforeGoal(ContraptionFlow flow)
        {
            var probe = new Simulation(Rules, flow.Machine.Clone(), flow.Challenge);
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run), flow.Notice);
            probe.Step(new DriveIntent(0, false));
            var ticks = 0;
            while (!probe.ReachedGoal)
            {
                probe.Step(new DriveIntent(1, false));
                Assert.That(++ticks, Is.LessThan(3000), "ゴールに届かない");
            }

            Hold(flow, FlowKey.Right, true);
            Wait(flow, ticks - 1);
            Assert.That(flow.GoalPending, Is.False);
        }

        /// <summary>達成する Tick だけを進める。</summary>
        public static void StepIntoTheGoal(ContraptionFlow flow)
        {
            try
            {
                flow.StepOneTick();
            }
            finally
            {
                Assert.That(flow.GoalPending, Is.True);
                Hold(flow, FlowKey.Right, false);
            }
        }

        public static void Solve(ContraptionFlow flow)
        {
            RunBeforeGoal(flow);
            StepIntoTheGoal(flow);
        }

        /// <summary>達成の演出の待ちを終える。</summary>
        public static void LeaveGoal(ContraptionFlow flow)
        {
            Wait(flow, 60);
            Assert.That(flow.Screen, Is.EqualTo(flow.AllCleared ? FlowScreen.Result : FlowScreen.Edit));
        }

        /// <summary>最後の課題の保存に失敗した、結果の画面。</summary>
        public static ContraptionFlow FailedResult(ProbeStore store)
        {
            store.Memory.Content = Saved(true, true, false);
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Solve(flow);
            LeaveGoal(flow);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Result, true)));
            return flow;
        }

        public static List<FlowEvent> SaveEvents(ContraptionFlow flow) =>
            flow.TakeEvents().FindAll(x => x is FlowEvent.Saved or FlowEvent.SaveFailed);
    }

    /// <summary>読み書きの回数を数え、決めた回数目に例外を投げるメモリの保存領域。</summary>
    internal sealed class ProbeStore : ISaveStore
    {
        public ProbeStore(string? content = null) => Memory = new MemorySaveStore { Content = content };

        public MemorySaveStore Memory { get; }

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public int Deletes { get; private set; }

        /// <summary>今から数えて何回目の読み込みで投げるか（0 は投げない）。</summary>
        public int ThrowOnRead { get; set; }

        public int ThrowOnWrite { get; set; }

        public bool ThrowEveryWrite { get; set; }

        /// <summary>次の 1 回の書き込みの直前に行うこと。</summary>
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
