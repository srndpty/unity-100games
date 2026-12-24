using System;
using System.IO;
using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性と大きさの上限（T10・F10）。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "two-keys-save.txt");

        /// <summary>設定の既定値を変えても期待値が動かないよう、値を直接書く。</summary>
        private static CoopConfig GoldenConfig => new()
        {
            PuzzleCount = 3,
            TimeLimitTicks = 36000,
            ConfirmWindowTicks = 120,
            DisconnectTicks = 180,
        };

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g097-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        /// <summary>期待する文字列は移行前のコードが書いたもの。一致すれば、移行前でも読める。</summary>
        [TestCase(0, "0E4CFEEF")]
        [TestCase(9, "2C5E774A")]
        [TestCase(1000000, "D8B2F4E4")]
        public void FormatIsUnchangedByTheMigration(int clears, string checksum)
        {
            var golden = $"kind=asymmetric-coop\nversion=1\nfingerprint=3AE52E2A\nclears={clears}\nchecksum={checksum}\n";
            Assert.That(SaveCodec.Encode(GoldenConfig, clears), Is.EqualTo(golden));
            Assert.That(SaveCodec.TryDecode(golden, GoldenConfig, out var read, out var reason), Is.True, reason);
            Assert.That(read, Is.EqualTo(clears));

            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            Assert.That(NewFlow().Clears, Is.EqualTo(clears), "前のファイルを読める");
        }

        /// <summary>書いたファイルが、移行前のコードが同じ回数で書くものとバイト単位で一致する。</summary>
        [Test]
        public void ClearWritesTheSameBytesAsBefore()
        {
            File.WriteAllText(SavePath, SaveCodec.Encode(GoldenConfig, 8));
            SaveSteps.Clear(NewFlow());
            var expected = "kind=asymmetric-coop\nversion=1\nfingerprint=3AE52E2A\nclears=9\nchecksum=2C5E774A\n";
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(expected)));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で最大の大きさにしても読める。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LargestAcceptedTextFitsInTheByteLimit(bool bom)
        {
            var text = Padded(64 * 1024);
            Assert.That(text.Length, Is.EqualTo(64 * 1024));
            Assert.That(SaveCodec.TryDecode(text, GoldenConfig, out var clears, out var reason), Is.True, reason);
            Assert.That(clears, Is.EqualTo(9));
            File.WriteAllText(SavePath, text, new UTF8Encoding(bom));
            Assert.That(new FileInfo(SavePath).Length, Is.LessThanOrEqualTo(SaveCodec.MaxFileBytes));
            Assert.That(new FileInfo(SavePath).Length, Is.GreaterThan(190000));
            Assert.That(NewFlow().Clears, Is.EqualTo(9));
        }

        /// <summary>文字数が 1 つ多ければ、大きさの上限より先にコーデックが拒否する。</summary>
        [Test]
        public void OneUnitOverTheTextLimitIsRejected() =>
            Assert.That(SaveCodec.TryDecode(Padded((64 * 1024) + 1), GoldenConfig, out _, out _), Is.False);

        [TestCase(0, true)]
        [TestCase(1, false)]
        public void FileOverTheByteLimitIsKeptAndReported(int over, bool decoded)
        {
            var bytes = new byte[SaveCodec.MaxFileBytes + over];
            File.WriteAllBytes(SavePath, bytes);
            var flow = NewFlow();
            Assert.That(flow.Notice!.Contains("上限", StringComparison.Ordinal), Is.EqualTo(!decoded), "上限ちょうどまでは中身で判定する");
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(Texts.TitleItems.Length + 1));
            Assert.That(
                flow.CurrentItems[Texts.TitleItems.Length],
                Is.EqualTo(decoded ? SaveSteps.Remake : "記録を読みなおす"), "大きすぎるだけなら、つくりなおせない");
            SaveSteps.Clear(flow);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Notice, Does.Contain("未保存のクリア 1回"));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes), "確かめずに上書きしない");
        }

        /// <summary>
        /// 未保存のクリアがないとき：ロックが外れたら読み直せて、ファイルには書かない。
        /// 今のコーデックが書く形と違うファイル（BOM・追加項目）も、そのまま残る。
        /// </summary>
        [TestCase("通常")]
        [TestCase("BOM")]
        [TestCase("追加項目")]
        public void LockedFileIsReadFromTheTitleWithoutAnyClear(string kind)
        {
            var text = kind == "追加項目" ? Padded(1000) : SaveCodec.Encode(GoldenConfig, 9);
            File.WriteAllText(SavePath, text, new UTF8Encoding(kind == "BOM"));
            var before = File.ReadAllBytes(SavePath);
            var written = Encoding.UTF8.GetBytes(SaveCodec.Encode(GoldenConfig, 9));
            Assert.That(before, kind == "通常" ? Is.EqualTo(written) : Is.Not.EqualTo(written), "書き直せば変わる");
            var calls = new ProbeStore(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            CoopFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = SaveSteps.NewFlow(calls);
                SaveSteps.Choose(flow, "記録を読みなおす");
                Assert.That(flow.Clears, Is.Zero);
                Assert.That(flow.CurrentItems, Has.Member("記録を読みなおす"));
            }

            SaveSteps.Choose(flow, "記録を読みなおす");
            Assert.That(flow.Clears, Is.EqualTo(9));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
            calls.AssertOnlyRead();
        }

        /// <summary>失敗の注入ではなく、実ファイルを他が開いているとき。</summary>
        [Test]
        public void LockedFileIsMergedAfterTheLockIsReleased()
        {
            File.WriteAllText(SavePath, SaveCodec.Encode(GoldenConfig, 9));
            var before = File.ReadAllBytes(SavePath);
            CoopFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow();
                Assert.That(flow.Notice, Does.Contain("成績を読み込めませんでした"));
                SaveSteps.Clear(flow);
                SaveSteps.Choose(flow, SaveSteps.Retry);
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(NewFlow().Clears, Is.EqualTo(10));
        }

        private CoopFlow NewFlow() => SaveSteps.NewFlow(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));

        /// <summary>全体が指定の文字数になるまで、余分な項目を足した正しいデータ。</summary>
        private static string Padded(int length)
        {
            var body = SaveLines.Header(SaveCodec.Kind, SaveCodec.Version, SaveCodec.Fingerprint(GoldenConfig)) +
                SaveLines.Line("clears", "9");
            var rest = length - SaveLines.Sign(body + SaveLines.Line("pad", "")).Length;
            return SaveLines.Sign(body + SaveLines.Line("pad", new string('あ', rest)));
        }
    }
}
