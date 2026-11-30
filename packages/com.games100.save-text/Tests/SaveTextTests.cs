using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace SaveText.Tests
{
    public sealed class SaveLinesTests
    {
        private const string Kind = "test-save";

        private static string Sample(int version = 1, uint fingerprint = 0xABCDEF01u) =>
            SaveLines.Sign(SaveLines.Header(Kind, version, fingerprint) + SaveLines.Line("money", SaveLines.Num(1234567890123L)) + SaveLines.Line("day", "3"));

        private static bool Open(string? text, out Dictionary<string, string> map, out SaveError? error) =>
            SaveLines.TryOpen(text, Kind, 1, 0xABCDEF01u, out map, out error);

        [Test]
        public void RoundTrip_ReadsTheValues()
        {
            Assert.That(Open(Sample(), out var map, out var error), Is.True, error?.ToString());
            Assert.That(SaveLines.TryLong(map, "money", out var money, out _), Is.True);
            Assert.That(money, Is.EqualTo(1234567890123L));
            Assert.That(SaveLines.TryInt(map, "day", 1, 7, out var day, out _), Is.True);
            Assert.That(day, Is.EqualTo(3));
        }

        [Test]
        public void CrLf_IsAccepted()
        {
            Assert.That(Open(Sample().Replace("\n", "\r\n"), out _, out var error), Is.True, error?.ToString());
        }

        [Test]
        public void EveryTruncation_IsRejected()
        {
            var text = Sample();
            for (int n = 0; n < text.Length; n++)
            {
                Assert.That(Open(text.Substring(0, n), out _, out var error), Is.False, $"{n} 文字で切った");
                Assert.That(error, Is.Not.Null);
            }
        }

        [Test]
        public void EveryOneCharChange_IsRejected()
        {
            var text = Sample();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') { continue; }
                var c = text[i] == '1' ? '2' : '1';
                var bad = text.Substring(0, i) + c + text.Substring(i + 1);
                Assert.That(Open(bad, out _, out _), Is.False, $"{i} 文字目を変えた");
            }
        }

        [Test]
        public void KindVersionAndFingerprint_AreChecked()
        {
            Assert.That(SaveLines.TryOpen(Sample(), "other", 1, 0xABCDEF01u, out _, out var e0), Is.False);
            Assert.That(e0!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
            Assert.That(Open(Sample(version: 2), out _, out var e1), Is.False);
            Assert.That(e1!.Kind, Is.EqualTo(SaveErrorKind.Version));
            Assert.That(Open(Sample(fingerprint: 1), out _, out var e2), Is.False);
            Assert.That(e2!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));
        }

        [Test]
        public void DuplicateKey_AndBadLine_AreRejected()
        {
            var dup = SaveLines.Sign(SaveLines.Header(Kind, 1, 0xABCDEF01u) + "day=1\nday=2\n");
            Assert.That(Open(dup, out _, out var e1), Is.False);
            Assert.That(e1!.Kind, Is.EqualTo(SaveErrorKind.DuplicateKey));
            var noEq = SaveLines.Sign(SaveLines.Header(Kind, 1, 0xABCDEF01u) + "day\n");
            Assert.That(Open(noEq, out _, out var e2), Is.False);
            Assert.That(e2!.Kind, Is.EqualTo(SaveErrorKind.Syntax));
        }

        [TestCase("01")]
        [TestCase("+1")]
        [TestCase(" 1")]
        [TestCase("1.0")]
        [TestCase("")]
        [TestCase("99999999999999999999")]
        public void NonCanonicalNumbers_AreRejected(string value)
        {
            var map = new Dictionary<string, string> { ["n"] = value };
            Assert.That(SaveLines.TryLong(map, "n", out _, out var error), Is.False);
            Assert.That(error!.Kind, Is.EqualTo(SaveErrorKind.Syntax));
        }

        [Test]
        public void IntRange_IsChecked()
        {
            var map = new Dictionary<string, string> { ["big"] = "2147483648", ["n"] = "8" };
            Assert.That(SaveLines.TryInt(map, "big", out _, out var e1), Is.False);
            Assert.That(e1!.Kind, Is.EqualTo(SaveErrorKind.Syntax));
            Assert.That(SaveLines.TryInt(map, "n", 1, 7, out _, out var e2), Is.False);
            Assert.That(e2!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
            Assert.That(SaveLines.TryInt(map, "missing", out _, out var e3), Is.False);
            Assert.That(e3!.Kind, Is.EqualTo(SaveErrorKind.MissingKey));
        }

        [Test]
        public void Line_RejectsSeparatorsInKeyAndNewlinesInValue()
        {
            Assert.Throws<ArgumentException>(() => SaveLines.Line("a=b", "1"));
            Assert.Throws<ArgumentException>(() => SaveLines.Line("", "1"));
            Assert.Throws<ArgumentException>(() => SaveLines.Line("a", "1\n2"));
            Assert.That(SaveLines.Line("a", "x=y"), Is.EqualTo("a=x=y\n"));
        }
    }

    public sealed class SaveStoreTests
    {
        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "save-text-tests-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) { Directory.Delete(_dir, recursive: true); }
        }

        [Test]
        public void File_WriteReadReplaceDelete()
        {
            var store = new FileSaveStore(Path.Combine(_dir, "sub", "save.txt"));
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing));
            Assert.That(store.TryWrite("一回目\n", out var f1), Is.True, f1);
            Assert.That(store.TryWrite("二回目\n", out var f2), Is.True, f2);
            Assert.That(store.TryRead(out var content, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(content, Is.EqualTo("二回目\n"));
            Assert.That(File.Exists(store.FilePath + ".tmp"), Is.False);
            Assert.That(store.TryDelete(out var f3), Is.True, f3);
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing));
            Assert.That(store.TryDelete(out _), Is.True, "無いものを消しても成功");
        }

        [Test]
        public void File_WriteFailure_IsReportedNotThrown()
        {
            // ファイルの場所にディレクトリがあると置き換えられない。
            var path = Path.Combine(_dir, "save.txt");
            Directory.CreateDirectory(path);
            var store = new FileSaveStore(path);
            Assert.That(store.TryWrite("x", out var failure), Is.False);
            Assert.That(failure, Is.Not.Empty);
        }

        [Test]
        public void File_EmptyPath_Throws()
        {
            Assert.Throws<ArgumentException>(() => _ = new FileSaveStore(" "));
        }

        [Test]
        public void Memory_InjectedFailures()
        {
            var store = new MemorySaveStore { ReadFailure = "読めない" };
            Assert.That(store.TryRead(out _, out var f1), Is.EqualTo(SaveReadStatus.Failed));
            Assert.That(f1, Is.EqualTo("読めない"));
            store.ReadFailure = null;
            store.WriteFailure = "書けない";
            Assert.That(store.TryWrite("x", out var f2), Is.False);
            Assert.That(f2, Is.EqualTo("書けない"));
            Assert.That(store.Writes, Is.EqualTo(0));
            Assert.That(store.TryDelete(out _), Is.False);
            store.WriteFailure = null;
            Assert.That(store.TryWrite("x", out _), Is.True);
            Assert.That(store.Writes, Is.EqualTo(1));
        }
    }
}
