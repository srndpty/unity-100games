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
        // 移行前のコード（ae3a8703）で書いたセーブ：始めたばかりの世界と、操縦役が目標を達成した時の自動保存
        private const string GoldenNew =
            "kind=pixel-physics\n" +
            "version=1\n" +
            "fingerprint=7A308DEB\n" +
            "seed=7\n" +
            "tick=0\n" +
            "goalTick=-1\n" +
            "initialWood=130\n" +
            "edited=0\n" +
            "burned=0\n" +
            "goal=000\n" +
            "cells=5:2560;0:7;5:249;0:10;5:177;0:11;5:58;0:12;5:74;0:17;5:82;0:16;5:55;0:14;5:67;0:25;5:77;1:37;5:30;0:22;5:59;0:34;5:72;0:3;1:" +
            "35;5:28;0:28;5:47;0:43;5:70;0:6;1:33;5:26;0:33;5:45;0:43;5:68;0:9;1:31;5:25;0:36;5:44;0:43;5:67;0:11;1:29;5:23;0:39;5:44;0:43;5:65" +
            ";0:14;1:27;5:22;0:40;5:1;0:2;2:40;0:2;5:1;0:42;5:63;0:17;1:25;0:2;5:18;0:43;5:1;0:2;2:40;0:2;5:1;0:42;4:1;0:7;4:14;5:7;4:1;5:31;0:" +
            "20;1:23;0:6;5:12;0:46;5:1;0:2;2:40;0:2;5:1;0:42;4:1;0:7;4:14;0:7;4:1;0:2;5:27;0:23;1:21;0:12;5:1;0:52;5:1;0:2;2:40;0:2;5:1;0:42;4:" +
            "1;0:7;4:14;0:7;4:1;0:9;5:18;0:26;1:19;0:66;5:1;0:44;5:1;0:42;4:1;0:7;4:14;0:7;4:1;0:21;5:1;0:32;1:17;0:67;5:1;0:44;5:1;0:42;4:1;0:" +
            "28;4:1;0:55;1:15;0:68;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:56;1:13;0:69;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:57;1:11;0:70;5:1;0:44;5:1;0:4" +
            "2;4:1;0:28;4:1;0:58;1:9;0:71;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:59;1:7;0:72;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:60;1:5;0:73;5:1;0:44;5:" +
            "1;0:42;4:1;0:28;4:1;0:61;1:3;0:74;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;" +
            "0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;" +
            "0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:42;4:1;0:28;4:1;0:138;5:1;0:44;5:1;0:40;4:34;" +
            "0:26483\n" +
            "lives=\n" +
            "worldHash=448699AC\n" +
            "checksum=6E01773C\n";

        private const string GoldenGoal =
            "kind=pixel-physics\n" +
            "version=1\n" +
            "fingerprint=7A308DEB\n" +
            "seed=2026\n" +
            "tick=606\n" +
            "goalTick=606\n" +
            "initialWood=130\n" +
            "edited=1188\n" +
            "burned=130\n" +
            "goal=111\n" +
            "cells=5:2809;0:7;2:6;5:240;0:10;2:9;5:234;0:13;2:11;5:55;2:4;5:171;0:15;2:14;5:52;2:7;5:165;0:18;2:16;5:50;2:9;5:42;0:1;5:4;0:17;5" +
            ":7;0:1;5:36;1:22;5:30;0:21;2:17;5:49;2:12;5:39;0:1;5:1;0:23;5:4;0:1;5:32;0:2;1:47;5:4;0:24;2:19;5:47;2:14;5:36;0:31;5:27;0:8;1:49;" +
            "0:25;2:22;5:44;2:15;5:33;0:37;5:19;0:13;1:47;0:26;2:22;5:44;2:17;5:28;0:49;5:1;0:23;1:45;0:27;2:22;5:44;2:20;5:23;0:76;1:43;0:49;5" +
            ":1;2:44;5:1;0:21;5:18;0:80;1:41;0:50;5:1;2:44;5:1;0:24;5:12;0:84;1:39;0:51;5:1;2:44;5:1;0:29;5:1;0:91;1:37;0:52;5:1;2:44;5:1;0:122" +
            ";1:35;0:53;5:1;2:44;5:1;0:123;1:33;0:54;5:1;2:44;5:1;0:124;1:31;0:55;5:1;2:44;5:1;0:125;1:29;0:56;5:1;2:44;5:1;0:126;1:27;0:57;5:1" +
            ";2:44;5:1;0:127;1:25;0:58;5:1;2:44;5:1;0:128;1:23;0:59;5:1;2:44;5:1;0:129;1:21;0:60;5:1;2:44;5:1;0:130;1:19;0:61;5:1;2:44;5:1;0:13" +
            "1;1:17;0:62;5:1;2:44;5:1;0:132;1:15;0:63;5:1;2:44;5:1;0:133;1:13;0:64;5:1;0:29;2:2;0:4;2:1;0:8;5:1;0:135;1:10;0:65;5:1;0:44;5:1;0:" +
            "136;1:8;0:66;5:1;0:44;5:1;0:136;1:7;0:67;5:1;0:44;5:1;0:138;1:4;0:68;5:1;0:44;5:1;0:138;1:3;0:69;5:1;0:44;5:1;0:139;1:1;0:70;5:1;0" +
            ":44;5:1;0:139;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:254;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:255;1:1;0:" +
            "255;1:1;0:255;1:1;0:2610\n" +
            "lives=\n" +
            "worldHash=DA3A4063\n" +
            "checksum=AAFBEB3C\n";

        private const int TextLimit = 1024 * 1024;

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "sandlab-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g092-save-" + Guid.NewGuid().ToString("N"));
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
            AssertContinues(flow, golden);
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(Encode(flow.Run!)));
        }

        /// <summary>同じ操作で達成した自動保存が、移行前と 1 バイトも違わない。</summary>
        [Test]
        public void GoalAutosaveWritesTheSameBytesAsBefore()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store, 2026);
            var pilot = new Pilot(flow);
            while (flow.Screen != FlowScreen.Result && !pilot.Done) { pilot.Step(); }
            Assert.That(pilot.Failures, Is.Empty);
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
            AssertContinues(flow, GoldenGoal);
        }

        // ---- 大きさ ----

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で書いても読める。</summary>
        [Test]
        public void LongestTextTheCodecAcceptsStillFits()
        {
            var text = Padded(GoldenGoal, TextLimit - GoldenGoal.Length);
            Assert.That(text.Length, Is.EqualTo(TextLimit));
            var config = new SandConfig();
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
            SandFlow flow;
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
            AssertContinues(restarted, Encode(flow.Run!));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>ロックが解けた後にタイトルで読み直せば、元のセーブから続けられる。</summary>
        [Test]
        public void LockedFileCanBeContinuedAfterRereading()
        {
            File.WriteAllText(SavePath, GoldenGoal);
            SandFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Pick(flow, Texts.Reread);
                Assert.That(flow.HasSave, Is.False);
            }

            Pick(flow, Texts.Reread);
            Pick(flow, Texts.Continue);
            AssertContinues(flow, GoldenGoal);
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

        /// <summary>
        /// 読んだ中身を書き直すと 1 バイトも違わず、続きからの世界はその次の Tick にいる（決定した Tick から進む。移行前と同じ）。
        /// </summary>
        private static void AssertContinues(SandFlow flow, string saved)
        {
            Assert.That(SaveCodec.TryDecode(saved, new SandConfig(), out var run, out var reason), Is.True, reason);
            Assert.That(Encode(run!), Is.EqualTo(saved));
            run!.Step();
            Assert.That(Encode(flow.Run!), Is.EqualTo(Encode(run)));
        }

        /// <summary>コーデックが読み飛ばす項目を足して、ちょうど <paramref name="extra"/> 文字だけ長くする。</summary>
        private static string Padded(string text, int extra)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            return SaveLines.Sign(body + "pad=" + new string('あ', extra - 5) + "\n");
        }
    }
}
