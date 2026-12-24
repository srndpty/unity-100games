using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SaveText.TestSupport;
using Probe = SaveText.TestSupport.ProbeStore;

namespace SaveText.Tests
{
    /// <summary>
    /// テスト用の保存先そのもののテスト。壊れると利用側のテストが誤って通るので、
    /// 期待値は独立した <see cref="Recorder"/> の記録から決め、検証対象の回数や状態からは決めない。
    /// </summary>
    public class TestSupportTests
    {
        /// <summary>届いた呼び出しをそのまま記録し、決めた結果を返す保存先。</summary>
        private sealed class Recorder : ISaveStore
        {
            public List<string> Log { get; } = new();

            /// <summary>届いた順に「、」でつないだ記録。</summary>
            public string Trace => string.Join("、", Log);

            public SaveReadStatus ReadStatus { get; set; } = SaveReadStatus.Loaded;

            public string ReadContent { get; set; } = "中身";

            public string Failure { get; set; } = "";

            public bool Succeeds { get; set; } = true;

            public Exception? Throws { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                Log.Add("読む");
                if (Throws != null) { throw Throws; }
                (content, failure) = (ReadContent, Failure);
                return ReadStatus;
            }

            public bool TryWrite(string content, out string failure)
            {
                Log.Add("書く:" + content);
                if (Throws != null) { throw Throws; }
                failure = Failure;
                return Succeeds;
            }

            public bool TryDelete(out string failure)
            {
                Log.Add("消す");
                if (Throws != null) { throw Throws; }
                failure = Failure;
                return Succeeds;
            }
        }

        /// <summary>1 つの操作を呼び、結果を文字列にする（例外は型と文言）。</summary>
        private static string Call(ISaveStore store, string op)
        {
            try
            {
                switch (op)
                {
                    case "読む":
                        var status = store.TryRead(out var content, out var failure);
                        return $"{status}|{content}|{failure}";
                    case "書く":
                        var wrote = store.TryWrite("新", out failure);
                        return $"{wrote}|{failure}";
                    default:
                        var deleted = store.TryDelete(out failure);
                        return $"{deleted}|{failure}";
                }
            }
            catch (Exception e)
            {
                return $"{e.GetType().Name}|{e.Message}";
            }
        }

        /// <summary>続けて呼び、結果を「、」でつなぐ。</summary>
        private static string Calls(ISaveStore store, params string[] ops) => string.Join("、", Array.ConvertAll(ops, op => Call(store, op)));

        private static (int Read, int Write, int Delete, int Wrote) Counts(Probe probe) =>
            (probe.ReadCalls, probe.WriteCalls, probe.DeleteCalls, probe.SuccessfulWrites);

        [TestCase(SaveReadStatus.Loaded, "中身", "")]
        [TestCase(SaveReadStatus.Loaded, "", "")]
        [TestCase(SaveReadStatus.Missing, "", "")]
        [TestCase(SaveReadStatus.Missing, "余り", "理由")]
        [TestCase(SaveReadStatus.Failed, "", "ロック中")]
        public void ReadPassesTheResultThrough(SaveReadStatus status, string content, string failure)
        {
            var inner = new Recorder { ReadStatus = status, ReadContent = content, Failure = failure };
            var probe = new Probe(inner);
            Assert.That(probe.TryRead(out var c, out var f), Is.EqualTo(status));
            Assert.That((c, f), Is.EqualTo((content, failure)));
            Assert.That(inner.Trace, Is.EqualTo("読む"), "1 回だけ、読むだけ");
            Assert.That(Counts(probe), Is.EqualTo((1, 0, 0, 0)));
        }

        [TestCase(true, "")]
        [TestCase(true, "知らせ")]
        [TestCase(false, "容量不足")]
        public void WriteAndDeletePassThrough(bool succeeds, string failure)
        {
            var inner = new Recorder { Succeeds = succeeds, Failure = failure };
            var probe = new Probe(inner);
            Assert.That(probe.TryWrite("書いた文", out var f), Is.EqualTo(succeeds));
            Assert.That(f, Is.EqualTo(failure));
            Assert.That(Counts(probe), Is.EqualTo((0, 1, 0, succeeds ? 1 : 0)));
            Assert.That(probe.TryDelete(out f), Is.EqualTo(succeeds));
            Assert.That(f, Is.EqualTo(failure));
            Assert.That(inner.Trace, Is.EqualTo("書く:書いた文、消す"));
            Assert.That(Counts(probe), Is.EqualTo((0, 1, 1, succeeds ? 1 : 0)));
        }

