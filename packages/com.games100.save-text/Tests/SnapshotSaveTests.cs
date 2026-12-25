using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using ScriptedRead = SaveText.TestSupport.ScriptedRead;
using ScriptedReadStore = SaveText.TestSupport.ScriptedReadStore;

namespace SaveText.Tests
{
    /// <summary>可変の進行（作品の機体や家に当たる）。</summary>
    internal sealed class Progress
    {
        public int Day { get; set; }

        public static string Encode(int day) => Ints.Encode(day);

        public static bool Decode(string content, out Progress value, out string reason)
        {
            var ok = Ints.Decode(content, 1, out var v, out reason);
            value = ok ? new Progress { Day = v[0] } : null!;
            return ok;
        }
    }

    public sealed class SnapshotSaveTests
    {
        private static readonly string _a = Progress.Encode(1);
        private static readonly string _b = Progress.Encode(2);
        private static readonly string _mine = Progress.Encode(50);
        private const string Broken1 = "壊れている";
        private const string Broken2 = "別の壊れ方";

        /// <summary>始めの状態。Found は、無かった後に現れたものと、読めなかった後に読めたものを分ける。</summary>
        public enum Start
        {
            Missing,
            Own,
            Taken,
            Written,
            FoundAfterMissing,
            FoundAfterUnreadable,
            FoundAfterRejected,
            Unreadable,
            Rejected,
            Vanished,
        }

        /// <summary>操作の直前に、保存先がどうなっているか。</summary>
        public enum Now
        {
            Same,
            Gone,
            OtherSave,
            OtherBroken,
            Locked,
        }

        private static readonly Start[] _starts =
        {
            Start.Missing, Start.Own, Start.Taken, Start.Written, Start.FoundAfterMissing, Start.FoundAfterUnreadable,
            Start.FoundAfterRejected, Start.Unreadable, Start.Rejected, Start.Vanished,
        };
        private static readonly Now[] _nows = { Now.Same, Now.Gone, Now.OtherSave, Now.OtherBroken, Now.Locked };

        private static SnapshotSave<Progress> Open(ISaveStore store) => new(store, Progress.Decode);

        private static SnapshotSave<Progress> Begin(Start start, ProbeStore store)
        {
            SnapshotSave<Progress> save;
            switch (start)
            {
                case Start.Missing:
                    return Open(store);
                case Start.Own:
                    store.Content = _a;
                    return Open(store);
                case Start.Taken:
                    store.Content = _a;
                    save = Open(store);
                    Assert.That(save.TryTake(out _), Is.True);
                    return save;
                case Start.Written:
                    save = Open(store);
                    Assert.That(save.Write(_a).Saved, Is.True);
                    return save;
                case Start.FoundAfterMissing:
                    save = Open(store);
                    store.Content = _a;
                    break;
                case Start.FoundAfterUnreadable:
                    store.Content = _a;
                    store.ReadFailure = "ロック中";
                    save = Open(store);
                    store.ReadFailure = null;
                    break;
                case Start.FoundAfterRejected:
                    store.Content = Broken1;
                    save = Open(store);
                    store.Content = _a;
                    break;
                case Start.Unreadable:
                    store.Content = _a;
                    store.ReadFailure = "ロック中";
                    return Open(store);
                case Start.Rejected:
                    store.Content = Broken1;
                    return Open(store);
                case Start.Vanished:
                    store.Content = Broken1;
                    save = Open(store);
                    store.Content = null;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(start));
            }

            save.Reload();
            return save;
        }

        private static void Change(ProbeStore store, Now now)
        {
            if (now == Now.Same) { return; }
            store.ReadFailure = now == Now.Locked ? "ロック中" : null;
            if (now == Now.Gone) { store.Content = null; }
            if (now == Now.OtherSave) { store.Content = _b; }
            if (now == Now.OtherBroken) { store.Content = Broken2; }
        }

        private static bool IsMine(Start start) => start is Start.Own or Start.Taken or Start.Written;

        private static bool WasReadable(Start start) => IsMine(start) || start is Start.FoundAfterMissing or Start.FoundAfterUnreadable or Start.FoundAfterRejected;

        [Test]
        public void S01_StartStates_AreWhatTheyClaim()
        {
            foreach (var start in _starts)
            {
                var store = new ProbeStore();
                var save = Begin(start, store);
                var found = WasReadable(start) && !IsMine(start);
                var expected = start switch
                {
                    Start.Missing => ExistingSave.Missing,
                    Start.Unreadable => ExistingSave.Unreadable,
                    Start.Rejected => ExistingSave.Rejected,
                    Start.Vanished => ExistingSave.Vanished,
                    _ => ExistingSave.Valid,
                };
                Assert.That((save.Existing, save.Found), Is.EqualTo((expected, found)), $"{start}");
                Assert.That(save.IsProtected, Is.EqualTo(!IsMine(start) && start != Start.Missing), $"{start}");
                Assert.That(save.CanAskOverwrite, Is.EqualTo(save.IsProtected && start != Start.Unreadable), $"{start}");
                Assert.That(save.ExistingReason.Length > 0, Is.EqualTo(start is Start.Unreadable or Start.Rejected or Start.Vanished), $"{start}");
                var content = start is Start.Missing or Start.Unreadable or Start.Vanished ? null : start == Start.Rejected ? Broken1 : _a;
                Assert.That(save.Content, Is.EqualTo(content), $"{start}");
                Assert.That(save.Stored != null, Is.EqualTo(found || start == Start.Own), $"{start}");
            }
        }

        /// <summary>始めの状態 × 書く直前の保存先の全ての組。書いてよいのは、自分のセーブか、守るものが何も無いときだけ。</summary>
        [Test]
        public void S02_Write_ReachesTheStoreOnlyWhenNothingIsProtected()
        {
            foreach (var start in _starts)
            {
                foreach (var now in _nows)
                {
                    var trace = $"{start} → {now}";
                    var store = new ProbeStore();
                    var save = Begin(start, store);
                    Change(store, now);
                    var (before, writes) = (store.Content, store.WriteCalls);

                    // 「無い」が「消えた」になるのは、最後に見たものが読めない・壊れた・消えたときだけ
                    var empty = store.Content == null && store.ReadFailure == null;
                    var allowed = IsMine(start) || (empty && (start == Start.Missing || WasReadable(start)));
                    var result = save.Write(_mine);
                    Assert.That(result.Status, Is.EqualTo(allowed ? SaveWriteStatus.Saved : SaveWriteStatus.Blocked), trace);
                    Assert.That(result.Reason.Length == 0, Is.EqualTo(allowed), trace);
                    Assert.That(store.WriteCalls - writes, Is.EqualTo(allowed ? 1 : 0), trace);
                    Assert.That(store.Content, Is.EqualTo(allowed ? _mine : before), trace);
                    Assert.That(save.IsProtected, Is.EqualTo(!allowed), trace);
                    Assert.That(save.CanAskOverwrite, Is.EqualTo(!allowed && store.ReadFailure == null), trace);
                    Assert.That(store.DeleteCalls, Is.EqualTo(0), trace);
                }
            }
        }

