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
        private const string Header = "kind=physics-character\nversion=1\nfingerprint=39B33FA0\n";
        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "grip-climber-save.txt");

        /// <summary>設定の既定値を変えても期待値が動かないよう、値を直接書く。</summary>
        private static GripConfig GoldenConfig => new()
        {
            ReachDistance = 1.6f,
            MaxStretch = 2.4f,
            MaxSpeed = 30f,
            MinY = -10f,
            MaxCoordinate = 200f,
            SectionCount = 3,
        };

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g099-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        /// <summary>期待する文字列は移行前のコードが書いたもの。一致すれば、移行前でも読める。</summary>
        [TestCase(0, 0, "1B67FE0A")]
        [TestCase(1, 1, "A64BF400")]
        [TestCase(3600, 2, "5FEAA6F0")]
        [TestCase(3600, 1000000, "270FDB49")]
        [TestCase(int.MaxValue, 1, "F4284030")]
        [TestCase(int.MaxValue, 1000000, "DF654226")]
        public void FormatIsUnchangedByTheMigration(int best, int clears, string checksum)
        {
            var golden = Golden(best, clears, checksum);
            Assert.That(SaveCodec.Encode(GoldenConfig, best, clears), Is.EqualTo(golden));
            Assert.That(
                SaveCodec.TryDecode(golden, GoldenConfig, out var readBest, out var readClears, out var reason), Is.True, reason);
            Assert.That((readBest, readClears), Is.EqualTo((best, clears)));
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = NewFlow();
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(((long)best, clears)), "前のファイルを読める");
            Assert.That(flow.IsProtected, Is.False);
        }

        [Test]
        public void ClearWritesTheSameBytesAsBefore()
        {
            File.WriteAllText(SavePath, SaveCodec.Encode(GoldenConfig, 5000, 1));
            SaveSteps.Clear(NewFlow(), 3600);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(Golden(3600, 2, "5FEAA6F0"))));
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
            Assert.That(SaveSteps.Shown(NewFlow()), Is.EqualTo((3600L, 2)));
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
            Assert.That(SaveSteps.Says(flow, "上限"), Is.EqualTo(over > 0), flow.Notice);
            Assert.That(flow.CurrentItems, Has.Member(over > 0 ? SaveSteps.Reread : SaveSteps.Remake));
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes), "確かめずに上書きしない");
        }

        /// <summary>ロックが外れたら読み直せて、BOM・追加項目を含むファイルも 1 バイトも変わらない。確認からの復旧でも同じ。</summary>
        [Test]
        public void ReadingBackLeavesEveryByte(
            [Values("通常", "BOM", "追加項目")] string kind, [Values(true, false)] bool throughTheQuestion)
        {
            var text = kind == "追加項目" ? Padded(1000) : SaveCodec.Encode(GoldenConfig, 3600, 2);
            var healthy = new UTF8Encoding(kind == "BOM").GetPreamble().Length == 0
                ? Encoding.UTF8.GetBytes(text)
                : Concat(Encoding.UTF8.GetPreamble(), Encoding.UTF8.GetBytes(text));
            GripFlow flow;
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
                    Assert.That(flow.Clears, Is.Zero);
                }
            }

            flow.TakeEvents();
            SaveSteps.Choose(flow, throughTheQuestion ? SaveSteps.RemakeYes : SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3600L, 2)));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(healthy));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
        }

        /// <summary>
        /// 「つくりなおす」の後の読み込みごとに、ファイルが違う（レビュー P2-1）。足すクリアがなければ、
        /// 正常なファイルを書き直さない。あれば 1 回だけ合算する。読めない間は書かない。
        /// </summary>
        [Test]
        public void ReadsThatDifferDuringTheRemakeNeverRewriteAGoodRecord(
            [Values("破損", "消失")] string opened,
            [Values("正常", "破損→正常", "消失→正常", "破損→読めない", "読めない", "破損")] string reads,
            [Values("通常", "BOM", "追加項目")] string kind, [Values(0, 2)] int unsaved)
        {
            var text = kind == "追加項目" ? Padded(1000) : SaveCodec.Encode(GoldenConfig, 3600, 2);
            var healthy = new List<byte>(kind == "BOM" ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>());
            healthy.AddRange(Encoding.UTF8.GetBytes(text));
            var store = new ScriptedFileStore(SavePath, healthy.ToArray());
            store.Set("破損");
            var flow = SaveSteps.NewFlow(store);
            for (var i = 0; i < unsaved; i++) { SaveSteps.Clear(flow, 5000); }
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
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3600L, 2)));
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
                var merged = last == "正常" ? (3600L, 2 + unsaved) : (unsaved > 0 ? 5000L : 0L, unsaved);
                Assert.That(SaveSteps.Stored(File.ReadAllText(SavePath)), Is.EqualTo(merged));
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
            File.WriteAllText(SavePath, SaveCodec.Encode(GoldenConfig, 3600, 2));
            var before = File.ReadAllBytes(SavePath);
            GripFlow flow;
            using (Lock())
            {
                flow = NewFlow();
                SaveSteps.Clear(flow, 5000);
                SaveSteps.Clear(flow, 3000);
                SaveSteps.Choose(flow, SaveSteps.Retry);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Shown(NewFlow()), Is.EqualTo((3000L, 4)));
        }

        /// <summary>1 文字でも変われば拒否し、元のファイルを残す。</summary>
        [Test]
        public void AnyChangedCharacterIsRejected()
        {
            var golden = Golden(3600, 2, "5FEAA6F0");
            for (var i = 0; i < golden.Length; i++)
            {
                var broken = golden.Substring(0, i) + (golden[i] == '7' ? '8' : '7') + golden.Substring(i + 1);
                Assert.That(SaveCodec.TryDecode(broken, GoldenConfig, out _, out _, out _), Is.False, $"{i} 文字目");
            }
        }

        private FileStream Lock() => new(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        private GripFlow NewFlow() => SaveSteps.NewFlow(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));

        private static string Golden(int best, int clears, string checksum) =>
            $"{Header}bestTicks={best}\nclears={clears}\nchecksum={checksum}\n";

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
            var body = Header + "bestTicks=3600\nclears=2\n";
            var rest = length - SaveLines.Sign(body + SaveLines.Line("pad", "")).Length;
            return SaveLines.Sign(body + SaveLines.Line("pad", new string('あ', rest)));
        }

        [Test]
        public void RecoveredFileKeepsExtraFieldAndEncoding([Values] bool bom)
        {
            File.WriteAllText(SavePath, SaveSteps.Broken);
            var flow = NewFlow();
            SaveSteps.Choose(flow, SaveSteps.Remake);
            File.WriteAllText(SavePath, Padded(512), new UTF8Encoding(bom));
            var original = File.ReadAllBytes(SavePath);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(original));
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3600L, 2)));
            Assert.That(SaveSteps.Shown(NewFlow()), Is.EqualTo(SaveSteps.Shown(flow)));
            Assert.That(flow.HasUnsaved, Is.False);
        }
    }
}
