using System;
using NUnit.Framework;

namespace SaveText.Tests
{
    public sealed class TallySaveTests
    {
        private static readonly BestTime _old = new(500, 9);
        private static readonly BestTime _play = new(300, 1);

        /// <summary>例外を切り替えられる通算記録（空が default と違う BestTime）。</summary>
        private sealed class Rig
        {
            public readonly ProbeStore Store = new();

            public Func<BestTime, BestTime, bool> MergeThrows { get; set; } = (_, _) => false;

            public bool EncodeThrows { get; set; }

            public bool DecodeThrows { get; set; }

            public TallySave<BestTime> Open() => new(
                Store,
                BestTime.Empty,
                v => EncodeThrows ? throw new InjectedException() : BestTime.Encode(v),
                Decode,
                (a, b) => MergeThrows(a, b) ? throw new InjectedException() : BestTime.Merge(a, b));

            public BestTime Disk()
            {
                Assert.That(BestTime.Decode(Store.Content!, out var value, out var reason), Is.True, reason);
                return value;
            }

            private bool Decode(string content, out BestTime value, out string reason) =>
                DecodeThrows ? throw new InjectedException() : BestTime.Decode(content, out value, out reason);
        }

        private static Rig WithOldRecord() => new() { Store = { Content = BestTime.Encode(_old) } };

        private static void State(TallySave<BestTime> tally, int best, int clears, bool unsaved, ExistingSave existing)
        {
            Assert.That(tally.Total, Is.EqualTo(new BestTime(best, clears)));
            Assert.That(tally.HasUnsaved, Is.EqualTo(unsaved));
            Assert.That(tally.Existing, Is.EqualTo(existing));
        }

        /// <summary>
        /// 累計が飽和すると、累計と元の記録の差は 0 になる。未保存の件数は、未保存の分そのものからしか分からない。
        /// </summary>
        [Test]
        public void Unsaved_TellsTheUnsavedPart_EvenWhenTheTotalIsSaturated()
        {
            static bool Read(string text, out int value, out string reason)
            {
                reason = "数でない";
                return int.TryParse(text, out value);
            }

            var store = new ProbeStore { Content = "2147483646", WriteFailure = "容量不足" };
            var tally = new TallySave<int>(store, 0, v => v.ToString(System.Globalization.CultureInfo.InvariantCulture), Read, (a, b) => (int)Math.Min(int.MaxValue, (long)a + b));
            Assert.That(tally.Unsaved, Is.Zero);
            for (int i = 1; i <= 3; i++)
            {
                Assert.That(tally.Record(1).Saved, Is.False);
                Assert.That(tally.Total, Is.EqualTo(int.MaxValue), "1 回目から変わらない");
                Assert.That(tally.Unsaved, Is.EqualTo(i));
                tally.Save();
                Assert.That(tally.Unsaved, Is.EqualTo(i), "やり直しても増えない");
            }

            store.WriteFailure = null;
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That((tally.Total, tally.Unsaved, tally.HasUnsaved), Is.EqualTo((int.MaxValue, 0, false)));
        }

