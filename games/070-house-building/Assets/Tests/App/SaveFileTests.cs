using System;
using System.Globalization;
using System.IO;
using System.Text;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存形式の互換性と大きさの上限（F10）。実ファイルは専用の一時フォルダだけに置く。</summary>
    public sealed class SaveFileTests
    {
        private const string GoldenHead = "kind=house\nversion=1\nfingerprint=961F05C0\nbrief=1\n";

        /// <summary>移行前のコードが <see cref="GoldenConfig"/> で書いたセーブ。</summary>
        private static readonly string _goldenHouse = GoldenHead + "spent=1032\nnext=4\n" +
            "floor=" + Zeros(34) + "31111" + Zeros(11) + "11111" + Zeros(11) + "11122" + Zeros(11) + "11122" + Zeros(105) + "\n" +
            "edges=" + Zeros(34) + "11211" + Zeros(205) + "1" + Zeros(16) + "3" + Zeros(16) + "1" + Zeros(16) + "1" + Zeros(116) + "\n" +
            "pieces=2\npiece.0=2,1,5,4,1\npiece.1=3,0,3,4,2\nchecksum=7C386A9F\n";

        private static readonly string _goldenEmpty = GoldenHead + "spent=0\nnext=1\nfloor=" + Zeros(192) + "\nedges=" + Zeros(412) + "\npieces=0\nchecksum=BE38BDC7\n";

        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "house.sav");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g070-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        // ---- 互換性 ----

        [TestCase(true)]
        [TestCase(false)]
        public void FormatIsUnchangedByTheMigration(bool empty)
        {
            var golden = empty ? _goldenEmpty : _goldenHouse;
            var expected = GoldenBuilder(empty);
            Assert.That(HouseSaveCodec.Encode(expected), Is.EqualTo(golden), "書く内容が移行前と同じ（移行前のコードでも読める）");

            File.WriteAllBytes(SavePath, Encoding.UTF8.GetBytes(golden));
            var flow = new BuildFlow(GoldenConfig(), NewStore());
            Pick(flow, BuildFlow.TitleContinue);
            AssertSameHouse(flow.Builder!, expected);
            Save(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Encoding.UTF8.GetBytes(golden)), "保存し直しても 1 バイトも変わらない");
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
        }

        [TestCase("BOM")]
        [TestCase("CRLF")]
        [TestCase("UTF-16")]
        public void OtherEncodingsThatWereReadableStillAre(string kind)
        {
            var text = HouseA();
            if (kind == "CRLF") { text = text.Replace("\n", "\r\n", StringComparison.Ordinal); }
            File.WriteAllText(SavePath, text, kind == "UTF-16" ? Encoding.Unicode : new UTF8Encoding(kind == "BOM"));
            var before = File.ReadAllBytes(SavePath);
            var flow = NewFlow(NewStore());
            Pick(flow, BuildFlow.TitleContinue);
            AssertSameHouse(flow.Builder!, Read(HouseA()));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before), "読むだけでは書き直さない");
        }

        // ---- 大きさの上限 ----

        /// <summary>全マスに床と 1 マスの家具、桁の最も多い番号・種類・額。設定の検証を通る範囲で、これより長いセーブは作れない。</summary>
        [Test]
        public void LargestLegalHouseIsSavedAndReadBack()
        {
            var largest = LargestHouse();
            var text = HouseSaveCodec.Encode(largest);
            Assert.That((long)text.Length, Is.EqualTo(LongestText()), "数え上げた最大と同じ長さ");
            Assert.That(text.Length, Is.EqualTo(5712), "HouseSaveCodec.MaxFileBytes の説明の値");
            Assert.That(Encoding.UTF8.GetByteCount(text), Is.EqualTo(text.Length), "ASCII だけ");

            Assert.That(NewStore().TryWrite(text, out var failure), Is.True, failure);
            Assert.That(NewStore().TryRead(out var read, out failure), Is.EqualTo(SaveReadStatus.Loaded), failure);
            Assert.That(HouseSaveCodec.TryDecode(largest.Rules, read, out var loaded, out var error), Is.True, error?.Message);
            AssertSameHouse(loaded!, largest);

            // コーデックは項目を足せないので、読めるファイルの大きさにも上限がある（全ての改行を CRLF、文字を UTF-32 にしても）
            var lines = text.Split('\n').LongLength - 1;
            var acceptable = ((LongestText() + lines) * 4) + 4;
            Assert.That(acceptable, Is.LessThan(24 * 1024));
            Assert.That(acceptable, Is.LessThan(HouseSaveCodec.MaxFileBytes / 2));
            File.WriteAllText(SavePath, text.Replace("\n", "\r\n", StringComparison.Ordinal), Encoding.UTF32);
            Assert.That(new FileInfo(SavePath).Length, Is.EqualTo(acceptable));
            Assert.That(NewStore().TryRead(out read, out failure), Is.EqualTo(SaveReadStatus.Loaded), failure);
            Assert.That(HouseSaveCodec.TryDecode(largest.Rules, read, out _, out error), Is.True, error?.Message);
        }

        [Test]
        public void ExtraItemsWereNeverAccepted()
        {
            var body = HouseA();
            body = body.Substring(0, body.LastIndexOf("checksum=", StringComparison.Ordinal));
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, SaveLines.Sign(body + "pad=0\n"), out _, out var error), Is.False);
            Assert.That(error!.Message.Contains("項目の数", StringComparison.Ordinal), Is.True);
        }

        /// <summary>上限ちょうどは中身で判定し（壊れている）、1 バイト超えは読まずに守る（読めない）。どちらも「無い」にしない。</summary>
        [TestCase(0, ExistingSave.Rejected)]
        [TestCase(1, ExistingSave.Unreadable)]
        public void FileOverTheLimitIsProtected(int over, ExistingSave expected)
        {
            var bytes = new byte[HouseSaveCodec.MaxFileBytes + over];
            File.WriteAllBytes(SavePath, bytes);
            var flow = NewFlow(NewStore());
            Assert.That(flow.Existing, Is.EqualTo(expected));
            Assert.That(flow.Notice.Contains("上限", StringComparison.Ordinal), Is.EqualTo(over > 0));
            StartNew(flow);
            Build(flow, 0);
            Save(flow);
            Assert.That(flow.Screen, Is.EqualTo(over > 0 ? FlowScreen.Paused : FlowScreen.OverwriteConfirm));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
        }

        // ---- 実ファイルの失敗 ----

        [Test]
        public void LockedFileIsKeptAndAskedAboutAfterTheLock()
        {
            File.WriteAllText(SavePath, HouseA(), new UTF8Encoding(true));
            var before = File.ReadAllBytes(SavePath);
            BuildFlow flow;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                flow = NewFlow(NewStore());
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Unreadable));
                StartNew(flow);
                Build(flow, 0);
                Save(flow);
                Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, true)));
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Save(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            No(flow);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Save(flow);
            Yes(flow);
            var again = NewFlow(NewStore());
            Pick(again, BuildFlow.TitleContinue);
            AssertSameHouse(again.Builder!, flow.Builder!);
        }

        /// <summary>読めたが書けないファイル。元のファイルも今の家も残る。置き換えを妨げられるのは Windows だけなので、どの OS でも失敗する場面も置く。</summary>
        [TestCase("ファイルを置き換えられない")]
        [TestCase("フォルダが使えない")]
        public void FailedWriteKeepsTheFileAndTheHouse(string failure)
        {
            var locked = failure == "ファイルを置き換えられない";
            if (locked && Environment.OSVersion.Platform != PlatformID.Win32NT) { Assert.Ignore("開いているファイルも置き換えられる OS"); }
            File.WriteAllText(SavePath, HouseA());
            var before = File.ReadAllBytes(SavePath);
            var flow = NewFlow(NewStore());
            Pick(flow, BuildFlow.TitleContinue);
            Build(flow, 11);
            var house = HouseSaveCodec.Encode(flow.Builder!);
            using (locked ? (IDisposable)new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.Read) : BlockFolder())
            {
                Pause(flow, BuildFlow.PauseSaveAndTitle);
                Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, true)));
                Assert.That(HouseSaveCodec.Encode(flow.Builder!), Is.EqualTo(house));
            }

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1));
            Pause(flow, BuildFlow.PauseSaveAndTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(house));
        }

        /// <summary>保存先のフォルダを別名へ退かし、同じ名前のファイルを置く（破棄すると元に戻す）。</summary>
        private Restore BlockFolder()
        {
            var moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            File.WriteAllText(_folder, "");
            return new Restore(() =>
            {
                File.Delete(_folder);
                Directory.Move(moved, _folder);
            });
        }

        private sealed class Restore : IDisposable
        {
            private readonly Action _action;

            public Restore(Action action) => _action = action;

            public void Dispose() => _action();
        }

        private FileSaveStore NewStore() => new(SavePath, HouseSaveCodec.MaxFileBytes);

        private static string Zeros(int count) => new('0', count);

        /// <summary>設定の既定値を変えても期待値が動かないよう、値を直接書く。</summary>
        private static HouseConfig GoldenConfig() => new()
        {
            FloorPrices = new[] { 10, 15, 12 },
            WallPrice = 20,
            DoorPrice = 100,
            WindowPrice = 80,
            HistoryLimit = 200,
            Furniture = new[]
            {
                new FurnitureSpec { Name = "ベッド", Width = 1, Depth = 2, Price = 300, Tag = FurnitureTag.Bed, Sleeps = 1 },
                new FurnitureSpec { Name = "机", Width = 2, Depth = 1, Price = 150 },
            },
            Briefs = new[]
            {
                new BriefSpec { Name = "小屋", Budget = 5000, Requirements = new[] { new RequirementSpec { Kind = RequirementKind.Enclosed } } },
                new BriefSpec { Name = "離れ", Budget = 9000, Requirements = new[] { new RequirementSpec { Kind = RequirementKind.Sleeps, Count = 2 } } },
            },
        };

        private static Builder GoldenBuilder(bool empty)
        {
            var b = new Builder(HouseRules.Create(GoldenConfig()), 1);
            if (empty) { return b; }
            Apply(b, Command.PaintFloor(new Vec2i(2, 2), new Vec2i(6, 5), FloorKind.Wood));
            Apply(b, Command.PaintFloor(new Vec2i(5, 4), new Vec2i(6, 5), FloorKind.Tile));
            Apply(b, Command.PaintFloor(new Vec2i(2, 2), new Vec2i(2, 2), FloorKind.Tatami));
            Apply(b, Command.BuildWalls(new Vec2i(2, 2), new Vec2i(7, 2)));
            Apply(b, Command.BuildWalls(new Vec2i(2, 2), new Vec2i(2, 6)));
            Apply(b, Command.PlaceDoor(Edge.Horizontal(4, 2)));
            Apply(b, Command.PlaceWindow(Edge.Vertical(2, 3)));
            Apply(b, Command.PlaceFurniture(1, new Vec2i(3, 3), 0));
            Apply(b, Command.PlaceFurniture(1, new Vec2i(5, 4), 1));
            Apply(b, Command.RemoveFurniture(1));
            Apply(b, Command.PlaceFurniture(0, new Vec2i(3, 4), 2));
            return b;
        }

        /// <summary>設定の検証とコーデックの範囲から数え上げた、最も長いセーブの文字数（番号はどれも違うので、7 桁の番号は 1 つだけ）。</summary>
        private static long LongestText()
        {
            static long Digits(long v) => v.ToString(CultureInfo.InvariantCulture).Length;
            static long Line(string key, long value) => key.Length + 1 + value + 1;
            long total = Line("kind", HouseSaveCodec.Kind.Length) + Line("version", Digits(HouseSaveCodec.Version)) + Line("fingerprint", 8);
            total += Line("brief", Digits(HouseConfig.MaxBriefs - 1)) + Line("spent", Digits(HouseConfig.MaxBudget)) + Line("next", Digits(House.MaxPieceId + 1L));
            total += Line("floor", Lot.CellCount) + Line("edges", Lot.EdgeCount) + Line("pieces", Digits(Lot.CellCount)) + Line("checksum", 8);
            for (var i = 0; i < Lot.CellCount; i++)
            {
                var cell = Lot.CellAt(i);
                total += Line("piece." + i.ToString(CultureInfo.InvariantCulture),
                    Digits(House.MaxPieceId - i) + Digits(HouseConfig.MaxFurnitureKinds - 1) + Digits(cell.X) + Digits(cell.Y) + 1 + 4);
            }

            return total;
        }

        private static Builder LargestHouse()
        {
            // 床と家具で 192 × 52,083 円、残りの 64 円を 1 円の壁で払い、8 桁の予算をちょうど使い切る
            const int perCell = HouseConfig.MaxBudget / 192;
            var config = GoldenConfig();
            config.FloorPrices = new[] { 1, 1, 1 };
            config.WallPrice = 1;
            config.Furniture = new FurnitureSpec[HouseConfig.MaxFurnitureKinds];
            for (var i = 0; i < config.Furniture.Length; i++) { config.Furniture[i] = new FurnitureSpec { Name = "家具 " + i, Price = perCell - 1 }; }
            config.Briefs = new BriefSpec[HouseConfig.MaxBriefs];
            for (var i = 0; i < config.Briefs.Length; i++)
            {
                config.Briefs[i] = new BriefSpec { Name = "依頼 " + i, Budget = HouseConfig.MaxBudget, Requirements = new[] { new RequirementSpec { Kind = RequirementKind.Enclosed } } };
            }

            var b = new Builder(HouseRules.Create(config), HouseConfig.MaxBriefs - 1);
            Apply(b, Command.PaintFloor(new Vec2i(0, 0), new Vec2i(Lot.Width - 1, Lot.Height - 1), FloorKind.Tatami));
            for (var y = 0; y < 4; y++) { Apply(b, Command.BuildWalls(new Vec2i(0, y), new Vec2i(Lot.Width, y))); }
            for (var i = 0; i < Lot.CellCount; i++)
            {
                Apply(b, Command.PlaceFurnitureAs(House.MaxPieceId - Lot.CellCount + 1 + i, HouseConfig.MaxFurnitureKinds - 1, Lot.CellAt(i), 3));
            }

            Assert.That((b.Spent, b.House.Pieces.Count, b.House.NextId), Is.EqualTo(((long)HouseConfig.MaxBudget, Lot.CellCount, House.MaxPieceId + 1)));
            return b;
        }

        private static void Apply(Builder b, Command c) => Assert.That(b.Apply(c), Is.EqualTo(Refusal.None), c.ToString());
    }
}