        /// <summary>包んだ保存先の例外は、同じ物をスタックトレースごと通す。起こした例外とは区別できる。</summary>
        [Test]
        public void ExceptionsOfTheInnerStorePassThrough([Values("読む", "書く", "消す")] string op)
        {
            var original = new IOException("元の例外");
            var probe = new Probe(new Recorder { Throws = original });
            var caught = Assert.Throws<IOException>(() => Direct(probe, op));
            Assert.That(caught, Is.SameAs(original));
            Assert.That(caught!.StackTrace!.Contains("Recorder", StringComparison.Ordinal), Is.True, caught.StackTrace);
            Assert.That(probe.LastInjected, Is.Null);
            Assert.That(Counts(probe), Is.EqualTo((op == "読む" ? 1 : 0, op == "書く" ? 1 : 0, op == "消す" ? 1 : 0, 0)));
        }

        private static void Direct(Probe store, string op)
        {
            if (op == "読む") { store.TryRead(out _, out _); }
            else if (op == "書く") { store.TryWrite("新", out _); }
            else { store.TryDelete(out _); }
        }

        /// <summary>起こした失敗は、解除するまで続き、その操作だけに効き、包んだ保存先に届かない。</summary>
        [Test]
        public void InjectedFailureLastsUntilCleared([Values("読む", "書く", "消す")] string op)
        {
            var inner = new Recorder();
            var probe = new Probe(inner);
            void Set(string? reason)
            {
                if (op == "読む") { probe.ReadFailure = reason; }
                else if (op == "書く") { probe.WriteFailure = reason; }
                else { probe.DeleteFailure = reason; }
            }

            Set("理由");
            var failed = op == "読む" ? "Failed||理由" : "False|理由";
            Assert.That(new[] { Call(probe, op), Call(probe, op) }, Is.EqualTo(new[] { failed, failed }));
            Assert.That(inner.Log, Is.Empty);
            foreach (var other in new[] { "読む", "書く", "消す" })
            {
                if (other != op) { Assert.That(Call(probe, other), Is.EqualTo(Call(new Recorder(), other)), other); }
            }

            Set(null);
            inner.Log.Clear();
            Assert.That(Call(probe, op), Is.EqualTo(Call(new Recorder(), op)));
            Assert.That(inner.Log, Has.Count.EqualTo(1));
            Assert.That(Counts(probe), Is.EqualTo((op == "読む" ? 3 : 1, op == "書く" ? 3 : 1, op == "消す" ? 3 : 1, 1)));
            Assert.That(probe.LastInjected, Is.Null);
        }

        [Test]
        public void InjectedExceptionLastsUntilCleared([Values("読む", "書く", "消す")] string op)
        {
            var inner = new Recorder();
            var probe = new Probe(inner);
            void Set(bool on)
            {
                if (op == "読む") { probe.ReadThrows = on; }
                else if (op == "書く") { probe.WriteThrows = on; }
                else { probe.DeleteThrows = on; }
            }

            Set(true);
            var first = Assert.Throws<NotSupportedException>(() => Direct(probe, op));
            Assert.That(first, Is.SameAs(probe.LastInjected));
            Assert.That(first!.Message, Is.EqualTo(op + " 1"));
            Assert.That(first.StackTrace!.Contains("ProbeStore.Try", StringComparison.Ordinal), Is.True, first.StackTrace);
            var second = Assert.Throws<NotSupportedException>(() => Direct(probe, op));
            Assert.That(second, Is.SameAs(probe.LastInjected).And.Not.SameAs(first));
            Assert.That(second!.Message, Is.EqualTo(op + " 2"));
            Assert.That(inner.Log, Is.Empty);

            Set(false);
            Assert.That(Call(probe, op), Is.EqualTo(Call(new Recorder(), op)));
            Assert.That(inner.Log, Has.Count.EqualTo(1));
            Assert.That(Counts(probe), Is.EqualTo((op == "読む" ? 3 : 0, op == "書く" ? 3 : 0, op == "消す" ? 3 : 0, op == "書く" ? 1 : 0)));
        }

