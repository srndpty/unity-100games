using System.Linq;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    public sealed class LevelBookTests
    {
        private const string Ok =
            "level 試し\nhint 右へ\nmap\n" +
            "G.......\n" +
            "........\n" +
            "S.g.C.DT\n" +
            "####^###\n" +
            "end\n";

        [Test]
        public void 地図を下の行から読み_凡例どおりのマスにする()
        {
            var level = LevelBook.Parse(Ok).Require().Levels[0];
            Assert.That(level.Name, Is.EqualTo("試し"));
            Assert.That(level.Hint, Is.EqualTo("右へ"));
            Assert.That(level.Width, Is.EqualTo(8));
            Assert.That(level.Height, Is.EqualTo(4));
            Assert.That(level.TileAt(0, 0), Is.EqualTo(TileKind.Solid));
            Assert.That(level.TileAt(4, 0), Is.EqualTo(TileKind.Spike));
            Assert.That(level.TileAt(2, 1), Is.EqualTo(TileKind.GreenSwitch));
            Assert.That(level.TileAt(4, 1), Is.EqualTo(TileKind.Crumble));
            Assert.That(level.TileAt(6, 1), Is.EqualTo(TileKind.Door));
            Assert.That(level.TileAt(7, 1), Is.EqualTo(TileKind.TimedSwitch));
            Assert.That(level.TileAt(0, 3), Is.EqualTo(TileKind.Goal));
            Assert.That(level.TileAt(-1, 0), Is.EqualTo(TileKind.Empty));
            Assert.That(level.CrumbleCount, Is.EqualTo(1));
            Assert.That(level.GreenCount, Is.EqualTo(1));
            Assert.That(level.IndexAt(2, 1), Is.EqualTo(0));
            Assert.That(level.IndexAt(0, 0), Is.EqualTo(-1));
            Assert.That(level.StartBox, Is.EqualTo(new Box(48, 256, Player.Width, Player.Height)));
        }

        [Test]
        public void 敵と足場は_move_の終点と周期と位相で往復する()
        {
            var level = LevelBook.Parse(
                "level 動く\nmap\nG.......\n.PP.....\nS..E....\n########\nend\n" +
                "move E 6 2 8 0\nmove P 5 1 4 2\n").Require().Levels[0];
            var walker = level.Walkers.Single();
            Assert.That(walker.Start, Is.EqualTo(new Box((3 * 256) + 16, 256, Mover.WalkerWidth, Mover.WalkerHeight)));
            Assert.That(walker.At(0), Is.EqualTo(walker.Start));
            Assert.That(walker.At(2).X, Is.EqualTo(walker.Start.X + (3 * 256 / 2)));
            Assert.That(walker.At(4), Is.EqualTo(walker.End));
            Assert.That(walker.At(6).X, Is.EqualTo(walker.Start.X + (3 * 256 / 2)));
            Assert.That(walker.At(8), Is.EqualTo(walker.Start));

            var platform = level.Platforms.Single();
            Assert.That(platform.Start, Is.EqualTo(new Box(256, (2 * 256) + 256 - Mover.PlatformHeight, 512, Mover.PlatformHeight)));
            Assert.That(platform.At(0), Is.EqualTo(platform.End), "位相 2 は周期 4 の半分");
            Assert.That(platform.At(2), Is.EqualTo(platform.Start));
        }

        [TestCase("level x\nmap\nG..\nS.?\n###\nend\n", "未知の文字")]
        [TestCase("level x\nmap\nG..\n...\n###\nend\n", "S はちょうど 1 つ")]
        [TestCase("level x\nmap\nGS.\nS..\n###\nend\n", "S はちょうど 1 つ")]
        [TestCase("level x\nmap\n...\nS..\n###\nend\n", "G がありません")]
        [TestCase("level x\nmap\nG..\nS.\n###\nend\n", "行の長さ")]
        [TestCase("level x\nmap\nGS\n##\nend\n", "地図の大きさ")]
        [TestCase("level x\nmap\nG..\nS..\n###\n", "end がありません")]
        [TestCase("level x\nhint a\n", "map がありません")]
        [TestCase("hint a\n", "level の後")]
        [TestCase("level x\nmap\nG..\nS..\n###\nend\nfoo\n", "未知の行")]
        [TestCase("", "1 つもありません")]
        [TestCase("level \nmap\nG..\nS..\n###\nend\n", "名前は")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\n", "E の move がありません")]
        [TestCase("level x\nmap\nG...\nS...\n####\nend\nmove E 3 1 4 0\n", "地図に E がありません")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 4 0\nmove E 2 1 4 0\n", "2 つあります")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 0 4 0\n", "同じ行か同じ列")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 3 1 4 0\n", "同じ行か同じ列")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 9 1 4 0\n", "地図の外")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 0 0\n", "偶数")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 5 0\n", "偶数")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 4 4\n", "位相")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 04 0\n", "整数")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1 -4 0\n", "整数")]
        [TestCase("level x\nmap\nG...\nS..E\n####\nend\nmove E 1 1\n", "move は")]
        [TestCase("level x\nmap\nG...\nSEE.\n####\nend\nmove E 1 2 4 0\n", "1 マス")]
        [TestCase("level x\nmap\nGP..\nS.P.\n####\nend\nmove P 3 1 4 0\n", "横に続けて")]
        [TestCase("level x\nmap\nG...\nSPP.\n####\nend\nmove P 3 1 4 0\n", "地図の外")]
        [TestCase("level x\nmap\nG.........\nSggggggggg\n##########\nend\n", "緑のスイッチは")]
        public void 誤ったデータを行番号付きで拒否する(string text, string message)
        {
            var result = LevelBook.Parse(text);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Errors.Any(e => e.Message.Contains(message) && e.Line >= 1), Is.True, string.Join("\n", result.Errors));
        }

        [Test]
        public void 大きさの上限ちょうどは受け付け_1_超えは拒否する()
        {
            string Map(int width, int height)
            {
                var rows = Enumerable.Range(0, height).Select(r => new string('.', width).ToCharArray()).ToArray();
                rows[0][0] = 'G';
                rows[height - 2][0] = 'S';
                rows[height - 1] = new string('#', width).ToCharArray();
                return "level x\nmap\n" + string.Join("\n", rows.Select(r => new string(r))) + "\nend\n";
            }

            Assert.That(LevelBook.Parse(Map(LevelBook.MaxWidth, LevelBook.MaxHeight)).Ok, Is.True);
            Assert.That(LevelBook.Parse(Map(LevelBook.MaxWidth + 1, LevelBook.MaxHeight)).Ok, Is.False);
            Assert.That(LevelBook.Parse(Map(LevelBook.MaxWidth, LevelBook.MaxHeight + 1)).Ok, Is.False);
            Assert.That(LevelBook.Parse(Map(LevelBook.MinSize, LevelBook.MinSize)).Ok, Is.True);
        }

        [Test]
        public void 問題数の上限を超えたら拒否する()
        {
            var one = "level x\nmap\nG..\nS..\n###\nend\n";
            Assert.That(LevelBook.Parse(string.Concat(Enumerable.Repeat(one, LevelBook.MaxLevels))).Ok, Is.True);
            Assert.That(LevelBook.Parse(string.Concat(Enumerable.Repeat(one, LevelBook.MaxLevels + 1))).Ok, Is.False);
        }
    }
}
