using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性と大きさの上限（F10）。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        // 移行前のコードで書いたセーブ（新規・飛行中・全達成）
        private const string GoldenNew =
            "kind=orbital-mechanics\nversion=3\nfingerprint=BC48CF46\nflightTicks=0\n" +
            "mission=0\nx=0\ny=105906176\nvx=0\n" +
            "vy=0\nheading=16384\nfuel=94371840\ntick=0\n" +
            "shipHash=0AEA8C66\nchecksum=7C203CAD\n";

        private const string GoldenFlying =
            "kind=orbital-mechanics\nversion=3\nfingerprint=BC48CF46\nflightTicks=333\n" +
            "mission=1\nm0_x=115572391\nm0_y=103195256\nm0_vx=17062676\n" +
            "m0_vy=-20441316\nm0_heading=0\nm0_fuel=1000\nm0_tick=302\n" +
            "m0_shipHash=02492356\nx=0\ny=106523376\nvx=0\n" +
            "vy=2399708\nheading=16384\nfuel=86787163\ntick=31\n" +
            "shipHash=6662799E\nchecksum=BD16AAD3\n";

        private const string GoldenCleared =
            "kind=orbital-mechanics\nversion=3\nfingerprint=BC48CF46\nflightTicks=906\n" +
            "mission=2\nm0_x=115572391\nm0_y=103195256\nm0_vx=17062676\n" +
            "m0_vy=-20441316\nm0_heading=0\nm0_fuel=1000\nm0_tick=302\n" +
            "m0_shipHash=02492356\nm1_x=135700362\nm1_y=105804104\nm1_vx=21310843\n" +
            "m1_vy=-18630544\nm1_heading=0\nm1_fuel=1000\nm1_tick=302\n" +
            "m1_shipHash=B9E83D64\nm2_x=110222083\nm2_y=178415495\nm2_vx=19747282\n" +
            "m2_vy=-12199330\nm2_heading=0\nm2_fuel=1000\nm2_tick=302\n" +
            "m2_shipHash=A3846CED\nx=110222083\ny=178415495\nvx=19747282\n" +
            "vy=-12199330\nheading=0\nfuel=1000\ntick=302\n" +
            "shipHash=A3846CED\nchecksum=8CDA3AEC\n";

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "orbital-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g095-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        // ---- 互換性 ----

        [TestCase(GoldenNew, 0)]
        [TestCase(GoldenFlying, 1)]
        [TestCase(GoldenCleared, 3)]
        public void SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged(string golden, int cleared)
        {
            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = Restart(NewStore());
            for (var i = 0; i < flow.MissionCount; i++)
            {
                Assert.That(flow.RecordAt(i) != null, Is.EqualTo(i < cleared));
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(golden)), "読むだけでは書き直さない");
            var config = new OrbitConfig();
            Assert.That(SaveCodec.TryDecode(golden, config, out var records, out var mission, out var ship, out var ticks, out var reason), Is.True, reason);
            Assert.That(SaveCodec.Encode(config, records!, mission, ship!, ticks), Is.EqualTo(golden), "書く内容が移行前と同じ");
            if (golden != GoldenFlying)
            {
                // 飛行中のセーブは、続けた Tick に 1 歩進むので比べない
                Assert.That(flow.SaveNow(), Is.True);
                Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(golden)));
            }
        }

        [TestCase("BOM")]
        [TestCase("CRLF")]
        [TestCase("UTF-16")]
        [TestCase("UTF-32")]
        [TestCase("余分な項目")]
        public void OtherFormsThatWereReadableStillAre(string kind)
        {
            var text = GoldenCleared;
            if (kind == "CRLF")
            {
                text = text.Replace("\n", "\r\n", StringComparison.Ordinal);
            }
            else if (kind == "余分な項目")
            {
                text = Padded(text, 1000);
            }

            Encoding encoding = kind switch
            {
                "UTF-16" => Encoding.Unicode,
                "UTF-32" => Encoding.UTF32,
                _ => new UTF8Encoding(kind == "BOM"),
            };
            File.WriteAllText(SavePath, text, encoding);
            AssertSameWorld(Restart(NewStore()), Restart(new MemorySaveStore { Content = GoldenCleared }));
        }

        // ---- 大きさの上限 ----

        /// <summary>桁の多い全達成のセーブを実際に作って往復する。どの項目も最大の桁にした長さより短い。</summary>
        [Test]
        public void LargeLegalSaveRoundTrips()
        {
            var config = new OrbitConfig { PlanetRadius = 1000, Mu = 10000000, FuelDeltaV = 10000 };
            Spacecraft Orbit(double periapsis, double apoapsis, long tick)
            {
                // 近点の反対側（遠点）を左下に置いて、座標と速度の符号も含めて長くする
                var a = (periapsis + apoapsis) / 2;
                var speed = Math.Sqrt(config.Mu * ((2 / apoapsis) - (1 / a)));
                var d = Math.Sqrt(0.5);
                return Spacecraft.Restore(
                    config, (long)(-apoapsis * d * Spacecraft.Scale), (long)(-apoapsis * d * Spacecraft.Scale),
                    (long)(speed * d * Spacecraft.Scale), (long)(-speed * d * Spacecraft.Scale), 65535, 10000L * Spacecraft.Scale, tick);
            }

            var records = new Spacecraft?[] { Orbit(1050, 1080, 700000000), Orbit(1500, 999000, 700000000), Orbit(1100, 1150, 700000000) };
            for (var i = 0; i < records.Length; i++)
            {
                Assert.That(Missions.Satisfied(i, records[i]!.Elements()), Is.True, $"ミッション {i + 1}");
            }

            var text = SaveCodec.Encode(config, records, 2, records[2]!, int.MaxValue);
            Assert.That(text.Length, Is.LessThanOrEqualTo(LongestText()));
            Assert.That(LongestText(), Is.LessThan(1200), "SaveCodec.MaxFileBytes の説明の値");
            Assert.That(Encoding.UTF8.GetByteCount(text), Is.EqualTo(text.Length), "ASCII だけ");
            Assert.That(NewStore().TryWrite(text, out var failure), Is.True, failure);
            var flow = new OrbitFlow(config, new FlowSettings(), NewStore());
            flow.Start(0);
            Assert.That(flow.HasSave, Is.True, flow.Notice);
            Pick(flow, Texts.Continue);
            for (var i = 0; i < records.Length; i++)
            {
                Assert.That(flow.RecordAt(i)!.SameState(records[i]!), Is.True);
            }

            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(text));
        }

        /// <summary>コーデックが受け付ける最大の文字数を、1 文字 3 バイトと BOM で書いても読める。</summary>
        [Test]
        public void LongestTextTheCodecAcceptsStillFits()
        {
            const int limit = 64 * 1024;
            var text = Padded(GoldenCleared, limit - GoldenCleared.Length);
            Assert.That(text.Length, Is.EqualTo(limit));
            Assert.That(SaveCodec.TryDecode(text, new OrbitConfig(), out _, out _, out _, out _, out var reason), Is.True, reason);
            Assert.That(SaveCodec.TryDecode(Padded(text, 0) + "\n", new OrbitConfig(), out _, out _, out _, out _, out _), Is.False);
            File.WriteAllText(SavePath, text, new UTF8Encoding(true));
            Assert.That(new FileInfo(SavePath).Length, Is.LessThanOrEqualTo(SaveCodec.MaxFileBytes));
            Assert.That(SaveCodec.MaxFileBytes, Is.EqualTo((3L * limit) + 3));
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
            Assert.That(flow.Notice!.Contains("上限", StringComparison.Ordinal), Is.EqualTo(over > 0), flow.Notice);
            StartNew(flow);
            AchieveAndNext(flow);
            Assert.That(flow.UnsavedRecords, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        // ---- 実ファイルの失敗 ----

        [Test]
        public void LockedFileIsKeptThroughAutosaves()
        {
            File.WriteAllText(SavePath, GoldenCleared, new UTF8Encoding(true));
            var before = File.ReadAllBytes(SavePath);
            OrbitFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
                StartNew(flow);
                AchieveAndNext(flow);
            }

            AchieveAndNext(flow);
            Assert.That((flow.FoundSave, flow.UnsavedRecords), Is.EqualTo((true, 2)));
            Pause(flow, PauseSave);
            No(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Pause(flow, PauseSave);
            Yes(flow);
            AssertSameWorld(Restart(NewStore()), flow);
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>保存先のフォルダが使えない（どの OS でも失敗する）。戻れば、その間の達成もまとめて書ける。</summary>
        [Test]
        public void ProgressSurvivesAnUnusableFolder()
        {
            File.WriteAllText(SavePath, GoldenNew);
            var flow = Restart(NewStore());
            var moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            File.WriteAllText(_folder, "");
            try
            {
                AchieveAndNext(flow);
                AchieveAndNext(flow);
                Assert.That((flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((true, 2)));
            }
            finally
            {
                File.Delete(_folder);
                Directory.Move(moved, _folder);
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(GoldenNew));
            Pause(flow, PauseSave);
            AssertSameWorld(Restart(NewStore()), flow);
        }

        private FileSaveStore NewStore() => new(SavePath, SaveCodec.MaxFileBytes);

        /// <summary>コーデックが読み飛ばす項目を足して、ちょうど <paramref name="extra"/> 文字だけ長くする。</summary>
        private static string Padded(string text, int extra)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            return extra == 0 ? text : SaveLines.Sign(body + "pad=" + new string('あ', extra - 5) + "\n");
        }

        /// <summary>設定と復元の検証の範囲から数えた、どの項目も最大の桁のときの文字数。</summary>
        private static long LongestText()
        {
            static long Digits(long v) => v.ToString(CultureInfo.InvariantCulture).Length;
            static long Line(string key, long value) => key.Length + 1 + value + 1;
            var position = 1 + Digits((long)Spacecraft.MaxRadius * Spacecraft.Scale);
            var speed = 1 + Digits((long)Spacecraft.MaxSpeed * Spacecraft.Scale);
            var ship = new List<(string Key, long Value)>
            {
                ("x", position), ("y", position), ("vx", speed), ("vy", speed), ("heading", 5),
                ("fuel", Digits(10000L * Spacecraft.Scale)), ("tick", Digits(int.MaxValue)), ("shipHash", 8),
            };
            var total = Line("kind", SaveCodec.Kind.Length) + Line("version", 1) + Line("fingerprint", 8) +
                Line("flightTicks", Digits(int.MaxValue)) + Line("mission", 1) + Line("checksum", 8);
            foreach (var (key, value) in ship)
            {
                total += Line(key, value) + (Missions.Count * Line("m0_" + key, value));
            }

            return total;
        }
    }
}
