using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>クリア記録の合算・未保存の件数・例外：どの順に失敗しても、1 回のクリアを 1 回だけ、起きた時点の値で残す。</summary>
    public sealed class ClearRecordTests
    {
        private static string Stored(int clears, long ticks, int caught) => new Records(clears, ticks, caught).Encode();

        private static void ShowsUnsaved(KeeperFlow f, int count)
        {
            Assert.That(f.HasUnsavedRecords, Is.EqualTo(count > 0));
            Assert.That(f.RecordNotice.Contains($"クリアが {count} 回", StringComparison.Ordinal), Is.EqualTo(count > 0), f.RecordNotice);
        }

        [Test]
        public void DifferentBestsFromSeveralUnsavedClearsAreAllKept()
        {
            var before = Stored(10, 100_000, 5);
            var (save, records) = (new ProbeStore(), new ProbeStore(before) { ReadFailure = SaveSteps.Locked });
            var f = SaveSteps.NewFlow(save, records);
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 90_000, caught: 3));
            var (fast, few) = (f.ResultTicks, f.World!.CaughtCount);
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 120_000, caught: 6));
            Assert.That((fast < 100_000, few < 5, f.ResultTicks > 100_000, f.World!.CaughtCount), Is.EqualTo((true, true, true, 6)), "速いが少ない・遅いが多い");
            Assert.That((records.Content, records.WriteCalls), Is.EqualTo((before, 0)));
            ShowsUnsaved(f, 2);
            Assert.That(SaveSteps.Numbers(f.Records), Is.EqualTo((2, fast, 6)));

            records.ReadFailure = null;
            SaveSteps.Choose(f, SaveSteps.Retry);
            Assert.That(SaveSteps.Numbers(SaveSteps.Decode(records.Content)), Is.EqualTo((12, fast, 6)));
            Assert.That((records.WriteCalls, f.RecordNotice), Is.EqualTo((1, "")));
            Assert.That(f.ResultNotice, Is.EqualTo("クリアの記録を 保存した"));
        }

        /// <summary>同じ冒険のセーブから 2 回クリアするのは、2 回の正当な再プレイ。通算はセーブと一緒に戻らない。</summary>
        [Test]
        public void ReplayingAnOldAdventure_AddsAClearAndNeverRewindsTheRecords()
        {
            var (save, records) = (new ProbeStore(), new ProbeStore());
            var f = SaveSteps.NewFlow(save, records);
            var old = SaveSteps.Adventure(ticks: 50_000, caught: 4);
            for (int i = 1; i <= 3; i++)
            {
                SaveSteps.ClearFrom(f, save, old);
                Assert.That(SaveSteps.Decode(records.Content).Clears, Is.EqualTo(i));
                var written = records.Content;
                f.StepTicks(600);
                Assert.That((records.WriteCalls, records.Content), Is.EqualTo((i, written)), "結果を眺めても増えない");
            }

            Assert.That(save.Content, Is.EqualTo(old));
        }

        [Test]
        public void ClearsWhileWritingFails_AreCountedOnceAcrossTheTitleAndReplays([Values] bool throws)
        {
            var records = new ProbeStore(Stored(4, 1_000_000, 2)) { WriteFailure = throws ? null : SaveSteps.Full, WriteThrows = throws };
            var f = SaveSteps.NewFlow(records: records);
            var ticks = new List<long>();
            for (int i = 1; i <= 3; i++)
            {
                Quietly(f, () => SaveSteps.QuickClear(f, i * 1000));
                ticks.Add(f.ResultTicks);
                ShowsUnsaved(f, i);
                Quietly(f, () => SaveSteps.Choose(f, SaveSteps.Retry));
                ShowsUnsaved(f, i);
                SaveSteps.Choose(f, SaveSteps.ToTitle);
                Quietly(f, () => SaveSteps.Choose(f, SaveSteps.Retry));
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
                ShowsUnsaved(f, i);
                Assert.That(SaveSteps.Numbers(SaveSteps.Decode(records.Content)), Is.EqualTo((4, 1_000_000L, 2)));
            }

            (records.WriteFailure, records.WriteThrows) = (null, false);
            SaveSteps.Choose(f, SaveSteps.Retry);
            var r = SaveSteps.Decode(records.Content);
            Assert.That((r.Clears, r.BestTicks), Is.EqualTo((7, ticks.Min())));
            Assert.That((f.RecordNotice, SaveSteps.Has(f, SaveSteps.Retry)), Is.EqualTo(("", false)));
        }

        /// <summary>保存先の例外を受け止めて続ける（Unity では次のフレームが来る）。</summary>
        private static void Quietly(KeeperFlow f, Action act)
        {
            try
            {
                act();
            }
            catch (NotSupportedException)
            {
                f.FlushIntents();
            }
        }

        [Test]
        public void CountSaturates_ButBestsAndTheUnsavedCountStayRight()
        {
            var (save, records) = (new ProbeStore(), new ProbeStore(Stored(int.MaxValue - 1, 100_000, 2)) { WriteFailure = SaveSteps.Full });
            var f = SaveSteps.NewFlow(save, records);
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 200_000, caught: 6));
            ShowsUnsaved(f, 1);
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 50_000, caught: 1));
            var best = f.ResultTicks;
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 300_000, caught: 1));
            Assert.That(f.Records.Clears, Is.EqualTo(int.MaxValue));
            ShowsUnsaved(f, 3);
            records.WriteFailure = null;
            SaveSteps.Choose(f, SaveSteps.Retry);
            Assert.That(SaveSteps.Numbers(SaveSteps.Decode(records.Content)), Is.EqualTo((int.MaxValue, best, 6)));

            // 飽和した後も、最短と最多は更新する
            SaveSteps.ClearFrom(f, save, SaveSteps.Adventure(ticks: 10_000, caught: 1));
            Assert.That(SaveSteps.Numbers(SaveSteps.Decode(records.Content)), Is.EqualTo((int.MaxValue, f.ResultTicks, 6)));
        }

        [Test]
        public void BestTicksKeepTheWholeLong()
        {
            var records = new ProbeStore(Stored(1, long.MaxValue, 1));
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f, (1L << 53) + 1);
            Assert.That(f.ResultTicks, Is.GreaterThan(1L << 53));
            Assert.That(SaveSteps.Decode(records.Content).BestTicks, Is.EqualTo(f.ResultTicks));
        }

        [Test]
        public void ExceptionWhileRecording_StillShowsTheResultAndCountsOnce([Values("読む", "書く")] string where, [Values] bool frame)
        {
            var records = new ProbeStore(Stored(4, 1_000_000, 2)) { ReadFailure = where == "読む" ? SaveSteps.Locked : null };
            var f = SaveSteps.NewFlow(records: records);
            records.ReadFailure = null;
            (records.ReadThrows, records.WriteThrows) = (where == "読む", where == "書く");
            SaveSteps.StartNew(f);
            SaveSteps.Read(f);
            SaveSteps.Boost(f.World!);
            Exception? thrown = null;
            var pilot = new Autopilot();
            for (int i = 0; i < 100_000 && thrown == null; i++)
            {
                pilot.Step(f);
                try
                {
                    if (frame) { f.UpdateFrame(1.0 / 60); }
                    else { f.StepTicks(1); }
                }
                catch (NotSupportedException error)
                {
                    thrown = error;
                }
            }

            Assert.That(thrown, Is.SameAs(records.LastInjected), "例外は元のまま伝える");
            Assert.That((f.Screen, f.World!.Mode, f.ResultTicks), Is.EqualTo((FlowScreen.Result, WorldMode.Cleared, f.World.PlayTicks)));
            Assert.That(SaveSteps.Has(f, SaveSteps.Retry) && SaveSteps.Has(f, SaveSteps.ToTitle), Is.True);
            ShowsUnsaved(f, 1);
            var ticks = f.ResultTicks;
            for (int i = 0; i < 300; i++) { f.UpdateFrame(1.0 / 60); }
            ShowsUnsaved(f, 1);

            (records.ReadThrows, records.WriteThrows) = (false, false);
            SaveSteps.Choose(f, SaveSteps.Retry);
            Assert.That(SaveSteps.Numbers(SaveSteps.Decode(records.Content)), Is.EqualTo((5, ticks, Math.Max(2, f.World.CaughtCount))));
        }

        // ---- つくりなおし ----

        [Test]
        public void VanishedRecordsAreNotRecreatedWithoutAsking()
        {
            var records = new ProbeStore(Stored(4, 1_000_000, 2)) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(records: records);
            Assert.That(SaveSteps.Has(f, SaveSteps.Remake), Is.False, "後で読めるかもしれない間は、つくりなおさせない");
            (records.ReadFailure, records.Content) = (null, null);
            SaveSteps.QuickClear(f);
            Assert.That((records.Content, records.WriteCalls), Is.EqualTo(((string?)null, 0)));
            Assert.That(f.RecordNotice.Contains("見つからなくなりました", StringComparison.Ordinal), Is.True, f.RecordNotice);
            Assert.That(f.RecordNotice.Contains("そのまま 残して", StringComparison.Ordinal), Is.False, "無い物を残しているとは言わない");
            SaveSteps.Choose(f, SaveSteps.Remake);
            SaveSteps.Choose(f, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Decode(records.Content).Clears, Is.EqualTo(1));
            Assert.That(f.RecordNotice, Is.Empty);
        }

        [Test]
        public void RecordsThatComeBackWhileAsking_AreMergedOrLeftAlone([Values] bool unsaved)
        {
            var good = Stored(4, 1_000_000, 2);
            var records = new ProbeStore(SaveSteps.BrokenRecords);
            var f = SaveSteps.NewFlow(records: records);
            if (unsaved) { SaveSteps.QuickClear(f); }
            var reject = f.Cues.Reject;
            SaveSteps.Choose(f, SaveSteps.Remake);
            records.Content = good;
            SaveSteps.Choose(f, SaveSteps.RemakeYes);
            Assert.That(records.WriteCalls, Is.EqualTo(unsaved ? 1 : 0), "戻った記録だけなら 1 バイトも書かない");
            Assert.That(SaveSteps.Decode(records.Content).Clears, Is.EqualTo(unsaved ? 5 : 4));
            Assert.That(f.Records.Clears, Is.EqualTo(unsaved ? 5 : 4));
            Assert.That((f.RecordNotice, f.Cues.Reject - reject, records.DeleteCalls), Is.EqualTo(("", 0, 0)));
        }

        /// <summary>未保存がないまま読めるようになった記録は、タイトルへ戻るだけで出る。書かない。</summary>
        [Test]
        public void ReadingAgainOnTheTitleNeverWrites()
        {
            var records = new ProbeStore(Stored(4, 1_000_000, 2)) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.Choose(f, "あそびかた");
            records.ReadFailure = null;
            SaveSteps.Key(f, InputButton.Cancel);
            Assert.That((f.Records.Clears, f.RecordNotice, records.WriteCalls, records.DeleteCalls), Is.EqualTo((4, "", 0, 0)));
        }

        /// <summary>記録しないクリア（眺める自動プレイ）の結果には、記録を読めなくても、足すもののない復旧の項目を出さない。</summary>
        [Test]
        public void AutoplayClearWithProtectedRecords_OffersNoRecoveryOnTheResult()
        {
            var records = new ProbeStore(SaveSteps.BrokenRecords);
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.StartNew(f);
            SaveSteps.Read(f);
            SaveSteps.Boost(f.World!);
            f.AutoplayActive = true;
            SaveSteps.Finish(f);
            Assert.That(f.Items.Select(m => m.Label), Is.EqualTo(new[] { SaveSteps.ToTitle }));
            Assert.That((f.HasUnsavedRecords, records.WriteCalls, records.Content), Is.EqualTo((false, 0, SaveSteps.BrokenRecords)));
        }

        [Test]
        public void RemakeThatFailsKeepsEverything([Values("書けない", "書く例外", "読めなくなる")] string how)
        {
            var records = new ProbeStore(SaveSteps.BrokenRecords);
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f);
            SaveSteps.Choose(f, SaveSteps.Remake);
            SaveSteps.MoveTo(f, SaveSteps.RemakeYes);
            records.WriteFailure = how == "書けない" ? SaveSteps.Full : null;
            records.WriteThrows = how == "書く例外";
            records.ReadFailure = how == "読めなくなる" ? SaveSteps.Locked : null;
            var reject = f.Cues.Reject;
            Quietly(f, () => SaveSteps.Now(f, InputButton.Confirm));
            Assert.That((f.Screen, records.Content, f.Cues.Reject - reject), Is.EqualTo((FlowScreen.Result, SaveSteps.BrokenRecords, 1)));
            ShowsUnsaved(f, 1);
            Assert.That(SaveSteps.Has(f, SaveSteps.Remake), Is.EqualTo(how != "読めなくなる"));
            (records.WriteFailure, records.WriteThrows, records.ReadFailure) = (null, false, null);
            SaveSteps.Choose(f, SaveSteps.Retry);
            Assert.That(records.Content, Is.EqualTo(SaveSteps.BrokenRecords), "前の確認を次の保存に使わない");
        }

        // ---- 連打 ----

        /// <summary>タイトルで記録を操作した直後の連打で、カーソルが移った先の「はじめから」「つづきから」を選ばない。</summary>
        [Test]
        public void MashingAfterARetryOnTheTitle_DoesNotStartAGame([Values] bool fails, [Values] bool remake)
        {
            var records = new ProbeStore(remake ? SaveSteps.BrokenRecords : null) { WriteFailure = SaveSteps.Full };
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f);
            SaveSteps.Choose(f, SaveSteps.ToTitle);
            if (!fails) { records.WriteFailure = null; }
            if (remake) { SaveSteps.Choose(f, SaveSteps.Remake); }
            SaveSteps.MoveTo(f, remake ? SaveSteps.RemakeYes : SaveSteps.Retry);
            var writes = records.WriteCalls;
            f.StepTicks(KeeperFlow.GuardTicks);
            for (int i = 0; i < KeeperFlow.GuardTicks; i++)
            {
                f.Tap(InputButton.Confirm);
                f.StepTicks(1);
            }

            Assert.That((f.Screen, records.WriteCalls - writes, f.HasUnsavedRecords), Is.EqualTo((FlowScreen.Title, 1, fails)));
            SaveSteps.Now(f, InputButton.Down);
            Assert.That(f.Cursor, Is.EqualTo(1), "方向キーは止めない");
        }

        [Test]
        public void MashingOnTheResult_NeverRemakes()
        {
            var records = new ProbeStore(SaveSteps.BrokenRecords);
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f);
            for (int i = 0; i < 300; i++)
            {
                f.Tap(InputButton.Confirm);
                f.StepTicks(1);
            }

            Assert.That((f.Screen, records.Content, records.WriteCalls), Is.EqualTo((FlowScreen.Result, SaveSteps.BrokenRecords, 0)));
            ShowsUnsaved(f, 1);
        }
    }
}
