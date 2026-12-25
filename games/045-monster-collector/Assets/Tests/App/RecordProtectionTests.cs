using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>クリア記録の保護：読めない記録を上書きせず、まだ書けていないクリアを失わず、復旧したら 1 回だけ合わせる。</summary>
    public sealed class RecordProtectionTests
    {
        private const string Retry = "クリアの記録を 保存しなおす";
        private const string Remake = "クリアの記録を つくりなおす";
        private const string RemakeYes = "つくりなおす";

        private static string TwoClears => Records.Empty.WithClear(900_000_000, 3).WithClear(800_000_000, 5).Encode();

        private static MemorySaveStore Store(string content, string? readFailure = null)
        {
            var store = new MemorySaveStore();
            store.TryWrite(content, out _);
            store.ReadFailure = readFailure;
            return store;
        }

        private static Records Read(MemorySaveStore store)
        {
            Assert.That(Records.TryDecode(store.Content, AppLab.Data.Species.Count, out var r, out var reason), Is.True, reason);
            return r;
        }

        /// <summary>タイトルから遊んで結果画面まで進める。</summary>
        private static void Clear(KeeperFlow flow)
        {
            if (flow.Screen == FlowScreen.Result) { Choose(flow, "タイトルへ"); }
            AppLab.RunUntil(flow, new Autopilot(), f => f.Screen == FlowScreen.Result, AutopilotTests.MaxTicks);
        }

        private static int IndexOf(KeeperFlow flow, string label)
        {
            for (int i = 0; i < flow.Items.Count; i++)
            {
                if (string.Equals(flow.Items[i].Label, label, StringComparison.Ordinal)) { return i; }
            }

            return -1;
        }

        private static bool Has(KeeperFlow flow, string label) => IndexOf(flow, label) >= 0;

        /// <summary>矢印キーで項目に合わせて決定する。</summary>
        private static void Choose(KeeperFlow flow, string label)
        {
            var index = IndexOf(flow, label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{label}」がある");
            for (int i = 0; i < flow.Items.Count && flow.Cursor != index; i++) { flow.Tap(InputButton.Down); flow.FlushIntents(); }
            flow.StepTicks(KeeperFlow.GuardTicks);
            flow.Tap(InputButton.Confirm);
            flow.FlushIntents();
        }

        [Test]
        public void ReadFailureThenRecovery_AddsTheClearOnce()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            Assert.That(store.Content, Is.EqualTo(TwoClears), "読めない間は書かない");

            store.ReadFailure = null;
            Choose(flow, Retry);
            var r = Read(store);
            Assert.That(r.Clears, Is.EqualTo(3));
            Assert.That(r.BestCaught, Is.GreaterThanOrEqualTo(5));
            Assert.That(r.BestTicks, Is.LessThanOrEqualTo(800_000_000), "最短は小さい方");
            Assert.That(Has(flow, Retry), Is.False, "保存できたら、しなおす項目は消える");
        }

        [Test]
        public void UnlockedBeforeTheClear_KeepsTheOldRecords()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            store.ReadFailure = null;
            Clear(flow);
            Assert.That(Read(store).Clears, Is.EqualTo(3), "書く前に読み直す");
        }

        [Test]
        public void RecoveredReadThenThreeWriteFailures_StillAddsOnce()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            store.ReadFailure = null;
            store.WriteFailure = "ディスクがいっぱいです";
            for (int i = 0; i < 3; i++) { Choose(flow, Retry); }
            Assert.That(store.Content, Is.EqualTo(TwoClears));
            store.WriteFailure = null;
            Choose(flow, Retry);
            Assert.That(Read(store).Clears, Is.EqualTo(3));
        }

        [Test]
        public void AnotherClearWhileFailing_IsAlsoKept()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            store.ReadFailure = null;
            store.WriteFailure = "ディスクがいっぱいです";
            Choose(flow, Retry);
            Clear(flow);
            Assert.That(store.Content, Is.EqualTo(TwoClears));
            store.WriteFailure = null;
            Choose(flow, Retry);
            Assert.That(Read(store).Clears, Is.EqualTo(4));
        }

        [Test]
        public void UnsavedClearSurvivesTheTitle_AndRereadingDoesNotCountTwice()
        {
            var store = Store(TwoClears);
            var flow = AppLab.Flow(1, records: store);
            store.WriteFailure = "ディスクがいっぱいです";
            Clear(flow);
            Choose(flow, "タイトルへ");
            Assert.That(flow.Records.Clears, Is.EqualTo(3), "まだ書けていないクリアも合わせて出す");
            for (int i = 0; i < 3; i++) { flow.RefreshTitle(); }
            Assert.That(flow.Records.Clears, Is.EqualTo(3), "読み直すたびに増えない");
            store.WriteFailure = null;
            Choose(flow, Retry);
            Assert.That(Read(store).Clears, Is.EqualTo(3));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Has(flow, Retry), Is.False);
            flow.RefreshTitle();
            Assert.That(flow.Records.Clears, Is.EqualTo(3));
        }

        [Test]
        public void RejectedRecordsAreNotErasedWithoutAsking()
        {
            var broken = TwoClears.Replace("clears=2", "clears=3", StringComparison.Ordinal);
            var store = Store(broken);
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            Assert.That(store.Content, Is.EqualTo(broken), "壊れていても黙って消さない");
            Choose(flow, Retry);
            Assert.That(store.Content, Is.EqualTo(broken));

            // 確認の既定は「やめる」。決定の連打では消えない。
            Choose(flow, Remake);
            Assert.That(flow.Items[flow.Cursor].Label, Is.EqualTo("やめる"));
            flow.StepTicks(KeeperFlow.GuardTicks);
            flow.Tap(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(store.Content, Is.EqualTo(broken));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));

            Choose(flow, Remake);
            Choose(flow, RemakeYes);
            Assert.That(Read(store).Clears, Is.EqualTo(1), "確かめたら、今回のクリアから数え直す");
        }

        [Test]
        public void RecordsThatVanishAfterAReadFailure_AreNotRecreatedSilently()
        {
            var store = new VanishingStore();
            var flow = new KeeperFlow(AppLab.Data, new MemorySaveStore(), store, 1);
            store.Vanished = true;
            Clear(flow);
            Choose(flow, Retry);
            Assert.That(store.Written, Is.Null, "読めなかった記録が消えても、黙って新しく作らない");
            Choose(flow, Remake);
            Choose(flow, RemakeYes);
            Assert.That(store.Written, Is.Not.Null);
        }

        [Test]
        public void ConfirmedRemakeStillKeepsRecordsThatBecameReadable()
        {
            var broken = TwoClears.Replace("clears=2", "clears=3", StringComparison.Ordinal);
            var store = Store(broken);
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            Choose(flow, Remake);
            store.TryWrite(TwoClears, out _);
            Choose(flow, RemakeYes);
            Assert.That(Read(store).Clears, Is.EqualTo(3), "確認の間に読めるようになったら合わせる");
        }

        [Test]
        public void FailedRemakeDoesNotLeaveAPermission()
        {
            var broken = TwoClears.Replace("clears=2", "clears=3", StringComparison.Ordinal);
            var store = Store(broken);
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            store.WriteFailure = "ディスクがいっぱいです";
            Choose(flow, Remake);
            Choose(flow, RemakeYes);
            store.WriteFailure = null;
            Assert.That(store.Content, Is.EqualTo(broken));
            Choose(flow, Retry);
            Assert.That(store.Content, Is.EqualTo(broken), "前の確認を次の保存に使わない");
        }

        [Test]
        public void UnreadableRecordsAreExplained_ApartFromTheAdventureSave()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            Assert.That(flow.RecordNotice.Contains("ロックされています", StringComparison.Ordinal), Is.True, flow.RecordNotice);
            Assert.That(flow.TitleNotice, Is.Empty, "冒険のセーブは読めている（無いだけ）");
            Assert.That(Has(flow, Remake), Is.False, "後で読めるかもしれない記録は、つくりなおさせない");
            store.ReadFailure = null;
            flow.RefreshTitle();
            Assert.That(flow.RecordNotice, Is.Empty);
            Assert.That(flow.Records.Clears, Is.EqualTo(2), "読めるようになったら戻る");

            var save = new MemorySaveStore { ReadFailure = "アクセスが拒否されました" };
            var other = AppLab.Flow(1, save, Store(TwoClears));
            Assert.That(other.RecordNotice, Is.Empty, "冒険のセーブが読めなくても、記録は別");
            Assert.That(other.Records.Clears, Is.EqualTo(2));
        }

        [Test]
        public void ConfirmScreen_CancelKeyAndPauseDoNothingToTheFile()
        {
            var broken = TwoClears.Replace("clears=2", "clears=3", StringComparison.Ordinal);
            var store = Store(broken);
            var flow = AppLab.Flow(1, records: store);
            Choose(flow, Remake);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            flow.Tap(InputButton.Pause);
            flow.FlushIntents();
            Assert.That(flow.IsPaused, Is.False);
            flow.Tap(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.Content, Is.EqualTo(broken));
        }

        private static int Count(string text, string part)
        {
            var n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) { n++; }
            return n;
        }

        /// <summary>タイトルは RecordNotice、結果は ResultNotice だけを画面に出す。どちらでも書けない理由と未保存の数が 1 回ずつ分かる。</summary>
        [Test]
        public void WriteFailureReasonIsShownOnTheTitleAndTheResult_UntilSaved()
        {
            var store = Store(TwoClears);
            var flow = AppLab.Flow(1, records: store);
            store.WriteFailure = "ディスクがいっぱいです";
            Clear(flow);
            Assert.That(Count(flow.ResultNotice, "ディスクがいっぱいです"), Is.EqualTo(1), flow.ResultNotice);
            Assert.That(Count(flow.ResultNotice, "クリアが 1 回"), Is.EqualTo(1), flow.ResultNotice);

            Choose(flow, "タイトルへ");
            Assert.That(Count(flow.RecordNotice, "ディスクがいっぱいです"), Is.EqualTo(1), "タイトルへ戻っても理由が分かる：" + flow.RecordNotice);

            // タイトルから保存し直して失敗したら、新しい理由に替わる。
            store.WriteFailure = "アクセスが拒否されました";
            Choose(flow, Retry);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Count(flow.RecordNotice, "アクセスが拒否されました"), Is.EqualTo(1), flow.RecordNotice);
            Assert.That(Count(flow.RecordNotice, "ディスクがいっぱいです"), Is.EqualTo(0), flow.RecordNotice);
            Assert.That(Count(flow.RecordNotice, "クリアが 1 回"), Is.EqualTo(1), flow.RecordNotice);
            Assert.That(Count(flow.RecordNotice, "読み込めません"), Is.EqualTo(0), "読めているので、読み込みの失敗とは言わない");
            Assert.That(flow.TitleNotice, Is.Empty, "冒険のセーブの案内には混ぜない");

            store.WriteFailure = null;
            Choose(flow, Retry);
            Assert.That(flow.RecordNotice, Is.Empty, "保存できたら古い理由は消える");
            flow.RefreshTitle();
            Assert.That(flow.RecordNotice, Is.Empty);
        }

        [Test]
        public void ReadFailureOnRetryReplacesTheOldWriteFailure()
        {
            var store = Store(TwoClears, "ロックされています");
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            Assert.That(Count(flow.ResultNotice, "ロックされています"), Is.EqualTo(1), flow.ResultNotice);
            Assert.That(Count(flow.ResultNotice, "失敗した"), Is.EqualTo(0), "読めないので、まだ書いていない：" + flow.ResultNotice);
            store.ReadFailure = null;
            store.WriteFailure = "ディスクがいっぱいです";
            Choose(flow, Retry);
            Assert.That(Count(flow.ResultNotice, "読み込めません"), Is.EqualTo(0), flow.ResultNotice);
            Assert.That(Count(flow.ResultNotice, "ディスクがいっぱいです"), Is.EqualTo(1), flow.ResultNotice);
        }

        [Test]
        public void FailedRemakeFromTheTitleShowsTheReason()
        {
            var broken = TwoClears.Replace("clears=2", "clears=3", StringComparison.Ordinal);
            var store = Store(broken);
            var flow = AppLab.Flow(1, records: store);
            store.WriteFailure = "ディスクがいっぱいです";
            Choose(flow, Remake);
            Choose(flow, RemakeYes);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Count(flow.RecordNotice, "ディスクがいっぱいです"), Is.EqualTo(1), flow.RecordNotice);
            Assert.That(Count(flow.RecordNotice, "読み込めません"), Is.EqualTo(1), "元の記録はまだ読めないまま");

            // 後で元の記録が読めるようになり、未保存の分もなければ、古い失敗は残さない。
            store.WriteFailure = null;
            store.TryWrite(TwoClears, out _);
            flow.RefreshTitle();
            Assert.That(flow.RecordNotice, Is.Empty);
        }

        [Test]
        public void LongFailureReasonIsShortened()
        {
            var store = Store(TwoClears);
            var flow = AppLab.Flow(1, records: store);
            store.WriteFailure = "使用中です " + new string('x', 1000);
            Clear(flow);
            Choose(flow, "タイトルへ");
            Assert.That(flow.RecordNotice.Contains("使用中です", StringComparison.Ordinal), Is.True, flow.RecordNotice);
            Assert.That(flow.RecordNotice.Contains("クリアが 1 回", StringComparison.Ordinal), Is.True, flow.RecordNotice);
            Assert.That(flow.RecordNotice.Length, Is.LessThan(250));
        }

        [Test]
        public void ClearCountSaturates()
        {
            var store = Store(new Records(int.MaxValue, 5, 1).Encode());
            var flow = AppLab.Flow(1, records: store);
            Clear(flow);
            Assert.That(Read(store).Clears, Is.EqualTo(int.MaxValue));
        }

        /// <summary>最初の読み込みだけ失敗し、その後はファイルが無くなる保存領域。</summary>
        private sealed class VanishingStore : ISaveStore
        {
            public bool Vanished { get; set; }

            public string? Written { get; private set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                content = Written ?? string.Empty;
                failure = Vanished ? string.Empty : "ロックされています";
                return Written != null ? SaveReadStatus.Loaded : Vanished ? SaveReadStatus.Missing : SaveReadStatus.Failed;
            }

            public bool TryWrite(string content, out string failure)
            {
                Written = content;
                failure = string.Empty;
                return true;
            }

            public bool TryDelete(out string failure) => throw new NotSupportedException("クリア記録は消さない");
        }
    }
}
