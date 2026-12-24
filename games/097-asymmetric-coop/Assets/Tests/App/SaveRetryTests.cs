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
        public const string Retry = "保存をやり直す";
        public const string Remake = "読めない記録をつくりなおす";
        public const string ToTitle = "タイトルへ";

        public static CoopFlow NewFlow(ISaveStore store)
        {
            var flow = new CoopFlow(new CoopConfig(), new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        public static string Saved(int clears) => SaveCodec.Encode(new CoopConfig(), clears);

        public static int Stored(MemorySaveStore store)
        {
            Assert.That(SaveCodec.TryDecode(store.Content, new CoopConfig(), out var clears, out var reason), Is.True, reason);
            return clears;
        }

        /// <summary>タイトルから仮想相手と 1 回クリアして、結果画面まで進める。</summary>
        public static void Clear(CoopFlow flow)
        {
            if (flow.Screen == FlowScreen.Result) { Choose(flow, ToTitle); }
            MoveTo(flow, Texts.TitleItems[0]);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
        }

        public static void Tap(CoopFlow flow, FlowKey key)
        {
            var time = Now(flow);
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        public static double Now(CoopFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        public static int IndexOf(CoopFlow flow, string label)
        {
            var index = Array.IndexOf(flow.CurrentItems, label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{label}」がない：{string.Join("／", flow.CurrentItems)}");
            return index;
        }

        public static void MoveTo(CoopFlow flow, string label)
        {
            var index = IndexOf(flow, label);
            while (flow.Cursor != index) { Tap(flow, FlowKey.Down); }
        }

        public static void Choose(CoopFlow flow, string label)
        {
            MoveTo(flow, label);
            Tap(flow, FlowKey.Confirm);
        }

        public static List<FlowEvent> SaveEvents(CoopFlow flow) =>
            flow.TakeEvents().Where(e => e == FlowEvent.Saved || e == FlowEvent.SaveFailed).ToList();
    }

    /// <summary>失敗した分も含めて、呼ばれた回数を数える保存領域。</summary>
    internal sealed class CountingStore : ISaveStore
    {
        private readonly ISaveStore _inner;

        public CountingStore(ISaveStore inner) => _inner = inner;

        public int Reads { get; private set; }

        public int WriteCalls { get; private set; }

        public int DeleteCalls { get; private set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            Reads++;
            return _inner.TryRead(out content, out failure);
        }

        public bool TryWrite(string content, out string failure)
        {
            WriteCalls++;
            return _inner.TryWrite(content, out failure);
        }

        public bool TryDelete(out string failure)
        {
            DeleteCalls++;
            return _inner.TryDelete(out failure);
        }

        public void AssertOnlyRead()
        {
            Assert.That(WriteCalls, Is.Zero, "書き込みを試さない");
            Assert.That(DeleteCalls, Is.Zero, "削除を試さない");
        }
    }

    /// <summary>通算記録を失わず、二重にも数えないこと。再試行と知らせ方（F12〜F14）。</summary>
    public sealed class SaveRetryTests
    {
        [Test]
        public void ClearAddsOneToTheStoredCount()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9) };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Assert.That(flow.Clears, Is.EqualTo(10));
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [Test]
        public void ClearWhileUnreadableIsMergedOnceAfterRecovery()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(9));
            store.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
        }

        /// <summary>
        /// 移行で変えた仕様：クリアしたときに元の記録を読めるようになっていれば、その場で読み直して合算する
        /// （前は、読めるようになっていても結果画面で「保存をやり直す」を選ぶまで書かなかった）。
        /// </summary>
        [Test]
        public void ClearAfterRecoveryIsMergedWithoutARetry()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            store.ReadFailure = null;
            SaveSteps.Clear(flow);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.ShowsSaveItems, Is.False);
        }

        [TestCase(false, 10)]
        [TestCase(true, 11)]
        public void RecoveryThenThreeWriteFailuresCountsEachClearOnce(bool clearAgain, int expected)
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            store.ReadFailure = null;
            store.WriteFailure = "書き込み不可";
            for (var i = 0; i < 3; i++)
            {
                SaveSteps.Choose(flow, SaveSteps.Retry);
                Assert.That(flow.Clears, Is.EqualTo(10), $"{i + 1} 回目の再試行");
                Assert.That(SaveSteps.Stored(store), Is.EqualTo(9));
            }

            if (clearAgain) { SaveSteps.Clear(flow); }
            store.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Clears, Is.EqualTo(expected));
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(expected));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        /// <summary>結果画面に居続けても、行き来しても、同じクリアは 1 回だけ。</summary>
        [Test]
        public void StayingOnTheResultNeverRecordsAgain()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9) };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            for (var i = 0; i < 300; i++) { flow.StepOneTick(); }
            flow.FocusLost();
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [TestCase(999998, 999999)]
        [TestCase(999999, 1000000)]
        [TestCase(1000000, 1000000)]
        public void CountSaturatesAtTheLimit(int before, int after)
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(before) };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Assert.That(flow.Clears, Is.EqualTo(after));
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(after));
        }

        [Test]
        public void TitleRetriesAfterAReplay()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), WriteFailure = "書き込み不可" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            SaveSteps.Choose(flow, "もう一度");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("未保存"));
            Assert.That(flow.Notice, Does.Contain("書き込み不可"));

            store.WriteFailure = "容量不足";
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Notice, Does.Contain("容量不足"));
            Assert.That(flow.Notice!.Contains("書き込み不可", StringComparison.Ordinal), Is.False, "古い理由は残さない");

            store.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Notice, Is.Null);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
        }

        [Test]
        public void EachAttemptReportsExactlyOneEvent()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }), "読めないままのクリア");
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }), "読めないままの再試行");
            store.ReadFailure = null;
            store.WriteFailure = "書き込み不可";
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }), "書けない再試行");
            store.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }), "成功");
            for (var i = 0; i < 30; i++) { flow.StepOneTick(); }
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
        }

        /// <summary>成功で項目が変わっても、続けて押した決定が「もう一度」や他の項目に効かない（F12）。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void MashingConfirmAfterASuccessfulRetryDoesNothingElse(bool fromTitle)
        {
            var (flow, store) = Unsaved(fromTitle);
            var screen = flow.Screen;
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            for (var i = 0; i < 10; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(flow.Screen, Is.EqualTo(screen));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HoldingConfirmRetriesOnce(bool fromTitle)
        {
            var (flow, store) = Unsaved(fromTitle);
            var screen = flow.Screen;
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
            for (var i = 0; i < 120; i++)
            {
                flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(screen));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        /// <summary>同じフレームの 2 回目の入力は、項目が変わる前の画面に向けたもの。</summary>
        [TestCase("click", false)]
        [TestCase("click", true)]
        [TestCase("key", false)]
        [TestCase("key", true)]
        [TestCase("mixed", false)]
        [TestCase("mixed", true)]
        public void SecondInputInTheSameFrameIsDropped(string kind, bool writeFails)
        {
            var (flow, store) = Unsaved(fromTitle: false);
            store.WriteFailure = writeFails ? "まだ書けない" : null;
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            flow.TakeEvents();
            var time = SaveSteps.Now(flow);
            if (kind == "key") { flow.Key(time, FlowKey.Confirm, true, 1); }
            else { flow.MenuClick(time, flow.MenuVersion, flow.Cursor); }
            if (kind == "click") { flow.MenuClick(time + 0.001, flow.MenuVersion, 0); }
            else { flow.Key(time + 0.001, FlowKey.Confirm, true, 2); }
            flow.MenuClick(time + 0.002, flow.MenuVersion, flow.Cursor);
            flow.StepOneTick();

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(SaveSteps.SaveEvents(flow), Has.Count.EqualTo(1));
        }

        /// <summary>項目の意味が変わる前に描いたボタンは、どの項目も、いつ押しても効かない。描き直したボタンは効く。</summary>
        [Test]
        public void ButtonsDrawnBeforeAnOperationNeverWork(
            [Values("成功した再試行", "失敗した再試行", "読みなおし", "確認を開く", "確認をやめる", "つくりなおす")] string action,
            [Values(1, 200)] int delay)
        {
            var store = new MemorySaveStore { Content = "壊れた成績" };
            if (action.EndsWith("再試行", StringComparison.Ordinal)) { (store.Content, store.WriteFailure) = (SaveSteps.Saved(9), "書き込み不可"); }
            if (action == "読みなおし") { store.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            if (action != "読みなおし") { SaveSteps.Clear(flow); }
            store.ReadFailure = null;
            if (action == "成功した再試行") { store.WriteFailure = null; }
            if (action is "確認をやめる" or "つくりなおす") { SaveSteps.Choose(flow, SaveSteps.Remake); }
            var (version, count) = (flow.MenuVersion, flow.CurrentItems.Length);
            SaveSteps.Choose(flow, action switch
            {
                "読みなおし" => "記録を読みなおす",
                "確認を開く" => SaveSteps.Remake,
                "確認をやめる" => "やめる",
                "つくりなおす" => "つくりなおす",
                _ => SaveSteps.Retry,
            });
            for (var i = 0; i < delay; i++) { flow.StepOneTick(); }
            var before = (flow.Screen, flow.Cursor, flow.MenuVersion, store.Writes, store.Content);
            for (var i = 0; i < count; i++)
            {
                flow.MenuClick(SaveSteps.Now(flow), version, i);
                flow.StepOneTick();
                Assert.That((flow.Screen, flow.Cursor, flow.MenuVersion, store.Writes, store.Content), Is.EqualTo(before), $"{i} 番目");
            }

            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.Not.EqualTo(before.Screen));
        }

        private static (CoopFlow Flow, MemorySaveStore Store) Unsaved(bool fromTitle)
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), WriteFailure = "書き込み不可" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            store.WriteFailure = null;
            return (flow, store);
        }
    }
}