        /// <summary>決めた回だけ、1 回だけ投げる。数え始めは設定した時で、それまでの呼び出しは数えない。</summary>
        [Test]
        public void ThrowsOnlyAtTheChosenCall(
            [Values("読む", "書く", "消す")] string op, [Values(0, 2)] int earlier, [Values(1, 2, 3)] int at)
        {
            var inner = new Recorder();
            var probe = new Probe(inner);
            for (var i = 0; i < earlier; i++) { Call(probe, op); }
            if (op == "読む") { probe.ThrowAtRead = at; }
            else if (op == "書く") { probe.ThrowAtWrite = at; }
            else { probe.ThrowAtDelete = at; }
            foreach (var other in new[] { "読む", "書く", "消す" })
            {
                if (other != op) { Call(probe, other); }
            }

            inner.Log.Clear();
            var normal = Call(new Recorder(), op);
            for (var call = 1; call <= 5; call++)
            {
                var expected = call == at ? $"NotSupportedException|{op} {earlier + call}" : normal;
                Assert.That(Call(probe, op), Is.EqualTo(expected), $"{call} 回目");
            }

            Assert.That(inner.Log, Has.Count.EqualTo(4), "投げた回だけ、包んだ保存先に届かない");
            Assert.That((probe.ThrowAtRead, probe.ThrowAtWrite, probe.ThrowAtDelete), Is.EqualTo((0, 0, 0)));
        }

        [Test]
        public void ThrowAtCanBeCancelledAndRejectsNegativeCounts()
        {
            var probe = new Probe { ThrowAtRead = 1, ThrowAtWrite = 1, ThrowAtDelete = 1 };
            (probe.ThrowAtRead, probe.ThrowAtWrite, probe.ThrowAtDelete) = (0, 0, 0);
            foreach (var op in new[] { "読む", "書く", "消す" }) { Assert.DoesNotThrow(() => Direct(probe, op)); }
            Assert.Throws<ArgumentOutOfRangeException>(() => probe.ThrowAtRead = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => probe.ThrowAtWrite = -1);
            Assert.Throws<ArgumentOutOfRangeException>(() => probe.ThrowAtDelete = -1);
        }

        /// <summary>例外と失敗の両方を決めたら例外。例外が済めば失敗が残る。</summary>
        [Test]
        public void ExceptionWinsOverFailure()
        {
            var inner = new Recorder();
            var probe = new Probe(inner)
            {
                ReadFailure = "理由",
                WriteFailure = "理由",
                DeleteFailure = "理由",
                ThrowAtRead = 1,
                ThrowAtWrite = 1,
                ThrowAtDelete = 1,
            };
            foreach (var op in new[] { "読む", "書く", "消す" })
            {
                Assert.That(Call(probe, op), Is.EqualTo($"NotSupportedException|{op} 1"));
                Assert.That(Call(probe, op), Does.EndWith("|理由"));
            }

            Assert.That(inner.Log, Is.Empty);
        }

        /// <summary>毎回の例外を起こしている間も、決めた回は進む（解除した後に余分な例外を残さない）。</summary>
        [Test]
        public void ChosenCallAdvancesWhileEveryCallThrows()
        {
            var probe = new Probe { WriteThrows = true, ThrowAtWrite = 1 };
            Assert.Throws<NotSupportedException>(() => Direct(probe, "書く"));
            probe.WriteThrows = false;
            Assert.That(Call(probe, "書く"), Is.EqualTo("True|"));
        }

