using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う操作。項目は番号でなく名前で選ぶ。</summary>
    internal static class SaveSteps
    {
        public const string Retry = "保存を再試行";
        public const string Reread = "記録を読みなおす";
        public const string Remake = "読めない記録をつくりなおす";
        public const string RemakeYes = "つくりなおす";
        public const string Cancel = "やめる";
        public const string ToTitle = "タイトルへ";
        public const string Broken = "壊れた記録";

        public static GripFlow NewFlow(ISaveStore store)
        {
            var flow = new GripFlow(new GripConfig(), new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        public static string Saved(int best, int clears) => SaveCodec.Encode(new GripConfig(), best, clears);

        public static (long Best, int Clears) Stored(string? content)
        {
            Assert.That(
                SaveCodec.TryDecode(content, new GripConfig(), out var best, out var clears, out var reason),
                Is.True, reason);
            return (best, clears);
        }

        public static (long Best, int Clears) Shown(GripFlow flow) => (flow.BestTicks, flow.Clears);

        /// <summary>始めてから指定の Tick 数でクリアする。例外が出たら返す（観測した側の続きは行う）。</summary>
        public static Exception? Clear(GripFlow flow, int ticks) => Finish(flow, Begin(flow) + ((ticks + 0.5) / 60d));

        /// <summary>タイトルか結果画面の先頭の項目から遊び始める。始めた時刻を返す。</summary>
        public static double Begin(GripFlow flow)
        {
            Rest(flow);
            while (flow.Cursor != 0) { Tap(flow, FlowKey.Up); }
            var time = Now(flow);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            return time;
        }

        public static Exception? Finish(GripFlow flow, double at)
        {
            flow.ObserveSwitch(true);
            flow.ObserveSection(0, at);
            flow.ObserveSection(1, at);
            return Catch(() => flow.ObserveSection(2, at));
        }

        public static Exception? Catch(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (NotSupportedException error)
            {
                return error;
            }
        }

        public static void Tap(GripFlow flow, FlowKey key)
        {
            var time = Now(flow);
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        public static double Now(GripFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        public static int IndexOf(GripFlow flow, string label)
        {
            var index = Array.IndexOf(flow.CurrentItems, label);
            Assert.That(
                index, Is.GreaterThanOrEqualTo(0),
                $"{flow.Screen} に「{label}」がない：{string.Join("／", flow.CurrentItems)}");
            return index;
        }

        public static void MoveTo(GripFlow flow, string label)
        {
            var index = IndexOf(flow, label);
            for (var i = 0; flow.Cursor != index; i++)
            {
                Assert.That(i, Is.LessThan(10), "カーソルが届かない");
                Tap(flow, FlowKey.Down);
            }
        }

        /// <summary>手を休めてから、キーで項目を選んで決定する。</summary>
        public static void Choose(GripFlow flow, string label)
        {
            Rest(flow);
            MoveTo(flow, label);
            Tap(flow, FlowKey.Confirm);
        }

        /// <summary>連打とみなされない長さだけ待つ。</summary>
        public static void Rest(GripFlow flow)
        {
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        public static FlowEvent[] SaveEvents(GripFlow flow) =>
            flow.TakeEvents().Where(e => e is FlowEvent.Saved or FlowEvent.SaveFailed).ToArray();

        public static bool Says(GripFlow flow, string text) =>
            flow.Notice != null && flow.Notice.Contains(text, StringComparison.Ordinal);
    }

    /// <summary>呼ばれた回数を数え、決めた回で例外を投げる保存先。</summary>
    internal sealed class ProbeStore : ISaveStore
    {
        public ProbeStore(string? content = null) => Memory = new MemorySaveStore { Content = content };

        public MemorySaveStore Memory { get; }

        public string? Content => Memory.Content;

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public int Deletes { get; private set; }

        public bool ThrowOnRead { get; set; }

        public bool ThrowOnWrite { get; set; }

        public Action? BeforeWrite { get; set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            Reads++;
            if (ThrowOnRead) { throw new NotSupportedException("読む"); }
            return Memory.TryRead(out content, out failure);
        }

        public bool TryWrite(string content, out string failure)
        {
            Writes++;
            BeforeWrite?.Invoke();
            if (ThrowOnWrite) { throw new NotSupportedException("書く"); }
            return Memory.TryWrite(content, out failure);
        }

        public bool TryDelete(out string failure)
        {
            Deletes++;
            return Memory.TryDelete(out failure);
        }
    }
}
