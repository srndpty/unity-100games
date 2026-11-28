using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>危険の地図（連鎖を見る予測）が、本番の試合を進めた結果と一致すること。</summary>
    public sealed class DangerMapTests
    {
        private static readonly FighterInput[] _idle = new FighterInput[Match.Seats];

        private static Match Map(params string[] rows) => Match.FromMap(new MatchConfig(), rows);

        /// <summary>予測した各 Step の燃えるマスと、本番を入力なしで進めた燃えるマスを、決着まで全て比べる。</summary>
        private static void AssertMatchesActual(Match match, DangerMap danger, string label)
        {
            var actual = match.Clone();
            for (var k = 1; k <= danger.Horizon + 5 && !actual.IsOver; k++)
            {
                actual.Step(_idle);
                if (actual.IsOver) { break; }
                for (var cell = 0; cell < actual.Arena.CellCount; cell++)
                {
                    Assert.That(danger.Overlaps(cell, k, k), Is.EqualTo(actual.Arena.IsBurning(cell)), $"{label} Step {k} マス ({cell % actual.Width},{cell / actual.Width})");
                }
            }
        }

        [Test]
        public void 予測は本番を進めた燃えるマスと全てのStepで一致する([Range(1, 60)] int seed)
        {
            var match = Match.Create(new MatchConfig(), seed);
            var random = new SeededRandom(seed * 101);
            for (var i = 0; i < 12; i++)
            {
                var cell = random.Next(match.Arena.CellCount);
                if (match.Arena.TileAt(cell) != Tile.Floor || match.BombAt(cell) != null) { continue; }
                match.AddBomb(random.Next(Match.Seats), match.Arena.Column(cell), match.Arena.Row(cell), 1 + random.Next(200), 1 + random.Next(6));
            }

            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            AssertMatchesActual(match, danger, $"シード {seed}");
        }

        [Test]
        public void 先に壊れた壁の跡を後の爆風が通る()
        {
            // (4,3) の爆弾が 30 Step 目に (3,3) の壁を壊し、59 Step 目に燃え終わる。(1,3) の爆弾は 120 Step 目に火力 5 で壁の跡を通って (6,3) まで届く
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#..+....#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            match.AddBomb(1, 4, 3, 30, 1);
            match.AddBomb(1, 1, 3, 120, 5);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            var beyond = match.Arena.Index(6, 3);
            Assert.That(danger.Overlaps(beyond, 120, 120), Is.True, "壁の跡を通る");
            Assert.That(danger.Start(beyond), Is.EqualTo(120), "今の盤なら壁で止まるマス");
            AssertMatchesActual(match, danger, "壁の跡");
        }

        [Test]
        public void 壁が燃え終わる前の爆発は壁で止まり同じStepに燃え終わるなら跡を通る()
        {
            // 壁は 10 Step 目から 39 Step 目まで燃え、40 Step 目の始めに床になる（炎を進めてから導火線を進める）
            foreach (var (fuse, passes) in new[] { (39, false), (40, true) })
            {
                var match = Map(
                    "#########",
                    "#1#######",
                    "#########",
                    "#..+....#",
                    "#.#.#.#.#",
                    "#0......#",
                    "#########");
                match.AddBomb(1, 4, 3, 10, 1);
                match.AddBomb(1, 1, 3, fuse, 5);
                var danger = new DangerMap();
                danger.Compute(match, chain: true);
                Assert.That(danger.Overlaps(match.Arena.Index(6, 3), fuse, fuse), Is.EqualTo(passes), $"導火線 {fuse}");
                AssertMatchesActual(match, danger, $"導火線 {fuse}");
            }
        }

        [Test]
        public void 先に焼けたアイテムの跡を後の爆風が通る()
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#..b....#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            match.AddBomb(1, 4, 3, 20, 1);
            match.AddBomb(1, 1, 3, 80, 5);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            Assert.That(danger.Overlaps(match.Arena.Index(6, 3), 80, 80), Is.True, "焼けたアイテムの跡を通る");
            AssertMatchesActual(match, danger, "アイテムの跡");
        }

        [Test]
        public void 時間差で2回燃えるマスの間の時間は危険にしない()
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            match.AddBomb(1, 2, 3, 10, 2);
            match.AddBomb(1, 6, 3, 100, 2);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            var middle = match.Arena.Index(4, 3);
            var spans = danger.Spans(middle);
            Assert.That(spans.Count, Is.EqualTo(2));
            Assert.That(spans[0], Is.EqualTo((10, 39)));
            Assert.That(spans[1], Is.EqualTo((100, 129)));
            Assert.That(danger.Overlaps(middle, 40, 99), Is.False, "間は燃えていない");
            Assert.That(danger.Overlaps(middle, 39, 40), Is.True);
            Assert.That(danger.SafeFrom(middle, 130), Is.True);
            Assert.That(danger.SafeFrom(middle, 129), Is.False);
        }

        [Test]
        public void 導火線の境界は本番と同じStepに爆発する()
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            var inputs = new FighterInput[Match.Seats];
            inputs[0] = new FighterInput(Dir.None, true);
            match.Step(inputs); // 0 が (1,1) に置く
            var placed = match.BombAt(match.Arena.Index(1, 1))!;
            Assert.That(placed.Fuse, Is.EqualTo(149), "置いた Step で 1 減る");
            var danger = new DangerMap();
            danger.Compute(match, chain: true, extraCell: match.Arena.Index(5, 1), extraRange: 1);
            Assert.That(danger.Start(match.Arena.Index(1, 1)), Is.EqualTo(149), "置いた直後の既存の爆弾（残り 149）");
            Assert.That(danger.Start(match.Arena.Index(5, 1)), Is.EqualTo(150), "仮定の新しい爆弾（次の Step に置く）");

            var one = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            one.AddBomb(1, 5, 3, 1, 1);
            danger.Compute(one, chain: true);
            Assert.That(danger.Start(one.Arena.Index(5, 3)), Is.EqualTo(1), "残り 1 の爆弾");
            AssertMatchesActual(one, danger, "残り 1");
        }

        [Test]
        public void 盤が予測どおりなら作り直さず違う変化があれば作り直す()
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            match.AddBomb(1, 5, 3, 40, 2);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            var start = danger.Start(match.Arena.Index(5, 3));
            for (var t = 1; t <= 10; t++)
            {
                match.Step(_idle);
                danger.Compute(match, chain: true);
                Assert.That(danger.Start(match.Arena.Index(5, 3)), Is.EqualTo(start - t), "ずらして使う");
            }

            Assert.That(danger.Rebuilds, Is.EqualTo(1));
            var inputs = new FighterInput[Match.Seats];
            inputs[0] = new FighterInput(Dir.None, true);
            match.Step(inputs);
            danger.Compute(match, chain: true);
            Assert.That(danger.Rebuilds, Is.EqualTo(2), "予測に無い爆弾が置かれた");
            Assert.That(danger.IsDangerous(match.Arena.Index(1, 1)), Is.True);
        }
    }
}
