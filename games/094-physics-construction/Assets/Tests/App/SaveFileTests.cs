using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性、大きさの上限、実ファイルの失敗。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        // 移行前のコード（21128af8）で、操縦役が課題 1・課題 3 を達成した時の自動保存
        private const string GoldenFirst =
            "kind=physics-construction\n" +
            "version=2\n" +
            "fingerprint=1D83BF56\n" +
            "challenge=1\n" +
            "runTicks=356\n" +
            "machine0=BAQAAAQEAAAAAAAAAAAAAAICAgICAgAAAAAAAAAAAAACAgICAQIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared0=1\n" +
            "machine1=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared1=0\n" +
            "machine2=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared2=0\n" +
            "checksum=A11FA939\n";

        private const string GoldenFinished =
            "kind=physics-construction\n" +
            "version=2\n" +
            "fingerprint=1D83BF56\n" +
            "challenge=2\n" +
            "runTicks=1240\n" +
            "machine0=BAQAAAQEAAAAAAAAAAAAAAICAgICAgAAAAAAAAAAAAACAgICAQIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared0=1\n" +
            "machine1=BAQAAAAEBAAAAAAAAAAAAAICAgICAgIAAAAAAAAAAAACAgICAQICAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared1=1\n" +
            "machine2=BAQAAAQEAAAEBAAAAAAAAAICAgICAgICAgIAAAAAAAACAgICAQICAgICAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n" +
            "cleared2=1\n" +
            "checksum=0D4C68B2\n";

        /// <summary>移行前のコードの、課題 2 の自動保存のチェックサム（中身全体に掛かる）。</summary>
        private const string GoldenSecondChecksum = "7B1FC710";

        private const int TextLimit = 64 * 1024;

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "contraption-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g094-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        private FileSaveStore NewStore() => new(SavePath, SaveCodec.MaxFileBytes);

        // ---- 互換性 ----

        [TestCase(GoldenFirst, FlowScreen.Edit)]
        [TestCase(GoldenFinished, FlowScreen.Result)]
        public void SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged(string golden, FlowScreen screen)
        {
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = NewFlow(NewStore());
            Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, Encode(flow)), Is.EqualTo((screen, golden)));
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(golden)));
        }

        /// <summary>同じ操作で達成した 3 回の自動保存が 1 バイトも違わず、達成した Tick と物理のハッシュも移行前と同じ。</summary>
        [Test]
        public void EveryAutosaveWritesTheSameBytesAsBefore()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow, store);
            var written = new List<string>();
            var goals = new List<(long, uint)>();
            while (!pilot.Done)
            {
                pilot.Step();
                if (store.WriteCalls == written.Count) { continue; }
                written.Add(store.Memory.Content!);
                goals.Add((flow.Tick, flow.Simulation!.Hash()));
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(store.WriteCalls, Is.EqualTo(3));
            Assert.That((written[0], written[2]), Is.EqualTo((GoldenFirst, GoldenFinished)));
            Assert.That(written[1].EndsWith("checksum=" + GoldenSecondChecksum + "\n", StringComparison.Ordinal), Is.True);
            Assert.That(goals, Is.EqualTo(new[] { (387L, 3397448623u), (889L, 215791638u), (1475L, 973731808u) }));
            Assert.That(flow.Tick, Is.EqualTo(1535));
        }

        [TestCase("BOM")]
        [TestCase("CRLF")]
        [TestCase("UTF-16")]
        [TestCase("UTF-32")]
        [TestCase("余分な項目")]
        public void OtherFormsThatWereReadableStillAre(string kind)
        {
            var text = GoldenFirst;
            if (kind == "CRLF") { text = text.Replace("\n", "\r\n", StringComparison.Ordinal); }
            else if (kind == "余分な項目") { text = Padded(text, 1000); }
            Encoding encoding = kind switch
            {
                "UTF-16" => Encoding.Unicode,
                "UTF-32" => Encoding.UTF32,
                _ => new UTF8Encoding(kind == "BOM"),
            };
            File.WriteAllText(SavePath, text, encoding);
            Assert.That(Encode(Continue(NewStore())), Is.EqualTo(GoldenFirst));
        }

        // ---- 大きさ ----

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で書いても読める。</summary>
        [Test]
        public void LongestTextTheCodecAcceptsStillFits()
        {
            var text = Padded(GoldenFirst, TextLimit - GoldenFirst.Length);
            Assert.That(text.Length, Is.EqualTo(TextLimit));
            File.WriteAllText(SavePath, text, new UTF8Encoding(true));
            Assert.That(new FileInfo(SavePath).Length, Is.LessThanOrEqualTo(SaveCodec.MaxFileBytes));
            Assert.That(SaveCodec.MaxFileBytes, Is.EqualTo((3 * TextLimit) + 3));
            Assert.That(NewFlow(NewStore()).HasSave, Is.True);
            File.WriteAllText(SavePath, Padded(GoldenFirst, TextLimit + 1 - GoldenFirst.Length));
            Assert.That(NewFlow(NewStore()).Existing, Is.EqualTo(ExistingSave.Rejected));
        }

        [TestCase(0, ExistingSave.Rejected)]
        [TestCase(1, ExistingSave.Unreadable)]
        public void FileOverTheLimitIsProtected(int over, ExistingSave expected)
        {
            var bytes = new byte[SaveCodec.MaxFileBytes + over];
            File.WriteAllBytes(SavePath, bytes);
            var flow = NewFlow(NewStore());
            Assert.That(flow.Existing, Is.EqualTo(expected));
            StartNew(flow);
            Assert.That((flow.SaveNow(), flow.SaveFailed), Is.EqualTo((false, true)));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        // ---- 実ファイルの失敗 ----

        /// <summary>ロック → 起動 → 最初から → 編集 → 解放 → 保存 → 確認 → 再起動。</summary>
        [Test]
        public void LockedFileIsKeptUntilTheOverwriteIsConfirmed()
        {
            File.WriteAllText(SavePath, GoldenFirst, new UTF8Encoding(true));
            var before = File.ReadAllBytes(SavePath);
            ContraptionFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
                StartNew(flow);
                Place(flow, 12, 8, Part.Wood);
                Assert.That(flow.SaveNow(), Is.False);
            }

            Pause(flow, Texts.Save);
            Assert.That(flow.FoundSave, Is.True);
            No(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Pick(flow, Texts.Save);
            Yes(flow);
            Assert.That(Encode(Continue(NewStore())), Is.EqualTo(Encode(flow)));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>遊んでいる間に保存先のフォルダが使えなくなる。課題は先へ進み、戻れば次の達成がその間の分も書く。</summary>
        [Test]
        public void ProgressSurvivesAnUnusableFolder()
        {
            File.WriteAllText(SavePath, Saved(false, false, false));
            var before = File.ReadAllBytes(SavePath);
            var flow = Continue(NewStore());
            var moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            File.WriteAllText(_folder, "");
            try
            {
                Solve(flow);
                LeaveGoal(flow);
                Assert.That((flow.SaveFailed, flow.UnsavedClears, flow.Challenge), Is.EqualTo((true, "課題 1", 1)));
            }
            finally
            {
                File.Delete(_folder);
                Directory.Move(moved, _folder);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Solve(flow);
            LeaveGoal(flow);
            Assert.That((flow.SaveFailed, flow.UnsavedClears, flow.Challenge), Is.EqualTo((false, "", 2)));
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow)));
        }

        /// <summary>コーデックが読み飛ばす項目を足して、ちょうど <paramref name="extra"/> 文字だけ長くする。</summary>
        private static string Padded(string text, int extra)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            return SaveLines.Sign(body + "pad=" + new string('あ', extra - 5) + "\n");
        }
    }
}