        /// <summary>直前の処理は 1 回だけ、数えた後・包んだ保存先の前に行う。</summary>
        [Test]
        public void BeforeHooksRunOnceBetweenCountingAndTheInnerStore([Values("読む", "書く")] string op)
        {
            var inner = new Recorder();
            var probe = new Probe(inner);
            var counted = 0;
            Action hook = () =>
            {
                counted = probe.ReadCalls + probe.WriteCalls;
                inner.Log.Add("直前");
            };
            if (op == "読む") { probe.BeforeRead = hook; }
            else { probe.BeforeWrite = hook; }
            Call(probe, op);
            Call(probe, op);
            var reached = op == "読む" ? "読む" : "書く:新";
            Assert.That(inner.Trace, Is.EqualTo($"直前、{reached}、{reached}"));
            Assert.That(counted, Is.EqualTo(1));
        }

        /// <summary>直前の処理で決めた失敗・例外・中身は、その呼び出しに効く。処理の中で次の分を決められる。</summary>
        [Test]
        public void BeforeHooksAffectTheSameCallAndCanRearm()
        {
            var probe = new Probe("古い");
            probe.BeforeRead = () =>
            {
                probe.Content = "新しい";
                probe.BeforeRead = () => probe.ReadFailure = "ロック中";
            };
            Assert.That(Call(probe, "読む"), Is.EqualTo("Loaded|新しい|"));
            Assert.That(Call(probe, "読む"), Is.EqualTo("Failed||ロック中"));
            probe.BeforeWrite = () => probe.WriteThrows = true;
            Assert.That(Call(probe, "書く"), Is.EqualTo("NotSupportedException|書く 1"));
            Assert.That(probe.Content, Is.EqualTo("新しい"));
        }

        [Test]
        public void CallsAreCountedEvenIfTheBeforeHookThrows([Values("読む", "書く")] string op)
        {
            var inner = new Recorder();
            var probe = new Probe(inner)
            {
                BeforeRead = () => throw new FormatException("処理の例外"),
                BeforeWrite = () => throw new FormatException("処理の例外"),
            };
            Assert.Throws<FormatException>(() => Direct(probe, op));
            Assert.That(inner.Log, Is.Empty);
            Assert.That(Counts(probe), Is.EqualTo((op == "読む" ? 1 : 0, op == "書く" ? 1 : 0, 0, 0)));
            Assert.That(probe.LastInjected, Is.Null);
        }

        private static void Plan(Probe probe, string op, int at)
        {
            if (op == "読む") { probe.ThrowAtRead = at; }
            else { probe.ThrowAtWrite = at; }
        }

        private static void Hook(Probe probe, string op, Action hook)
        {
            if (op == "読む") { probe.BeforeRead = hook; }
            else { probe.BeforeWrite = hook; }
        }

        /// <summary>直前の処理が投げた呼び出しも、決めた回に数える。両方が重なれば処理の例外が出て、決めた例外は次へずれない。</summary>
        [Test]
        public void ChosenCallAdvancesEvenIfTheBeforeHookThrows([Values("読む", "書く")] string op, [Values(1, 2, 3)] int at)
        {
            var inner = new Recorder();
            var probe = new Probe(inner);
            var original = new FormatException("処理の例外");
            Plan(probe, op, at);
            Hook(probe, op, () => throw original);
            Assert.That(Assert.Throws<FormatException>(() => Direct(probe, op)), Is.SameAs(original));
            Assert.That(probe.LastInjected, Is.Null);
            Assert.That(inner.Log, Is.Empty);
            var normal = Call(new Recorder(), op);
            for (var call = 2; call <= 4; call++)
            {
                Assert.That(Call(probe, op), Is.EqualTo(call == at ? $"NotSupportedException|{op} {call}" : normal), $"{call} 回目");
            }

            Assert.That(inner.Log, Has.Count.EqualTo(at == 1 ? 3 : 2));
            Assert.That((probe.ThrowAtRead, probe.ThrowAtWrite), Is.EqualTo((0, 0)));
        }

