using System;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>未保存のクリアがないまま記録を読めなくなったときの復旧。どの場合も画面に操作が 1 つは残る。</summary>
    public sealed class SaveReloadTests
    {
        private const string Broken = "壊れた成績";
        private const string Reread = "記録を読みなおす";

        /// <summary>確認の間に読めなくなった：復旧したら累計を維持し、中身は変わらない。</summary>
        [Test]
        public void BlockedRemakeRecoversToTheHealthyRecord()
        {
            var (flow, store, calls) = BlockedRemake();
            store.ReadFailure = null;
            store.Content = SaveSteps.Saved(9);
            flow.TakeEvents();
            SaveSteps.Choose(flow, Reread);
            calls.AssertOnlyRead();
            Assert.That(flow.Clears, Is.EqualTo(9));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9)));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty, "読んだだけで、保存していない");
            SaveSteps.Clear(flow);
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
        }

        /// <summary>復旧しても壊れたままなら、つくりなおしをもう一度選べる。</summary>
        [Test]
        public void BlockedRemakeCanBeChosenAgainWhenStillBroken()
        {
            var (flow, store, calls) = BlockedRemake();
            store.ReadFailure = null;
            SaveSteps.Choose(flow, Reread);
            Assert.That(store.Content, Is.EqualTo(Broken));
            calls.AssertOnlyRead();
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.Zero);
        }

        /// <summary>読めない間に消えたら、確認なしでは書かず、つくりなおしを選べる。</summary>
        [Test]
        public void BlockedRemakeThenVanishedStillNeedsTheQuestion()
        {
            var (flow, store, calls) = BlockedRemake();
            store.ReadFailure = null;
            store.Content = null;
            SaveSteps.Choose(flow, Reread);
            calls.AssertOnlyRead();
            Assert.That(store.Content, Is.Null);
            Assert.That(flow.Notice, Does.Contain("見つからなくなりました"));
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.Zero);
        }

        [Test]
        public void RecordLockedAtStartupIsReadFromTheTitle()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var calls = new ProbeStore(store);
            var flow = SaveSteps.NewFlow(calls);
            Assert.That(flow.Clears, Is.Zero);
            for (var i = 0; i < 3; i++)
            {
                flow.TakeEvents();
                SaveSteps.Choose(flow, Reread);
                Assert.That(SaveSteps.SaveEvents(flow), Is.Empty, "保存を試していない");
                Assert.That(flow.Notice, Does.Contain("ロック中"));
                Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9)));
                Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), "一時的な失敗ではつくりなおせない");
            }

            store.ReadFailure = null;
            SaveSteps.Choose(flow, Reread);
            Assert.That(flow.Clears, Is.EqualTo(9));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9)));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
            calls.AssertOnlyRead();
        }

        /// <summary>読めたが書けない：失うものがないので失敗とも保存したとも知らせず、次のクリアで書けなければ知らせる。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ReadableButUnwritableRecordIsRecovered(bool duringTheQuestion)
        {
            var store = new MemorySaveStore
            {
                Content = duringTheQuestion ? Broken : SaveSteps.Saved(9),
                ReadFailure = duringTheQuestion ? null : "ロック中",
                WriteFailure = "書き込み不可",
            };
            var flow = SaveSteps.NewFlow(store);
            if (duringTheQuestion) { SaveSteps.Choose(flow, SaveSteps.Remake); }
            store.ReadFailure = null;
            store.Content = SaveSteps.Saved(9);
            flow.TakeEvents();
            SaveSteps.Choose(flow, duringTheQuestion ? "つくりなおす" : Reread);
            Assert.That(flow.Clears, Is.EqualTo(9));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty, "書けていないので、保存したとは知らせない");
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo("記録を読めました"));
            if (duringTheQuestion)
            {
                Assert.That(flow.RemakeBody, Does.Contain("通算クリア 9回"));
                Assert.That(flow.RemakeBody.Contains("保存しました", StringComparison.Ordinal), Is.False);
                SaveSteps.Choose(flow, "もどる");
            }

            SaveSteps.Clear(flow);
            Assert.That(flow.Notice, Does.Contain("書き込み不可"));
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
            Assert.That(flow.Clears, Is.EqualTo(10));
        }

        /// <summary>読み直しの後、項目が消えたり「つくりなおす」が出たりしても、続けて押した決定は何もしない（F12）。</summary>
        [Test]
        public void MashingAfterTheReloadDoesNothingElse(
            [Values("正常", "破損", "消失")] string recovered, [Values(true, false)] bool byKey)
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var calls = new ProbeStore(store);
            var flow = SaveSteps.NewFlow(calls);
            store.ReadFailure = null;
            store.Content = recovered switch { "正常" => SaveSteps.Saved(9), "破損" => Broken, _ => null };
            var before = store.Content;
            var index = SaveSteps.IndexOf(flow, Reread);
            SaveSteps.MoveTo(flow, Reread);
            flow.TakeEvents();
            var reads = calls.ReadCalls;
            for (var i = 0; i < 10; i++)
            {
                if (byKey)
                {
                    SaveSteps.Tap(flow, FlowKey.Confirm);
                    continue;
                }

                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, index);

                // 1 回目と同じフレームの 2 回目は、結果が出る前の画面に向けたもの
                flow.MenuClick(SaveSteps.Now(flow) + 0.001, flow.MenuVersion, i == 0 ? 0 : index);
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cursor, Is.EqualTo(index));
            Assert.That(flow.IsDone(index), Is.True);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(calls.ReadCalls, Is.EqualTo(reads + 1), "読み直したのは最初の 1 回だけ");
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
            calls.AssertOnlyRead();
        }

        /// <summary>つくりなおせなかった案内が指す項目は、戻った画面に必ずあり、カーソルもそこにある。</summary>
        [Test]
        public void FailureTextNamesAnItemThatExists(
            [Values(true, false)] bool unsaved, [Values("読めない", "書けない", "読めたが書けない")] string failure)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            if (unsaved) { SaveSteps.Clear(flow); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            if (failure == "読めない") { store.ReadFailure = "ロック中"; }
            else { store.WriteFailure = "書き込み不可"; }
            if (failure == "読めたが書けない") { store.Content = SaveSteps.Saved(9); }
            SaveSteps.Choose(flow, "つくりなおす");
            var body = flow.RemakeBody;
            SaveSteps.Choose(flow, "もどる");
            var named = new[] { SaveSteps.Retry, SaveSteps.Remake, Reread }
                .Where(item => body.Contains($"「{item}」", StringComparison.Ordinal)).ToArray();
            if (failure == "読めたが書けない" && !unsaved)
            {
                Assert.That(named, Is.Empty, "復旧したので、やり直すことはない");
                Assert.That(flow.ShowsSaveItems, Is.False);
                return;
            }

            Assert.That(named, Has.Length.EqualTo(1), body);
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(named[0]));
            Assert.That(body.Contains("未保存のクリア", StringComparison.Ordinal), Is.EqualTo(unsaved), body);
        }

        private static (CoopFlow Flow, MemorySaveStore Store, ProbeStore Calls) BlockedRemake()
        {
            var store = new MemorySaveStore { Content = Broken };
            var calls = new ProbeStore(store);
            var flow = SaveSteps.NewFlow(calls);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.ReadFailure = "ロック中";
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(store.Content, Is.EqualTo(Broken));
            calls.AssertOnlyRead();
            SaveSteps.Choose(flow, "もどる");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
            return (flow, store, calls);
        }
    }
}