        /// <summary>始めの状態 × 確認の間の変化の全ての組。確かめた相手と状態も文字列も同じときだけ書く。</summary>
        [Test]
        public void S03_ConfirmedWrite_OnlyReplacesTheExplainedTarget([Values(false, true)] bool reloadWhileAsking, [Values(false, true)] bool writeWhileAsking)
        {
            foreach (var start in _starts)
            {
                foreach (var now in _nows)
                {
                    var trace = $"{start} → {now}";
                    var store = new ProbeStore();
                    var save = Begin(start, store);
                    var writes = store.WriteCalls;
                    var ticket = save.AskOverwrite();
                    if (IsMine(start) || start is Start.Missing or Start.Unreadable)
                    {
                        Assert.That(ticket, Is.Null, trace);
                        continue;
                    }

                    var target = store.Content;
                    Change(store, now);

                    // 確認の間に別の読み込み・保存の要求があっても、相手は替わらない
                    if (reloadWhileAsking) { save.Reload(); }
                    var mineNow = false;
                    if (writeWhileAsking) { mineNow = save.Write(_mine).Saved; }
                    if (mineNow)
                    {
                        // 守るものが無くなって普通に書けた。確認する相手はもういない
                        Assert.That(WasReadable(start) && now == Now.Gone, Is.True, trace);
                        writes++;
                    }

                    var before = store.Content;
                    var same = !mineNow && store.ReadFailure == null && store.Content == target;
                    var result = save.WriteConfirmed(ticket!, Progress.Encode(77));
                    Assert.That(result.Status, Is.EqualTo(same ? SaveWriteStatus.Saved : SaveWriteStatus.Blocked), trace);
                    Assert.That(store.WriteCalls - writes, Is.EqualTo(same ? 1 : 0), trace);
                    Assert.That(store.Content, Is.EqualTo(same ? Progress.Encode(77) : before), trace);

                    // 断った後も、同じ券では二度と書けない
                    Assert.That(save.WriteConfirmed(ticket!, Progress.Encode(78)).Status, Is.EqualTo(SaveWriteStatus.Blocked), trace);
                    Assert.That(store.WriteCalls - writes, Is.EqualTo(same ? 1 : 0), trace);
                }
            }
        }

        /// <summary>文字列はどちらも無い（null）のに、状態だけが「消えた」から「無い」に変わる。</summary>
        [Test]
        public void S03_ConfirmedWrite_ComparesTheStateToo()
        {
            var store = new ProbeStore();
            var save = Begin(Start.Vanished, store);
            var ticket = save.AskOverwrite()!;
            store.Content = _a;
            save.Reload();
            store.Content = null;
            save.Reload();
            Assert.That((save.Existing, save.Content), Is.EqualTo((ExistingSave.Missing, (string?)null)));
            Assert.That(save.WriteConfirmed(ticket, _mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(store.WriteCalls, Is.EqualTo(0));
        }

        [Test]
        public void S04_ReloadNeverWrites_AndNeverTouchesTheTakenProgress()
        {
            foreach (var start in _starts)
            {
                foreach (var now in _nows)
                {
                    var store = new ProbeStore();
                    var save = Begin(start, store);
                    var progress = save.TryTake(out var taken) ? taken : new Progress { Day = 1 };
                    progress.Day = 40;
                    var (writes, deletes) = (store.WriteCalls, store.DeleteCalls);
                    Change(store, now);
                    var before = store.Content;
                    for (int i = 0; i < 3; i++) { Assert.That(save.Reload(), Is.EqualTo(save.Existing)); }
                    Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((writes, deletes, before)), $"{start} → {now}");
                    Assert.That(progress.Day, Is.EqualTo(40));
                    Assert.That(save.Stored, Is.Not.SameAs(progress));
                }
            }
        }

        [Test]
        public void S05_Take_HandsOverTheValueOnce()
        {
            var store = new ProbeStore { Content = _a };
            var save = Open(store);
            Assert.That(save.TryTake(out var first), Is.True);
            Assert.That(store.Reads, Is.EqualTo(1), "起動の時に読めたものは読み直さない");
            Assert.That(save.Stored, Is.Null, "渡した値を持ち続けない");
            first.Day = 9;
            Assert.That(save.TryTake(out var second), Is.True);
            Assert.That((second.Day, ReferenceEquals(first, second)), Is.EqualTo((1, false)), "もう一度なら読み直す");
            Assert.That(save.Write(_mine).Saved, Is.True, "引き継いだセーブには確かめずに書く");
            Assert.That(save.TryTake(out var third), Is.True);
            Assert.That(third.Day, Is.EqualTo(50), "書いた後は、書いた内容を読む");
        }

        [Test]
        public void S06_TakeOfAFoundSave_UsesWhatIsThereNow()
        {
            foreach (var now in _nows)
            {
                var store = new ProbeStore();
                var save = Begin(Start.FoundAfterUnreadable, store);
                var ticket = save.AskOverwrite();
                Change(store, now);
                var readable = now is Now.Same or Now.OtherSave;
                Assert.That(save.TryTake(out var value), Is.EqualTo(readable), $"{now}");
                Assert.That(save.Found, Is.False, $"{now}");
                Assert.That(value?.Day, Is.EqualTo(readable ? now == Now.Same ? 1 : 2 : (int?)null), $"{now}");
                if (!readable) { continue; }
                Assert.That(save.WriteConfirmed(ticket!, _mine).Status, Is.EqualTo(SaveWriteStatus.Blocked), "引き継いだら、前の確認は使えない");
                Assert.That(store.WriteCalls, Is.EqualTo(0));
            }
        }

        [Test]
        public void S07_FoundStaysUntilTakenOrOverwritten()
        {
            var store = new ProbeStore();
            var save = Begin(Start.FoundAfterMissing, store);
            for (int i = 0; i < 3; i++)
            {
                save.Reload();
                Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
                save.AskOverwrite();
                save.CancelOverwrite();
                Assert.That(save.Found, Is.True);
            }

            store.ReadFailure = "またロック中";
            save.Reload();
            store.ReadFailure = null;
            save.Reload();
            Assert.That(save.Found, Is.True, "読めなくなってまた読めた");
            Assert.That(store.WriteCalls, Is.EqualTo(0));
        }

        private static readonly Start[] _askable = { Start.FoundAfterMissing, Start.FoundAfterUnreadable, Start.FoundAfterRejected, Start.Rejected, Start.Vanished };

        [Test]
        public void S08_TicketIsSpentBySuccessFailureExceptionAndCancel([ValueSource(nameof(_askable))] Start start)
        {
            // 失敗：次も確かめ直す
            var store = new ProbeStore();
            var save = Begin(start, store);
            var before = store.Content;
            var failed = save.AskOverwrite()!;
            store.WriteFailure = "容量不足";
            var result = save.WriteConfirmed(failed, _mine);
            Assert.That((result.Status, result.Reason), Is.EqualTo((SaveWriteStatus.Failed, "容量不足")));
            store.WriteFailure = null;
            Refused(save, store, failed, before, 1);
            Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked), "失敗しても守ったまま");

