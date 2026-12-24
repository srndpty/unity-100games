using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace SaveText.Tests
{
    /// <summary>通算記録の復旧：選べる操作、断り、結末の分類、理由、例外。</summary>
    public sealed class TallyRecoveryTests
    {
        private const string Broken = "壊れた記録";
        private const string Locked = "ロック中";
        private const string NoWrite = "書き込み不可";

        private static TallyRecovery<Count> New(ISaveStore store) => new(
            new TallySave<Count>(store, default, Count.Encode, Count.Decode, Count.Merge));

        /// <summary>元の記録の状態と、未保存の有無をそろえる。書き込みは直し、数え直せるよう回数も返す。</summary>
        private static TallyRecovery<Count> Prepare(ProbeStore store, string existing, bool unsaved)
        {
            store.Content = existing switch { "無い" => null, "破損" => Broken, _ => Ints.Encode(7) };
            store.ReadFailure = existing is "失敗" or "消失" ? Locked : null;
            var records = New(store);
            if (existing == "消失")
            {
                store.ReadFailure = null;
                store.Content = null;
                records.Reload();
            }

            if (unsaved)
            {
                store.WriteFailure = NoWrite;
                records.Record(new Count(1));
                store.WriteFailure = null;
            }

            return records;
        }

        // ---- 選べる操作 ----

        [TestCase("無い", false)]
        [TestCase("無い", true, RecoveryAction.Retry)]
        [TestCase("正常", false)]
        [TestCase("正常", true, RecoveryAction.Retry)]
        [TestCase("失敗", false, RecoveryAction.Reload)]
        [TestCase("失敗", true, RecoveryAction.Retry)]
        [TestCase("破損", false, RecoveryAction.Remake)]
        [TestCase("破損", true, RecoveryAction.Retry, RecoveryAction.Remake)]
        [TestCase("消失", false, RecoveryAction.Remake)]
        [TestCase("消失", true, RecoveryAction.Retry, RecoveryAction.Remake)]
        public void OnlyTheseActionsCanBeChosen(string existing, bool unsaved, params RecoveryAction[] expected)
        {
            var store = new ProbeStore();
            var records = Prepare(store, existing, unsaved);
            Assert.That(records.Available(), Is.EqualTo(expected));
            Assert.That(records.HasUnsaved, Is.EqualTo(unsaved));
            Assert.That(records.ReadFailure != null, Is.EqualTo(existing is "失敗" or "破損" or "消失"));

            // 出していない操作は、呼んでも保存領域に触れず、何も変えない
            foreach (var action in new[] { RecoveryAction.Retry, RecoveryAction.Reload, RecoveryAction.Remake })
            {
                if (expected.Contains(action)) { continue; }
                var before = State(store, records);
                Run(records, action);
                Assert.That(State(store, records), Is.EqualTo(before), $"{action}");
                Assert.That(records.Result, Is.EqualTo(RecoveryResult.NotAttempted), $"{action}");
            }
        }

        private static string State(ProbeStore store, TallyRecovery<Count> records) => string.Join(
            "|", store.Content, store.Reads, store.WriteCalls, store.DeleteCalls, records.Total, records.HasUnsaved,
            records.ReadFailure, records.WriteFailure, string.Join(",", records.Available()));

        private static void Run(TallyRecovery<Count> records, RecoveryAction action)
        {
            switch (action)
            {
                case RecoveryAction.Retry: records.Retry(); break;
                case RecoveryAction.Reload: records.Reload(); break;
                case RecoveryAction.Remake: records.RemakeConfirmed(); break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        [Test]
        public void DefaultsAreNeitherSuccessNorAnAction()
        {
            Assert.That(default(RecoveryResult), Is.EqualTo(RecoveryResult.NotAttempted));
            Assert.That(default(RecoveryAction), Is.EqualTo(RecoveryAction.None));
            Assert.That(New(new ProbeStore()).Result, Is.EqualTo(RecoveryResult.NotAttempted));
            Assert.That(() => new TallyRecovery<Count>(null!), Throws.ArgumentNullException);
        }

        /// <summary>前の操作の成功を、次に断った操作の結末と取り違えない。</summary>
        [Test]
        public void RefusalReplacesTheLastResult()
        {
            var records = New(new ProbeStore());
            records.Record(new Count(1));
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.Saved));
            records.Retry();
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.NotAttempted));
        }

        // ---- 結末 ----

        /// <summary>操作の間に外で変わった結果ごとの結末。書いた回数・中身・理由まで決まる。</summary>
        [TestCase(RecoveryAction.Reload, "失敗", false, "正常", RecoveryResult.Restored, 0)]
        [TestCase(RecoveryAction.Reload, "失敗", false, "破損", RecoveryResult.StillProtected, 0)]
        [TestCase(RecoveryAction.Reload, "失敗", false, "無い", RecoveryResult.StillProtected, 0)]
        [TestCase(RecoveryAction.Reload, "失敗", false, "失敗", RecoveryResult.StillProtected, 0)]
        [TestCase(RecoveryAction.Retry, "失敗", true, "正常", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Retry, "失敗", true, "破損", RecoveryResult.Failed, 0)]
        [TestCase(RecoveryAction.Retry, "失敗", true, "無い", RecoveryResult.Failed, 0)]
        [TestCase(RecoveryAction.Retry, "失敗", true, "失敗", RecoveryResult.Failed, 0)]
        [TestCase(RecoveryAction.Remake, "破損", false, "正常", RecoveryResult.Restored, 0)]
        [TestCase(RecoveryAction.Remake, "破損", true, "正常", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Remake, "破損", false, "破損", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Remake, "破損", true, "破損", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Remake, "消失", false, "無い", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Remake, "消失", true, "無い", RecoveryResult.Saved, 1)]
        [TestCase(RecoveryAction.Remake, "破損", false, "失敗", RecoveryResult.StillProtected, 0)]
        [TestCase(RecoveryAction.Remake, "破損", true, "失敗", RecoveryResult.Failed, 0)]
        public void EachOutcomeIsToldApart(
            RecoveryAction action, string existing, bool unsaved, string found, RecoveryResult expected, int writes)
        {
            var store = new ProbeStore();
            var records = Prepare(store, existing, unsaved);
            store.ReadFailure = found == "失敗" ? Locked : null;

            // 今の版が書かない追加項目があっても、足す分がなければ 1 バイトも変えない
            var kept = found switch { "無い" => null, "破損" => Broken, _ => WithExtraLine(7) };
            store.Content = kept;
            var (reads, before) = (store.Reads, store.WriteCalls);
            Run(records, action);
            Assert.That(records.Result, Is.EqualTo(expected));
            Assert.That(store.Reads, Is.EqualTo(reads + 1), "読み直しは 1 回だけ");
            Assert.That(store.WriteCalls, Is.EqualTo(before + writes));
            Assert.That(store.DeleteCalls, Is.Zero);
            var total = (found == "正常" ? 7 : 0) + (unsaved ? 1 : 0);
            Assert.That(records.Total.Clears, Is.EqualTo(total));
            Assert.That(store.Content, Is.EqualTo(writes > 0 ? Ints.Encode(total) : kept));
            Assert.That(records.HasUnsaved, Is.EqualTo(expected == RecoveryResult.Failed));
            Assert.That(records.WriteFailure, Is.Null, "書こうとしていない");
            Assert.That(records.ReadFailure != null, Is.EqualTo(writes == 0 && found != "正常"));
        }

        private static string WithExtraLine(int count) => SaveLines.Sign(
            SaveLines.Header("tally-test", 1, 7) + SaveLines.Line("v0", SaveLines.Num(count)) + SaveLines.Line("later", "1"));

        /// <summary>書けなければ、未保存の分がなくても失敗。理由は残り、書けたら消える。</summary>
        [Test]
        public void WriteFailureStaysUntilTheNextOperation([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore();
            var records = Prepare(store, "破損", unsaved);
            store.WriteFailure = NoWrite;
            records.RemakeConfirmed();
            Assert.That((records.Result, records.WriteFailure), Is.EqualTo((RecoveryResult.Failed, NoWrite)));
            Assert.That(records.HasUnsaved, Is.EqualTo(unsaved));
            Assert.That(store.Content, Is.EqualTo(Broken));
            records.Reload();
            Assert.That(records.WriteFailure, Is.EqualTo(NoWrite), "断った操作では消えない");
            store.WriteFailure = null;
            records.RemakeConfirmed();
            Assert.That((records.Result, records.WriteFailure), Is.EqualTo((RecoveryResult.Saved, (string?)null)));
            Assert.That(records.Available(), Is.Empty);
        }

        /// <summary>書けなかった後に読めなくなったら、古い書き込みの理由を残さない。</summary>
        [Test]
        public void OldWriteFailureIsGoneWhenTheRecordCannotBeRead()
        {
            var store = new ProbeStore { WriteFailure = NoWrite };
            var records = Prepare(store, "破損", false);
            store.WriteFailure = NoWrite;
            records.RemakeConfirmed();
            store.ReadFailure = Locked;
            records.RemakeConfirmed();
            Assert.That((records.Result, records.WriteFailure, records.ReadFailure),
                Is.EqualTo((RecoveryResult.StillProtected, (string?)null, Locked)));
            records.Reload();
            Assert.That(records.WriteFailure, Is.Null);
        }

        [Test]
        public void SeveralRecordsAreSavedTogetherAndStopAtTheLimit()
        {
            var store = new ProbeStore { Content = Ints.Encode(int.MaxValue - 1), WriteFailure = NoWrite };
            var records = New(store);
            for (var i = 0; i < 3; i++)
            {
                records.Record(new Count(1));
                Assert.That(records.Result, Is.EqualTo(RecoveryResult.Failed));
            }

            store.WriteFailure = null;
            records.Retry();
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.Saved));
            Assert.That(store.Content, Is.EqualTo(Ints.Encode(int.MaxValue)));

            // 上限で値が変わらなくても、書けなければ未保存で、再試行できる
            store.WriteFailure = NoWrite;
            records.Record(new Count(1));
            Assert.That(records.Available(), Is.EqualTo(new[] { RecoveryAction.Retry }));
            store.WriteFailure = null;
            records.Retry();
            Assert.That((records.Result, records.HasUnsaved), Is.EqualTo((RecoveryResult.Saved, false)));
        }

        // ---- 例外 ----

        /// <summary>保存の例外は、結末と理由を決めてから、元の例外のまま伝わる。記録は 1 回だけ数える。</summary>
        [Test]
        public void ExceptionsAreClassifiedAndRethrown(
            [Values(RecoveryAction.None, RecoveryAction.Retry, RecoveryAction.Remake)] RecoveryAction action,
            [Values(true, false)] bool onRead)
        {
            if (action == RecoveryAction.None && onRead) { return; }
            var store = new ProbeStore();
            var records = Prepare(store, action == RecoveryAction.None ? "正常" : "破損", action == RecoveryAction.Retry);
            var content = store.Content = action == RecoveryAction.Retry ? Ints.Encode(7) : store.Content;
            store.ReadThrows = onRead;
            store.WriteThrows = !onRead;
            var thrown = Assert.Throws<InjectedException>(() =>
            {
                if (action == RecoveryAction.None) { records.Record(new Count(1)); }
                else { Run(records, action); }
            })!;
            Assert.That(thrown.StackTrace!.Contains(nameof(ProbeStore), StringComparison.Ordinal), Is.True, thrown.StackTrace);
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.Failed));
            Assert.That(records.WriteFailure, Is.EqualTo(thrown.Message));
            Assert.That(store.Content, Is.EqualTo(content));
            Assert.That(records.HasUnsaved, Is.EqualTo(action != RecoveryAction.Remake));

            store.ReadThrows = store.WriteThrows = false;
            if (action == RecoveryAction.Remake) { return; }
            records.Retry();
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.Saved));
            Assert.That(store.Content, Is.EqualTo(Ints.Encode(8)));
        }

        /// <summary>読み直しだけの例外は、保存の失敗にしない。守りは続き、前の結末も残らない。</summary>
        [Test]
        public void ExceptionWhileReloadingIsNotASaveFailure()
        {
            var store = new ProbeStore();
            var records = Prepare(store, "失敗", false);
            store.ReadFailure = null;
            store.ReadThrows = true;
            Assert.Throws<InjectedException>(records.Reload);
            Assert.That((records.Result, records.WriteFailure), Is.EqualTo((RecoveryResult.StillProtected, (string?)null)));
            Assert.That(records.ReadFailure, Is.Not.Null);
            Assert.That(records.Available(), Is.EqualTo(new[] { RecoveryAction.Reload }));
            store.ReadThrows = false;
            records.Reload();
            Assert.That((records.Result, records.Total.Clears, store.WriteCalls), Is.EqualTo((RecoveryResult.Restored, 7, 0)));
        }

        /// <summary>つくりなおしの読み直しで出た例外の理由は、次の読み直しで消える。</summary>
        [Test]
        public void ReloadClearsTheReasonOfTheLastException()
        {
            var store = new ProbeStore();
            var records = Prepare(store, "破損", false);
            store.ReadThrows = true;
            Assert.Throws<InjectedException>(records.RemakeConfirmed);
            Assert.That((records.Result, records.WriteFailure != null), Is.EqualTo((RecoveryResult.Failed, true)));
            store.ReadThrows = false;
            store.Content = Ints.Encode(7);
            records.Reload();
            Assert.That((records.Result, records.WriteFailure), Is.EqualTo((RecoveryResult.Restored, (string?)null)));
        }

        [Test]
        public void EncodingExceptionIsAlsoAFailure()
        {
            var store = new ProbeStore();
            var records = new TallyRecovery<Count>(new TallySave<Count>(
                store, default, _ => throw new InjectedException(), Count.Decode, Count.Merge));
            Assert.Throws<InjectedException>(() => records.Record(new Count(1)));
            Assert.That((records.Result, records.HasUnsaved, store.WriteCalls), Is.EqualTo((RecoveryResult.Failed, true, 0)));
        }

        // ---- 乱択 ----

        /// <summary>
        /// 選べない操作も混ぜた乱択。モデルは仕様をそのまま書いたもので、製品の判定・合算を呼ばない。
        /// </summary>
        [Test]
        public void RandomOperationsMatchTheModel()
        {
            var seen = new HashSet<RecoveryResult>();
            for (var seed = 1; seed <= 1500; seed++)
            {
                var random = new Random(seed);
                var store = new ProbeStore();
                var (file, readable, writable, throws) = ("正常", random.Next(2) == 0, true, false);
                var (fileCount, known, stored, unsaved, writes) = (7, "", 0, 0, 0);
                store.Content = Ints.Encode(7);
                store.ReadFailure = readable ? null : Locked;
                var records = New(store);
                void Load()
                {
                    if (!readable) { known = "失敗"; }
                    else if (file == "無い") { known = known is "" or "無い" ? "無い" : "消失"; }
                    else if (file == "破損") { known = "破損"; }
                    else { (known, stored) = ("正常", fileCount); }
                }

                bool Guarded() => known is "失敗" or "破損" or "消失";
                Load();
                for (var step = 0; step < 40; step++)
                {
                    var operation = random.Next(8);
                    var message = $"シード {seed}・{step} 手目・操作 {operation}";
                    var expected = records.Result;
                    var caught = false;
                    if (operation == 0) { readable = !readable; }
                    if (operation == 1) { writable = !writable; }
                    if (operation == 2) { throws = !throws; }
                    if (operation == 3 && Guarded())
                    {
                        file = random.Next(3) switch { 0 => "無い", 1 => "破損", _ => "正常" };
                        fileCount = random.Next(1, 9);
                        store.Content = file switch { "無い" => null, "破損" => Broken, _ => Ints.Encode(fileCount) };
                    }

                    (store.ReadFailure, store.WriteFailure, store.WriteThrows) = (readable ? null : Locked, writable ? null : NoWrite, throws);
                    if (operation >= 4)
                    {
                        var allowed = operation switch
                        {
                            4 => true,
                            5 => unsaved > 0,
                            6 => known == "失敗" && unsaved == 0,
                            _ => known is "破損" or "消失",
                        };
                        if (operation == 4) { unsaved++; }
                        expected = RecoveryResult.NotAttempted;
                        if (allowed)
                        {
                            if (Guarded()) { Load(); }
                            if (operation == 6) { expected = known == "正常" ? RecoveryResult.Restored : RecoveryResult.StillProtected; }
                            else if (operation == 7 && known == "正常" && unsaved == 0) { expected = RecoveryResult.Restored; }
                            else if (known == "失敗" || (Guarded() && operation != 7))
                            {
                                expected = unsaved > 0 ? RecoveryResult.Failed : RecoveryResult.StillProtected;
                            }
                            else
                            {
                                writes++;
                                caught = throws;
                                expected = throws || !writable ? RecoveryResult.Failed : RecoveryResult.Saved;
                                if (expected == RecoveryResult.Saved)
                                {
                                    (stored, unsaved) = (stored + unsaved, 0);
                                    (known, file, fileCount) = ("正常", "正常", stored);
                                }
                            }
                        }

                        try
                        {
                            if (operation == 4) { records.Record(new Count(1)); }
                            else { Run(records, (RecoveryAction)(operation - 4)); }
                            Assert.That(caught, Is.False, message);
                        }
                        catch (InjectedException)
                        {
                            Assert.That(caught, Is.True, message);
                        }
                    }

                    seen.Add(records.Result);
                    Assert.That(records.Result, Is.EqualTo(expected), message);
                    Assert.That((records.Total.Clears, records.HasUnsaved), Is.EqualTo((stored + unsaved, unsaved > 0)), message);
                    Assert.That(store.WriteCalls, Is.EqualTo(writes), message);
                    Assert.That(store.Content, Is.EqualTo(file switch { "無い" => null, "破損" => Broken, _ => Ints.Encode(fileCount) }), message);
                    Assert.That(records.ReadFailure != null, Is.EqualTo(Guarded()), message);
                }
            }

            Assert.That(seen, Has.Count.EqualTo(5), "全ての結末が起きた");
        }

        // ---- 理由の形 ----

        [TestCase("短い", 5, "短い")]
        [TestCase("a\r\nb\nc", 5, "a b c")]
        [TestCase("123456", 6, "123456")]
        [TestCase("1234567", 6, "123…67")]
        [TestCase("1234567", 5, "12…67")]
        [TestCase("1234567", 1, "…")]
        [TestCase("", 1, "")]
        public void ReasonFitsInOneLine(string reason, int maxLength, string expected) =>
            Assert.That(FailureReason.OneLine(reason, maxLength), Is.EqualTo(expected));

        [Test]
        public void ReasonRejectsWrongArguments()
        {
            Assert.That(() => FailureReason.OneLine(null!, 5), Throws.ArgumentNullException);
            Assert.That(() => FailureReason.OneLine("a", 0), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }
}
