using System;
using System.IO;
using System.Linq;
using System.Text;
using Game.Core.Play;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>専用の一時フォルダの実ファイルで確かめる：移す前との互換・文字コード・改行・サイズの上限・ロック。</summary>
    public sealed class SaveFileTests
    {
        /// <summary>移す前のコードが書いた 3 日目の朝（シード 7・成り行き・遊んだ時間 61.5 秒）。</summary>
        private const string BeforeMigration =
            "kind=summer\nversion=2\nfingerprint=0D305AD7\nseed=7\n" +
            "day=3\nplayms=61500\nstat.study=14\nstat.body=10\n" +
            "stat.sense=10\nstat.fatigue=0\nstat.money=200\nstat.sumi=0\n" +
            "stat.shiori=0\nflag.met_sumi=0\nflag.met_shiori=0\nflag.rooftop=0\n" +
            "flag.reading_club=0\nflag.rain_shiori=0\nflag.festival_sumi=0\nflag.festival_shiori=0\n" +
            "done.e_open=1\ndone.e_sumi_first=0\ndone.e_sumi_talk=0\ndone.e_sumi_telescope=0\n" +
            "done.e_sumi_roof=0\ndone.e_sumi_future=0\ndone.e_shiori_first=0\ndone.e_shiori_talk=0\n" +
            "done.e_reading=0\ndone.e_shiori_rain=0\ndone.e_shiori_letter=0\ndone.e_festival_poster=0\n" +
            "done.e_festival_sumi=0\ndone.e_festival_shiori=0\ndone.e_festival_alone=0\ndone.e_tired=0\n" +
            "done.e_study_good=0\ndone.e_create_good=0\ndone.e_exercise_rain=0\ndone.e_work_bonus=0\n" +
            "done.e_meteor=0\nlog.count=4\nlog.0=1:action:study:2\nlog.1=1:event:e_study_good:0\n" +
            "log.2=1:event:e_open:0\nlog.3=2:action:rest:1\nchecksum=6B7E71E8\n";

        private string _dir = "";

        private string SavePath => Path.Combine(_dir, "meteor_summer_save.txt");

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "meteor_app_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private FileSaveStore Store() => new(SavePath, SummerFlow.MaxSaveFileBytes);

        private SummerFlow Open() => SaveSteps.Open(Store());

        [Test]
        public void SaveWrittenBeforeMigration_IsContinued_AndTheSameTextIsWritten()
        {
            File.WriteAllText(SavePath, BeforeMigration);
            var f = Open();
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Detail, Is.EqualTo("3 日目の朝から"));
            SaveSteps.Continue(f);
            Assert.That((f.Day, f.PlaySeconds, f.Summer!.Seed), Is.EqualTo((3, 61.5, 7)));
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(BeforeMigration), "読むだけでは変えない");
            Assert.That(SaveSteps.Morning(3, 7, 61500), Is.EqualTo(BeforeMigration), "書く文字列も同じ");
            var expected = f.Summer.Hash();
            SaveSteps.NextMorning(f);
            SaveSteps.Leave(f);
            var again = Open();
            SaveSteps.Continue(again);
            Assert.That(again.Day, Is.EqualTo(4));
            Assert.That(again.SummerHash, Is.Not.EqualTo(expected));
            Assert.That(File.ReadAllBytes(SavePath)[0], Is.EqualTo((byte)'k'), "BOM を付けない");
        }

        /// <summary>
        /// 各 ED の直前の朝と、遊んだ時間の両端。末尾のチェックサムが本文全体を代表する（値は移す前のコードで作った）。
        /// </summary>
        [TestCase(PilotPolicy.Sumi, 0, "sumi", "10E4057C")]
        [TestCase(PilotPolicy.Sumi, SummerSaveCodec.MaxPlayMilliseconds, "sumi", "90ECBDDA")]
        [TestCase(PilotPolicy.Shiori, 0, "shiori", "FDE9C286")]
        [TestCase(PilotPolicy.Shiori, SummerSaveCodec.MaxPlayMilliseconds, "shiori", "D74CC9C0")]
        [TestCase(PilotPolicy.Drift, 0, "summer", "784A2CAC")]
        [TestCase(PilotPolicy.Drift, SummerSaveCodec.MaxPlayMilliseconds, "summer", "17072C8A")]
        public void LastMorningOfEachEnding_IsTheSameText_AndReachesTheEnding(PilotPolicy policy, int playMs, string ending, string checksum)
        {
            var last = SaveSteps.At(AppLab.Book.Days, int.MaxValue, policy);
            var text = SummerSaveCodec.Encode(AppLab.Book, last.Snapshot(), playMs);
            Assert.That(text, Does.EndWith("\nchecksum=" + checksum + "\n"));
            File.WriteAllText(SavePath, text);
            var f = Open();
            SaveSteps.Continue(f);
            Assert.That((f.SummerHash, f.PlaySeconds), Is.EqualTo((last.Hash(), playMs / 1000.0)));
            var pilot = new Autopilot(AppLab.Book, policy, int.MaxValue);
            for (int i = 0; i < 500 && f.View != PlayView.Ending; i++)
            {
                pilot.Drive(f);
                f.StepTicks(1);
            }

            Assert.That(AppLab.Book.Endings[f.EndingIndex].Id, Is.EqualTo(ending));
            Assert.That(File.Exists(SavePath), Is.True, "ED の途中では残す");
            SaveSteps.Finish(f);
            Assert.That(Directory.GetFiles(_dir), Is.Empty);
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

        [Test]
        public void EveryAcceptedEncodingIsRead_AndNotRewritten(
            [Values("UTF-8", "UTF-8 BOM", "UTF-16", "UTF-32")] string encoding, [Values("\n", "\r\n")] string newline)
        {
            var text = SaveSteps.Morning(AppLab.Book.Days, 7, SummerSaveCodec.MaxPlayMilliseconds);
            var bytes = Bytes(text.Replace("\n", newline, StringComparison.Ordinal), encoding);
            File.WriteAllBytes(SavePath, bytes);
            var f = Open();
            SaveSteps.Continue(f);
            Assert.That((f.Screen, f.Day), Is.EqualTo((FlowScreen.Playing, AppLab.Book.Days)));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        /// <summary>
        /// 復号は、数の書き方を 1 通りに限り、キーの過不足も拒否するので、読める最大は書ける最大と同じ長さになる。
        /// 台本の全ての ID・値の最大の桁数・記録の上限から見積もった長さを、最も大きい書き方（UTF-32・CRLF・BOM）にしても上限に収まる。
        /// </summary>
        [Test]
        public void LimitHoldsTheLargestPossibleSave_InTheLargestEncoding()
        {
            var b = AppLab.Book;
            const int Number = 11;
            var chars = "kind=summer\nversion=2\nfingerprint=00000000\nchecksum=00000000\n".Length;
            var lines = 4;
            void Line(int keyAndValue)
            {
                chars += keyAndValue + 2;
                lines++;
            }

            foreach (var key in new[] { "seed", "day", "playms", "log.count" }) { Line(key.Length + Number); }
            foreach (var st in b.Stats) { Line("stat.".Length + st.Id.Length + Number); }
            foreach (var flag in b.Flags) { Line("flag.".Length + flag.Length + 1); }
            foreach (var e in b.Events) { Line("done.".Length + e.Id.Length + 1); }
            var id = Math.Max(b.Events.Max(e => e.Id.Length), b.Actions.Max(a => a.Id.Length));
            for (int i = 0; i < b.Days * 5; i++) { Line("log.000".Length + "30:choice:".Length + id + 1 + Number); }
            var bytes = 4 + (4 * (chars + lines));
            TestContext.WriteLine($"{chars} 文字・{bytes} バイト");
            Assert.That(bytes, Is.LessThan(SummerFlow.MaxSaveFileBytes));
        }

        /// <summary>上限ちょうどまでは読んで中身で判断し、1 バイトでも超えたら「読めない」として守る。どちらも勝手に消さない・書かない。</summary>
        [Test]
        public void TooLargeFile_IsNeitherReadNorOverwritten([Values(0, 1)] int over)
        {
            var bytes = Enumerable.Repeat((byte)'x', SummerFlow.MaxSaveFileBytes + over).ToArray();
            File.WriteAllBytes(SavePath, bytes);
            var f = Open();
            var detail = f.TitleItems[SummerFlow.TitleContinue].Detail;
            Assert.That(detail.Contains("上限", StringComparison.Ordinal), Is.EqualTo(over == 1), detail);
            SaveSteps.New(f);
            Assert.That(f.OverwriteItems[SaveSteps.Yes].Label, Is.EqualTo(over == 1 ? "もう一度読む" : "上書きしてはじめる"));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(new FileInfo(SavePath).Length == bytes.Length, Is.EqualTo(over == 1));
        }

        [Test]
        public void LockedFile_IsKept_AndContinuedWhenReleased()
        {
            var old = SaveSteps.Morning(4, 7);
            File.WriteAllText(SavePath, old);
            SummerFlow f;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f = Open();
                SaveSteps.New(f);
                AppLab.ClickNow(f, SaveSteps.Yes);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(old));
            SaveSteps.New(f);
            Assert.That(f.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue));
            SaveSteps.WaitGuard(f);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((f.Day, Directory.GetFiles(_dir).Length), Is.EqualTo((4, 1)));
        }

        /// <summary>読めるが置き換えられない・消せない間：確かめても始めず、遊んでいれば続き、終わった夏休みは次に消す。</summary>
        [Test]
        public void ReadableButUnreplaceableFile_IsReported_AndRetried()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) { Assert.Ignore("開いているファイルも置き換えられる OS"); }
            File.WriteAllText(SavePath, SaveSteps.Broken);
            var f = Open();
            SaveSteps.New(f);
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                AppLab.ClickNow(f, SaveSteps.Yes);
                Assert.That((f.Screen, Directory.GetFiles(_dir).Length), Is.EqualTo((FlowScreen.Title, 1)));
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(SaveSteps.Broken));
            SaveSteps.New(f);
            AppLab.ClickNow(f, SaveSteps.Yes);
            var first = File.ReadAllText(SavePath);
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                SaveSteps.NextMorning(f);
                Assert.That(f.SaveProblem, Is.Not.Empty);
                SaveSteps.Finish(f);
                AppLab.Tap(f, InputButton.Confirm);
                Assert.That(SaveSteps.CanContinue(f), Is.False);
                Assert.That(Directory.GetFiles(_dir).Length, Is.EqualTo(1), "失敗した一時ファイルを残さない");
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(first));
            SaveSteps.HowToAndBack(f);
            Assert.That(Directory.GetFiles(_dir), Is.Empty);
        }
    }
}