            // 書き込みの例外
            var thrown = save.AskOverwrite()!;
            store.WriteThrows = true;
            Assert.Throws<InjectedException>(() => save.WriteConfirmed(thrown, _mine));
            store.WriteThrows = false;
            Refused(save, store, thrown, before, 2);

            // 読み直しの例外
            thrown = save.AskOverwrite()!;
            store.ReadThrows = true;
            Assert.Throws<InjectedException>(() => save.WriteConfirmed(thrown, _mine));
            store.ReadThrows = false;
            Refused(save, store, thrown, before, 2);
            save.Reload();

            // 空の内容（引数の誤り）
            thrown = save.AskOverwrite()!;
            Assert.Throws<ArgumentException>(() => save.WriteConfirmed(thrown, ""));
            Refused(save, store, thrown, before, 2);

            // やめた
            var canceled = save.AskOverwrite()!;
            save.CancelOverwrite();
            Refused(save, store, canceled, before, 2);

            // 開き直すと、前の券は使えない
            var old = save.AskOverwrite()!;
            var current = save.AskOverwrite()!;
            Refused(save, store, old, before, 2);
            Assert.That(save.WriteConfirmed(current, _mine).Saved, Is.True, "古い券を断っても、今の確認は使える");
            Refused(save, store, current, _mine, 3);
            Assert.That(save.Write(_a).Saved, Is.True, "上書きした後は自分のセーブ");
        }

        private static void Refused(SnapshotSave<Progress> save, ProbeStore store, OverwriteTicket ticket, string? content, int writes)
        {
            var reads = store.Reads;
            var result = save.WriteConfirmed(ticket, "使ってはいけない");
            Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(result.Reason, Is.Not.Empty);
            Assert.That((store.Reads, store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((reads, writes, 0, content)));
        }

        [Test]
        public void S09_TicketOfAnotherSave_IsRefusedByBoth()
        {
            var (first, second) = (new ProbeStore(), new ProbeStore());
            var a = Begin(Start.Rejected, first);
            var b = Begin(Start.Rejected, second);
            var (ticketA, ticketB) = (a.AskOverwrite()!, b.AskOverwrite()!);
            Refused(a, first, ticketB, Broken1, 0);
            Refused(b, second, ticketA, Broken1, 0);
            Assert.That(a.WriteConfirmed(ticketA, _mine).Saved, Is.True, "取り違えても、正しい確認は残る");
            Assert.That(b.WriteConfirmed(ticketB, _mine).Saved, Is.True);

            // 同じ保存先を開き直した後も、前の券は使えない
            first.Content = Broken1;
            var before = Open(first);
            var stale = before.AskOverwrite()!;
            Refused(Open(first), first, stale, Broken1, 1);
        }

        [Test]
        public void S10_Exceptions_NeverUnlockTheSave([Values(false, true)] bool storeThrows)
        {
            var decodeThrows = false;
            bool Decode(string content, out Progress value, out string reason) =>
                decodeThrows ? throw new InjectedException() : Progress.Decode(content, out value, out reason);
            var store = new ProbeStore { Content = _a };
            var save = new SnapshotSave<Progress>(store, Decode);
            void Break(bool on)
            {
                store.ReadThrows = on && storeThrows;
                decodeThrows = on && !storeThrows;
            }

            Break(true);
            Assert.Throws<InjectedException>(() => save.Reload());
            Assert.That((save.Existing, save.Stored, save.Found), Is.EqualTo((ExistingSave.Unreadable, (Progress?)null, false)));
            Assert.That(save.AskOverwrite(), Is.Null);
            Assert.Throws<InjectedException>(() => save.Write(_mine));
            Assert.Throws<InjectedException>(() => save.TryTake(out _));
            Break(false);
            Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked), "読めなかった後に読めたので、別のセーブとして守る");
            Assert.That(save.Found, Is.True);

            // 見つけたセーブの読み直しで例外が出ても、守りは続く
            Break(true);
            Assert.Throws<InjectedException>(() => save.Reload());
            Break(false);
            Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, _a)));
            Assert.That(save.TryTake(out var value), Is.True);
            Assert.That(value.Day, Is.EqualTo(1));

            store.WriteThrows = true;
            Assert.Throws<InjectedException>(() => save.Write(_mine));
            store.WriteThrows = false;
            Assert.That(store.Content, Is.EqualTo(_a));
            Assert.That(save.Write(_mine).Saved, Is.True, "自分のセーブなら、直れば書ける");
        }

        [Test]
        public void S11_FailedWrite_KeepsTheFileAndCanBeRetried()
        {
            var store = new ProbeStore { Content = _a, WriteFailure = "容量不足" };
            var save = Open(store);
            Assert.That(save.TryTake(out var progress), Is.True);
            progress.Day = 50;
            var result = save.Write(Progress.Encode(progress.Day));
            Assert.That((result.Status, result.Reason), Is.EqualTo((SaveWriteStatus.Failed, "容量不足")));
            Assert.That((store.Content, progress.Day, save.IsProtected), Is.EqualTo((_a, 50, false)));
            store.WriteFailure = null;
            Assert.That(save.Write(Progress.Encode(progress.Day)).Saved, Is.True);
            Assert.That((store.Content, save.Content), Is.EqualTo((_mine, _mine)));
        }

        [Test]
        public void S12_RealFile_LockedThenReleased_IsKept()
        {
            var dir = Path.Combine(Path.GetTempPath(), "snapshot-save-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSaveStore(Path.Combine(dir, "save.txt"), 4096);
                Assert.That(store.TryWrite(_a, out var failure), Is.True, failure);
                SnapshotSave<Progress> save;
                using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    save = Open(store);
                    Assert.That(save.Existing, Is.EqualTo(ExistingSave.Unreadable));
                    Assert.That(save.AskOverwrite(), Is.Null);
                }

                Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
                var ticket = save.AskOverwrite()!;
                File.WriteAllText(store.FilePath, _b);
                Assert.That(save.WriteConfirmed(ticket, _mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
                Assert.That(File.ReadAllText(store.FilePath), Is.EqualTo(_b));
                Assert.That(save.WriteConfirmed(save.AskOverwrite()!, _mine).Saved, Is.True);
                Assert.That(File.ReadAllText(store.FilePath), Is.EqualTo(_mine));
            }
            finally
            {
                if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
            }
        }

        /// <summary>_a の権限を持ったまま、保存先がどう見えているか。</summary>
        public enum Held
        {
            Written,
            Taken,
            Reread,
            Unreadable,
            Found,
            OtherFound,
            Rejected,
            Vanished,
            Missing,
        }

        private static (SnapshotSave<Progress> Save, SaveOwnership Right) Hold(Held held, ProbeStore store)
        {
            SnapshotSave<Progress> save;
            SaveOwnership? right;
            if (held == Held.Taken)
            {
                store.Content = _a;
                save = Open(store);
                Assert.That(save.TryTake(out _, out right), Is.True);
            }
            else
            {
                save = Open(store);
                Assert.That(save.Write(_a, out right).Saved, Is.True);
            }

            if (held is Held.Unreadable or Held.Found)
            {
                store.ReadFailure = "ロック中";
                save.Reload();
                if (held == Held.Found) { store.ReadFailure = null; }
            }
            else if (held is Held.Rejected or Held.Vanished or Held.OtherFound) { store.Content = Broken1; }
            else if (held == Held.Missing) { store.Content = null; }
            if (held is not (Held.Written or Held.Taken)) { save.Reload(); }
            if (held is Held.Vanished or Held.OtherFound)
            {
                store.Content = held == Held.Vanished ? null : _b;
                save.Reload();
            }

            return (save, right!);
        }

        /// <summary>権限を得た後の見え方 × 直前の変化の全ての組。消すのは、今あるセーブが権限のものと同じときだけ。</summary>
        [Test]
        public void S14_Delete_OnlyRemovesTheSaveItOwns()
        {
            foreach (var held in new[] { Held.Written, Held.Taken, Held.Reread, Held.Unreadable, Held.Found, Held.OtherFound, Held.Rejected, Held.Vanished, Held.Missing })
            {
                foreach (var now in new[] { _a, _b, Broken2, null, "ロック中" })
                {
                    var trace = $"{held} → {now ?? "なし"}";
                    var store = new ProbeStore();
                    var (save, right) = Hold(held, store);
                    var locked = now == "ロック中";
                    store.ReadFailure = locked ? now : null;
                    if (!locked) { store.Content = now; }
                    var (before, writes, reads) = (store.Content, store.WriteCalls, store.Reads);
                    var match = now == _a;
                    var expected = locked ? SaveDeleteStatus.Failed : match || now == null ? SaveDeleteStatus.Deleted : SaveDeleteStatus.Replaced;
                    var result = save.Delete(right);
                    Assert.That((result.Status, result.Completed), Is.EqualTo((expected, !locked)), trace);
                    Assert.That(result.Reason.Length == 0, Is.EqualTo(expected == SaveDeleteStatus.Deleted), trace);
                    Assert.That((store.DeleteCalls, store.WriteCalls, store.Reads - reads), Is.EqualTo((match ? 1 : 0, writes, 1)), trace);
                    Assert.That(store.Content, Is.EqualTo(match ? null : before), trace);
                    if (match) { Assert.That((save.Existing, save.Content, save.Stored, save.Found), Is.EqualTo((ExistingSave.Missing, (string?)null, (Progress?)null, false)), trace); }

                    // 消さなかったセーブは、次の確かめない保存からも守る
                    if (expected != SaveDeleteStatus.Deleted)
                    {
                        Assert.That(save.IsProtected, Is.True, trace);
                        Assert.That(save.Write(_mine).Status, Is.EqualTo(SaveWriteStatus.Blocked), trace);
                    }

                    if (locked) { continue; }

                    // 完了した権限は、同じ文字列のセーブが戻ってきても使えない
                    store.Content = _a;
                    reads = store.Reads;
                    Assert.That((save.Delete(right).Status, store.Content, store.Reads), Is.EqualTo((SaveDeleteStatus.Replaced, _a, reads)), trace);
                }
            }
        }

        /// <summary>読んだだけ・見つけただけ・保存に失敗しただけでは、権限が渡らない。成功したときだけ渡る。</summary>
        [Test]
        public void S15_OwnershipComesOnlyFromASuccessfulSaveOrTake()
        {
            Assert.That(typeof(SaveOwnership).GetConstructors(), Is.Empty);
            foreach (var start in _starts)
            {
                foreach (var failure in new[] { null, "容量不足" })
                {
                    var trace = $"{start}、書き込みの失敗 {failure ?? "なし"}";
                    var store = new ProbeStore();
                    var save = Begin(start, store);
                    save.Reload();
                    store.WriteFailure = failure;
                    var ticket = save.AskOverwrite();
                    var result = save.Write(_mine, out var right);
                    Assert.That(right?.Content, Is.EqualTo(result.Saved ? _mine : null), trace);

                    store = new ProbeStore();
                    save = Begin(start, store);
                    Assert.That((save.TryTake(out _, out right), right?.Content), Is.EqualTo(WasReadable(start) ? (true, _a) : (false, (string?)null)), trace);

                    store = new ProbeStore();
                    save = Begin(start, store);
                    ticket = save.AskOverwrite();
                    if (ticket == null) { continue; }
                    store.WriteFailure = failure;
                    result = save.WriteConfirmed(ticket, _mine, out right);
                    Assert.That((result.Saved, right?.Content), Is.EqualTo((failure == null, failure == null ? _mine : null)), trace);
                    Assert.That((save.WriteConfirmed(ticket, _mine, out right).Status, right), Is.EqualTo((SaveWriteStatus.Blocked, (SaveOwnership?)null)), trace);
                }
            }
        }

        [Test]
        public void S16_FailedDelete_IsRetriedWithTheSameOwnership([Values(false, true)] bool throws, [Values(false, true)] bool lands)
        {
            var store = new ProbeStore();
            var save = Open(store);
            save.Write(_a, out var right);
            (store.DeleteFailure, store.DeleteThrows, store.DeleteLands) = ("ロック中", throws, lands);
            if (throws) { Assert.Throws<InjectedException>(() => save.Delete(right!)); }
            else
            {
                var result = save.Delete(right!);
                Assert.That((result.Status, result.Completed, result.Reason), Is.EqualTo((SaveDeleteStatus.Failed, false, "ロック中")));
            }

            (store.DeleteFailure, store.DeleteThrows, store.DeleteLands) = (null, false, false);
            Assert.That(store.Content, Is.EqualTo(lands ? null : _a));

            // 新しい進行の保存に失敗・例外になっても、前の削除のやり直しは失わない
            store.WriteFailure = "容量不足";
            Assert.That((save.Write(_b, out var none).Status, none), Is.EqualTo((SaveWriteStatus.Failed, (SaveOwnership?)null)));
            (store.WriteFailure, store.WriteThrows) = (null, true);
            Assert.Throws<InjectedException>(() => save.Write(_b));
            store.WriteThrows = false;
            Assert.That((save.Delete(right!).Status, save.Existing, store.Content, store.DeleteCalls), Is.EqualTo((SaveDeleteStatus.Deleted, ExistingSave.Missing, (string?)null, lands ? 1 : 2)));
            Assert.That(save.Write(_b).Saved, Is.True, "消した後は、確かめずに新しく書ける");
        }

        /// <summary>次の保存・引き継ぎが成功したら、書いた文字列が同じでも前の権限では消せない。別の保存先の権限も使えない。</summary>
        [Test]
        public void S17_OldAndForeignOwnerships_NeverReachTheStore()
        {
            var store = new ProbeStore();
            var save = Open(store);
            save.Write(_a, out var first);
            save.Write(_a, out var second);
            save.Reload();
            Assert.That(save.TryTake(out _, out var third), Is.True);
            store.Content = Broken1;
            save.Reload();
            Assert.That(save.WriteConfirmed(save.AskOverwrite()!, _a, out var fourth).Saved, Is.True);
            save.Write(_a);
            var other = Open(store);
            Assert.That(other.TryTake(out _, out var foreign), Is.True);
            var reads = store.Reads;
            foreach (var old in new[] { first, second, third, fourth })
            {
                var result = save.Delete(old!);
                Assert.That((result.Status, result.Completed, result.Reason.Length > 0), Is.EqualTo((SaveDeleteStatus.Replaced, true, true)));
            }

            var refused = save.Delete(foreign!);
            Assert.That((refused.Status, refused.Completed, refused.Reason.Length > 0), Is.EqualTo((SaveDeleteStatus.NotAttempted, false, true)));
            Assert.That((store.Content, store.Reads, store.DeleteCalls, save.Existing, save.Found), Is.EqualTo((_a, reads, 0, ExistingSave.Valid, false)));
            Assert.That(other.Delete(foreign!).Status, Is.EqualTo(SaveDeleteStatus.Deleted), "断られた権限は、元の保存先ではまだ使える");

            // 読む途中の例外でも権限は残る。見つけたセーブの確認中に自分のセーブを消したら、その確認は使えない
            save.Write(_b, out var last);
            store.ReadThrows = true;
            Assert.Throws<InjectedException>(() => save.Delete(last!));
            store.ReadThrows = false;
            save.Reload();
            var ticket = save.AskOverwrite()!;
            Assert.That((save.Found, save.Delete(last!).Status), Is.EqualTo((true, SaveDeleteStatus.Deleted)));
            Assert.That(save.WriteConfirmed(ticket, _mine).Status, Is.EqualTo(SaveWriteStatus.Blocked));
        }

        [Test]
        public void S18_RealFile_DeleteIsRefusedWhileLocked_AndSparesAReplacement()
        {
            var dir = Path.Combine(Path.GetTempPath(), "snapshot-save-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSaveStore(Path.Combine(dir, "save.txt"), 4096);
                var save = Open(store);
                Assert.That(save.Write(_a, out var right).Saved, Is.True);
                using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // 読めるが消せない（Windows）。消せる環境では Deleted になる
                    Assert.That(save.Delete(right!).Status, Is.EqualTo(File.Exists(store.FilePath) ? SaveDeleteStatus.Failed : SaveDeleteStatus.Deleted));
                }

                File.WriteAllText(store.FilePath, _b);
                Assert.That(save.Delete(right!).Status, Is.EqualTo(SaveDeleteStatus.Replaced));
                Assert.That(File.ReadAllText(store.FilePath), Is.EqualTo(_b));
                Assert.That(save.TryTake(out _, out right), Is.True);
                Assert.That(save.Delete(right!).Status, Is.EqualTo(SaveDeleteStatus.Deleted));
                Assert.That(File.Exists(store.FilePath), Is.False);
                Assert.That(Open(store).Existing, Is.EqualTo(ExistingSave.Missing));
            }
            finally
            {
                if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
            }
        }

        /// <summary>完了とみなすのは Deleted と Replaced だけ。試していない・失敗・知らない値では、呼び出し側が権限を捨てない。</summary>
        [Test]
        public void S19_OnlyDeletedAndReplaced_AreCompleted()
        {
            Assert.That((default(SaveDeleteResult).Status, default(SaveDeleteResult).Reason), Is.EqualTo((SaveDeleteStatus.NotAttempted, "")));
            for (var status = -1; status < 100; status++)
            {
                var result = (SaveDeleteResult)Activator.CreateInstance(
                    typeof(SaveDeleteResult), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { (SaveDeleteStatus)status, "" }, null)!;
                Assert.That(result.Completed, Is.EqualTo((SaveDeleteStatus)status is SaveDeleteStatus.Deleted or SaveDeleteStatus.Replaced), $"{status}");
            }
        }

        /// <summary>始めの状態 × 確認の間の変化の全ての組。確かめた相手と同じ、読めるセーブだけを、1 回の読み込みで引き継ぐ。</summary>
        [Test]
        public void S21_ConfirmedTake_OnlyTakesTheExplainedTarget([Values(false, true)] bool reloadWhileAsking)
        {
            foreach (var start in _starts)
            {
                foreach (var now in _nows)
                {
                    var trace = $"{start} → {now}";
                    var store = new ProbeStore();
                    var save = Begin(start, store);
                    var writes = store.WriteCalls;
                    var ticket = save.AskOverwrite();
                    if (ticket == null) { continue; }
                    var target = store.Content;
                    Change(store, now);
                    if (reloadWhileAsking) { save.Reload(); }
                    var reads = store.Reads;
                    var same = WasReadable(start) && now == Now.Same;
                    Assert.That(save.TryTakeConfirmed(ticket, out var value), Is.EqualTo(same), trace);
                    Assert.That(store.Reads - reads, Is.EqualTo(1), trace);
                    Assert.That(value == null ? null : Progress.Encode(value.Day), Is.EqualTo(same ? target : null), trace);
                    Assert.That(save.Found, Is.EqualTo(!same && store.ReadFailure == null && (store.Content == _a || store.Content == _b)), trace);

                    // 券は使い切る。引き継げたときだけ、以後は確かめずに書ける
                    Assert.That(save.TryTakeConfirmed(ticket, out _), Is.False, trace);
                    Assert.That(save.WriteConfirmed(ticket, _mine).Status, Is.EqualTo(SaveWriteStatus.Blocked), trace);
                    Assert.That(store.Reads - reads, Is.EqualTo(1), trace);
                    Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((writes, 0)), trace);
                    var before = store.Content;
                    var free = same || (now == Now.Gone && WasReadable(start));
                    Assert.That(save.Write(_mine).Saved, Is.EqualTo(free), trace);
                    Assert.That(store.Content, Is.EqualTo(free ? _mine : before), trace);
                }
            }
        }

        /// <summary>比べるために読んだ後で保存先が変わっても、受け取るのは比べた値。<see cref="SnapshotSave{T}.TryTake(out T)"/> の契約（今あるものを引き継ぐ）は変えない。</summary>
        [Test]
        public void S22_ConfirmedTake_DoesNotReadAgainAfterComparing([Values(false, true)] bool confirmed)
        {
            var reads = new ScriptedReadStore(new MemorySaveStore());
            var save = Open(reads);
            reads.Script(ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_b));
            save.Reload();
            var ticket = save.AskOverwrite()!;
            Progress value;
            if (confirmed) { Assert.That(save.TryTakeConfirmed(ticket, out value), Is.True); }
            else
            {
                save.Reload();
                Assert.That(save.Content, Is.EqualTo(_a), "先に比べても");
                Assert.That(save.TryTake(out value), Is.True);
            }

            Assert.That((value.Day, reads.Remaining), Is.EqualTo(confirmed ? (1, 1) : (2, 0)));
            Assert.That(save.Stored, Is.Null, "渡した値を持ち続けない");
        }

        [Test]
        public void S23_ConfirmedTake_ExceptionsAndForeignTickets_NeverUnlockTheSave()
        {
            var store = new ProbeStore();
            var save = Begin(Start.FoundAfterMissing, store);
            var ticket = save.AskOverwrite()!;
            store.ReadThrows = true;
            Assert.Throws<InjectedException>(() => save.TryTakeConfirmed(ticket, out _));
            store.ReadThrows = false;
            Assert.That((save.IsProtected, save.Existing), Is.EqualTo((true, ExistingSave.Unreadable)));
            Assert.That(save.TryTakeConfirmed(ticket, out _), Is.False, "例外でも使い切る");
            save.Reload();
            Assert.That(save.Found, Is.True);

            var foreign = Begin(Start.FoundAfterMissing, new ProbeStore()).AskOverwrite()!;
            var old = save.AskOverwrite()!;
            var current = save.AskOverwrite()!;
            var reads = store.Reads;
            Assert.That(save.TryTakeConfirmed(foreign, out _) || save.TryTakeConfirmed(old, out _), Is.False);
            save.CancelOverwrite();
            Assert.That(save.TryTakeConfirmed(current, out _), Is.False, "やめた券");
            Assert.That((store.Reads, store.WriteCalls, save.Found), Is.EqualTo((reads, 0, true)));
        }

        /// <summary>引き継ぎに成功したら、前の権限では消せない（<see cref="SnapshotSave{T}.TryTake(out T)"/> と同じ）。</summary>
        [Test]
        public void S24_ConfirmedTake_InvalidatesTheOldOwnership()
        {
            var store = new ProbeStore();
            var save = Open(store);
            Assert.That(save.Write(_a, out var old).Saved, Is.True);
            store.ReadFailure = "ロック中";
            save.Reload();
            store.ReadFailure = null;
            save.Reload();
            Assert.That(save.Found, Is.True);
            Assert.That(save.TryTakeConfirmed(save.AskOverwrite()!, out _), Is.True);
            Assert.That(save.Delete(old!).Status, Is.EqualTo(SaveDeleteStatus.Replaced));
            Assert.That((store.DeleteCalls, store.Content), Is.EqualTo((0, _a)));
        }

        [Test]
        public void S13_Misuse_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new SnapshotSave<Progress>(null!, Progress.Decode));
            Assert.Throws<ArgumentNullException>(() => _ = new SnapshotSave<Progress>(new ProbeStore(), null!));
            var store = new ProbeStore { Content = Broken1 };
            var save = Open(store);
            Assert.Throws<ArgumentException>(() => save.Write(""), "守っている間でも引数の誤りは隠さない");
            Assert.Throws<ArgumentException>(() => save.Write(null!));
            Assert.Throws<ArgumentNullException>(() => save.WriteConfirmed(null!, _mine));
            Assert.Throws<ArgumentNullException>(() => save.TryTakeConfirmed(null!, out _));
            Assert.Throws<ArgumentNullException>(() => save.Delete(null!));

            static bool Null(string content, out Progress value, out string reason)
            {
                value = null!;
                reason = "";
                return true;
            }

            Assert.Throws<InvalidOperationException>(() => _ = new SnapshotSave<Progress>(store, Null));
            Assert.That(store.WriteCalls, Is.EqualTo(0));
        }
    }

    /// <summary>
    /// 乱択の操作列で SnapshotSave と参照モデルを 1 操作ごとに比べる。
    /// モデルは「最後に見たもの」と「自分のセーブか」「失うかもしれないものを見たか」だけを持ち、製品の状態（ExistingSave）では判断しない。
    /// 保存先は、いつでも外から替わりうる。
    /// </summary>
    public sealed class SnapshotModelTests
    {
        private const int Steps = 40;
        private static readonly string?[] _outside = { null, "壊れている", "別の壊れ方", Progress.Encode(1), Progress.Encode(2) };

        [Test]
        public void S20_MatchesTheModel() => Run(1000);

        [Test]
        [Explicit("全件の照合。パッケージを変えたときに実行する")]
        public void S20_MatchesTheModel_Full() => Run(20000);

        private static void Run(int seeds)
        {
            var seen = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int seed = 0; seed < seeds; seed++) { new Session(seed, seen).Play(); }
            var text = $"{seeds} シード × {Steps} 操作:";
            foreach (var pair in seen) { text += $" {pair.Key}={pair.Value}"; }
            TestContext.WriteLine(text);
            foreach (var key in new[]
            {
                "Write-Saved", "Write-Failed", "Write-Blocked", "Write-例外", "Take-true", "Take-false", "Take-例外", "Reload-例外",
                "確かめてTake-true", "確かめてTake-相手が変わった", "確かめてTake-読めない", "確かめてTake-例外", "確かめてTake-使えない券",
                "Ask-あり", "Ask-なし", "Confirm-Saved", "Confirm-Failed", "Confirm-例外", "Confirm-相手が変わった", "Confirm-読めない",
                "Confirm-古い券", "Confirm-別の保存先の券", "Cancel", "再起動", "見つけたセーブ",
                "Delete-Deleted", "Delete-既に無い", "Delete-Replaced", "Delete-Failed", "Delete-例外", "Delete-成立したのに失敗",
                "Delete-失効した権限", "Delete-別の保存先の権限", "Delete-見つけた印のまま", "Delete-同じ文字列の古い権限",
            })
            {
                Assert.That(seen.ContainsKey(key), Is.True, $"「{key}」が一度も起きていない");
            }
        }

        private sealed class Session
        {
            private readonly int _seed;
            private readonly SortedDictionary<string, int> _seen;
            private readonly List<string> _log = new();
            private readonly ProbeStore _store = new();
            private readonly List<OverwriteTicket> _tickets = new();
            private readonly OverwriteTicket _foreign;
            private uint _random;
            private int _serial = 100;
            private SnapshotSave<Progress> _save = null!;

            // モデル
            private string? _file;
            private bool _locked;
            private string? _text;
            private bool _unreadable;
            private bool _mine;
            private bool _danger;
            private bool _inHand;
            private int _deletes;
            private readonly List<(SaveOwnership Right, string Text)> _rights = new();
            private readonly SaveOwnership _foreignRight;
            private int _live = -1; // 有効な権限の番号
            private OverwriteTicket? _ticket;
            private string? _targetText;
            private bool _targetGood;

            public Session(int seed, SortedDictionary<string, int> seen)
            {
                (_seed, _seen) = (seed, seen);
                _random = unchecked(((uint)seed + 1) * 2654435761u) | 1u;
                _foreign = new SnapshotSave<Progress>(new ProbeStore { Content = "壊れている" }, Progress.Decode).AskOverwrite()!;
                new SnapshotSave<Progress>(new ProbeStore(), Progress.Decode).Write(Progress.Encode(1), out var foreign);
                _foreignRight = foreign!;
                SetFile(_outside[Next(_outside.Length)]);
                _locked = Next(3) == 0;
                Restart();
            }

            private static bool Good(string? text) => text != null && Progress.Decode(text, out _, out _);

            private bool Found => Good(_text) && !_mine;

            private bool Protected => _danger || Found;

            public void Play()
            {
                for (int i = 0; i < Steps; i++) { Step(); }
            }

            private void Step()
            {
                switch (Next(20))
                {
                    case 0:
                    case 1:
                        SetFile(_outside[Next(_outside.Length)]);
                        Log("外から変更");
                        break;
                    case 2:
                        _locked = !_locked;
                        Log("ロックを切替");
                        break;
                    case 3:
                        _store.WriteFailure = _store.WriteFailure == null ? "書けない" : null;
                        Log("書き込みの失敗を切替");
                        break;
                    case 4:
                        if (Next(4) == 0) { Restart(); }
                        break;
                    case 5:
                    case 6:
                        if (Throwing(read: true, () => _save.Reload())) { Mark("Reload-例外"); }
                        else
                        {
                            Read(first: false);
                            _save.Reload();
                        }

                        Log("Reload");
                        break;
                    case 7:
                        Take();
                        break;
                    case 8:
                    case 9:
                    case 10:
                        Write();
                        break;
                    case 11:
                    case 12:
                        _ticket = _save.AskOverwrite();
                        var can = Protected && !_unreadable;
                        Equal(_ticket != null, can, "確かめられるか");
                        (_targetText, _targetGood) = (_text, Good(_text));
                        if (_ticket != null) { _tickets.Add(_ticket); }
                        Mark(can ? "Ask-あり" : "Ask-なし");
                        Log("Ask");
                        break;
                    case 13:
                        if (Next(3) != 0) { break; }
                        _save.CancelOverwrite();
                        _ticket = null;
                        Mark("Cancel");
                        Log("Cancel");
                        break;
                    case 14:
                    case 15:
                        Delete();
                        break;
                    case 16:
                    case 17:
                        TakeConfirmed();
                        break;
                    default:
                        Confirm();
                        break;
                }

                Compare();
            }

            private void Restart()
            {
                _store.ReadFailure = _locked ? "読めない" : null;
                Read(first: true);
                _save = new SnapshotSave<Progress>(_store, Progress.Decode);
                (_ticket, _live) = (null, -1);
                _rights.Clear();
                Mark("再起動");
                Log("再起動");
                Compare();
            }

            private void Read(bool first)
            {
                _unreadable = _locked;
                _text = _locked ? null : _file;
                _mine = Good(_text) && (first || _mine);
                _inHand = Good(_text);
                _danger = _locked || (_text == null ? _danger && !first : !Good(_text));
                if (Found) { Mark("見つけたセーブ"); }
            }

            /// <summary>ときどき保存領域に例外を起こす。起きたら、モデルは「読めない」か「何も変わらない」になる。</summary>
            private bool Throwing(bool read, Action act)
            {
                if (Next(8) != 0) { return false; }
                (_store.ReadThrows, _store.WriteThrows) = (read, !read);
                Assert.Throws<InjectedException>(() => act());
                (_store.ReadThrows, _store.WriteThrows) = (false, false);
                if (read) { (_text, _unreadable, _mine, _danger, _inHand) = (null, true, false, true, false); }
                return true;
            }

            private void Take()
            {
                if ((!_mine || !_inHand) && Throwing(read: true, () => _save.TryTake(out _)))
                {
                    Mark("Take-例外");
                    Log("Take 例外");
                    return;
                }

                // 自分のセーブでも、前に渡した・書いた後なら読み直す
                if (!_mine || !_inHand) { Read(first: false); }
                var ok = _save.TryTake(out var value, out var right);
                Equal(ok, Good(_text), "引き継げたか");
                Grant(right, ok ? _text : null);
                if (ok)
                {
                    Equal(Progress.Encode(value.Day), _text!, "引き継いだ中身");
                    (_mine, _ticket, _inHand) = (true, null, false);
                    value.Day = -1; // 渡した後に書き換えても、以後の読み込みに影響しない
                }

                Mark(ok ? "Take-true" : "Take-false");
                Log("Take");
            }

            /// <summary>1 回だけ読み、確かめた文字列と同じで正しいセーブのときだけ、その値が渡る。</summary>
            private void TakeConfirmed()
            {
                if (_tickets.Count == 0 && Next(4) != 0) { return; }
                var ticket = Next(8) == 0 || _tickets.Count == 0 ? _foreign : Next(4) == 0 ? _tickets[Next(_tickets.Count)] : _ticket ?? _tickets[^1];
                var reads = _store.Reads;
                if (!ReferenceEquals(ticket, _ticket))
                {
                    Mark("確かめてTake-使えない券");
                    Log("確かめて Take 使えない券");
                    Equal(_save.TryTakeConfirmed(ticket, out _), false, "使えない券");
                    Equal(_store.Reads, reads, "読まない");
                    return;
                }

                _ticket = null;
                if (Throwing(read: true, () => _save.TryTakeConfirmed(ticket, out _)))
                {
                    Mark("確かめてTake-例外");
                    Log("確かめて Take 例外");
                    return;
                }

                Read(first: false);
                var same = Good(_text) && _text == _targetText;
                var ok = _save.TryTakeConfirmed(ticket, out var value);
                Mark(same ? "確かめてTake-true" : _unreadable ? "確かめてTake-読めない" : "確かめてTake-相手が変わった");
                Log("確かめて Take");
                Equal(ok, same, "確かめたものを引き継げたか");
                Equal(_store.Reads, reads + 1, "1 回だけ読む");
                if (!ok) { return; }
                Equal(Progress.Encode(value.Day), _text!, "引き継いだ中身");
                (_mine, _inHand, _live) = (true, false, -1);
                value.Day = -1;
            }

            private void Write()
            {
                var content = Progress.Encode(_serial++);
                if (_mine && Throwing(read: false, () => _save.Write(content)))
                {
                    Mark("Write-例外");
                    Log("Write 例外");
                    return;
                }

                // ときどき前と同じ文字列を書く（文字列が同じでも、前の権限では消せない）
                if (_live >= 0 && Next(4) == 0) { content = _rights[_live].Text; }
                if (!_mine) { Read(first: false); }
                var blocked = Protected;
                Finish("Write", blocked ? SaveWriteStatus.Blocked : null, content, _save.Write(content, out var right), right);
            }

            /// <summary>成功したときだけ権限が渡り、それだけが有効になる。</summary>
            private void Grant(SaveOwnership? right, string? text)
            {
                Equal(right?.Content ?? "（なし）", text ?? "（なし）", "権限の文字列");
                if (right == null) { return; }
                _live = _rights.Count;
                _rights.Add((right, text!));
            }

            /// <summary>渡すのは、有効な・失効した・別の保存先の権限のどれか。消えるのは、有効な権限のものが今もあるときだけ。</summary>
            private void Delete()
            {
                var pick = _live >= 0 && Next(3) > 0 ? _live : _rights.Count > 0 && Next(4) > 0 ? Next(_rights.Count) : -1;
                if (pick != _live || pick < 0)
                {
                    var reads = _store.Reads;
                    var refused = _save.Delete(pick < 0 ? _foreignRight : _rights[pick].Right);
                    Mark(pick < 0 ? "Delete-別の保存先の権限" : _text == _rights[pick].Text ? "Delete-同じ文字列の古い権限" : "Delete-失効した権限");
                    Log("Delete 使えない権限");
                    Equal(refused.Status, pick < 0 ? SaveDeleteStatus.NotAttempted : SaveDeleteStatus.Replaced, "使えない権限の結果");
                    Equal(_store.Reads, reads, "読まない");
                    return;
                }

                var (right, content) = _rights[pick];
                if (Throwing(read: true, () => _save.Delete(right)))
                {
                    Mark("Delete-例外");
                    Log("Delete 例外");
                    return;
                }

                Read(first: false);
                var match = !_unreadable && _text == content;
                if (match && Found) { Mark("Delete-見つけた印のまま"); }
                var lands = match && Next(4) == 0;
                _store.DeleteLands = lands;
                _store.DeleteFailure = lands || Next(4) == 0 ? "消せない" : null;
                var fails = _store.DeleteFailure != null || _store.WriteFailure != null;
                var expected = _unreadable || (match && fails) ? SaveDeleteStatus.Failed
                    : match || _text == null ? SaveDeleteStatus.Deleted
                    : SaveDeleteStatus.Replaced;
                if (match) { _deletes++; }
                var result = _save.Delete(right);
                (_store.DeleteLands, _store.DeleteFailure) = (false, null);
                Mark(lands ? "Delete-成立したのに失敗" : expected == SaveDeleteStatus.Deleted && !match ? "Delete-既に無い" : "Delete-" + expected);
                Log("Delete");
                Equal(result.Status, expected, "削除の結果");
                Equal(result.Reason.Length == 0, expected == SaveDeleteStatus.Deleted, "削除の理由の有無");
                if (match && (lands || !fails)) { SetModelFile(null); }
                if (expected != SaveDeleteStatus.Failed) { _live = -1; }
                if (expected == SaveDeleteStatus.Replaced) { _mine = false; }
                if (expected != SaveDeleteStatus.Deleted) { return; }
                _ticket = null;
                if (match) { (_text, _mine, _danger, _inHand) = (null, false, false, false); }
            }

            private void Confirm()
            {
                if (_tickets.Count == 0 && Next(4) != 0) { return; }
                var content = Progress.Encode(_serial++);
                var ticket = Next(8) == 0 || _tickets.Count == 0 ? _foreign : Next(4) == 0 ? _tickets[Next(_tickets.Count)] : _ticket ?? _tickets[^1];
                if (!ReferenceEquals(ticket, _ticket))
                {
                    var reads = _store.Reads;
                    Mark(ReferenceEquals(ticket, _foreign) ? "Confirm-別の保存先の券" : "Confirm-古い券");
                    Finish("Confirm", SaveWriteStatus.Blocked, content, _save.WriteConfirmed(ticket, content, out var none), none);
                    Equal(_store.Reads, reads, "読まない");
                    return;
                }

                _ticket = null;
                if (Throwing(read: true, () => _save.WriteConfirmed(ticket, content)))
                {
                    Mark("Confirm-例外");
                    Log("Confirm 例外");
                    return;
                }

                Read(first: false);
                // 消えたセーブを確かめた（相手が null）なら、今も「消えた」のままのときだけ同じ相手
                var same = !_unreadable && _text == _targetText && Good(_text) == _targetGood && Protected;
                if (!same) { Mark(_unreadable ? "Confirm-読めない" : "Confirm-相手が変わった"); }
                Finish("Confirm", same ? null : SaveWriteStatus.Blocked, content, _save.WriteConfirmed(ticket, content, out var right), right);
            }

            /// <summary>expected が null なら、保存領域まで届くはず。</summary>
            private void Finish(string operation, SaveWriteStatus? expected, string content, SaveWriteResult result, SaveOwnership? right)
            {
                var status = expected ?? (_store.WriteFailure == null ? SaveWriteStatus.Saved : SaveWriteStatus.Failed);
                if (status == SaveWriteStatus.Saved)
                {
                    SetModelFile(content);
                    (_text, _mine, _danger, _unreadable, _ticket, _inHand) = (content, true, false, false, null, false);
                }

                Mark(operation + "-" + status);
                Log(operation);
                Equal(result.Status, status, "結果");
                Grant(right, status == SaveWriteStatus.Saved ? content : null);
                Equal(result.Reason.Length == 0, status == SaveWriteStatus.Saved, "理由の有無");
            }

            private void Compare()
            {
                _store.ReadFailure = _locked ? "読めない" : null;
                Equal(_store.Content ?? "（なし）", _file ?? "（なし）", "ファイル");
                Equal(_store.DeleteCalls, _deletes, "削除");
                Equal(_save.Content ?? "（なし）", _text ?? "（なし）", "読んだ文字列");
                Equal(_save.Found, Found, "見つけた印");
                Equal(_save.IsProtected, Protected, "守っているか");
                Equal(_save.CanAskOverwrite, Protected && !_unreadable, "確かめられるか");
                Equal(_save.Existing == ExistingSave.Unreadable, _unreadable, "読めないか");
                Equal(_save.Stored == null ? "（なし）" : Progress.Encode(_save.Stored.Day), _inHand ? _text! : "（なし）", "案内に使う中身");
            }

            private void SetFile(string? content)
            {
                SetModelFile(content);
                _store.Content = content;
            }

            private void SetModelFile(string? content) => _file = content;

            private void Log(string operation) => _log.Add($"{operation}（ファイル {_file?.Length ?? -1}、ロック {_locked}、自分 {_mine}、守る {Protected}）");

            private void Mark(string key)
            {
                _seen.TryGetValue(key, out var n);
                _seen[key] = n + 1;
            }

            private void Equal<TValue>(TValue actual, TValue expected, string what)
            {
                if (EqualityComparer<TValue>.Default.Equals(actual, expected)) { return; }
                Assert.Fail($"seed {_seed}：{what} が {actual}（期待 {expected}）\n操作列:\n{string.Join("\n", _log)}");
            }

            // System.Random は Mono と .NET で系列が一致する保証がない
            private int Next(int bound)
            {
                _random ^= _random << 13;
                _random ^= _random >> 17;
                _random ^= _random << 5;
                return (int)((_random >> 4) % (uint)bound);
            }
        }
    }
}