        /// <summary>直前の処理の中で決めた回は、次の呼び出しから数える。その呼び出しが投げるかどうかは、もう決まっている。</summary>
        [Test]
        public void ChosenCallSetInTheBeforeHookCountsFromTheNextCall(
            [Values("読む", "書く")] string op, [Values(0, 1, 2)] int before, [Values(0, 1, 2)] int inside)
        {
            var probe = new Probe(new Recorder());
            Plan(probe, op, before);
            Hook(probe, op, () => Plan(probe, op, inside));
            var normal = Call(new Recorder(), op);
            for (var call = 1; call <= 4; call++)
            {
                var throws = call == 1 ? before == 1 : call - 1 == inside;
                Assert.That(Call(probe, op), Is.EqualTo(throws ? $"NotSupportedException|{op} {call}" : normal), $"{call} 回目");
            }
        }

        /// <summary>直後の処理は、書けた後に 1 回だけ。書けないうちは残る。処理の例外でも、書けた事実は数える。</summary>
        [Test]
        public void AfterWriteRunsOnceAfterASuccessfulWrite()
        {
            var inner = new Recorder { Succeeds = false };
            var probe = new Probe(inner);
            probe.AfterWrite = () => inner.Log.Add("直後");
            Call(probe, "書く");
            probe.WriteFailure = "理由";
            Call(probe, "書く");
            probe.WriteFailure = null;
            probe.ThrowAtWrite = 1;
            Call(probe, "書く");
            Assert.That(inner.Trace, Is.EqualTo("書く:新"));
            inner.Succeeds = true;
            Call(probe, "書く");
            Call(probe, "書く");
            Assert.That(inner.Trace, Is.EqualTo("書く:新、書く:新、直後、書く:新"));
            Assert.That(Counts(probe), Is.EqualTo((0, 5, 0, 2)));
            probe.AfterWrite = () => throw new FormatException("処理の例外");
            Assert.Throws<FormatException>(() => Direct(probe, "書く"));
            Assert.That(Counts(probe), Is.EqualTo((0, 6, 0, 3)));
        }

        /// <summary>DeleteLands は、失敗・例外を伝えながら実際には消す。失敗を決めていなければ何も変えない。</summary>
        [TestCase("失敗", "False|理由")]
        [TestCase("例外", "NotSupportedException|消す 1")]
        [TestCase("決めた回", "NotSupportedException|消す 1")]
        [TestCase("正常", "True|")]
        public void DeleteLandsDeletesExactlyOnce(string kind, string expected)
        {
            foreach (var lands in new[] { false, true })
            {
                var inner = new Recorder();
                var probe = new Probe(inner)
                {
                    DeleteLands = lands,
                    DeleteFailure = kind == "失敗" ? "理由" : null,
                    DeleteThrows = kind == "例外",
                    ThrowAtDelete = kind == "決めた回" ? 1 : 0,
                };
                Assert.That(Call(probe, "消す"), Is.EqualTo(expected));
                Assert.That(inner.Log, Has.Count.EqualTo(lands || kind == "正常" ? 1 : 0));
                Assert.That(Counts(probe), Is.EqualTo((0, 0, 1, 0)));
            }
        }

        /// <summary>DeleteLands なのに実際には消せなければ、「消えたのに失敗」を再現できていない。決めた失敗・例外の代わりに、前提の不成立を伝える。</summary>
        [Test]
        public void DeleteLandsReportsThatNothingWasDeleted([Values("失敗", "例外", "決めた回")] string kind)
        {
            var memory = new Probe("守る") { DeleteLands = true };
            memory.Memory.WriteFailure = "容量不足";
            var inner = new Recorder { Succeeds = false, Failure = "容量不足" };
            var recorded = new Probe(inner) { DeleteLands = true };
            foreach (var probe in new[] { memory, recorded })
            {
                probe.DeleteFailure = kind == "失敗" ? "理由" : null;
                probe.DeleteThrows = kind == "例外";
                probe.ThrowAtDelete = kind == "決めた回" ? 1 : 0;
                var error = Assert.Throws<InvalidOperationException>(() => Direct(probe, "消す"));
                Assert.That(error!.Message, Is.EqualTo("DeleteLands の前提が成り立たない：包んだ保存先が消せなかった（容量不足）"));
                Assert.That(probe.LastInjected, Is.Null);
                Assert.That(Counts(probe), Is.EqualTo((0, 0, 1, 0)));
            }

            Assert.That(memory.Content, Is.EqualTo("守る"));
            Assert.That(inner.Trace, Is.EqualTo("消す"), "1 回だけ、読まない");
        }

