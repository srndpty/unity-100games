using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>実ファイル（専用の一時フォルダだけ）での保護と、大きさの上限（F10）。</summary>
    public sealed class SaveFileTests
    {
        private string _folder = "";
        private string _path = "";

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "game080-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _path = Path.Combine(_folder, "save.txt");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        private FileSaveStore Store() => new(_path, SaveLab.MaxFileBytes);

        /// <summary>別のプログラムが開いている間に起動する。</summary>
        private SaveLab StartLocked(out ProbeStore store)
        {
            store = new ProbeStore(Store());
            using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None)) { return new SaveLab(store); }
        }

        [Test]
        public void ResetAfterAnotherProcessClosesTheFile_KeepsEveryByte()
        {
            File.WriteAllText(_path, SaveLab.Compose(solved: true, "# 残すセーブ"));
            var before = File.ReadAllBytes(_path);
            var lab = StartLocked(out var store);
            Assert.That(lab.Protected, Is.True);
            using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None)) { Assert.That(lab.Reset(), Is.False); }
            Assert.That(lab.Reset(), Is.True);
            Assert.That(lab.Solved, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
            Assert.That(lab.Start() && lab.Open() && lab.Edit("# 続き") && lab.Back(), Is.True);
            Assert.That(File.ReadAllText(_path), Is.EqualTo(SaveLab.Compose(solved: true, "# 続き")));
        }

        [Test]
        public void ABrokenFile_IsReplacedOnlyByTheDecision()
        {
            foreach (var raw in new[] { "", SaveLab.Broken, "\0\0\0" })
            {
                File.WriteAllText(_path, raw);
                var before = File.ReadAllBytes(_path);
                var store = new ProbeStore(Store());
                var lab = new SaveLab(store);
                Assert.That(lab.Reset(), Is.True);
                Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before), "確認を開いただけでは消さない");
                lab.Wait();
                // 開いたままのファイルを置き換えられるかは OS で違うので、保存先を包んで書き込みだけを失敗させる
                store.WriteFailure = "容量が足りません";
                Assert.That(lab.Replace(), Is.False, "置き換えられない間は失敗");
                Assert.That(store.WriteCalls, Is.EqualTo(1));
                store.WriteFailure = null;
                Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
                Assert.That(lab.Protected, Is.True);
                Assert.That(lab.Reset(), Is.True);
                lab.Wait();
                Assert.That(lab.Replace(), Is.True);
                Assert.That(File.ReadAllText(_path), Is.EqualTo(SaveLab.Compose(solved: false, "")));
                Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
            }
        }

        [Test]
        public void ASaveThatAppearsLater_IsKept()
        {
            var lab = new SaveLab(Store());
            Assert.That(lab.Start() && lab.Open() && lab.Edit("# 今の下書き"), Is.True);
            var other = SaveLab.Compose(solved: true, "# 後から置かれたセーブ");
            File.WriteAllText(_path, other);
            Assert.That(lab.Back(), Is.False);
            Assert.That(File.ReadAllText(_path), Is.EqualTo(other));
        }

        /// <summary>設定の上限いっぱいのセーブが、読み込めるどの文字コードでも上限に収まり、上限に余分がほとんどない。</summary>
        [Test]
        public void TheLargestReadableSave_FitsTheLimit()
        {
            var text = SaveLab.Widest(out var open);
            var largest = 0L;
            foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
            {
                File.WriteAllText(_path, text, encoding);
                largest = Math.Max(largest, new FileInfo(_path).Length);
                var lab = open(Store());
                Assert.That(lab.Protected, Is.False, $"{encoding.WebName}: {lab.Message}");
                Assert.That(lab.Solved, Is.GreaterThan(1));
                if (encoding is UTF8Encoding)
                {
                    // 書き直せて、もう一度読める
                    Assert.That(lab.Start() && lab.Open() && lab.Back(), Is.True);
                    Assert.That(open(Store()).Protected, Is.False);
                }
            }

            TestContext.Progress.WriteLine($"最大 {largest} バイト、上限 {SaveLab.MaxFileBytes} バイト");
            Assert.That(SaveLab.MaxFileBytes - largest, Is.InRange(0, 200));
        }

        /// <summary>上限ちょうどは読んで「壊れている」と分かる。1 バイトでも超えたら読まずに守り、初期化もさせない。</summary>
        [Test]
        public void TheLimit_SeparatesBrokenFromUnreadable()
        {
            using (var file = File.Create(_path)) { file.SetLength(SaveLab.MaxFileBytes); }
            var exact = new SaveLab(Store());
            Assert.That(exact.Reset(), Is.True);
            Assert.That(exact.Screen, Is.EqualTo(ScreenId.SaveConfirm));

            foreach (var length in new[] { SaveLab.MaxFileBytes + 1L, 512L * 1024 * 1024 })
            {
                using (var file = File.OpenWrite(_path)) { file.SetLength(length); }
                var before = GC.GetAllocatedBytesForCurrentThread();
                var lab = new SaveLab(Store());
                Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1024 * 1024), "中身を読まずに断る");
                Assert.That(lab.Message, Does.Contain("上限"));
                Assert.That(lab.Reset() || lab.Reload() || lab.Start(), Is.False);
                Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
                Assert.That(new FileInfo(_path).Length, Is.EqualTo(length));
            }

            // 確認中に大きなファイルへ替わっても、上書きしない
            exact.Wait();
            Assert.That(exact.Replace(), Is.False);
            Assert.That(new FileInfo(_path).Length, Is.EqualTo(512L * 1024 * 1024));
        }
    }
}
