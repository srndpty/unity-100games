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
            AssertError(Lab.OffbeatText.Replace("hit 3 ..x...x.........", "hit 3 x.....x.........", StringComparison.Ordinal), 11, "拍の裏");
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

        private const string TwoBars =
            "game mimic\ntitle 二\nbars 8\ntempo 0 120\nnote 0 次は 2 小節\n" +
            "cue 1 x...x...........\ncue 2 ..x.....x.......\nhit 3 x...x...........\nhit 4 ..x.....x.......\nend\n";

        [Test]
        public void 真似るは続けて合図のある小節を1組の手本にし_同じ小節数の後に写して押す()
        {
            var chart = Lab.Parse(TwoBars);
            Assert.That(chart.Phrases.Select(p => (p.CueBar, p.Bars)), Is.EqualTo(new[] { (1, 2) }));
            Assert.That(chart.Phrases[0].HitBar, Is.EqualTo(3));
            Assert.That(chart.PhraseAt(0), Is.EqualTo(-1));
            Assert.That(Enumerable.Range(1, 7).Select(chart.PhraseAt), Is.All.EqualTo(0));
            Assert.That(Lab.Chart(GameKind.Mimic).Phrases.Select(p => (p.CueBar, p.Bars)), Is.EqualTo(new[] { (1, 1), (3, 1) }));
            Assert.That(Lab.Chart(GameKind.Pose).Phrases, Is.Empty, "まねっこだけ");

            // 写し先の違い・写し先の外の対象・3 小節の手本・真似る小節の合図を拒否する。
            AssertError(TwoBars.Replace("hit 4 ..x.....x.......", "hit 4 ..x.....x.....x.", StringComparison.Ordinal), 9, "前に合図がありません（2 小節前）");
            AssertError(TwoBars.Replace("hit 3 x...x...........", "hit 3 x...............", StringComparison.Ordinal), 6, "対応する対象がありません（2 小節後）");
            AssertError(TwoBars.Replace("end\n", "hit 6 x...............\nend\n", StringComparison.Ordinal), 10, "前に合図がありません。");
            AssertError(TwoBars.Replace("cue 2 ..x.....x.......\n", "cue 2 ..x.....x.......\ncue 3 x...............\n", StringComparison.Ordinal), 6, "2 小節まで");
            AssertError(
                TwoBars.Replace("hit 3 x...x...........\nhit 4 ..x.....x.......\n", "hit 2 x...x...........\n", StringComparison.Ordinal), 8,
                "前に合図がありません");
        }

        [Test]
        public void テンポの変わる小節と手本の長さが変わる組には直前の小節に案内が要る()
        {
            AssertError(Lab.MimicText.Replace("note 2 速くなる\n", string.Empty, StringComparison.Ordinal), 5, "2 小節目に note");
            AssertError(Lab.MimicText.Replace("note 2 速くなる", "note 1 速くなる", StringComparison.Ordinal), 5, "2 小節目に note");
            AssertError(TwoBars.Replace("note 0 次は 2 小節\n", string.Empty, StringComparison.Ordinal), 5, "手本が 2 小節になるので、0 小節目に note");

            // 1 小節に戻る組にも要る。2 小節の組が続くなら要らない。
            var back = TwoBars.Replace("bars 8", "bars 10", StringComparison.Ordinal)
                .Replace("end\n", "cue 6 x...............\nhit 7 x...............\nend\n", StringComparison.Ordinal);
            AssertError(back, 10, "手本が 1 小節になるので、5 小節目に note");
            var announced = back.Replace("cue 6", "note 5 1 小節に戻る\ncue 6", StringComparison.Ordinal);
            Assert.That(ChartBook.Parse(announced).Errors, Is.Empty, string.Join("\n", ChartBook.Parse(announced).Errors));
            Assert.That(Lab.Parse(announced).Phrases.Select(p => (p.CueBar, p.Bars)), Is.EqualTo(new[] { (1, 2), (6, 1) }));
        }

        [Test]
        public void 休止の始まる小節にも直前の小節に案内が要る()
        {
            // OffbeatText の 6 行目が rest 2 1。
            AssertError(Lab.OffbeatText.Replace("note 1 次は音が消える\n", string.Empty, StringComparison.Ordinal), 6, "2 小節目から休止になるので、1 小節目に note");
            Assert.That(ChartBook.Parse(Lab.OffbeatText).Errors, Is.Empty);

            // 0 小節目から始まる休止には直前の小節がないので要らない。
            var fromStart = Lab.OffbeatText.Replace("rest 2 1", "rest 0 1", StringComparison.Ordinal);
            Assert.That(ChartBook.Parse(fromStart).Errors, Is.Empty, string.Join("\n", ChartBook.Parse(fromStart).Errors));
        }

        [TestCase("note 2 速くなる", "note 9 速くなる", "範囲外")]
        [TestCase("note 2 速くなる", "note 2 速くなる\nnote 2 もう一度", "2 回")]
        [TestCase("note 2 速くなる", "note 2", "小節と案内の文")]
        [TestCase("note 2 速くなる", "note x 速くなる", "小節と案内の文")]
        public void 案内の誤りを行番号付きで拒否する(string from, string to, string message)
        {
            var text = Lab.MimicText.Replace(from, to, StringComparison.Ordinal);
            var result = ChartBook.Parse(text);
            Assert.That(result.Errors.Any(e => e.Message.Contains(message, StringComparison.Ordinal)), Is.True, string.Join("\n", result.Errors));
            AssertError(Lab.MimicText.Replace("note 2 速くなる", "note 2 " + new string('あ', ChartBook.MaxNoteLength + 1), StringComparison.Ordinal), 6, "40 文字まで");
            Assert.That(ChartBook.Parse(Lab.MimicText.Replace("note 2 速くなる", "note 2 " + new string('あ', ChartBook.MaxNoteLength), StringComparison.Ordinal)).Ok, Is.True);
        }

        [Test]
        public void 案内は小節で引き_小節は位置から決まる()
        {
            var chart = Lab.Chart(GameKind.Mimic);
            Assert.That(chart.Notes.Select(n => (n.Bar, n.Text)), Is.EqualTo(new[] { (2, "速くなる") }));
            Assert.That(chart.NoteAt(2), Is.EqualTo("速くなる"));
            Assert.That(chart.NoteAt(1), Is.Null);
            Assert.That(chart.NoteAt(-1), Is.Null);
            Assert.That(chart.NoteAt(chart.Bars), Is.Null);
            Assert.That(chart.BarAt(-1), Is.EqualTo(-1));
            for (var bar = 0; bar < chart.Bars; bar++)
            {
                var start = chart.SampleAt((long)bar * Clock.StepsPerBar);
                Assert.That(chart.BarAt(start), Is.EqualTo(bar), $"{bar} 小節目の頭");
                if (bar > 0) { Assert.That(chart.BarAt(start - 1), Is.EqualTo(bar - 1), $"{bar} 小節目の頭の 1 サンプル前"); }
            }

            Assert.That(chart.BarAt(chart.Length + 100), Is.EqualTo(chart.Bars - 1));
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
