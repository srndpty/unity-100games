using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class RoomBookTests
    {
        private const string Good = "room 部屋\nhint 案内\ngravity up\nmap\n####\n#S.#\n#.G#\n####\nend\n";

        [Test]
        public void ParsesARoom()
        {
            var book = RoomBook.Parse(Good).Require();
            var room = book.Rooms[0];
            Assert.That(room.Name, Is.EqualTo("部屋"));
            Assert.That(room.Hint, Is.EqualTo("案内"));
            Assert.That(room.Size, Is.EqualTo(4));
            Assert.That(room.StartGravity, Is.EqualTo(Gravity.Up));
            Assert.That((room.StartColumn, room.StartRow), Is.EqualTo((1, 2)));
            Assert.That(room.TileAt(2, 1), Is.EqualTo(TileKind.Goal));
            Assert.That(room.StartBox.Top, Is.EqualTo(3 * TileMotion.Units.Tile), "重力が上なら天井の側に足を着ける");
        }

        [TestCase("room 部屋\ngravity down\nmap\n####\n#S.#\n#.?#\n####\nend\n", 6, "未知の文字")]
        [TestCase("room 部屋\ngravity down\nmap\n####\n#S.#\n#..#\n####\nend\n", 3, "ゴール")]
        [TestCase("room 部屋\ngravity down\nmap\n####\n#SS#\n#.G#\n####\nend\n", 3, "ちょうど 1 つ")]
        [TestCase("room 部屋\ngravity down\nmap\n#####\n#S.G#\n#...#\n#####\nend\n", 4, "正方形")]
        [TestCase("room 部屋\ngravity down\nmap\n###\n#SG\n###\nend\n", 3, "一辺")]
        [TestCase("room 部屋\ngravity sideways\nmap\n####\n#S.#\n#.G#\n####\nend\n", 2, "gravity は")]
        [TestCase("room 部屋\nmap\n####\n#S.#\n#.G#\n####\nend\n", 1, "gravity がありません")]
        [TestCase("room 部屋\ngravity down\nmap\n####\n#S.#\n#.G#\n####\n", 3, "end がありません")]
        [TestCase("gravity down\n", 1, "room の後")]
        [TestCase("room 部屋\ngravity down\nflip\n", 3, "未知の行")]
        [TestCase("", 1, "1 つもありません")]
        public void RejectsWithLineNumbers(string text, int line, string message)
        {
            var result = RoomBook.Parse(text);
            Assert.That(result.Ok, Is.False);
            var found = false;
            foreach (var error in result.Errors)
            {
                if (error.Line == line && error.Message.Contains(message, System.StringComparison.Ordinal)) { found = true; }
            }

            Assert.That(found, Is.True, string.Join(" / ", result.Errors));
        }

        [Test]
        public void RejectsTooManyRoomsAndLongNames()
        {
            var many = string.Empty;
            for (var i = 0; i <= RoomBook.MaxRooms; i++) { many += Good; }
            Assert.That(RoomBook.Parse(many).Ok, Is.False);
            Assert.That(RoomBook.Parse(Good.Replace("部屋", new string('あ', RoomBook.MaxNameLength + 1))).Ok, Is.False);
            Assert.That(RoomBook.Parse(Good.Replace("部屋", new string('あ', RoomBook.MaxNameLength))).Ok, Is.True);
        }

        [Test]
        public void FingerprintIgnoresNamesButSeesTilesAndGravity()
        {
            var a = RoomBook.Parse(Good).Require().Rooms[0];
            var renamed = RoomBook.Parse(Good.Replace("部屋", "別名")).Require().Rooms[0];
            var down = RoomBook.Parse(Good.Replace("gravity up", "gravity down")).Require().Rooms[0];
            var moved = RoomBook.Parse(Good.Replace("#.G#", "#G.#")).Require().Rooms[0];
            Assert.That(renamed.Fingerprint, Is.EqualTo(a.Fingerprint));
            Assert.That(down.Fingerprint, Is.Not.EqualTo(a.Fingerprint));
            Assert.That(moved.Fingerprint, Is.Not.EqualTo(a.Fingerprint));
        }
    }
}