        [Test]
        public void NoRecord_StartsFromTheGivenEmpty()
        {
            var rig = new Rig();
            var tally = rig.Open();
            State(tally, int.MaxValue, 0, false, ExistingSave.Missing);
            Assert.That(tally.Record(_play).Saved, Is.True);
            State(tally, 300, 1, false, ExistingSave.Valid);
            Assert.That(tally.Record(new BestTime(400, 1)).Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 2)));
            Assert.That(rig.Open().Total, Is.EqualTo(new BestTime(300, 2)), "再起動");
        }

        [Test]
        public void T03_RepeatedWriteFailures_LoseNothing()
        {
            var rig = WithOldRecord();
            var tally = rig.Open();
            var before = rig.Store.Content;
            rig.Store.WriteFailure = "容量不足";
            for (int i = 1; i <= 4; i++)
            {
                Assert.That(tally.Record(_play).Status, Is.EqualTo(SaveWriteStatus.Failed));
                Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Failed), "保存し直しても増えない");
                State(tally, 300, 9 + i, true, ExistingSave.Valid);
                Assert.That(rig.Store.Content, Is.EqualTo(before));
            }

            rig.Store.WriteFailure = null;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.Save().Saved, Is.True);
                State(tally, 300, 13, false, ExistingSave.Valid);
                Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 13)));
            }
        }

        [Test]
        public void T04_UnreadableThenUnwritableThenRecovered_MergesOnce()
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var before = rig.Store.Content;
            var tally = rig.Open();
            State(tally, int.MaxValue, 0, false, ExistingSave.Unreadable);
            Assert.That(tally.Record(_play).Status, Is.EqualTo(SaveWriteStatus.Blocked));
            State(tally, 300, 1, true, ExistingSave.Unreadable);
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));

            rig.Store.ReadFailure = null;
            rig.Store.WriteFailure = "容量不足";
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Failed));
                State(tally, 300, 10, true, ExistingSave.Valid);
                Assert.That(rig.Store.Content, Is.EqualTo(before));
            }

            Assert.That(tally.Record(_play).Status, Is.EqualTo(SaveWriteStatus.Failed));
            State(tally, 300, 11, true, ExistingSave.Valid);
            rig.Store.WriteFailure = null;
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That(tally.Save().Saved, Is.True);
            State(tally, 300, 11, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 11)));
        }

        [Test]
        public void T07_Remake_IsRefusedWhileOnlyIoFails()
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var before = rig.Store.Content;
            var tally = rig.Open();
            tally.Record(_play);
            Assert.That(tally.CanRemake, Is.False);
            Assert.That(tally.RemakeConfirmed().Status, Is.EqualTo(SaveWriteStatus.Blocked));
            State(tally, 300, 1, true, ExistingSave.Unreadable);
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
            Assert.That(rig.Store.Content, Is.EqualTo(before));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T07_Remake_ReplacesRejectedOrVanished_WithTheUnsavedPart(bool vanished)
        {
            var rig = new Rig { Store = { Content = "壊れている" } };
            var tally = rig.Open();
            tally.Record(_play);
            if (vanished)
            {
                rig.Store.Content = null;
                Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Blocked), "消えても黙って作らない");
            }

            var before = rig.Store.Content;
            Assert.That(tally.Existing, Is.EqualTo(vanished ? ExistingSave.Vanished : ExistingSave.Rejected));
            Assert.That(tally.CanRemake, Is.True);
            rig.Store.WriteFailure = "容量不足";
            Assert.That(tally.RemakeConfirmed().Status, Is.EqualTo(SaveWriteStatus.Failed));
            rig.Store.WriteFailure = null;
            Assert.That(tally.HasUnsaved, Is.True);
            Assert.That(rig.Store.Content, Is.EqualTo(before));
            Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Blocked), "過去の確認を使わない");
            Assert.That(tally.Record(_play).Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(rig.Store.Content, Is.EqualTo(before));

            Assert.That(tally.RemakeConfirmed().Saved, Is.True);
            State(tally, 300, 2, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 2)));
            Assert.That(tally.CanRemake, Is.False);
        }

        [Test]
        public void T07_Remake_ReadsAgainFirst()
        {
            var rig = new Rig { Store = { Content = "壊れている" } };
            var tally = rig.Open();
            tally.Record(_play);
            rig.Store.ReadFailure = "ロック中";
            Assert.That(tally.CanRemake, Is.True);
            Assert.That(tally.RemakeConfirmed().Status, Is.EqualTo(SaveWriteStatus.Blocked), "確認の後で I/O の失敗に変わった");
            Assert.That(tally.Existing, Is.EqualTo(ExistingSave.Unreadable));
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));

            rig.Store.ReadFailure = null;
            Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(tally.CanRemake, Is.True);
            rig.Store.Content = BestTime.Encode(_old);
            Assert.That(tally.RemakeConfirmed().Saved, Is.True);
            State(tally, 300, 10, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 10)), "確認の後に読めたら合算する");
        }

        [Test]
        public void T07_Remake_DoesNotResetAGoodRecord()
        {
            var rig = WithOldRecord();
            var tally = rig.Open();
            Assert.That(tally.CanRemake, Is.False);
            Assert.That(tally.RemakeConfirmed().Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(_old));
        }

        [Test]
        public void T07_Remake_WithNothingUnsaved_WritesTheEmptyRecord()
        {
            var rig = new Rig { Store = { Content = "壊れている" } };
            var tally = rig.Open();
            Assert.That(tally.RemakeConfirmed().Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(BestTime.Empty));
        }

        /// <summary>確かめた後の 1 回の読み直しだけで決める。戻っていて足す分がなければ書かない。</summary>
        [Test]
        public void T07_RemakeUnlessRestored_DecidesFromOneRead(
            [Values("戻った", "破損", "消失", "読めない")] string found, [Values(true, false)] bool unsaved)
        {
            var rig = new Rig { Store = { Content = "壊れている" } };
            var tally = rig.Open();
            if (unsaved) { tally.Record(_play); }
            rig.Store.Content = found switch { "戻った" => BestTime.Encode(_old), "消失" => null, _ => "壊れている" };
            rig.Store.ReadFailure = found == "読めない" ? "ロック中" : null;
            var before = rig.Store.Content;
            var reads = rig.Store.Reads;
            var result = tally.RemakeUnlessRestored();
            Assert.That(rig.Store.Reads, Is.EqualTo(reads + 1));
            Assert.That(rig.Store.DeleteCalls, Is.EqualTo(0));
            if (found == "読めない")
            {
                Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.Blocked));
                Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
                Assert.That(rig.Store.Content, Is.EqualTo(before));
                Assert.That(tally.HasUnsaved, Is.EqualTo(unsaved));
            }
            else if (found == "戻った" && !unsaved)
            {
                Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.NotAttempted));
                Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
                Assert.That(rig.Store.Content, Is.SameAs(before));
                State(tally, 500, 9, false, ExistingSave.Valid);
            }
            else
            {
                Assert.That(result.Saved, Is.True);
                Assert.That(rig.Store.WriteCalls, Is.EqualTo(1));
                Assert.That(rig.Disk(), Is.EqualTo(
                    found == "戻った" ? new BestTime(300, 10) : unsaved ? _play : BestTime.Empty));
                Assert.That(tally.HasUnsaved, Is.False);
            }
        }

        [Test]
        public void T07_RemakeUnlessRestored_WritesNothingWhenThereIsNothingToDo()
        {
            foreach (var rig in new[] { WithOldRecord(), new Rig() })
            {
                var tally = rig.Open();
                rig.EncodeThrows = true;
                Assert.That(tally.RemakeUnlessRestored().Status, Is.EqualTo(SaveWriteStatus.NotAttempted));
                Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
            }
        }

        [Test]
        public void T13_Vanished_IsNotRecreatedSilently()
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            tally.Record(_play);
            rig.Store.ReadFailure = null;
            rig.Store.Content = null;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Blocked));
                State(tally, 300, 1, true, ExistingSave.Vanished);
            }

            Assert.That(rig.Store.Content, Is.Null);
            rig.Store.Content = BestTime.Encode(_old);
            Assert.That(tally.Save().Saved, Is.True, "戻ってきたら合算する");
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 10)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void T15_MergeThrowsInRecord_AcceptsNothing(bool firstMerge)
        {
            var rig = WithOldRecord();
            var tally = rig.Open();
            rig.Store.WriteFailure = "容量不足";
            tally.Record(_play);
            var before = rig.Store.Content;
            // 1 つ目は未保存分どうし、2 つ目は保存済みの分（9 回）との合算
            rig.MergeThrows = (a, _) => firstMerge ? a.Clears == 1 : a.Clears == 9;
            Assert.Throws<InjectedException>(() => tally.Record(new BestTime(100, 1)));
            State(tally, 300, 10, true, ExistingSave.Valid);
            Assert.That(rig.Store.Content, Is.EqualTo(before));

            rig.MergeThrows = (_, _) => false;
            rig.Store.WriteFailure = null;
            Assert.That(tally.Record(new BestTime(100, 1)).Saved, Is.True, "受理していないので渡し直す");
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(100, 11)));
        }

        [Test]
        public void T15_MergeThrowsAfterReloadingInRecord_AcceptsNothing()
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            tally.Record(_play);
            rig.Store.ReadFailure = null;
            rig.MergeThrows = (a, _) => a.Clears == 9;
            Assert.Throws<InjectedException>(() => tally.Record(new BestTime(100, 1)));
            State(tally, 300, 1, true, ExistingSave.Valid);
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));

            rig.MergeThrows = (_, _) => false;
            Assert.That(tally.Record(new BestTime(100, 1)).Saved, Is.True);
            State(tally, 100, 11, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(100, 11)), "二重に数えない");
        }

        [Test]
        public void T15_MergeThrowsAfterReloadingInSave_IsRetried()
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            tally.Record(_play);
            rig.Store.ReadFailure = null;
            rig.MergeThrows = (a, _) => a.Clears == 9;
            for (int i = 0; i < 3; i++)
            {
                Assert.Throws<InjectedException>(() => tally.Save());
                State(tally, 300, 1, true, ExistingSave.Valid);
                Assert.That(rig.Store.WriteCalls, Is.EqualTo(0), "合算できない間は書かない");
            }

            rig.MergeThrows = (_, _) => false;
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 10)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T15_EncodeOrWriteThrows_KeepsTheAcceptedPlay(bool storeThrows)
        {
            var rig = WithOldRecord();
            var tally = rig.Open();
            var before = rig.Store.Content;
            rig.EncodeThrows = !storeThrows;
            rig.Store.WriteThrows = storeThrows;
            Assert.Throws<InjectedException>(() => tally.Record(_play));
            State(tally, 300, 10, true, ExistingSave.Valid);
            Assert.Throws<InjectedException>(() => tally.Save());
            Assert.Throws<InjectedException>(() => tally.Record(_play));
            State(tally, 300, 11, true, ExistingSave.Valid);
            Assert.That(rig.Store.Content, Is.EqualTo(before));

            rig.EncodeThrows = false;
            rig.Store.WriteThrows = false;
            Assert.That(tally.Save().Saved, Is.True);
            State(tally, 300, 11, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 11)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T15_DecodeOrReadThrows_KeepsTheAcceptedPlay_AndNeverWrites(bool storeThrows)
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            rig.Store.ReadFailure = null;
            var before = rig.Store.Content;
            rig.DecodeThrows = !storeThrows;
            rig.Store.ReadThrows = storeThrows;
            Assert.Throws<InjectedException>(() => tally.Record(_play));
            State(tally, 300, 1, true, ExistingSave.Unreadable);
            Assert.Throws<InjectedException>(() => tally.Save());
            Assert.Throws<InjectedException>(() => tally.RemakeConfirmed());
            State(tally, 300, 1, true, ExistingSave.Unreadable);
            Assert.That(tally.CanRemake, Is.False);
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
            Assert.That(rig.Store.Content, Is.EqualTo(before));

            rig.DecodeThrows = false;
            rig.Store.ReadThrows = false;
            Assert.That(tally.Record(_play).Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, 11)));
        }

        /// <summary>読み直しだけでは、ファイルに触れない（失敗した分も含めて、試したことがない）。</summary>
        private static void OnlyRead(Rig rig, string? content)
        {
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(0));
            Assert.That(rig.Store.DeleteCalls, Is.EqualTo(0));
            Assert.That(rig.Store.Content, Is.EqualTo(content));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void T19_Reload_RestoresTheRecord_WithoutWriting(bool rejected, bool unsaved)
        {
            var rig = WithOldRecord();
            var good = rig.Store.Content;
            if (rejected) { rig.Store.Content = "壊れている"; }
            else { rig.Store.ReadFailure = "ロック中"; }
            var broken = rig.Store.Content;
            var tally = rig.Open();
            if (unsaved) { tally.Record(_play); }
            var (best, clears) = unsaved ? (300, 1) : (int.MaxValue, 0);
            var existing = rejected ? ExistingSave.Rejected : ExistingSave.Unreadable;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.ReloadIfProtected(), Is.EqualTo(existing), "まだ読めない");
                State(tally, best, clears, unsaved, existing);
                Assert.That(tally.ExistingReason, Is.Not.Empty);
                Assert.That(tally.CanRemake, Is.EqualTo(rejected));
                OnlyRead(rig, broken);
            }

            rig.Store.ReadFailure = null;
            rig.Store.Content = good;
            rig.EncodeThrows = true; // 符号化を呼ばない
            rig.Store.WriteThrows = true;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.ReloadIfProtected(), Is.EqualTo(ExistingSave.Valid));
                State(tally, unsaved ? 300 : 500, unsaved ? 10 : 9, unsaved, ExistingSave.Valid);
                Assert.That(tally.ExistingReason, Is.Empty);
                OnlyRead(rig, good);
            }

            Assert.That(rig.Open().Total, Is.EqualTo(_old), "未保存の分は、まだファイルにない");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void T19_Reload_ThenSaveOrRecord_CountsEverythingOnce(bool unsaved, bool record)
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            if (unsaved) { tally.Record(_play); }
            rig.Store.ReadFailure = null;
            tally.ReloadIfProtected();
            tally.ReloadIfProtected();
            var result = record ? tally.Record(new BestTime(400, 1)) : tally.Save();
            Assert.That(result.Saved, Is.True);
            var expected = new BestTime(unsaved ? 300 : record ? 400 : 500, 9 + (unsaved ? 1 : 0) + (record ? 1 : 0));
            State(tally, expected.Best, expected.Clears, false, ExistingSave.Valid);
            Assert.That(rig.Disk(), Is.EqualTo(expected));
            tally.ReloadIfProtected();
            State(tally, expected.Best, expected.Clears, false, ExistingSave.Valid);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T19_Reload_KeepsVanishedProtected(bool unsaved)
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var tally = rig.Open();
            if (unsaved) { tally.Record(_play); }
            rig.Store.ReadFailure = null;
            rig.Store.Content = null;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(tally.ReloadIfProtected(), Is.EqualTo(ExistingSave.Vanished), "初めから無いことにしない");
                State(tally, unsaved ? 300 : int.MaxValue, unsaved ? 1 : 0, unsaved, ExistingSave.Vanished);
                OnlyRead(rig, null);
            }

            Assert.That(tally.Save().Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(tally.CanRemake, Is.True);
            OnlyRead(rig, null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T19_Reload_DoesNotReadWhenNothingIsProtected(bool missing)
        {
            var rig = missing ? new Rig() : WithOldRecord();
            var tally = rig.Open();
            rig.Store.WriteFailure = "容量不足";
            tally.Record(_play);
            var reads = rig.Store.Reads;
            var writes = rig.Store.WriteCalls;
            var existing = missing ? ExistingSave.Missing : ExistingSave.Valid;
            rig.Store.ReadThrows = true;
            Assert.That(tally.ReloadIfProtected(), Is.EqualTo(existing));
            State(tally, 300, missing ? 1 : 10, true, existing);
            Assert.That(rig.Store.Reads, Is.EqualTo(reads));
            Assert.That(rig.Store.WriteCalls, Is.EqualTo(writes));
        }

        [TestCase(Fault.Decode, false)]
        [TestCase(Fault.Decode, true)]
        [TestCase(Fault.Read, false)]
        [TestCase(Fault.Read, true)]
        [TestCase(Fault.MergeAfterReload, false)]
        [TestCase(Fault.MergeAfterReload, true)]
        public void T19_Reload_IsRetriedAfterAnException(Fault fault, bool unsaved)
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = "ロック中";
            var before = rig.Store.Content;
            var tally = rig.Open();
            if (unsaved) { tally.Record(_play); }
            rig.Store.ReadFailure = null;
            Break(rig, fault);

            // 合算の例外は、既存の記録を読めた後に起きる
            var existing = fault == Fault.MergeAfterReload ? ExistingSave.Valid : ExistingSave.Unreadable;
            for (int i = 0; i < 3; i++)
            {
                Assert.Throws<InjectedException>(() => tally.ReloadIfProtected());
                State(tally, unsaved ? 300 : int.MaxValue, unsaved ? 1 : 0, unsaved, existing);
                OnlyRead(rig, before);
            }

            Break(rig, null);
            Assert.That(tally.ReloadIfProtected(), Is.EqualTo(ExistingSave.Valid));
            State(tally, unsaved ? 300 : 500, unsaved ? 10 : 9, unsaved, ExistingSave.Valid);
            OnlyRead(rig, before);
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(unsaved ? 300 : 500, unsaved ? 10 : 9)), "二重に数えない");
        }

        public enum Fault
        {
            MergeUnsaved,
            MergeStored,
            MergeAfterReload,
            Encode,
            Write,
            Decode,
            Read,
        }

        private static void Break(Rig rig, Fault? fault)
        {
            rig.MergeThrows = (a, _) => fault switch
            {
                Fault.MergeUnsaved => a.Clears == 1,
                Fault.MergeStored => a.Clears == 9,
                Fault.MergeAfterReload => a.Clears == 9,
                _ => false,
            };
            rig.EncodeThrows = fault == Fault.Encode;
            rig.Store.WriteThrows = fault == Fault.Write;
            rig.DecodeThrows = fault == Fault.Decode;
            rig.Store.ReadThrows = fault == Fault.Read;
        }

        /// <summary>全て同じ型の例外で、前の未保存分もある。公開の口だけで正しくやり直せる。</summary>
        [TestCase(Fault.MergeUnsaved, false)]
        [TestCase(Fault.MergeStored, false)]
        [TestCase(Fault.MergeAfterReload, false)]
        [TestCase(Fault.Encode, true)]
        [TestCase(Fault.Write, true)]
        [TestCase(Fault.Decode, true)]
        [TestCase(Fault.Read, true)]
        public void T15_Accepted_TellsHowToRetryAfterAnException(Fault fault, bool expected)
        {
            // 読み直しの場面は、前の試合のときに読めていない。ほかは読めているが書けない
            var reload = fault == Fault.MergeAfterReload || fault == Fault.Decode || fault == Fault.Read;
            var rig = WithOldRecord();
            rig.Store.ReadFailure = reload ? "ロック中" : null;
            rig.Store.WriteFailure = "容量不足";
            var tally = rig.Open();
            tally.Record(_play);
            Assert.That(tally.HasUnsaved, Is.True);
            rig.Store.ReadFailure = null;
            rig.Store.WriteFailure = null;
            var before = rig.Store.Content;

            var plays = new BestTime(100, 1);
            Break(rig, fault);
            var accepted = !expected;
            Assert.Throws<InjectedException>(() => tally.Record(plays, out accepted));
            Assert.That(accepted, Is.EqualTo(expected));
            Assert.That(tally.Unsaved, Is.EqualTo(expected ? new BestTime(100, 2) : _play));
            Assert.That(rig.Store.Content, Is.EqualTo(before));

            for (int i = 0; i < 2; i++)
            {
                // 直らないままやり直しても、受理の扱いは変わらない
                if (accepted) { Assert.Throws<InjectedException>(() => tally.Save()); }
                else { Assert.Throws<InjectedException>(() => tally.Record(plays, out accepted)); }
                Assert.That(accepted, Is.EqualTo(expected));
            }

            Break(rig, null);
            var result = accepted ? tally.Save() : tally.Record(plays, out accepted);
            Assert.That(result.Saved, Is.True);
            Assert.That(accepted, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(100, 11)), "消失も二重計上もない");
            Assert.That(rig.Open().Total, Is.EqualTo(new BestTime(100, 11)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void T15_Accepted_IsTheOnlyDifference_WhenTheTotalIsSaturated(bool mergeThrows)
        {
            // 累計・未保存の印・既存データの状態は、受理してもしなくても同じになる
            var rig = new Rig { Store = { Content = BestTime.Encode(new BestTime(300, int.MaxValue)), WriteFailure = "容量不足" } };
            var tally = rig.Open();
            tally.Record(_play);
            rig.MergeThrows = (_, _) => mergeThrows;
            rig.EncodeThrows = !mergeThrows;
            var accepted = mergeThrows;
            Assert.Throws<InjectedException>(() => tally.Record(_play, out accepted));
            State(tally, 300, int.MaxValue, true, ExistingSave.Valid);
            Assert.That(accepted, Is.EqualTo(!mergeThrows));

            rig.MergeThrows = (_, _) => false;
            rig.EncodeThrows = false;
            rig.Store.WriteFailure = null;
            Assert.That((accepted ? tally.Save() : tally.Record(_play)).Saved, Is.True);
            Assert.That(rig.Disk(), Is.EqualTo(new BestTime(300, int.MaxValue)));
        }

        [TestCase(null, null, SaveWriteStatus.Saved)]
        [TestCase(null, "容量不足", SaveWriteStatus.Failed)]
        [TestCase("ロック中", null, SaveWriteStatus.Blocked)]
        public void Accepted_IsTrueWheneverRecordReturns(string? readFailure, string? writeFailure, SaveWriteStatus expected)
        {
            var rig = WithOldRecord();
            rig.Store.ReadFailure = readFailure;
            rig.Store.WriteFailure = writeFailure;
            Assert.That(rig.Open().Record(_play, out var accepted).Status, Is.EqualTo(expected));
            Assert.That(accepted, Is.True);
        }

        [Test]
        public void ConstructorException_LeavesTheFile()
        {
            var rig = WithOldRecord();
            var before = rig.Store.Content;
            rig.DecodeThrows = true;
            Assert.Throws<InjectedException>(() => rig.Open());
            Assert.That(rig.Store.Content, Is.EqualTo(before));
        }

        [Test]
        public void Misuse_Throws()
        {
            var store = new ProbeStore();
            Assert.Throws<ArgumentNullException>(() => _ = new TallySave<Count>(null!, default, Count.Encode, Count.Decode, Count.Merge));
            Assert.Throws<ArgumentNullException>(() => _ = new TallySave<Count>(store, default, null!, Count.Decode, Count.Merge));
            Assert.Throws<ArgumentNullException>(() => _ = new TallySave<Count>(store, default, Count.Encode, null!, Count.Merge));
            Assert.Throws<ArgumentNullException>(() => _ = new TallySave<Count>(store, default, Count.Encode, Count.Decode, null!));
            Assert.That(store.Reads, Is.EqualTo(0));
        }

        [Test]
        public void Rule_SaturatingAdd() =>
            Rule(new Count(0), Count.Encode, Count.Decode, Count.Merge, new Count(int.MaxValue - 1), new Count(1), new Count(1), new Count(int.MaxValue));

        [Test]
        public void Rule_IndependentWins() =>
            Rule(new Wins(0, 0), Wins.Encode, Wins.Decode, Wins.Merge, new Wins(int.MaxValue, 3), new Wins(1, 0), new Wins(0, 1), new Wins(int.MaxValue, 4));

        [Test]
        public void Rule_BestTimeAndClears() =>
            Rule(BestTime.Empty, BestTime.Encode, BestTime.Decode, BestTime.Merge, new BestTime(500, int.MaxValue - 1), new BestTime(300, 1), new BestTime(400, 1), new BestTime(300, int.MaxValue));

        [Test]
        public void Rule_MaskAndCount() =>
            Rule(new Seen(0, 0), Seen.Encode, Seen.Decode, Seen.Merge, new Seen(0b0101, 7), new Seen(0b0010, 1), new Seen(0b0101, 1), new Seen(0b0111, 9));

        /// <summary>規則の約束と、読めない・書けない間をはさんだ合算が 1 回だけであることを、空を渡して確かめる。</summary>
        private static void Rule<T>(T empty, Func<T, string> encode, SaveDecoder<T> decode, Func<T, T, T> merge, T stored, T a, T b, T expected)
            where T : struct
        {
            foreach (var x in new[] { empty, stored, a, b, expected })
            {
                Assert.That(merge(empty, x), Is.EqualTo(x), "空が単位元（左）");
                Assert.That(merge(x, empty), Is.EqualTo(x), "空が単位元（右）");
                foreach (var y in new[] { stored, a, b })
                {
                    Assert.That(merge(x, y), Is.EqualTo(merge(y, x)), "順に依らない");
                    Assert.That(merge(merge(x, y), stored), Is.EqualTo(merge(x, merge(y, stored))), "括り方に依らない");
                }
            }

            var store = new ProbeStore { Content = encode(stored), ReadFailure = "ロック中", WriteFailure = "容量不足" };
            var tally = new TallySave<T>(store, empty, encode, decode, merge);
            Assert.That(tally.Total, Is.EqualTo(empty));
            tally.Record(a);
            Assert.That(tally.Total, Is.EqualTo(a));
            store.ReadFailure = null;
            tally.Record(b);
            tally.Save();
            Assert.That(tally.Total, Is.EqualTo(expected));
            store.WriteFailure = null;
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That(tally.Save().Saved, Is.True);
            Assert.That(store.Content, Is.EqualTo(encode(expected)));
            Assert.That(new TallySave<T>(store, empty, encode, decode, merge).Total, Is.EqualTo(expected));
        }
    }
}
