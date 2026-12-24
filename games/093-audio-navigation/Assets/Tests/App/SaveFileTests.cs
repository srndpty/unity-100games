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
        // 移行前のコード（6938aabd）で書いたセーブ：始めたばかりの探索と、操縦役が第 1 問・最終問を解いた時の自動保存
        private const string GoldenNew =
            "kind=audio-navigation\n" +
            "version=2\n" +
            "fingerprint=B2D3E0BE\n" +
            "seed=7\n" +
            "stage=0\n" +
            "x=12288\n" +
            "z=12288\n" +
            "yaw=0\n" +
            "tick=0\n" +
            "stageTick=0\n" +
            "collisions=0\n" +
            "totalCollisions=0\n" +
            "totalTicks=0\n" +
            "touchingWall=0\n" +
            "pingCooldown=0\n" +
            "lastPing=-1\n" +
            "runHash=2313B0E7\n" +
            "checksum=232670ED\n";

        private const string GoldenFirst =
            "kind=audio-navigation\n" +
            "version=2\n" +
            "fingerprint=B2D3E0BE\n" +
            "seed=2026\n" +
            "stage=1\n" +
            "x=12288\n" +
            "z=12288\n" +
            "yaw=0\n" +
            "tick=2930\n" +
            "stageTick=0\n" +
            "collisions=0\n" +
            "totalCollisions=0\n" +
            "totalTicks=2930\n" +
            "touchingWall=0\n" +
            "pingCooldown=0\n" +
            "lastPing=-1\n" +
            "runHash=5566CC6B\n" +
            "checksum=9B24F375\n";

        private const string GoldenFinished =
            "kind=audio-navigation\n" +
            "version=2\n" +
            "fingerprint=B2D3E0BE\n" +
            "seed=2026\n" +
            "stage=5\n" +
            "x=123060\n" +
            "z=126528\n" +
            "yaw=16384\n" +
            "tick=44902\n" +
            "stageTick=19509\n" +
            "collisions=0\n" +
            "totalCollisions=0\n" +
            "totalTicks=44902\n" +
            "touchingWall=0\n" +
            "pingCooldown=22\n" +
            "lastPing=12544\n" +
            "runHash=0B824576\n" +
            "checksum=9795D061\n";

        /// <summary>移行前のコードの、第 2〜4 問の自動保存のチェックサム（中身全体に掛かる）。</summary>
        private static readonly string[] _middleChecksums = { "4E7DAB77", "6066A431", "46B4EF0F" };

        private const int TextLimit = 64 * 1024;

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "echowalk-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g093-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        private FileSaveStore NewStore() => new(SavePath, SaveCodec.MaxFileBytes);

        /// <summary>見本は既定の 5 問の設定で書いてある。</summary>
        private static EchoFlow Launch(ISaveStore store, int seed = 2026)
        {
            var flow = new EchoFlow(new EchoConfig(), new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        private static string Text(EchoFlow flow) => SaveCodec.Encode(flow.Run!, new EchoConfig());

        // ---- 互換性 ----

        [TestCase(GoldenNew)]
        [TestCase(GoldenFirst)]
        [TestCase(GoldenFinished)]
        public void SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged(string golden)
        {
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = Launch(NewStore());
            Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
            Pick(flow, Texts.Continue);
            AssertContinues(flow, golden);
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Text(flow)));
        }

        /// <summary>同じ操作で解いた 5 回の自動保存が、移行前と 1 バイトも違わない。</summary>
        [Test]
        public void EveryAutosaveWritesTheSameBytesAsBefore()
        {
            var store = new ProbeStore();
            var flow = Launch(store);
            var pilot = new Pilot(flow, store);
            var written = new List<string>();
            while (!pilot.Done)
            {
                pilot.Step();
                if (store.WriteCalls > written.Count) { written.Add(store.Memory.Content!); }
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That((store.WriteCalls, flow.AutoSaves, flow.AutoSaveFailures), Is.EqualTo((5, 5, 0)));
            Assert.That((written[0], written[4]), Is.EqualTo((GoldenFirst, GoldenFinished)));
            Assert.That(
                new[] { Checksum(written[1]), Checksum(written[2]), Checksum(written[3]) }, Is.EqualTo(_middleChecksums));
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
            var flow = Launch(NewStore());
            Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
            Pick(flow, Texts.Continue);
            AssertContinues(flow, GoldenFirst);
        }

        // ---- 大きさ ----

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で書いても読める。</summary>
        [Test]
        public void LongestTextTheCodecAcceptsStillFits()
        {
            var text = Padded(GoldenFirst, TextLimit - GoldenFirst.Length);
            Assert.That(text.Length, Is.EqualTo(TextLimit));
            var config = new EchoConfig();
            Assert.That(SaveCodec.TryDecode(text, config, out _, out var reason), Is.True, reason);
            Assert.That(SaveCodec.TryDecode(Padded(GoldenFirst, TextLimit + 1 - GoldenFirst.Length), config, out _, out _), Is.False);
            File.WriteAllText(SavePath, text, new UTF8Encoding(true));
            Assert.That(new FileInfo(SavePath).Length, Is.LessThanOrEqualTo(SaveCodec.MaxFileBytes));
            Assert.That(SaveCodec.MaxFileBytes, Is.EqualTo((3 * TextLimit) + 3));
            Assert.That(Launch(NewStore()).HasSave, Is.True);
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
            SolveStage(flow);
            Assert.That(flow.AutoSaveFailures, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        // ---- 実ファイルの失敗 ----

        /// <summary>ロック → 起動 → 最初から → 解放 → クリア → 保存 → 確認 → 再起動。</summary>
        [Test]
        public void LockedFileIsKeptUntilTheOverwriteIsConfirmed()
        {
            File.WriteAllText(SavePath, Fresh(7), new UTF8Encoding(true));
            var before = File.ReadAllBytes(SavePath);
            EchoFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
                StartNew(flow);
                Assert.That(flow.SaveNow(), Is.False);
            }

            SolveStage(flow);
            Assert.That((flow.AutoSaves, flow.AutoSaveFailures, flow.FoundSave), Is.EqualTo((0, 1, true)));
            ToClearScreen(flow);
            Pick(flow, Texts.RetrySave);
            No(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Pick(flow, Texts.RetrySave);
            Yes(flow);
            var restarted = NewFlow(NewStore());
            Pick(restarted, Texts.Continue);
            Assert.That(restarted.Run!.Stage, Is.EqualTo(1));
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow.Run!)));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>ロックが解けた後にタイトルで読み直せば、元のセーブから続けられる。</summary>
        [Test]
        public void LockedFileCanBeContinuedAfterRereading()
        {
            File.WriteAllText(SavePath, GoldenFirst);
            EchoFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = Launch(NewStore());
                Pick(flow, Texts.Reread);
                Assert.That(flow.HasSave, Is.False);
            }

            Pick(flow, Texts.Reread);
            Pick(flow, Texts.Continue);
            AssertContinues(flow, GoldenFirst);
        }

        /// <summary>遊んでいる間に保存先のフォルダが使えなくなる。戻れば、次のクリアの自動保存がその間の分も書く。</summary>
        [Test]
        public void ProgressSurvivesAnUnusableFolder()
        {
            File.WriteAllText(SavePath, AlmostClear());
            var before = File.ReadAllBytes(SavePath);
            var flow = Continue(NewStore());
            var moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            File.WriteAllText(_folder, "");
            try
            {
                StepIntoTheGoal(flow);
                Assert.That((flow.SaveFailed, flow.UnsavedClears), Is.EqualTo((true, "第 1 問")));
            }
            finally
            {
                File.Delete(_folder);
                Directory.Move(moved, _folder);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            ToClearScreen(flow);
            Pick(flow, Texts.NextStage);
            SolveStage(flow);
            Assert.That((flow.AutoSaves, flow.AutoSaveFailures, flow.UnsavedClears), Is.EqualTo((1, 1, "")));
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow.Run!)));
        }

        /// <summary>
        /// 読んだ中身を書き直すと 1 バイトも違わず、続きからの探索はその次の Tick にいる（決定した Tick から進む。移行前と同じ）。
        /// 全問を解いた記録は結果の画面へ戻り、進まない。
        /// </summary>
        private static void AssertContinues(EchoFlow flow, string saved)
        {
            var config = new EchoConfig();
            Assert.That(SaveCodec.TryDecode(saved, config, out var run, out var reason), Is.True, reason);
            Assert.That(SaveCodec.Encode(run!, config), Is.EqualTo(saved));
            Assert.That(flow.Screen, Is.EqualTo(run!.Finished ? FlowScreen.Result : FlowScreen.Play));
            run.Step(default);
            Assert.That(Text(flow), Is.EqualTo(SaveCodec.Encode(run, config)));
        }

        private static string Checksum(string text) =>
            text.Substring(text.LastIndexOf('=') + 1).TrimEnd('\n');

        /// <summary>コーデックが読み飛ばす項目を足して、ちょうど <paramref name="extra"/> 文字だけ長くする。</summary>
        private static string Padded(string text, int extra)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            return SaveLines.Sign(body + "pad=" + new string('あ', extra - 5) + "\n");
        }
    }
}
