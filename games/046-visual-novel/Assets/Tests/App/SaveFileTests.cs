using System;
using System.IO;
using System.Text;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>専用の一時フォルダの実ファイルで確かめる：文字コード・改行・サイズの上限・ロック。</summary>
    public sealed class SaveFileTests
    {
        private string _dir = "";

        private string QuickPath => Path.Combine(_dir, "quick.txt");

        private string ReadPath => Path.Combine(_dir, "read.txt");

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "lantern_app_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private NovelFlow Open() => new(
            AppLab.Script,
            new FileSaveStore(QuickPath, NovelSaveCodec.MaxQuickFileBytes),
            new FileSaveStore(ReadPath, NovelSaveCodec.MaxReadFileBytes));

        private static string FullRead()
        {
            var log = new ReadLog(AppLab.Script);
            foreach (var id in AppLab.Script.TextIds) { log.MarkRead(id); }
            for (int i = 0; i < AppLab.Script.Endings.Count; i++) { log.MarkEnding(i); }
            return NovelSaveCodec.EncodeRead(log);
        }

        private static byte[] Bytes(string text, string encoding)
        {
            Encoding e = encoding switch
            {
                "UTF-8" => new UTF8Encoding(false),
                "UTF-8 BOM" => new UTF8Encoding(true),
                "UTF-16" => new UnicodeEncoding(false, true),
                _ => new UTF32Encoding(false, true),
            };
            var body = e.GetBytes(text);
            var all = new byte[e.GetPreamble().Length + body.Length];
            e.GetPreamble().CopyTo(all, 0);
            body.CopyTo(all, e.GetPreamble().Length);
            return all;
        }

        /// <summary>移す前と同じく、BOM・改行の違うファイルも読む。最も大きい書き方でも上限に余裕があり、読むだけでは 1 バイトも変えない。</summary>
        [Test]
        public void LargestSavesInEveryAcceptedEncodingAreRead(
            [Values("UTF-8", "UTF-8 BOM", "UTF-16", "UTF-32")] string encoding, [Values("\n", "\r\n")] string newline)
        {
            var quick = SaveSteps.QuickAt(0);
            var quickBytes = Bytes(quick.Replace("\n", newline, StringComparison.Ordinal), encoding);
            var readBytes = Bytes(FullRead().Replace("\n", newline, StringComparison.Ordinal), encoding);
            Assert.That(quickBytes.Length * 8, Is.LessThan(NovelSaveCodec.MaxQuickFileBytes));
            Assert.That(readBytes.Length * 8, Is.LessThan(NovelSaveCodec.MaxReadFileBytes));
            File.WriteAllBytes(QuickPath, quickBytes);
            File.WriteAllBytes(ReadPath, readBytes);

            var f = Open();
            Assert.That((f.ReadCount, f.EndingsReached), Is.EqualTo((f.TextCount, AppLab.Script.Endings.Count)));
            SaveSteps.Click(f, NovelFlow.TitleContinue);
            Assert.That(SaveSteps.Story(f), Is.EqualTo(quick));
            SaveSteps.ToTitle(f);
            f.SaveReadLog();
            Assert.That(File.ReadAllBytes(QuickPath), Is.EqualTo(quickBytes));
            Assert.That(File.ReadAllBytes(ReadPath), Is.EqualTo(readBytes));
        }

        [Test]
        public void OversizedFilesAreNeitherMissingNorOverwritten()
        {
            File.WriteAllBytes(QuickPath, new byte[NovelSaveCodec.MaxQuickFileBytes + 1]);
            File.WriteAllBytes(ReadPath, new byte[NovelSaveCodec.MaxReadFileBytes + 1]);
            var f = Open();
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Detail, Does.StartWith("クイックセーブを読めませんでした"));
            SaveSteps.Click(f, NovelFlow.TitleNew);
            AppLab.Next(f);
            SaveSteps.Key(f, InputButton.QuickSave);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
            SaveSteps.ToTitle(f);
            Assert.That(new FileInfo(QuickPath).Length, Is.EqualTo(NovelSaveCodec.MaxQuickFileBytes + 1));
            Assert.That(new FileInfo(ReadPath).Length, Is.EqualTo(NovelSaveCodec.MaxReadFileBytes + 1));
        }

        [Test]
        public void LockedFilesAreKeptAndUsableAfterTheLock()
        {
            var a = SaveSteps.QuickAt(0);
            File.WriteAllText(QuickPath, a);
            File.WriteAllText(ReadPath, SaveSteps.ReadAfter("bad"));
            NovelFlow f;
            using (new FileStream(QuickPath, FileMode.Open, FileAccess.Read, FileShare.None))
            using (new FileStream(ReadPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f = Open();
                SaveSteps.Click(f, NovelFlow.TitleNew);
                AppLab.Next(f);
                SaveSteps.Key(f, InputButton.QuickSave);
                f.SaveReadLog();
                Assert.That((f.Screen, f.EndingsReached), Is.EqualTo((FlowScreen.Reading, 0)));
            }

            Assert.That(File.ReadAllText(QuickPath), Is.EqualTo(a));
            SaveSteps.AskOverwrite(f);
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            Assert.That(File.ReadAllText(QuickPath), Is.EqualTo(SaveSteps.Story(f)));
            f.SaveReadLog();
            Assert.That(SaveSteps.Decode(File.ReadAllText(ReadPath)).EndingsReached, Is.EqualTo(1));
            Assert.That(Directory.GetFiles(_dir).Length, Is.EqualTo(2), "一時ファイルを残さない");
        }
    }
}
