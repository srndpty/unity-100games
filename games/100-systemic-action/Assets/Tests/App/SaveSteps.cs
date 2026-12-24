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

        /// <summary>ファイルに書く解法の番号。製品の対応表を使わずに書く。</summary>
        public const int Bridge = 1;
        public const int Plank = 2;
        public const int Both = 3;

        public static ShrineFlow NewFlow(ISaveStore store)
        {
            var flow = new ShrineFlow(new SystemicConfig(), new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        public static string Saved(int clears, int mask) => SaveCodec.Encode(new SystemicConfig(), clears, mask);

        public static (int Clears, int Mask) Stored(string? content)
        {
            Assert.That(
                SaveCodec.TryDecode(content, new SystemicConfig(), out var clears, out var mask, out var reason),
                Is.True, reason);
            return (clears, mask);
        }

        /// <summary>画面に出る累計。解法は種類の数。</summary>
        public static (int Clears, int Solutions) Shown(ShrineFlow flow) => (flow.Clears, flow.Solutions);

        /// <summary>始めてから指定の足場でクリアする。例外が出たら返す（観測した側の続きは行う）。</summary>
        public static Exception? Clear(ShrineFlow flow, CrossingRoute route)
        {
            Begin(flow);
            Prepare(flow, route);
            return Catch(flow.ReachAltar);
        }

        /// <summary>タイトルか結果画面の先頭の項目から遊び始める。</summary>
        public static void Begin(ShrineFlow flow)
        {
            Rest(flow);
            while (flow.Cursor != 0) { Tap(flow, FlowKey.Up); }
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>仕掛けをそろえ、指定の足場で対岸へ着く。</summary>
        public static void Prepare(ShrineFlow flow, CrossingRoute route)
        {
            ReadyAltar(flow);
            flow.ObserveCrossingSupport(route);
            flow.ObserveCrossingBank(east: true);
        }

        public static void ReadyAltar(ShrineFlow flow)
        {
            flow.SelectEffect(Effect.Electric);
            flow.ApplyEffect(Shrine.MetalBox);
            flow.ApplyEffect(Shrine.Contact);
            flow.SelectEffect(Effect.Water);
            flow.ApplyEffect(Shrine.Plank);
            Assert.That(flow.Session.AltarReady, Is.True);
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

        public static void Tap(ShrineFlow flow, FlowKey key)
        {
            var time = Now(flow);
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        public static double Now(ShrineFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        public static int IndexOf(ShrineFlow flow, string label)
        {
            var index = Array.IndexOf(flow.CurrentItems, label);
            Assert.That(
                index, Is.GreaterThanOrEqualTo(0),
                $"{flow.Screen} に「{label}」がない：{string.Join("／", flow.CurrentItems)}");
            return index;
        }

        public static void MoveTo(ShrineFlow flow, string label)
        {
            var index = IndexOf(flow, label);
            for (var i = 0; flow.Cursor != index; i++)
            {
                Assert.That(i, Is.LessThan(10), "カーソルが届かない");
                Tap(flow, FlowKey.Down);
            }
        }

        /// <summary>手を休めてから、キーで項目を選んで決定する。</summary>
        public static void Choose(ShrineFlow flow, string label)
        {
            Rest(flow);
            MoveTo(flow, label);
            Tap(flow, FlowKey.Confirm);
        }

        /// <summary>連打とみなされない長さだけ待つ。</summary>
        public static void Rest(ShrineFlow flow)
        {
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        public static FlowEvent[] SaveEvents(ShrineFlow flow) =>
            flow.TakeEvents().Where(e => e is FlowEvent.Saved or FlowEvent.SaveFailed).ToArray();

        public static bool Says(ShrineFlow flow, string text) =>
            flow.Notice != null && flow.Notice.Contains(text, StringComparison.Ordinal);
    }

    /// <summary>呼ばれた回数を数え、指定した間は例外を投げる保存先。</summary>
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

    /// <summary>進行の記録。保存の結末が違っても同じになることと、移行前のコードの値と同じことを確かめる。</summary>
    internal static class RunTrace
    {
        /// <summary>同じ時刻に同じ入力と観測を送り、フレームごとの Tick・画面・世界・経路・反応・ゴールを並べる。</summary>
        public static string[] Of(ShrineFlow flow, out int errors)
        {
            var lines = new List<string>();
            var failed = 0;
            void Do(Action action)
            {
                if (SaveSteps.Catch(action) != null) { failed++; }
            }

            flow.Key(0.01, FlowKey.Confirm, true, 1);
            flow.Key(0.02, FlowKey.Confirm, false, 1);
            for (var frame = 1; frame <= 400; frame++)
            {
                var now = frame * 0.0173;
                if (frame == 20) { flow.QueueCast(now, Shrine.Torch, Effect.Fire); }
                if (frame == 21) { flow.QueueCast(now, Shrine.Torch, Effect.Wind); }
                if (frame == 30) { flow.QueueCast(now, Shrine.MetalBox, Effect.Electric); }
                if (frame == 40) { flow.QueueCast(now, -1, Effect.Wind); }
                if (frame == 50) { flow.FocusLost(); }
                if (frame == 60) { flow.Key(now, FlowKey.Back, true, 2); }
                if (frame == 61) { flow.Key(now, FlowKey.Back, false, 2); }
                if (frame == 70) { flow.QueueCast(now, Shrine.Contact, Effect.Electric); }
                if (frame == 80) { flow.QueueCast(now, Shrine.Plank, Effect.Water); }
                if (frame == 90) { flow.ObserveCrossingSupport(CrossingRoute.Bridge); }
                if (frame == 100) { flow.ObserveCrossingBank(east: false); }
                if (frame == 110) { flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank); }
                if (frame == 120) { flow.ObserveCrossingBank(east: true); }
                if (frame >= 300) { Do(flow.ReachAltar); }
                Do(() => flow.Advance(now));
                var goals = flow.TakeEvents().Count(e => e == FlowEvent.Goal);
                var impacts = string.Join(",", flow.TakeImpacts().Select(i => $"{i.Target}/{i.Source}/{(int)i.Effect}/{(int)i.Change}/{i.Depth}"));
                lines.Add($"{flow.Tick} {flow.Screen} {flow.Session.World.Hash()} {flow.Route} {goals} " +
                    $"[{impacts}] [{string.Join(",", flow.TakeFreeCasts())}] {flow.LastEffectFeedback} {flow.Selected}");
            }

            errors = failed;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            return lines.ToArray();
        }

        /// <summary>実行ごとに変わらない要約（FNV-1a）。</summary>
        public static uint Digest(IEnumerable<string> lines)
        {
            var hash = 2166136261u;
            foreach (var letter in string.Join("\n", lines)) { hash = unchecked((hash ^ letter) * 16777619u); }
            return hash;
        }
    }
}
