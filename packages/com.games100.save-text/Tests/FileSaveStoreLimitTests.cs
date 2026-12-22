using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace SaveText.Tests
{
    public sealed class FileSaveStoreLimitTests
    {
        private string _dir = "";
        private string _path = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "save-limit-tests-" + Guid.NewGuid().ToString("N"));
            _path = Path.Combine(_dir, "save.txt");
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) { Directory.Delete(_dir, recursive: true); }
        }

        // 1・2・3・4 バイトの文字（最後は補助文字で、UTF-16 では 2 単位）
        [TestCase("abcdefghijkl")]
        [TestCase("éééééé")]
        [TestCase("あいうえ")]
        [TestCase("😀😀😀")]
        public void T06_ExactlyTheLimit_IsAllowed_AndOneByteMore_IsNot(string twelveBytes)
        {
            Assert.That(Encoding.UTF8.GetByteCount(twelveBytes), Is.EqualTo(12));
            var store = new FileSaveStore(_path, 12);
            Assert.That(store.TryWrite(twelveBytes, out var failure), Is.True, failure);
            Assert.That(new FileInfo(_path).Length, Is.EqualTo(12));
            Assert.That(store.TryRead(out var content, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(content, Is.EqualTo(twelveBytes));

            Assert.That(store.TryWrite(twelveBytes + "x", out failure), Is.False);
            Assert.That(failure, Does.Contain("12"));
            Assert.That(File.ReadAllText(_path), Is.EqualTo(twelveBytes), "既存のファイルを変えない");
            Assert.That(Directory.GetFiles(_dir), Is.EqualTo(new[] { _path }), "一時ファイルを残さない");

            File.WriteAllBytes(_path, Encoding.UTF8.GetBytes(twelveBytes + "x"));
            Assert.That(store.TryRead(out content, out failure), Is.EqualTo(SaveReadStatus.Failed), "無いとはしない");
            Assert.That(content, Is.Empty);
            Assert.That(failure, Does.Contain("12"));
            Assert.That(new FileInfo(_path).Length, Is.EqualTo(13), "読んでも変えない");
        }

        [Test]
        public void T06_TooLargeWrite_DoesNotTouchTheFolder()
        {
            // 一時ファイルを作るなら、先に保存先のフォルダができる
            var store = new FileSaveStore(Path.Combine(_dir, "none", "save.txt"), 4);
            Assert.That(store.TryWrite("12345", out _), Is.False);
            Assert.That(store.TryWrite("ああ", out _), Is.False);
            Assert.That(Directory.Exists(Path.Combine(_dir, "none")), Is.False);
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing));
        }

        [Test]
        public void T06_Bom_IsCountedButNotReturned()
        {
            var bom = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'b' };
            File.WriteAllBytes(_path, bom);
            Assert.That(new FileSaveStore(_path, 5).TryRead(out var content, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(content, Is.EqualTo("ab"));
            Assert.That(new FileSaveStore(_path, 4).TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Failed));
        }

        [Test]
        public void T06_EncodingsAndBadBytes_AreReadTheSameAsWithoutLimit()
        {
            const string text = "day=1\nあ😀\r\n";
            var cases = new[]
            {
                Array.Empty<byte>(),
                new byte[] { 0xEF, 0xBB, 0xBF },
                new UTF8Encoding(false).GetBytes(text),
                WithBom(new UTF8Encoding(true), text),
                WithBom(new UnicodeEncoding(bigEndian: false, byteOrderMark: true), text),
                WithBom(new UnicodeEncoding(bigEndian: true, byteOrderMark: true), text),
                WithBom(new UTF32Encoding(bigEndian: false, byteOrderMark: true), text),
                new byte[] { (byte)'a', 0xFF, 0xE3, 0x81, (byte)'b' },
            };
            for (int i = 0; i < cases.Length; i++)
            {
                File.WriteAllBytes(_path, cases[i]);
                Assert.That(new FileSaveStore(_path).TryRead(out var expected, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(new FileSaveStore(_path, 64).TryRead(out var actual, out var failure), Is.EqualTo(SaveReadStatus.Loaded), failure);
                Assert.That(string.Equals(actual, expected, StringComparison.Ordinal), Is.True, $"{i} 番目の読み方が違う");
            }
        }

        [Test]
        public void T06_UnpairedSurrogate_IsCountedAsWritten()
        {
            // 対になっていない代用符号位置は置換文字（3 バイト）で書かれる
            Assert.That(new FileSaveStore(_path, 2).TryWrite("\uD83D", out _), Is.False);
            Assert.That(new FileSaveStore(_path, 3).TryWrite("\uD83D", out var failure), Is.True, failure);
            Assert.That(new FileInfo(_path).Length, Is.EqualTo(3));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void T06_BadLimit_Throws(int maxBytes)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new FileSaveStore(_path, maxBytes));
        }

        [Test]
        public void T06_LargestLimit_DoesNotOverflow()
        {
            var store = new FileSaveStore(_path, int.MaxValue);
            Assert.That(store.TryWrite("あ", out var failure), Is.True, failure);
            Assert.That(store.TryRead(out var content, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(content, Is.EqualTo("あ"));
        }

        [Test]
        public void T06_MultipleBuffers_AreReadWhole()
        {
            var text = new string('あ', 30000);
            var store = new FileSaveStore(_path, 90000);
            Assert.That(store.TryWrite(text, out var failure), Is.True, failure);
            Assert.That(store.TryRead(out var content, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(string.Equals(content, text, StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void T06_FileKnownToBeTooLarge_IsNotRead()
        {
            using var file = new ScriptedStream(size: 101);
            Assert.That(FileSaveStore.TryReadLimited(file, 100, Encoding.UTF8, out var content), Is.False);
            Assert.That(content, Is.Empty);
            Assert.That(file.BytesRead, Is.EqualTo(0));
        }

        [Test]
        public void T06_Length_IsReadOnce_SoUncheckedSizeIsNeverAllocated()
        {
            // 確かめた後に伸びた長さで容量を決めると、int に収まらない値や確かめていない大きさで確保してしまう
            using var file = new ScriptedStream(size: 10) { LaterLength = (long)int.MaxValue + 1 };
            Assert.That(FileSaveStore.TryReadLimited(file, 100, Encoding.UTF8, out var content), Is.True);
            Assert.That(content, Is.EqualTo(new string('a', 10)));
            Assert.That(file.LengthCalls, Is.EqualTo(1));
        }

        // 長さは 10 と答えるが、実際は伸び続けている。1 回の読み込みの単位より小さい上限・大きい上限・ちょうど
        [TestCase(10)]
        [TestCase(100)]
        [TestCase(16 * 1024)]
        [TestCase(100_000)]
        public void T06_FileGrowingAfterTheLengthCheck_StopsOneByteOverTheLimit(int maxBytes)
        {
            using var file = new ScriptedStream(size: 10_000_000) { FirstLength = 10 };
            Assert.That(FileSaveStore.TryReadLimited(file, maxBytes, Encoding.UTF8, out var content), Is.False);
            Assert.That(content, Is.Empty);
            Assert.That(file.BytesRead, Is.LessThanOrEqualTo((long)maxBytes + 1));
        }

        [TestCase(0, 1, true)]
        [TestCase(1, 1, true)]
        [TestCase(2, 1, false)]
        [TestCase(99, 100, true)]
        [TestCase(100, 100, true)]
        [TestCase(101, 100, false)]
        [TestCase(16 * 1024, 16 * 1024, true)]
        [TestCase(40_000, 40_000, true)]
        [TestCase(40_001, 40_000, false)]
        [TestCase(20, int.MaxValue, true)]
        public void T06_Boundaries_HoldForWholeAndShortReads(int size, int maxBytes, bool allowed)
        {
            foreach (var chunk in new[] { int.MaxValue, 7, 1 })
            {
                // 長さを 0 と答えさせ、長さの確認ではなく読んだ量だけで決まる場合も見る
                foreach (var firstLength in new long[] { size, 0 })
                {
                    using var file = new ScriptedStream(size) { FirstLength = firstLength, Chunk = chunk };
                    Assert.That(FileSaveStore.TryReadLimited(file, maxBytes, Encoding.UTF8, out var content), Is.EqualTo(allowed));
                    Assert.That(content.Length, Is.EqualTo(allowed ? size : 0));
                    Assert.That(file.BytesRead, Is.LessThanOrEqualTo((long)maxBytes + 1));
                }
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void T06_OneByteLimit_OnARealFile(int size)
        {
            File.WriteAllBytes(_path, Encoding.UTF8.GetBytes(new string('a', size)));
            var status = new FileSaveStore(_path, 1).TryRead(out var content, out _);
            Assert.That(status, Is.EqualTo(size <= 1 ? SaveReadStatus.Loaded : SaveReadStatus.Failed));
            Assert.That(content.Length, Is.EqualTo(size <= 1 ? size : 0));
        }

        [Test]
        public void T11_WithLimit_ReplacesAtomically_AndCleansUp()
        {
            var store = new FileSaveStore(_path, 64);
            Assert.That(store.TryWrite("一回目", out var f1), Is.True, f1);
            Assert.That(store.TryWrite("二回目", out var f2), Is.True, f2);
            Assert.That(Directory.GetFiles(_dir), Is.EqualTo(new[] { _path }));

            // 置き換えを妨げる。止められる OS では古い内容、止められない OS では新しい内容が、完全な形で残る
            bool replaced;
            using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                replaced = store.TryWrite("三回目", out var failure);
                Assert.That(failure.Length == 0, Is.EqualTo(replaced));
            }

            Assert.That(File.ReadAllText(_path), Is.EqualTo(replaced ? "三回目" : "二回目"));
            Assert.That(Directory.GetFiles(_dir), Is.EqualTo(new[] { _path }), "失敗しても一時ファイルを片付ける");
            Assert.That(store.TryDelete(out var f3), Is.True, f3);
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing));
        }

        [Test]
        public void T11_WithLimit_IoFailures_AreReportedNotThrown()
        {
            Directory.CreateDirectory(_path);
            var store = new FileSaveStore(_path, 64);
            Assert.That(store.TryRead(out _, out var readFailure), Is.EqualTo(SaveReadStatus.Failed));
            Assert.That(readFailure, Is.Not.Empty);
            Assert.That(store.TryWrite("x", out var writeFailure), Is.False);
            Assert.That(writeFailure, Is.Not.Empty);
            Assert.That(Directory.GetFiles(_dir, store.TempPattern), Is.Empty);
        }

        [Test]
        public void TooLargeFile_IsProtectedBySaveSlot()
        {
            var text = Count.Encode(new Count(9));
            File.WriteAllText(_path, text);
            var slot = new SaveSlot(new FileSaveStore(_path, 8));
            Assert.That(slot.Load<Count>(Count.Decode, out _), Is.EqualTo(ExistingSave.Unreadable));
            Assert.That(slot.Write("x").Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(File.ReadAllText(_path), Is.EqualTo(text));
        }

        private static byte[] WithBom(Encoding encoding, string text)
        {
            var bom = encoding.GetPreamble();
            var body = encoding.GetBytes(text);
            var all = new byte[bom.Length + body.Length];
            bom.CopyTo(all, 0);
            body.CopyTo(all, bom.Length);
            return all;
        }

        /// <summary>答える長さ・1 回に返す量・実際の中身の量を別々に決められるファイルの代わり。</summary>
        private sealed class ScriptedStream : Stream
        {
            private readonly long _size;

            public ScriptedStream(long size) => _size = size;

            /// <summary>最初に答える長さ（省略時は実際の量）。</summary>
            public long? FirstLength { get; set; }

            /// <summary>2 回目以降に答える長さ（省略時は最初と同じ）。</summary>
            public long? LaterLength { get; set; }

            public int Chunk { get; set; } = int.MaxValue;

            public int LengthCalls { get; private set; }

            public long BytesRead { get; private set; }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length
            {
                get
                {
                    LengthCalls++;
                    var first = FirstLength ?? _size;
                    return LengthCalls == 1 ? first : LaterLength ?? first;
                }
            }

            public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var n = (int)Math.Min(Math.Min(count, Chunk), _size - BytesRead);
                for (int i = 0; i < n; i++) { buffer[offset + i] = (byte)'a'; }
                BytesRead += n;
                return n;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