        /// <summary>DeleteLands で包んだ保存先が例外を投げたら、決めた失敗・例外ではなく、元の例外をそのまま伝える。</summary>
        [Test]
        public void DeleteLandsKeepsTheExceptionOfTheInnerStore([Values("失敗", "例外", "決めた回")] string kind)
        {
            var original = new IOException("元の例外");
            var inner = new Recorder { Throws = original };
            var probe = new Probe(inner)
            {
                DeleteLands = true,
                DeleteFailure = kind == "失敗" ? "理由" : null,
                DeleteThrows = kind == "例外",
                ThrowAtDelete = kind == "決めた回" ? 1 : 0,
            };
            var caught = Assert.Throws<IOException>(() => Direct(probe, "消す"));
            Assert.That(caught, Is.SameAs(original));
            Assert.That(caught!.StackTrace!.Contains("Recorder", StringComparison.Ordinal), Is.True, caught.StackTrace);
            Assert.That(probe.LastInjected, Is.Null);
            Assert.That((inner.Trace, probe.DeleteCalls), Is.EqualTo(("消す", 1)));
        }

        /// <summary>失敗を決めていなければ、DeleteLands でも包んだ保存先の失敗をそのまま返す。記録が無いときの消去は成功なので、前提は成り立つ。</summary>
        [Test]
        public void DeleteLandsOnlyChecksInjectedFailures()
        {
            var probe = new Probe("守る") { DeleteLands = true };
            probe.Memory.WriteFailure = "容量不足";
            Assert.That(Call(probe, "消す"), Is.EqualTo("False|容量不足"));
            probe.Memory.WriteFailure = null;
            probe.DeleteFailure = "理由";
            Assert.That(Calls(probe, "消す", "消す"), Is.EqualTo("False|理由、False|理由"));
            Assert.That(probe.Content, Is.Null);
        }

        /// <summary>メモリ上の保存先：無い記録の読み込みと消去も数え、起こした失敗・例外では中身が変わらない。</summary>
        [Test]
        public void MemoryContentsChangeOnlyOnSuccess()
        {
            var probe = new Probe();
            Assert.That(Calls(probe, "読む", "消す"), Is.EqualTo("Missing||、True|"));
            Assert.That(Counts(probe), Is.EqualTo((1, 0, 1, 0)));
            probe.Content = "守る";
            (probe.WriteFailure, probe.DeleteFailure) = ("理由", "理由");
            Call(probe, "書く");
            Call(probe, "消す");
            (probe.WriteThrows, probe.DeleteThrows) = (true, true);
            Call(probe, "書く");
            Call(probe, "消す");
            Assert.That((probe.Memory.Content, probe.Memory.Writes), Is.EqualTo(("守る", 0)));
            Assert.That(Counts(probe), Is.EqualTo((1, 2, 3, 0)), "中身の設定は数えない");
        }

        /// <summary>MemorySaveStore 側の失敗は元の意味のまま（書き込みの失敗は消去も止め、Writes は成功だけ）。</summary>
        [Test]
        public void MemoryFailuresKeepTheirOwnMeaning()
        {
            var probe = new Probe("守る");
            probe.Memory.WriteFailure = "容量不足";
            Assert.That(Calls(probe, "書く", "消す"), Is.EqualTo("False|容量不足、False|容量不足"));
            Assert.That((probe.Memory.Writes, probe.Content), Is.EqualTo((0, "守る")));
            Assert.That(Counts(probe), Is.EqualTo((0, 1, 1, 0)));
        }

        [Test]
        public void ProbesDoNotShareState()
        {
            var used = new Probe("a") { ReadThrows = true, WriteFailure = "理由", ThrowAtDelete = 1 };
            foreach (var op in new[] { "読む", "書く", "消す" }) { Call(used, op); }
            (used.ThrowAtRead, used.ThrowAtWrite, used.ThrowAtDelete) = (1, 1, 1);
            var fresh = new Probe();
            Assert.That((Counts(fresh), fresh.Content, fresh.LastInjected), Is.EqualTo(((0, 0, 0, 0), (string?)null, (Exception?)null)));
            Assert.That(Calls(fresh, "読む", "書く", "消す"), Is.EqualTo("Missing||、True|、True|"));
            Assert.That(Counts(used), Is.EqualTo((1, 1, 1, 0)));
        }

