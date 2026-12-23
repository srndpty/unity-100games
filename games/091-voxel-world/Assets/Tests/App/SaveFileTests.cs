using System;
using System.IO;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性、大きさの上限、実ファイルの失敗。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        // 移行前のコード（ed13f8a5）で書いたセーブ：始めたばかりの世界と、操縦役が目標を達成した時の自動保存
        private const string GoldenNew =
            "kind=voxel-world\nversion=1\nfingerprint=D67B3AA3\nseed=7\ntick=0\ngoalTick=-1\n" +
            "playerX=133120\nplayerY=40960\nplayerZ=133120\nyaw=0\npitch=0\nselected=1\nmined=0\nplaced=0\nacross=0\n" +
            "minedKinds=000000\nedits=\nworldHash=41F8E4C0\nchecksum=95052013\n";

        private const string GoldenGoal =
            "kind=voxel-world\nversion=1\nfingerprint=D67B3AA3\nseed=2026\ntick=514\ngoalTick=513\n" +
            "playerX=133120\nplayerY=49152\nplayerZ=74957\nyaw=10752\npitch=-544\nselected=4\nmined=9\nplaced=20\nacross=1\n" +
            "minedKinds=111111\nedits=22560:1;26656:1;30752:1;34848:1;38368:4;38432:4;38496:4;38560:4;38624:4;38688:4;" +
            "38752:4;38944:1;42336:4;42400:4;42464:4;42976:4;43040:4;43104:4;46368:4;46432:4;50273:0;54369:0;54498:0;58528:0\n" +
            "worldHash=3C75CFA3\nchecksum=7A5F459D\n";

        private const int TextLimit = 1024 * 1024;

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "chunkfield-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g091-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        private FileSaveStore NewStore() => new(SavePath, SaveCodec.MaxFileBytes);

        // ---- 互換性 ----

        [TestCase(GoldenNew)]
        [TestCase(GoldenGoal)]
        public void SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged(string golden)
        {
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = NewFlow(NewStore());
            Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow.Run!), Is.EqualTo(golden), "読み込んだ世界は 1 Tick も進んでいない");
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(golden)));
        }

        /// <summary>同じ操作で達成した自動保存が、移行前と 1 バイトも違わない。</summary>
        [Test]
        public void GoalAutosaveWritesTheSameBytesAsBefore()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store, 2026);
            var pilot = new Pilot(flow);
            Assert.That(pilot.RunToEnd(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(store.Content, Is.EqualTo(GoldenGoal));
        }

        [TestCase("BOM")]
        [TestCase("CRLF")]
        [TestCase("UTF-16")]
        [TestCase("UTF-32")]
        [TestCase("余分な項目")]
        public void OtherFormsThatWereReadableStillAre(string kind)
        {
            var text = GoldenGoal;
            if (kind == "CRLF") { text = text.Replace("\n", "\r\n", StringComparison.Ordinal); }
            else if (kind == "余分な項目") { text = Padded(text, 1000); }
            Encoding encoding = kind switch
            {
                "UTF-16" => Encoding.Unicode,
                "UTF-32" => Encoding.UTF32,
                _ => new UTF8Encoding(kind == "BOM"),
            };
            File.WriteAllText(SavePath, text, encoding);
            var flow = NewFlow(NewStore());
            Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow.Run!), Is.EqualTo(GoldenGoal));
        }

        // ---- 大きさ ----

        /// <summary>編集が上限ちょうどの世界（添字は全て 6 桁）を、実ファイルで往復する。1 件でも超えると書けない。</summary>
        [Test]
        public void LargestLegalWorldRoundTrips()
        {
            var text = AlmostDone(42, SaveCodec.MaxEdits);
            Assert.That(text.Length, Is.GreaterThan(SaveCodec.MaxEdits * 9).And.LessThan(200 * 1024), "SaveCodec.MaxFileBytes の説明の値");
            Assert.That(NewStore().TryWrite(text, out var failure), Is.True, failure);
            var flow = Continue(NewStore());
            Assert.That(flow.SaveNow(), Is.True, flow.SaveMessage);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow.Run!)));
            var before = File.ReadAllBytes(SavePath);
            Achieve(flow);
            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
        }

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で書いても読める。</summary>
        [Test]
        public void LongestTextTheCodecAcceptsStillFits()
        {
            var text = Padded(GoldenGoal, TextLimit - GoldenGoal.Length);
            Assert.That(text.Length, Is.EqualTo(TextLimit));
            var config = new VoxelConfig();
            Assert.That(SaveCodec.TryDecode(text, config, out _, out var reason), Is.True, reason);
            Assert.That(SaveCodec.TryDecode(Padded(GoldenGoal, TextLimit + 1 - GoldenGoal.Length), config, out _, out _), Is.False);
            File.WriteAllText(SavePath, text, new UTF8Encoding(true));
            Assert.That(new FileInfo(SavePath).Length, Is.LessThanOrEqualTo(SaveCodec.MaxFileBytes));
            Assert.That(SaveCodec.MaxFileBytes, Is.EqualTo((3L * TextLimit) + 3));
            Assert.That(NewFlow(NewStore()).HasSave, Is.True);
        }

        [TestCase(0, ExistingSave.Rejected)]
        [TestCase(1, ExistingSave.Unreadable)]
        public void FileOverTheLimitIsProtected(int over, ExistingSave expected)
        {
            var bytes = new byte[SaveCodec.MaxFileBytes + over];
            File.WriteAllBytes(SavePath, bytes);
            var flow = NewFlow(NewStore());
            Assert.That(flow.Existing, Is.EqualTo(expected));
            Assert.That(flow.SaveMessage.Contains("上限", StringComparison.Ordinal) || over == 0, Is.True, flow.SaveMessage);
            StartNew(flow);
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        // ---- 実ファイルの失敗 ----

        /// <summary>ロック → 起動 → 新しい世界 → 解放 → 保存 → 確認 → 再起動。</summary>
        [Test]
        public void LockedFileIsKeptUntilTheOverwriteIsConfirmed()
        {
            File.WriteAllText(SavePath, GoldenGoal, new UTF8Encoding(true));
            var before = File.ReadAllBytes(SavePath);
            VoxelFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
                StartNew(flow);
                Assert.That(flow.SaveNow(), Is.False);
            }

            Assert.That(flow.SaveNow(), Is.False);
            Assert.That(flow.FoundSave, Is.True);
            Pause(flow, Texts.Save);
            No(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Pause(flow, Texts.Save);
            Yes(flow);
            var restarted = NewFlow(NewStore());
            Pick(restarted, Texts.Continue);
            Assert.That(Encode(restarted.Run!), Is.EqualTo(Encode(flow.Run!)));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>ロックが解けた後にタイトルで読み直せば、元のセーブから続けられる。</summary>
        [Test]
        public void LockedFileCanBeContinuedAfterRereading()
        {
            File.WriteAllText(SavePath, GoldenGoal);
            VoxelFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Pick(flow, Texts.Reread);
                Assert.That(flow.HasSave, Is.False);
            }

            Pick(flow, Texts.Reread);
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow.Run!), Is.EqualTo(GoldenGoal));
        }

        /// <summary>遊んでいる間に保存先のフォルダが使えなくなる。戻れば、その間の分も書ける。</summary>
        [Test]
        public void ProgressSurvivesAnUnusableFolder()
        {
            File.WriteAllText(SavePath, AlmostDone());
            var before = File.ReadAllBytes(SavePath);
            var flow = Continue(NewStore());
            var moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            File.WriteAllText(_folder, "");
            try
            {
                Achieve(flow);
                Assert.That(flow.SaveFailed, Is.True);
            }
            finally
            {
                File.Delete(_folder);
                Directory.Move(moved, _folder);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            ToResult(flow);
            Pick(flow, Texts.RetrySave);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow.Run!)));
        }

        /// <summary>コーデックが読み飛ばす項目を足して、ちょうど <paramref name="extra"/> 文字だけ長くする。</summary>
        private static string Padded(string text, int extra)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            return SaveLines.Sign(body + "pad=" + new string('あ', extra - 5) + "\n");
        }
    }
}
