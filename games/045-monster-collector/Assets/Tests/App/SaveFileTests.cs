using System;
using System.IO;
using System.Linq;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>専用の一時フォルダの実ファイルで確かめる：文字コード・改行・サイズの上限・ロック。</summary>
    public sealed class SaveFileTests
    {
        private string _dir = "";

        private string SavePath => Path.Combine(_dir, "save.txt");

        private string RecordPath => Path.Combine(_dir, "records.txt");

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "thornwild_app_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private KeeperFlow Open() => SaveSteps.NewFlow(
            new FileSaveStore(SavePath, KeeperFlow.MaxSaveFileBytes),
            new FileSaveStore(RecordPath, KeeperFlow.MaxRecordFileBytes));

        /// <summary>手持ちもボックスもいっぱいで、最大のレベルの冒険のうち、種類と育て始めのレベルを変えて最も長くなるもの。</summary>
        private static string LargestAdventure()
        {
            var data = AppLab.Data;
            var longest = "";
            foreach (var species in data.Species)
            {
                for (int level = 1; level <= data.Rules.LevelCap; level++)
                {
                    var m = Monster.Create(species, level, data.Rules);
                    m.GainExp(data.Rules, 1_000_000);
                    var w = World.New(data, int.MinValue);
                    w.ChooseStarter(0);
                    SaveSteps.Boost(w);
                    w.Roster.LoadUnchecked(
                        Enumerable.Range(0, w.Roster.PartyMax).Select(_ => m.Clone()),
                        Enumerable.Range(0, w.Roster.BoxMax).Select(_ => m.Clone()));
                    Assert.That(w.Roster.HasRoom, Is.False);
                    SaveSteps.SetCaught(w, (1 << data.Species.Count) - 1);
                    w.AddPlayTicks(int.MaxValue);
                    w.WarpForTest("town", 10, 4, Direction.Up);
                    var text = SaveSteps.Text(w);
                    if (text.Length > longest.Length) { longest = text; }
                }
            }

            return longest;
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
            return e.GetPreamble().Concat(e.GetBytes(text)).ToArray();
        }

        /// <summary>移す前と同じく、BOM・改行の違うファイルも読む。最も大きい書き方でも上限に余裕があり、読むだけでは 1 バイトも変えない。</summary>
        [Test]
        public void LargestSavesInEveryAcceptedEncodingAreRead(
            [Values("UTF-8", "UTF-8 BOM", "UTF-16", "UTF-32")] string encoding, [Values("\n", "\r\n")] string newline)
        {
            var adventure = LargestAdventure();
            var saveBytes = Bytes(adventure.Replace("\n", newline, StringComparison.Ordinal), encoding);
            var recordBytes = Bytes(new Records(int.MaxValue, long.MaxValue, 6).Encode().Replace("\n", newline, StringComparison.Ordinal), encoding);
            TestContext.WriteLine($"冒険 {adventure.Length} 文字・{saveBytes.Length} バイト、記録 {recordBytes.Length} バイト");
            Assert.That(saveBytes.Length * 4, Is.LessThan(KeeperFlow.MaxSaveFileBytes));
            Assert.That(recordBytes.Length * 4, Is.LessThan(KeeperFlow.MaxRecordFileBytes));
            File.WriteAllBytes(SavePath, saveBytes);
            File.WriteAllBytes(RecordPath, recordBytes);

            var f = Open();
            Assert.That((f.TitleNotice, f.RecordNotice), Is.EqualTo(("", "")));
            Assert.That(SaveSteps.Numbers(f.Records), Is.EqualTo((int.MaxValue, long.MaxValue, 6)));
            SaveSteps.Choose(f, SaveSteps.Continue);
            Assert.That(SaveSteps.Text(f.World!), Is.EqualTo(adventure));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(saveBytes));
            Assert.That(File.ReadAllBytes(RecordPath), Is.EqualTo(recordBytes));

            SaveSteps.OpenCenter(f);
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Bytes(SaveSteps.Text(f.World!), "UTF-8")), "書くときは BOM なしの UTF-8");
        }

        [Test]
        public void OversizedFilesAreNeitherMissingNorOverwritten()
        {
            File.WriteAllBytes(SavePath, new byte[KeeperFlow.MaxSaveFileBytes + 1]);
            File.WriteAllBytes(RecordPath, new byte[KeeperFlow.MaxRecordFileBytes + 1]);
            var f = Open();
            Assert.That(f.TitleNotice, Does.StartWith("セーブデータを読み込めません"));
            Assert.That(f.RecordNotice, Does.StartWith("クリア記録を 読み込めません"));
            SaveSteps.StartNew(f);
            SaveSteps.OpenCenter(f);
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            SaveSteps.Read(f);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.Boost(f.World!);
            SaveSteps.Finish(f);
            Assert.That(f.HasUnsavedRecords, Is.True);
            Assert.That(new FileInfo(SavePath).Length, Is.EqualTo(KeeperFlow.MaxSaveFileBytes + 1));
            Assert.That(new FileInfo(RecordPath).Length, Is.EqualTo(KeeperFlow.MaxRecordFileBytes + 1));
        }

        [Test]
        public void LockedFilesAreKeptAndUsableAfterTheLock()
        {
            var a = SaveSteps.Adventure(seed: 7);
            File.WriteAllText(SavePath, a);
            File.WriteAllText(RecordPath, new Records(4, 1_000_000, 2).Encode());
            KeeperFlow f;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.None))
            using (new FileStream(RecordPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f = Open();
                SaveSteps.StartNew(f);
                SaveSteps.OpenCenter(f);
                SaveSteps.Choose(f, SaveSteps.SaveItem);
                Assert.That((f.Screen, f.InDialogue, f.Cues.Save), Is.EqualTo((FlowScreen.CenterMenu, true, 0)));
                SaveSteps.Read(f);
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(a));
            SaveSteps.AskOverwrite(f);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(a));
            SaveSteps.Choose(f, SaveSteps.Overwrite);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(SaveSteps.Text(f.World!)));
            SaveSteps.Read(f);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.Boost(f.World!);
            SaveSteps.Finish(f);
            Assert.That(SaveSteps.Decode(File.ReadAllText(RecordPath)).Clears, Is.EqualTo(5));
            Assert.That(Directory.GetFiles(_dir).Length, Is.EqualTo(2), "一時ファイルを残さない");
        }
    }
}