        [Test]
        public void MemoryIsOnlyForMemoryStores()
        {
            var memory = new MemorySaveStore { Content = "a" };
            Assert.That(new Probe(memory).Memory, Is.SameAs(memory));
            var probe = new Probe(new Recorder());
            Assert.Throws<InvalidOperationException>(() => _ = probe.Memory);
            Assert.Throws<InvalidOperationException>(() => _ = probe.Content);
        }

        /// <summary>実ファイルを包んでも、起こした失敗ではファイルに触れず、普段はファイルの結果がそのまま出る。</summary>
        [Test]
        public void WrapsRealFiles()
        {
            var folder = Path.Combine(Path.GetTempPath(), "games100-probe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                var probe = new Probe(new FileSaveStore(path));
                Assert.That(Calls(probe, "読む", "書く", "読む"), Is.EqualTo("Missing||、True|、Loaded|新|"));
                (probe.WriteFailure, probe.DeleteFailure, probe.ReadFailure) = ("理由", "理由", "理由");
                foreach (var op in new[] { "読む", "書く", "消す" }) { Assert.That(Call(probe, op), Does.EndWith("|理由")); }
                Assert.That(File.ReadAllText(path), Is.EqualTo("新"));
                probe.DeleteFailure = null;
                Assert.That(Call(probe, "消す"), Is.EqualTo("True|"));
                Assert.That(Directory.GetFiles(folder), Is.Empty);
                Assert.That(Counts(probe), Is.EqualTo((3, 2, 2, 1)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>予定した順に 1 回ずつ返し、包んだ保存先を読まない。使い切った後の読み込みは例外。</summary>
        [Test]
        public void ScriptedReadsComeInOrderAndNeverRepeat()
        {
            var inner = new Recorder();
            var script = new ScriptedReadStore(inner);
            Assert.That(Call(script, "読む"), Is.EqualTo("Loaded|中身|"), "予定するまでは包んだ保存先");
            script.Script(ScriptedRead.Loaded("壊れた文"), ScriptedRead.Missing, ScriptedRead.Failed("ロック中"), ScriptedRead.Loaded("正常"));
            Assert.That(script.Remaining, Is.EqualTo(4));
            Assert.That(
                Calls(script, "読む", "読む", "読む", "読む"),
                Is.EqualTo("Loaded|壊れた文|、Missing||、Failed||ロック中、Loaded|正常|"));
            Assert.That(script.Remaining, Is.Zero);
            for (var i = 0; i < 2; i++) { Assert.That(Call(script, "読む"), Is.EqualTo("InvalidOperationException|予定にない読み込み")); }
            Assert.That(inner.Trace, Is.EqualTo("読む"));
            script.Script(ScriptedRead.Missing);
            Assert.That(Call(script, "読む"), Is.EqualTo("Missing||"), "予定し直せる");
        }

        [Test]
        public void ScriptedStorePassesWritesAndDeletesThrough()
        {
            var inner = new Recorder { Succeeds = false, Failure = "理由" };
            var script = new ScriptedReadStore(inner);
            script.Script(ScriptedRead.Missing);
            Assert.That(Calls(script, "書く", "消す"), Is.EqualTo("False|理由、False|理由"));
            Assert.That((inner.Log.Count, inner.Log[0], inner.Log[1], script.Remaining), Is.EqualTo((2, "書く:新", "消す", 1)));
        }

        /// <summary>余分な読み込みは、例外を握りつぶされても ProbeStore の回数に残る。</summary>
        [Test]
        public void ExtraReadsAreCountedByTheProbe()
        {
            var script = new ScriptedReadStore(new Recorder());
            var probe = new Probe(script);
            script.Script(ScriptedRead.Missing);
            Call(probe, "読む");
            Call(probe, "読む");
            Assert.That((probe.ReadCalls, probe.LastInjected), Is.EqualTo((2, (Exception?)null)));
        }
    }
}
