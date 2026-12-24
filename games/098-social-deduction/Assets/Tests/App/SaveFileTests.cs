using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性と大きさの上限。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        private const string Header = "kind=social-deduction\nversion=1\nfingerprint=1688E94C\n";
        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "among-rooms-save.txt");

        /// <summary>設定の既定値を変えても期待値が動かないよう、値を直接書く。</summary>
        private static DeductionConfig GoldenConfig => new()
        {
            PlayerCount = 4,
            RoomCount = 6,
            TasksPerCrew = 3,
            KillCooldownTicks = 1200,
            MeetingTicks = 1800,
            VotingTicks = 1200,
        };

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g098-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        /// <summary>期待する文字列は移行前のコードが書いたもの。一致すれば、移行前でも読める。</summary>
        [TestCase(0, 0, "0A295D59")]
        [TestCase(7, 0, "2D4D15A4")]
        [TestCase(0, 3, "A822074E")]
        [TestCase(7, 3, "074A9B3B")]
        [TestCase(1000000, 3, "CA5D0537")]
        [TestCase(3, 1000000, "28A08CC3")]
        [TestCase(1000000, 1000000, "939311C7")]
        public void FormatIsUnchangedByTheMigration(int crew, int impostor, string checksum)
        {
            var golden = Golden(crew, impostor, checksum);
            Assert.That(SaveCodec.Encode(GoldenConfig, crew, impostor), Is.EqualTo(golden));
            Assert.That(
                SaveCodec.TryDecode(golden, GoldenConfig, out var readCrew, out var readImpostor, out var reason), Is.True, reason);
            Assert.That((readCrew, readImpostor), Is.EqualTo((crew, impostor)));
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = NewFlow();
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((crew, impostor)), "前のファイルを読める");
            Assert.That(flow.IsProtected, Is.False);
        }

        [Test]
        public void WinWritesTheSameBytesAsBefore()
        {
            File.WriteAllText(SavePath, Golden(7, 3, "074A9B3B"));
            SaveSteps.Win(NewFlow(), crew: true);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(Golden(8, 3, "8F617376"))));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で最大の大きさにしても読める。</summary>
        [Test]
        public void LargestAcceptedTextFitsInTheByteLimit([Values(true, false)] bool bom)
        {
            Assert.That(SaveCodec.MaxFileBytes, Is.EqualTo(196611));
            var text = Padded(64 * 1024);
            Assert.That(text.Length, Is.EqualTo(64 * 1024));
            File.WriteAllText(SavePath, text, new UTF8Encoding(bom));
            Assert.That(new FileInfo(SavePath).Length, Is.InRange(190000L, (long)SaveCodec.MaxFileBytes));
            Assert.That(SaveSteps.Shown(NewFlow()), Is.EqualTo((7, 3)));
        }

        [Test]
        public void OneUnitOverTheTextLimitIsRejected() =>
            Assert.That(SaveCodec.TryDecode(Padded((64 * 1024) + 1), GoldenConfig, out _, out _, out _), Is.False);

        /// <summary>上限ちょうどまでは中身で判定し、1 バイトでも超えたら読まずに守る。</summary>
        [TestCase(0)]
        [TestCase(1)]
        public void FileAtOrOverTheByteLimitIsKept(int over)
        {
            var bytes = new byte[SaveCodec.MaxFileBytes + over];
            File.WriteAllBytes(SavePath, bytes);
            var flow = NewFlow();
            Assert.That(SaveSteps.Has(flow.Notice, "上限"), Is.EqualTo(over > 0), flow.Notice);
            Assert.That(flow.CurrentItems, Has.Member(over > 0 ? SaveSteps.Reread : SaveSteps.Remake));
            SaveSteps.Win(flow, crew: false);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes), "確かめずに上書きしない");
        }

        /// <summary>ロックが外れたら読み直せて、BOM・追加項目を含むファイルも 1 バイトも変わらない。確認からの復旧でも同じ。</summary>
        [Test]
        public void ReadingBackLeavesEveryByte(
            [Values("通常", "BOM", "追加項目")] string kind, [Values(true, false)] bool throughTheQuestion)
        {
            var text = kind == "追加項目" ? Padded(1000) : SaveCodec.Encode(GoldenConfig, 7, 3);
            var healthy = new UTF8Encoding(kind == "BOM").GetPreamble().Length == 0
                ? Encoding.UTF8.GetBytes(text)
                : Concat(Encoding.UTF8.GetPreamble(), Encoding.UTF8.GetBytes(text));
            DeductionFlow flow;
            if (throughTheQuestion)
            {
                File.WriteAllText(SavePath, SaveSteps.Broken);
                flow = NewFlow();
                SaveSteps.Choose(flow, SaveSteps.Remake);
                File.WriteAllBytes(SavePath, healthy);
            }
            else
            {
                File.WriteAllBytes(SavePath, healthy);
                using (Lock())
                {
                    flow = NewFlow();
                    SaveSteps.Choose(flow, SaveSteps.Reread);
                    Assert.That(SaveSteps.Shown(flow), Is.EqualTo((0, 0)));
                }
            }

            flow.TakeEvents();
            SaveSteps.Choose(flow, throughTheQuestion ? SaveSteps.RemakeYes : SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 3)));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(healthy));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
        }

        /// <summary>
        /// 「つくりなおす」の後の読み込みごとに、ファイルが違う。足す勝敗がなければ、
        /// 正常なファイルを書き直さない。あれば 1 回だけ合算する。読めない間は書かない。
        /// </summary>
        [Test]
        public void ReadsThatDifferDuringTheRemakeNeverRewriteAGoodRecord(
            [Values("破損", "消失")] string opened,
            [Values("正常", "破損→正常", "消失→正常", "破損→読めない", "読めない", "破損")] string reads,
            [Values("通常", "BOM", "追加項目")] string kind, [Values(0, 2)] int unsaved)
        {
            var text = kind == "追加項目" ? Padded(1000) : SaveCodec.Encode(GoldenConfig, 7, 3);
            var healthy = new List<byte>(kind == "BOM" ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>());
            healthy.AddRange(Encoding.UTF8.GetBytes(text));
            var store = new ScriptedFileStore(SavePath, healthy.ToArray());
            store.Set("破損");
            var flow = NewFlow(store);
            for (var i = 0; i < unsaved; i++) { SaveSteps.Win(flow, crew: false); }
            store.Set(opened);
            if (opened == "消失")
            {
                // 読めない記録が消えたと分かった後で確認を開く
                if (unsaved > 0) { SaveSteps.Choose(flow, SaveSteps.Retry); }
            }

            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.RemakeYes);
            flow.TakeEvents();
            store.Calls.Clear();
            foreach (var next in reads.Split('→')) { store.Next.Enqueue(next); }
            SaveSteps.Tap(flow, FlowKey.Confirm);

            var last = store.State;
            var writes = store.Calls.FindAll(call => call.StartsWith("書く", StringComparison.Ordinal));
            Assert.That(store.Calls, Has.No.Member("消す"));
            if (unsaved == 0) { Assert.That(writes, Has.No.Member("書く:正常"), "足す分がないのに正常な記録を書き直した"); }
            Assert.That(writes, Has.No.Member("書く:読めない"));
            Assert.That(writes.Count, Is.LessThanOrEqualTo(1));
            Assert.That(store.Calls.FindAll(call => call.StartsWith("読む", StringComparison.Ordinal)), Has.Count.EqualTo(1), "1 回の読み直しで決める");
            var events = SaveSteps.SaveEvents(flow);
            if (last == "正常" && writes.Count == 0)
            {
                Assert.That(unsaved, Is.Zero);
                Assert.That(events, Is.Empty);
                Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(healthy.ToArray()));
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 3)));
                Assert.That(flow.Outcome, Is.EqualTo(Texts.ReadBack));
            }
            else if (last == "読めない")
            {
                Assert.That(writes, Is.Empty);
                Assert.That(events, Is.EqualTo(unsaved > 0 ? new[] { FlowEvent.SaveFailed } : Array.Empty<FlowEvent>()));
                Assert.That(flow.HasUnsaved, Is.EqualTo(unsaved > 0));
            }
            else
            {
                Assert.That(events, Is.EqualTo(new[] { FlowEvent.Saved }));
                Assert.That(flow.HasUnsaved, Is.False);
                var merged = last == "正常" ? (7, 3 + unsaved) : (0, unsaved);
                Assert.That(Stored(), Is.EqualTo(merged));
            }
        }

        /// <summary>読むたびに決めた状態へファイルを替え、呼ばれた時のファイルの状態を記録する保存先。</summary>
        private sealed class ScriptedFileStore : ISaveStore
        {
            private readonly string _path;
            private readonly byte[] _healthy;
            private readonly FileSaveStore _file;

            public ScriptedFileStore(string path, byte[] healthy)
            {
                _path = path;
                _healthy = healthy;
                _file = new FileSaveStore(path, SaveCodec.MaxFileBytes);
            }

            public string State { get; private set; } = "";

            public Queue<string> Next { get; } = new();

            public List<string> Calls { get; } = new();

            public void Set(string state)
            {
                State = state;
                if (state == "消失") { File.Delete(_path); }
                if (state == "破損") { File.WriteAllText(_path, SaveSteps.Broken); }
                if (state == "正常") { File.WriteAllBytes(_path, _healthy); }
            }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                if (Next.Count > 0) { Set(Next.Dequeue()); }
                Calls.Add("読む:" + State);
                if (State != "読めない") { return _file.TryRead(out content, out failure); }
                content = "";
                failure = "ロック中";
                return SaveReadStatus.Failed;
            }

            public bool TryWrite(string content, out string failure)
            {
                Calls.Add("書く:" + State);
                return _file.TryWrite(content, out failure);
            }

            public bool TryDelete(out string failure)
            {
                Calls.Add("消す");
                return _file.TryDelete(out failure);
            }
        }

        [Test]
        public void LockedFileIsMergedAfterTheLockIsReleased()
        {
            File.WriteAllText(SavePath, SaveCodec.Encode(GoldenConfig, 7, 3));
            var before = File.ReadAllBytes(SavePath);
            DeductionFlow flow;
            using (Lock())
            {
                flow = NewFlow();
                SaveSteps.Win(flow, crew: false);
                SaveSteps.Win(flow, crew: true);
                SaveSteps.Choose(flow, SaveSteps.Retry);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Shown(NewFlow()), Is.EqualTo((8, 4)));
        }

        /// <summary>署名は正しくても、範囲の外の数・足りない項目は拒否し、元のファイルを残す。</summary>
        [TestCase("crewWins=1000001\nimpostorWins=0\n")]
        [TestCase("crewWins=-1\nimpostorWins=0\n")]
        [TestCase("crewWins=0\nimpostorWins=1000001\n")]
        [TestCase("crewWins=0\nimpostorWins=-1\n")]
        [TestCase("crewWins=7\n")]
        [TestCase("impostorWins=3\n")]
        [TestCase("crewWins=07\nimpostorWins=3\n")]
        public void InvalidRecordIsKept(string body)
        {
            var text = SaveLines.Sign(Header + body);
            File.WriteAllText(SavePath, text);
            var flow = NewFlow();
            Assert.That(flow.IsProtected, Is.True);
            SaveSteps.Win(flow, crew: true);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(text));
            Assert.That(flow.HasUnsaved, Is.True);
        }

        /// <summary>1 文字でも変われば拒否し、元のファイルを残す。</summary>
        [Test]
        public void AnyChangedCharacterIsRejected()
        {
            var golden = Golden(8, 3, "8F617376");
            for (var i = 0; i < golden.Length; i++)
            {
                var broken = golden.Substring(0, i) + (golden[i] == '7' ? '8' : '7') + golden.Substring(i + 1);
                Assert.That(SaveCodec.TryDecode(broken, GoldenConfig, out _, out _, out _), Is.False, $"{i} 文字目");
            }
        }

        private (int Crew, int Impostor) Stored()
        {
            Assert.That(
                SaveCodec.TryDecode(File.ReadAllText(SavePath), GoldenConfig, out var crew, out var impostor, out var reason),
                Is.True, reason);
            return (crew, impostor);
        }

        private FileStream Lock() => new(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        private DeductionFlow NewFlow() => NewFlow(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));

        private static DeductionFlow NewFlow(ISaveStore store)
        {
            var flow = new DeductionFlow(GoldenConfig, new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        private static string Golden(int crew, int impostor, string checksum) =>
            $"{Header}crewWins={crew}\nimpostorWins={impostor}\nchecksum={checksum}\n";

        private static byte[] Concat(byte[] a, byte[] b)
        {
            var all = new byte[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        /// <summary>全体が指定の文字数になるまで、余分な項目を足した正しいデータ。</summary>
        private static string Padded(int length)
        {
            var body = Header + "crewWins=7\nimpostorWins=3\n";
            var rest = length - SaveLines.Sign(body + SaveLines.Line("pad", "")).Length;
            return SaveLines.Sign(body + SaveLines.Line("pad", new string('あ', rest)));
        }
    }
}
