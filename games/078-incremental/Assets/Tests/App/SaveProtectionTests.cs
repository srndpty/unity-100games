using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>既存のセーブの守りと、オフライン精算の確定。時刻は全て FakeClock から渡す。</summary>
    public sealed class SaveProtectionTests
    {
        private const long T0 = 1_700_000_000;
        private const string Locked = "他のプロセスが使用中です";
        private const string Broken = "kind=incremental\nversion=1\nこわれた本文\n";
        private const string Broken2 = "kind=incremental\nversion=1\n別のこわれた本文\n";

        /// <summary>毎秒 1、残高 25 のセーブ。</summary>
        private static readonly string _a = OverwriteRegressionTests.ProgressedSave(T0);

        /// <summary>A より進んだ別のセーブ。</summary>
        private static readonly string _b = OverwriteRegressionTests.ProgressedSave(T0, extraClicks: 500);

        private static IncrementalFlow NewFlow(ISaveStore store, IClock clock) => new(IncrementalConfig.CreateDefault(), store, clock);

        /// <summary>画面が替わった直後の受付停止を過ごしてから操作する。</summary>
        private static bool Do(IncrementalFlow flow, Intent intent)
        {
            if (flow.Screen != ScreenState.Playing)
            {
                for (var i = 0; i < 4; i++) { flow.StepRealTime(0.25f); }
            }

            return flow.Apply(intent);
        }

        private static IncrementalGame Read(string? content)
        {
            Assert.That(IncrementalSaveCodec.TryDecode(IncrementalConfig.CreateDefault(), content, out var game, out var error), Is.True, error?.Message);
            return game!;
        }

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        // ---- 起動 ----

        [TestCase(null, null, SaveSlotStatus.Missing, IntentKind.StartNew)]
        [TestCase("A", null, SaveSlotStatus.Valid, IntentKind.ContinueSave)]
        [TestCase("A", Locked, SaveSlotStatus.IoFailed, IntentKind.RereadSave)]
        [TestCase(Broken, null, SaveSlotStatus.Corrupted, IntentKind.RereadSave)]
        public void Launch_ReportsTheSaveAndNeverDefaultsToOverwriting(string? content, string? failure, SaveSlotStatus status, IntentKind byDefault)
        {
            var store = new MemorySaveStore { Content = content == "A" ? _a : content, ReadFailure = failure };
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            Assert.That((flow.SaveStatus, flow.DefaultTitleIntent.Kind, flow.CanReread), Is.EqualTo((status, byDefault, byDefault == IntentKind.RereadSave)));
            Assert.That(flow.SaveStatusDetail.Length > 0, Is.EqualTo(flow.CanReread));
            if (failure != null) { Assert.That(Has(flow.SaveStatusDetail, failure), Is.True); }
            Assert.That(store.Writes, Is.Zero);
        }

        // ---- 新規開始 ----

        /// <summary>読めない間に始めても遊べる。自動・購入・手動・フォーカス喪失のどの保存も書かず、遊びも遮らない。</summary>
        [Test]
        public void StartWhileLocked_PlaysWithoutWritingAndSaysSo()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(Has(flow.SaveHoldNotice, "保留"), Is.True);
            for (var i = 0; i < 20; i++) { Assert.That(flow.Apply(Intent.ClickProduce()), Is.True); }
            flow.ConsumeEvent();
            Assert.That(flow.Apply(Intent.BuyFacility(0)), Is.True);
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.Purchased));
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks * 3);
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.None));
            Assert.That(flow.Apply(Intent.AutoSave()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow.Apply(Intent.ManualSave()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(Has(flow.StatusMessage, Locked), Is.True);
            Assert.That((store.Content, store.Writes), Is.EqualTo((_a, 0)));
            Assert.That(flow.Game!.LastSavedUtcSeconds, Is.EqualTo(T0 + 100));
        }

        /// <summary>起動後に読めるようになった・壊れた・現れたセーブは、新規開始で確かめる。やめれば何も変わらない。</summary>
        [TestCase("A", Locked, "A")]
        [TestCase("A", Locked, Broken)]
        [TestCase("A", Locked, null)]
        [TestCase(Broken, null, Broken)]
        [TestCase(Broken, null, "A")]
        [TestCase(Broken, null, null)]
        [TestCase(null, null, "A")]
        [TestCase("A", null, "A")]
        [TestCase("A", null, "B")]
        public void StartNew_AsksBeforeReplacingAnything(string? first, string? failure, string? now)
        {
            var store = new MemorySaveStore { Content = Text(first), ReadFailure = failure };
            var clock = new FakeClock(T0 + 100);
            var flow = NewFlow(store, clock);
            store.ReadFailure = null;
            store.Content = Text(now);
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            Assert.That((flow.Screen, flow.Confirming, flow.Game), Is.EqualTo((ScreenState.Confirm, ConfirmKind.StartNew, (IncrementalGame?)null)));
            Assert.That(flow.ConfirmQuestion, Is.Not.Empty);
            Assert.That(Do(flow, Intent.ConfirmNo()), Is.True);
            Assert.That((flow.Screen, store.Content, store.Writes), Is.EqualTo((ScreenState.Title, Text(now), 0)));

            Do(flow, Intent.StartNew());
            clock.Advance(7);
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.True);
            Assert.That((flow.Screen, store.Writes, flow.FoundSave, flow.SaveHoldNotice), Is.EqualTo((ScreenState.Playing, 1, false, "")));
            var saved = Read(store.Content);
            Assert.That((saved.TotalProduced, saved.LastSavedUtcSeconds), Is.EqualTo((0m, T0 + 107)));
            Assert.That(saved.ComputeHash(), Is.EqualTo(flow.Game!.ComputeHash()));
        }

        private static string? Text(string? name) => name == "A" ? _a : name == "B" ? _b : name;

        [Test]
        public void StartNew_WithoutAnySaveDoesNotAsk()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store, new FakeClock(T0));
            Assert.That(flow.Apply(Intent.StartNew()), Is.True);
            Assert.That((flow.Screen, store.Writes), Is.EqualTo((ScreenState.Playing, 1)));
        }

        /// <summary>読めないまま始めた後に読めるようになったら、見つけたセーブとして守る。上書きは手動の保存で確かめたときだけ。</summary>
        [Test]
        public void SaveRecoveredDuringPlay_IsHeldUntilConfirmed()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var clock = new FakeClock(T0 + 100);
            var flow = NewFlow(store, clock);
            Do(flow, Intent.StartNew());
            store.ReadFailure = null;
            flow.Apply(Intent.ClickProduce());
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks * 2);
            Assert.That((flow.Screen, flow.FoundSave, store.Content), Is.EqualTo((ScreenState.Playing, true, _a)));

            Assert.That(flow.Apply(Intent.ManualSave()), Is.False);
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((ScreenState.Confirm, ConfirmKind.Save)));
            Assert.That(Has(flow.ConfirmQuestion, "累計 40"), Is.True, flow.ConfirmQuestion);
            var ticks = flow.Game!.OnlineTicks;
            Assert.That(flow.Apply(Intent.AutoSave()), Is.False);
            Do(flow, Intent.ConfirmNo());
            Assert.That((flow.Screen, store.Content, flow.Game!.OnlineTicks), Is.EqualTo((ScreenState.Playing, _a, ticks)));

            clock.Advance(20);
            flow.StepFixedTicks(IncrementalConfig.TickRate);
            flow.Apply(Intent.ManualSave());
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.True);
            Assert.That((flow.Screen, flow.SaveHoldNotice, store.Writes), Is.EqualTo((ScreenState.Playing, "", 1)));
            Assert.That(Read(store.Content).ComputeHash(), Is.EqualTo(flow.Game!.ComputeHash()));
            Assert.That(flow.Game!.LastSavedUtcSeconds, Is.EqualTo(T0 + 120));

            // 以後はふだんの自動保存に戻る
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks);
            Assert.That(store.Writes, Is.EqualTo(2));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SaveAndReturnToTitle_AsksWhenHeld(bool yes)
        {
            var store = new MemorySaveStore { Content = Broken, ReadFailure = Locked };
            var flow = NewFlow(store, new FakeClock(T0));
            Do(flow, Intent.StartNew());
            flow.Apply(Intent.ClickProduce());
            store.ReadFailure = null;
            flow.Apply(Intent.Pause());
            Assert.That(Do(flow, Intent.SaveAndReturnToTitle()), Is.False);
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((ScreenState.Confirm, ConfirmKind.SaveAndReturnToTitle)));
            Do(flow, yes ? Intent.ConfirmYes() : Intent.ConfirmNo());
            Assert.That(flow.Screen, Is.EqualTo(yes ? ScreenState.Title : ScreenState.Paused));
            Assert.That(flow.Game == null, Is.EqualTo(yes));
            if (yes) { Assert.That(Read(store.Content).TotalProduced, Is.EqualTo(1m)); }
            else { Assert.That(store.Content, Is.EqualTo(Broken)); }
        }

        // ---- 確認中の差し替え ----

        [TestCase("A", "B")]
        [TestCase("A", Broken)]
        [TestCase("A", null)]
        [TestCase("A", "ロック")]
        [TestCase("見つけたA", "B")]
        [TestCase("見つけたA", null)]
        [TestCase("見つけたA", "ロック")]
        [TestCase(Broken, Broken2)]
        [TestCase(Broken, "A")]
        [TestCase(Broken, null)]
        [TestCase(Broken, "ロック")]
        public void SaveReplacedWhileConfirming_IsNotOverwritten(string shown, string? replaced)
        {
            var found = shown == "見つけたA";
            var store = new MemorySaveStore { Content = found ? _a : Text(shown), ReadFailure = found ? Locked : null };
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            store.ReadFailure = null;
            Do(flow, Intent.StartNew());
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm));
            if (replaced == "ロック") { store.ReadFailure = Locked; }
            else { store.Content = Text(replaced); }
            var kept = store.Content;
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.False);
            Assert.That((flow.Screen, flow.Game, store.Content, store.Writes), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, kept, 0)));
            Assert.That(Has(flow.StatusMessage, "上書きしていません"), Is.True);
        }

        [Test]
        public void FailedOverwrite_StaysOnTheTitleAndAsksAgain()
        {
            foreach (var first in new[] { _a, Broken })
            {
                var store = new MemorySaveStore { Content = first };
                var flow = NewFlow(store, new FakeClock(T0 + 100));
                Do(flow, Intent.StartNew());
                store.WriteFailure = "ディスクがいっぱいです";
                Assert.That(Do(flow, Intent.ConfirmYes()), Is.False);
                Assert.That((flow.Screen, store.Content), Is.EqualTo((ScreenState.Title, first)));
                Assert.That(Has(flow.StatusMessage, "ディスクがいっぱいです"), Is.True);
                store.WriteFailure = null;
                Do(flow, Intent.StartNew());
                Assert.That((flow.Screen, store.Content), Is.EqualTo((ScreenState.Confirm, first)));
            }
        }

        // ---- 続きからとオフライン精算 ----

        [TestCase(Locked, false, SaveSlotStatus.IoFailed)]
        [TestCase(null, true, SaveSlotStatus.Corrupted)]
        [TestCase(null, false, SaveSlotStatus.Missing)]
        public void Continue_ReadFailureStaysAndLaterSettlesOnce(string? failure, bool broken, SaveSlotStatus status)
        {
            var store = new ProbeStore(new MemorySaveStore { Content = _a });
            var clock = new FakeClock(T0 + 300);
            var flow = NewFlow(store, clock);
            store.Memory.ReadFailure = failure;
            store.Memory.Content = broken ? Broken : failure != null ? _a : null;
            store.Reads = 0;
            Assert.That(Do(flow, Intent.ContinueSave()), Is.False);
            Assert.That((flow.Screen, flow.SaveStatus, flow.Game, store.Reads, store.WriteCalls), Is.EqualTo((ScreenState.Title, status, (IncrementalGame?)null, 1, 0)));
            Assert.That(flow.StatusMessage, Is.Not.Empty);

            // 復旧した後の次の操作で、1 回だけ精算する
            store.Memory.ReadFailure = null;
            store.Memory.Content = _a;
            Do(flow, status == SaveSlotStatus.Missing ? Intent.StartNew() : Intent.RereadSave());
            if (status == SaveSlotStatus.Missing) { Do(flow, Intent.ConfirmNo()); }
            Assert.That((flow.FoundSave, store.WriteCalls), Is.EqualTo((true, 0)));
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That((flow.Game!.Balance, flow.LastOfflineResult!.Value.Produced), Is.EqualTo((325m, 300m)));
            Assert.That(Read(store.Memory.Content).ComputeHash(), Is.EqualTo(flow.Game!.ComputeHash()));
        }

        /// <summary>読み直しを何度しても、報酬も時刻も確定しない。</summary>
        [Test]
        public void Reread_NeverSettles()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var clock = new FakeClock(T0 + 100);
            var flow = NewFlow(store, clock);
            for (var i = 0; i < 5; i++)
            {
                clock.Advance(50);
                store.ReadFailure = i % 2 == 0 ? null : Locked;
                if (flow.CanReread) { Do(flow, Intent.RereadSave()); }
                Assert.That((store.Content, store.Writes, flow.Game), Is.EqualTo((_a, 0, (IncrementalGame?)null)));
            }
        }

        /// <summary>
        /// 精算を書けなければ始めない。見つけたセーブは見つけたままで、新規開始は必ず確かめる。
        /// 何度失敗しても、書けたときに、その時点までの経過を 1 回だけ精算する。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void SettlementFailures_ThenSuccessPaysExactlyOnce(bool found)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = found ? Locked : null };
            var clock = new FakeClock(T0 + 100);
            var flow = NewFlow(store, clock);
            store.ReadFailure = null;
            if (found) { Do(flow, Intent.RereadSave()); }
            store.WriteFailure = "ディスクがいっぱいです";
            for (var i = 0; i < 5; i++)
            {
                clock.Advance(100);
                Assert.That(Do(flow, Intent.ContinueSave()), Is.False);
                Assert.That((flow.Screen, flow.Game, flow.LastOfflineResult.HasValue, flow.FoundSave), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, false, found)));
                Assert.That(Has(flow.StatusMessage, "ディスクがいっぱいです"), Is.True);
                Assert.That(store.Content, Is.EqualTo(_a));
            }

            store.WriteFailure = null;
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That((flow.Game!.Balance, flow.Game!.LastSavedUtcSeconds, flow.FoundSave), Is.EqualTo((625m, T0 + 600, false)));

            // 保存に成功した直後に落ちて起動し直しても、同じ期間はもう数えない
            var again = NewFlow(store, clock);
            Assert.That(Do(again, Intent.ContinueSave()), Is.True);
            Assert.That((again.Game!.Balance, again.LastOfflineResult!.Value.Status), Is.EqualTo((625m, OfflineStatus.NoElapsed)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AfterFailedSettlement_StartNewStillAsks(bool found)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = found ? Locked : null };
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            store.ReadFailure = null;
            if (found) { Do(flow, Intent.RereadSave()); }
            store.WriteFailure = "書けません";
            Do(flow, Intent.ContinueSave());
            store.WriteFailure = null;
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            Assert.That((flow.Screen, store.Content, store.Writes, flow.FoundSave), Is.EqualTo((ScreenState.Confirm, _a, 0, found)));
            Do(flow, Intent.ConfirmNo());
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That(flow.Game!.Balance, Is.EqualTo(125m));
        }

        /// <summary>見つけたセーブを精算する直前に、別のセーブに替わったら書かない。</summary>
        [TestCase("B")]
        [TestCase(Broken)]
        [TestCase(null)]
        public void FoundSaveReplacedDuringSettlement_IsNotOverwritten(string? replaced)
        {
            var store = new ProbeStore(new MemorySaveStore { Content = _a, ReadFailure = Locked });
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            store.Memory.ReadFailure = null;
            Do(flow, Intent.RereadSave());
            store.AfterRead = () => store.Memory.Content = Text(replaced);
            Assert.That(Do(flow, Intent.ContinueSave()), Is.False);
            Assert.That((flow.Screen, flow.Game, store.Memory.Content, store.WriteCalls), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, Text(replaced), 0)));
        }

        /// <summary>
        /// 精算が要らない（同一時刻・巻き戻り）引き継ぎで、1 回目は A、2 回目は別の中身を読んだら始めない。
        /// 始めなかったセーブは採用済みにならず、次の新規開始・再試行でも守る。
        /// </summary>
        [TestCase("B", 0, SaveSlotStatus.Valid)]
        [TestCase("B", -300, SaveSlotStatus.Valid)]
        [TestCase(Broken, 0, SaveSlotStatus.Corrupted)]
        [TestCase("ロック", 0, SaveSlotStatus.IoFailed)]
        [TestCase(null, 0, SaveSlotStatus.Missing)]
        public void FoundSaveReplacedDuringTakeover_IsNotStarted(string? replaced, long elapsed, SaveSlotStatus status)
        {
            var store = new ProbeStore(new MemorySaveStore { Content = _a, ReadFailure = Locked });
            var flow = NewFlow(store, new FakeClock(T0 + elapsed));
            store.Memory.ReadFailure = null;
            Do(flow, Intent.RereadSave());
            Assert.That(flow.FoundSave, Is.True);
            store.Reads = 0;
            store.AfterRead = () =>
            {
                if (replaced == "ロック") { store.Memory.ReadFailure = Locked; }
                else { store.Memory.Content = Text(replaced); }
            };
            Assert.That(Do(flow, Intent.ContinueSave()), Is.False);
            Assert.That((flow.Screen, flow.Game, flow.SaveStatus, flow.FoundSave), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, status, replaced == "B")));
            Assert.That((store.Reads, store.WriteCalls), Is.EqualTo((2, 0)));
            Assert.That(flow.StatusMessage, Is.Not.Empty);

            // 次の新規開始：失うセーブがあれば確かめ、読めなければ保留する。どちらも書かない
            if (replaced == null) { return; }
            var kept = store.Memory.Content;
            Do(flow, Intent.StartNew());
            Assert.That((flow.Screen, store.Memory.Content, store.WriteCalls), Is.EqualTo((replaced == "ロック" ? ScreenState.Playing : ScreenState.Confirm, kept, 0)));
            if (replaced != "B") { return; }
            Do(flow, Intent.ConfirmNo());
            Assert.That(flow.FoundSave, Is.True);

            // 再試行：今ある B から、B の中身のまま始まる。起動し直しても同じ
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That((flow.Screen, flow.FoundSave, store.Memory.Content), Is.EqualTo((ScreenState.Playing, false, _b)));
            Assert.That(flow.Game!.ComputeHash(), Is.EqualTo(Read(_b).ComputeHash()));
            var again = NewFlow(store, new FakeClock(T0 + elapsed));
            Assert.That(Do(again, Intent.ContinueSave()), Is.True);
            Assert.That(again.Game!.ComputeHash(), Is.EqualTo(Read(_b).ComputeHash()));
        }

        /// <summary>書けたのに失敗と返る・例外になる保存領域でも、次は書けた中身から数えるので二重に精算しない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteThatLandedButReportedFailure_IsNotPaidTwice(bool throws)
        {
            var store = new ProbeStore(new MemorySaveStore { Content = _a });
            var clock = new FakeClock(T0 + 100);
            var flow = NewFlow(store, clock);
            store.LandThenFail = true;
            store.Throws = throws;
            if (throws) { Assert.Throws<IOException>(() => Do(flow, Intent.ContinueSave())); }
            else { Assert.That(Do(flow, Intent.ContinueSave()), Is.False); }
            Assert.That((flow.Screen, flow.Game), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null)));
            store.LandThenFail = false;
            clock.Advance(10);
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That(flow.Game!.Balance, Is.EqualTo(135m));
        }

        [TestCase(-300, OfflineStatus.RejectedNegative, 0, 1)]
        [TestCase(0, OfflineStatus.NoElapsed, 0, 1)]
        [TestCase(1, OfflineStatus.Applied, 1, 1)]
        [TestCase(86_400, OfflineStatus.Applied, 86_400, 1)]
        [TestCase(86_401, OfflineStatus.AppliedClamped, 86_400, 1)]
        [TestCase(3_000_000_000, OfflineStatus.AppliedClamped, 86_400, 1)]
        public void FoundSave_KeepsTheTimeRules(long elapsed, OfflineStatus status, long applied, int writes)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var clock = new FakeClock(T0 + elapsed);
            var flow = NewFlow(store, clock);
            store.ReadFailure = null;
            Do(flow, Intent.RereadSave());
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            var result = flow.LastOfflineResult!.Value;
            Assert.That((result.Status, result.Produced, store.Writes), Is.EqualTo((status, (decimal)applied, writes)));
            Assert.That(flow.Game!.LastSavedUtcSeconds, Is.EqualTo(Math.Max(T0, T0 + elapsed)));
            Assert.That((flow.FoundSave, flow.SaveHoldNotice), Is.EqualTo((false, "")));

            // 精算が要らなければ、引き継ぎは同じ中身の書き直しで、時刻も動かさない
            if (applied == 0) { Assert.That(store.Content, Is.EqualTo(_a)); }

            // 引き継いだので、以後は確かめずに保存できる
            Assert.That(flow.Apply(Intent.ManualSave()), Is.True);
            Assert.That(Read(store.Content).Balance, Is.EqualTo(25m + applied));
        }

        /// <summary>経過のない・巻き戻った時刻では書かないので、書けない保存領域でも今までどおり続けられる。</summary>
        [TestCase(0)]
        [TestCase(-300)]
        public void ContinueWithoutSettlementNeedsNoWrite(long elapsed)
        {
            var store = new MemorySaveStore { Content = _a, WriteFailure = "書けません" };
            var flow = NewFlow(store, new FakeClock(T0 + elapsed));
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That(flow.Game!.Balance, Is.EqualTo(25m));
        }

        /// <summary>見つけたセーブを引き継げなければ、精算が要らなくても始めない。見つけたまま残り、書けるようになれば始められる。</summary>
        [Test]
        public void FoundSaveThatCannotBeTakenOver_StaysFound()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var clock = new FakeClock(T0);
            var flow = NewFlow(store, clock);
            store.ReadFailure = null;
            Do(flow, Intent.RereadSave());
            store.WriteFailure = "書けません";
            for (var i = 0; i < 3; i++)
            {
                Assert.That(Do(flow, Intent.ContinueSave()), Is.False);
                Assert.That((flow.Screen, flow.Game, flow.FoundSave, store.Content), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, true, _a)));
                Assert.That(Has(flow.StatusMessage, "書けません"), Is.True);
            }

            store.WriteFailure = null;
            clock.Advance(30);
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            Assert.That((flow.Game!.Balance, flow.FoundSave), Is.EqualTo((55m, false)));
            var again = NewFlow(store, clock);
            Do(again, Intent.ContinueSave());
            Assert.That(again.Game!.Balance, Is.EqualTo(55m));
        }

        // ---- 連打 ----

        /// <summary>同じ操作を続けて届けても、確認を素通りしない・2 回精算しない。</summary>
        [Test]
        public void MashingNeverOverwrites()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store, new FakeClock(T0 + 100));
            store.ReadFailure = null;

            // 「読み直す」の連打が「つづきから」に当たらない
            for (var i = 0; i < 10; i++) { flow.Apply(flow.DefaultTitleIntent); }
            Assert.That((flow.Screen, flow.FoundSave, store.Writes), Is.EqualTo((ScreenState.Title, true, 0)));

            // 「さいしょから」の連打が「はい」に当たらず、開いた直後の「はい」も「やめる」も効かない
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            for (var i = 0; i < 10; i++)
            {
                Assert.That(flow.Apply(Intent.StartNew()), Is.False);
                Assert.That(flow.Apply(Intent.ConfirmYes()), Is.False);
                Assert.That(flow.Apply(Intent.ConfirmNo()), Is.False);
            }

            Assert.That((flow.Screen, store.Content), Is.EqualTo((ScreenState.Confirm, _a)));

            // 「はい」「やめる」の 2 回目は何もしない
            Do(flow, Intent.ConfirmNo());
            Assert.That(flow.Apply(Intent.ConfirmYes()), Is.False);
            Assert.That(flow.Apply(Intent.StartNew()), Is.False);
            Assert.That(flow.Apply(Intent.ContinueSave()), Is.False);
            Do(flow, Intent.ContinueSave());
            for (var i = 0; i < 10; i++) { Assert.That(flow.Apply(Intent.ContinueSave()), Is.False); }
            Assert.That((flow.Game!.Balance, store.Writes), Is.EqualTo((125m, 1)));
        }

        /// <summary>一時停止から開いた確認を閉じた直後に、下にある「保存せずタイトルへ」へ当たらない。</summary>
        [Test]
        public void ClosingTheConfirmDoesNotLeakToThePauseMenu()
        {
            var store = new MemorySaveStore { Content = Broken, ReadFailure = Locked };
            var flow = NewFlow(store, new FakeClock(T0));
            Do(flow, Intent.StartNew());
            store.ReadFailure = null;
            flow.Apply(Intent.Pause());
            Do(flow, Intent.ManualSave());
            Do(flow, Intent.ConfirmNo());
            Assert.That(flow.Apply(Intent.ReturnToTitle()), Is.False);
            Assert.That(flow.Apply(Intent.SaveAndReturnToTitle()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Paused));
            Assert.That(Do(flow, Intent.ReturnToTitle()), Is.True);
        }

        /// <summary>
        /// 確認を閉じてから 0.8 秒は、どの画面に戻っても選ぶ操作を全て捨てる。
        /// 生産・固定刻み・自動の保存は止めない。過ぎれば元どおり受け付ける。
        /// </summary>
        [TestCase(ScreenState.Playing, false)]
        [TestCase(ScreenState.Playing, true)]
        [TestCase(ScreenState.Paused, false)]
        [TestCase(ScreenState.Paused, true)]
        [TestCase(ScreenState.Result, false)]
        [TestCase(ScreenState.Result, true)]
        [TestCase(ScreenState.Title, false)]
        public void AfterTheConfirmCloses_ChoicesAreDroppedForAWhile(ScreenState from, bool yes)
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 100m;
            var store = new MemorySaveStore { Content = Broken, ReadFailure = Locked };
            var flow = new IncrementalFlow(config, store, new FakeClock(T0));
            if (from != ScreenState.Title)
            {
                Do(flow, Intent.StartNew());
                for (var i = 0; i < (from == ScreenState.Result ? 100 : 50); i++) { flow.Apply(Intent.ClickProduce()); }
                if (from == ScreenState.Paused) { flow.Apply(Intent.Pause()); }
            }

            store.ReadFailure = null;
            Do(flow, from == ScreenState.Title ? Intent.StartNew() : Intent.ManualSave());
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm));
            Do(flow, yes ? Intent.ConfirmYes() : Intent.ConfirmNo());
            Assert.That(flow.Screen, Is.EqualTo(from));
            var (content, writes, balance) = (store.Content, store.Writes, flow.Game?.Balance);

            var choices = new[]
            {
                Intent.ManualSave(), Intent.Pause(), Intent.Resume(), Intent.SaveAndReturnToTitle(), Intent.ReturnToTitle(),
                Intent.StartNew(), Intent.ContinueSave(), Intent.RereadSave(), Intent.OpenHowToPlay(),
                Intent.ConfirmYes(), Intent.ConfirmNo(), Intent.BuyFacility(0), Intent.BuyUpgrade(0),
            };
            for (var round = 0; round < 3; round++)
            {
                foreach (var choice in choices)
                {
                    Assert.That((flow.Apply(choice), flow.Screen), Is.EqualTo((false, from)), choice.Kind.ToString());
                }

                flow.StepRealTime(0.25f);
            }

            Assert.That((store.Content, store.Writes, flow.Game?.Balance), Is.EqualTo((content, writes, balance)));

            // 止めないもの
            if (from == ScreenState.Playing)
            {
                var ticks = flow.Game!.OnlineTicks;
                Assert.That(flow.StepRealTime(0.02f), Is.GreaterThan(0));
                Assert.That(flow.Game!.OnlineTicks, Is.GreaterThan(ticks));
                Assert.That(flow.Apply(Intent.ClickProduce()), Is.True);
            }

            if (from != ScreenState.Title)
            {
                Assert.That(flow.IsInputReady, Is.False);
                Assert.That((flow.Apply(Intent.AutoSave()), flow.Screen, store.Writes), Is.EqualTo((yes, from, yes ? writes + 1 : writes)));
            }

            // 過ぎれば受け付ける
            flow.StepRealTime(0.1f);
            var next = from == ScreenState.Playing ? Intent.Pause() : from == ScreenState.Paused ? Intent.Resume() : from == ScreenState.Result ? Intent.ManualSave() : Intent.OpenHowToPlay();
            Assert.That(flow.Apply(next) || flow.Screen == ScreenState.Confirm, Is.True);
        }

        /// <summary>結果画面で保留していたら、理由を出し、確かめて保存できる。もう一度遊んでも守りは続く。</summary>
        [Test]
        public void ResultWhileHeld_CanBeSavedAfterConfirming()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 3m;
            var store = new MemorySaveStore { Content = Broken, ReadFailure = Locked };
            var flow = new IncrementalFlow(config, store, new FakeClock(T0));
            Do(flow, Intent.StartNew());
            store.ReadFailure = null;
            for (var i = 0; i < 3; i++) { flow.Apply(Intent.ClickProduce()); }
            Assert.That((flow.Screen, flow.IsResultSaved, flow.SaveHoldNotice.Length > 0, store.Content), Is.EqualTo((ScreenState.Result, false, true, Broken)));
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.GoalReached));
            Do(flow, Intent.ManualSave());
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.True);
            Assert.That((flow.Screen, flow.IsResultSaved, store.Writes), Is.EqualTo((ScreenState.Result, true, 1)));

            // 保存し直しに失敗したら、保存済みとは見せない
            store.WriteFailure = "書けません";
            Assert.That(Do(flow, Intent.ManualSave()), Is.False);
            Assert.That(flow.IsResultSaved, Is.False);
            store.WriteFailure = null;

            // 自分の結果のセーブは、もう一度遊ぶときに確かめない（今までどおり）
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            Assert.That((flow.Screen, store.Writes), Is.EqualTo((ScreenState.Playing, 2)));
        }

        /// <summary>
        /// 確認を閉じた直後の停止の間に目標へ届いても、K の連打で確認を開き直さない。
        /// 停止が過ぎてから届いたら、直後の K もすぐ受け付ける。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ReachingTheGoalAfterTheConfirm_DropsManualSaveOnlyWhileGuarded(bool waited)
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 3m;
            var store = new MemorySaveStore { Content = Broken, ReadFailure = Locked };
            var flow = new IncrementalFlow(config, store, new FakeClock(T0));
            Do(flow, Intent.StartNew());
            store.ReadFailure = null;
            flow.Apply(Intent.ManualSave());
            Do(flow, Intent.ConfirmNo());
            if (waited) { flow.StepFixedTicks(IncrementalConfig.TickRate); }
            for (var i = 0; i < 3; i++) { flow.Apply(Intent.ClickProduce()); }
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Result));
            flow.Apply(Intent.ManualSave());
            Assert.That(flow.Screen, Is.EqualTo(waited ? ScreenState.Confirm : ScreenState.Result));
            if (waited) { return; }
            Do(flow, Intent.ManualSave());
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm));
        }

        /// <summary>結果画面の保存の案内は、最後の保存で分かった理由と次の操作だけを持つ。</summary>
        [Test]
        public void ResultSaveNotice_FollowsTheLastSaveOnly()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 3m;
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = new IncrementalFlow(config, store, new FakeClock(T0));
            Do(flow, Intent.StartNew());
            Assert.That(flow.Apply(Intent.BuyFacility(0)), Is.False);
            for (var i = 0; i < 3; i++) { flow.Apply(Intent.ClickProduce()); }
            Assert.That(flow.ResultSaveNotice, Is.EqualTo("クリア状態の保存が未完了です。\n" + flow.SaveHoldNotice));

            // 読めないまま K：読めない理由も出る
            Do(flow, Intent.ManualSave());
            Assert.That(Has(flow.ResultSaveNotice, Locked) && Has(flow.ResultSaveNotice, flow.SaveHoldNotice), Is.True);

            // 壊れたセーブが見えた：確認中は出さず、やめると今の理由だけになる
            store.ReadFailure = null;
            store.Content = Broken;
            Do(flow, Intent.ManualSave());
            Assert.That((flow.Screen, flow.ResultSaveNotice), Is.EqualTo((ScreenState.Confirm, "")));
            Do(flow, Intent.ConfirmNo());
            Assert.That(Has(flow.ResultSaveNotice, Locked), Is.False);
            Assert.That(Has(flow.ResultSaveNotice, "作り直しを確認"), Is.True);

            // 上書きの失敗・差し替えの検出：理由と、まだ守っていることの両方
            store.WriteFailure = "ディスクがいっぱいです";
            Do(flow, Intent.ManualSave());
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.False);
            Assert.That(Has(flow.ResultSaveNotice, "ディスクがいっぱいです") && Has(flow.ResultSaveNotice, "作り直しを確認"), Is.True);
            store.WriteFailure = null;
            Do(flow, Intent.ManualSave());
            store.Content = Broken2;
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.False);
            Assert.That(Has(flow.ResultSaveNotice, "変わりました") && !Has(flow.ResultSaveNotice, "ディスク"), Is.True);

            // 上書きできたら消え、自分のセーブになった後の失敗では K の案内に替わる
            Do(flow, Intent.ManualSave());
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.True);
            Assert.That(flow.ResultSaveNotice, Is.Empty);
            store.WriteFailure = "書けません";
            Do(flow, Intent.ManualSave());
            Assert.That(flow.ResultSaveNotice, Is.EqualTo("保存に失敗しました：書けません\nK でもう一度保存できます。"));

            // もう一度遊んで目標に届くまでに、前の試合の失敗は残らない
            Do(flow, Intent.StartNew());
            store.WriteFailure = null;
            Assert.That(flow.ResultSaveNotice, Is.Empty);
            for (var i = 0; i < 3; i++) { flow.Apply(Intent.ClickProduce()); }
            Assert.That((flow.Screen, flow.ResultSaveNotice), Is.EqualTo((ScreenState.Result, "")));
        }

        // ---- 実ファイル ----

        [Test]
        public void RealFile_LockRecoverSettleAndRestart()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game078-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "incremental.sav");
                File.WriteAllText(path, _a);
                var clock = new FakeClock(T0 + 100);
                IncrementalFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = NewFlow(FileStore(path), clock);
                    Assert.That((flow.SaveStatus, flow.CanReread), Is.EqualTo((SaveSlotStatus.IoFailed, true)));
                    Do(flow, Intent.RereadSave());
                    Do(flow, Intent.StartNew());
                    flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks);
                    flow.Apply(Intent.Pause());
                    Do(flow, Intent.ReturnToTitle());
                    Assert.That(flow.SaveStatus, Is.EqualTo(SaveSlotStatus.IoFailed));
                }

                Assert.That(File.ReadAllText(path), Is.EqualTo(_a));
                Do(flow, Intent.RereadSave());
                Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
                Assert.That(flow.Game!.Balance, Is.EqualTo(125m));

                // 再起動：同じ時刻では増えず、進んだ分だけ増える
                var second = NewFlow(FileStore(path), clock);
                Do(second, Intent.ContinueSave());
                Assert.That(second.Game!.Balance, Is.EqualTo(125m));
                clock.Advance(40);
                var third = NewFlow(FileStore(path), clock);
                Do(third, Intent.ContinueSave());
                Assert.That(third.Game!.Balance, Is.EqualTo(165m));

                // 確認中の差し替え
                var fourth = NewFlow(FileStore(path), clock);
                Do(fourth, Intent.StartNew());
                File.WriteAllText(path, _b);
                Assert.That(Do(fourth, Intent.ConfirmYes()), Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo(_b));
                Assert.That(Directory.GetFiles(folder).Length, Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private static FileSaveStore FileStore(string path) => new(path, IncrementalSaveCodec.MaxFileBytes);

        /// <summary>読み書きの回数を数え、読んだ直後の差し替えと、書けたのに失敗する書き込みを起こす。</summary>
        private sealed class ProbeStore : ISaveStore
        {
            public ProbeStore(MemorySaveStore memory) => Memory = memory;

            public MemorySaveStore Memory { get; }

            public int Reads { get; set; }

            public int WriteCalls { get; private set; }

            public Action? AfterRead { get; set; }

            public bool LandThenFail { get; set; }

            public bool Throws { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                Reads++;
                var status = Memory.TryRead(out content, out failure);
                AfterRead?.Invoke();
                AfterRead = null;
                return status;
            }

            public bool TryWrite(string content, out string failure)
            {
                WriteCalls++;
                var ok = Memory.TryWrite(content, out failure);
                if (!LandThenFail) { return ok; }
                failure = "書いた後に失敗しました";
                return Throws ? throw new IOException(failure) : false;
            }

            public bool TryDelete(out string failure) => throw new NotSupportedException();
        }

        [Test]
        public void ConfirmGuardEndsAtPointEightSeconds([Values(-1, 0, 1)] int offset)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store, new FakeClock(T0));
            Assert.That(Do(flow, Intent.StartNew()), Is.True);
            flow.StepFixedTicks((IncrementalConfig.TickRate * 4 / 5) + offset);
            Assert.That(flow.Apply(Intent.ConfirmYes()), Is.EqualTo(offset >= 0));
            Assert.That(store.Writes, Is.EqualTo(offset >= 0 ? 1 : 0));
            Assert.That(NewFlow(store, new FakeClock(T0)).CanContinue, Is.EqualTo(offset >= 0));
        }
    }
}
