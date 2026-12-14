using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class ChartBookTests
    {
        private static readonly int[] _holdPartners = { 1, 0, 3, 2, 5, 4 };

        [Test]
        public void 五種の譜面を読み_対象と合図をサンプルに直す()
        {
            var book = Lab.Book;
            Assert.That(book.Charts.Select(c => c.Kind), Is.EqualTo(new[] { GameKind.Mimic, GameKind.Hold, GameKind.Side, GameKind.Pose, GameKind.Offbeat }));

            var mimic = book.Find(GameKind.Mimic)!;
            Assert.That(mimic.Title, Is.EqualTo("手本"));
            Assert.That(mimic.Bars, Is.EqualTo(6));
            Assert.That(mimic.Targets.Count, Is.EqualTo(6));
            Assert.That(mimic.Targets[0].Sample, Is.EqualTo(32 * 6000));
            Assert.That(mimic.Targets[4].Sample, Is.EqualTo((48 * 6000) + (16 * 4800)));
            Assert.That(mimic.Length, Is.EqualTo((48 * 6000) + (48 * 4800)));
            Assert.That(mimic.Tempo.BpmAt(48), Is.EqualTo(150));

            var hold = book.Find(GameKind.Hold)!;
            Assert.That(hold.Targets.Select(t => t.Kind), Is.EqualTo(new[]
            {
                TargetKind.Tap, TargetKind.Release, TargetKind.Tap, TargetKind.Release, TargetKind.Tap, TargetKind.Release,
            }));
            Assert.That(hold.Targets.Select(t => t.Partner), Is.EqualTo(_holdPartners));

            var side = book.Find(GameKind.Side)!;
            Assert.That(side.Cues.Select(c => c.Kind), Is.EqualTo(new[] { TargetKind.Left, TargetKind.Right, TargetKind.Left, TargetKind.Right }));
            Assert.That(side.Targets.All(t => t.Partner == -1), Is.True);

            var pose = book.Find(GameKind.Pose)!;
            Assert.That(pose.Targets.Select(t => t.Kind), Is.EqualTo(new[] { TargetKind.Up, TargetKind.Down, TargetKind.PoseLeft, TargetKind.PoseRight }));
            Assert.That(pose.BarHasCue(1) && pose.BarHasTarget(2) && !pose.BarHasTarget(1), Is.True);
        }

        [Test]
        public void コメントと空行は読み飛ばす()
        {
            var chart = Lab.Parse("// 先頭\n\n" + Lab.PoseText.Replace("bars 4", "bars 4   // 小節", StringComparison.Ordinal));
            Assert.That(chart.Bars, Is.EqualTo(4));
        }

        [TestCase("tempo 0 96\n", "tempo 0 96\nbogus 1\n", 5, "使えません")]
        [TestCase("tempo 0 96\n", "tempo 0 130\n", 4, "BPM 130")]
        [TestCase("tempo 0 96\n", "tempo 1 96\n", 4, "0 小節目")]
        [TestCase("tempo 0 96\n", "tempo 0 96\ntempo 2 120\ntempo 2 150\n", 6, "昇順")]
        [TestCase("tempo 0 96\n", "tempo 0 96\ntempo 9 120\n", 5, "範囲外")]
        [TestCase("bars 4\n", "bars 3\n", 3, "bars は")]
        [TestCase("bars 4\n", "bars 4\nbars 5\n", 4, "2 回")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...>...\nhit 3 ^...............\n", 7, "最初と最後")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...>..\n", 6, "16 文字")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...x...\n", 6, "「x」")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...>...\nhit 2 ^...............\n", 7, "2 回")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...>...\nhit 9 ^...............\n", 7, "範囲外")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<...v...\n", 6, "前に合図")]
        [TestCase("hit 2 ^...v...<...>...\n", "hit 2 ^...v...<.......\n", 5, "対応する対象")]
        [TestCase("title 型\n", "", 1, "title がありません")]
        public void 誤りは行番号付きで拒否する(string from, string to, int line, string message) =>
            AssertError(Lab.PoseText.Replace(from, to, StringComparison.Ordinal), line, message);

        [Test]
        public void 休止の小節に合図は置けない() =>
            AssertError(Lab.PoseText.Replace("tempo 0 96\n", "tempo 0 96\nrest 1 1\n", StringComparison.Ordinal), 6, "休止");

        [Test]
        public void 休止のはみ出しと重なりを拒否する()
        {
            AssertError(Lab.OffbeatText.Replace("rest 2 1", "rest 5 2", StringComparison.Ordinal), 6, "はみ出し");
            AssertError(Lab.OffbeatText.Replace("rest 2 1\n", "rest 2 1\nrest 2 2\n", StringComparison.Ordinal), 7, "重なって");
        }

        [Test]
        public void 裏拍の対象は拍の裏だけで_合図の行は書けない()
        {
            AssertError(Lab.OffbeatText.Replace("hit 3 ..x...x.........", "hit 3 x.....x.........", StringComparison.Ordinal), 9, "拍の裏");
            AssertError(Lab.OffbeatText.Replace("rest 2 1\n", "rest 2 1\ncue 1 ..x.............\n", StringComparison.Ordinal), 7, "合図の行");
        }

        [Test]
        public void 溜めるの押すと離すは組でなければならない()
        {
            AssertError(Lab.HoldText.Replace("hit 2 ....r...........", "hit 2 ................", StringComparison.Ordinal), 6, "離すがありません");
            AssertError(Lab.HoldText.Replace("hit 1 x.......r...x...", "hit 1 ........r...x...", StringComparison.Ordinal), 6, "押すがありません");
            AssertError(Lab.HoldText.Replace("hit 2 ....r...........", "hit 2 .........r......", StringComparison.Ordinal), 8, "1〜3 拍後");
            AssertError(Lab.HoldText.Replace("hit 1 x.......r...x...", "hit 1 x..r........x...", StringComparison.Ordinal), 6, "1〜3 拍後");
        }

        [Test]
        public void 真似るは1小節か2小節前の合図を受け付ける()
        {
            // 4 小節目の 15 文字目は、2 小節前（2 小節目の 15 文字目）の合図だけで受け付ける。
            var noCue = Lab.MimicText.Replace("hit 4 x.......x.......", "hit 4 x.......x.....x.", StringComparison.Ordinal);
            AssertError(noCue, 9, "前に合図");
            var twoBars = noCue.Replace("end\n", "cue 2 ..............x.\nend\n", StringComparison.Ordinal);
            Assert.That(ChartBook.Parse(twoBars).Errors, Is.Empty, string.Join("\n", ChartBook.Parse(twoBars).Errors));
            var chart = Lab.Parse(twoBars);
            Assert.That(chart.Targets.Count, Is.EqualTo(7));
        }

        [Test]
        public void 種類の重複_end_の欠け_game_の外の行_空の譜面集を拒否する()
        {
            AssertError(Lab.PoseText + Lab.PoseText, 8, "2 回");
            AssertError(Lab.PoseText.Replace("end\n", string.Empty, StringComparison.Ordinal), 1, "end がありません");
            AssertError("title 外\n" + Lab.PoseText, 1, "game の外");
            AssertError("game dance\n", 1, "種類");
            AssertError("// 空\n", 1, "譜面がありません");
            AssertError(Lab.PoseText.Replace("hit 2 ^...v...<...>...\n", string.Empty, StringComparison.Ordinal).Replace("cue 1 ^...v...<...>...\n", string.Empty, StringComparison.Ordinal), 1, "対象がありません");
        }

        [Test]
        public void 誤りは止めずに全て集める()
        {
            var text = Lab.PoseText.Replace("tempo 0 96", "tempo 0 97", StringComparison.Ordinal).Replace("hit 2 ^...v...<...>...", "hit 2 ^...v...<...>..", StringComparison.Ordinal);
            var errors = ChartBook.Parse(text).Errors;
            Assert.That(errors.Select(e => e.Line), Has.Member(4).And.Member(6));
        }

        private static void AssertError(string text, int line, string message)
        {
            var result = ChartBook.Parse(text);
            Assert.That(result.Ok, Is.False, "受け付けてしまった");
            Assert.That(
                result.Errors.Any(e => e.Line == line && e.Message.Contains(message, StringComparison.Ordinal)), Is.True,
                string.Join("\n", result.Errors));
            Assert.Throws<FormatException>(() => result.Require());
        }
    }
}
