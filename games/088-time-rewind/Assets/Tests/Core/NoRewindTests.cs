using System;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>
    /// 巻き戻しを使わなければ勝てないことを、問ごとの構造と実際の自機の動きで確かめる。
    /// 自機の位置は 1/256 マス単位で、入力の列を総当たりすると状態が尽きない（4 Tick 刻みでも 30 万状態で 36 Tick までしか届かない）。
    /// そこで、勝つのに必要な出来事（罠の中の緑のスイッチ・動く足場への乗り移り）が巻き戻しなしでは起こせない理由を、
    /// 自機を実際に動かして測った量（跳べる高さ・滞空時間）と地図のデータで確かめる。
    /// </summary>
    public sealed class NoRewindTests
    {
        private static LevelBook Book => LevelBook.Parse(Lab.DataText("Levels.txt")).Require();

        /// <summary>罠：左右の壁に挟まれた縦穴。<paramref name="rim"/> は壁の上端の行（そこより下が穴）。</summary>
        [TestCase(1, 7, 9, 1, 5)]
        [TestCase(2, 5, 7, 1, 5)]
        [TestCase(4, 21, 21, 1, 5)]
        [TestCase(5, 6, 8, 1, 5)]
        public void 罠の中の緑のスイッチを押したら_巻き戻さずには出られない(int number, int left, int right, int floor, int rim)
        {
            var level = Book.Levels[number - 1];
            var config = new RewindConfig();

            // 穴の形：床の下は固い。穴の中は空（スイッチを除く）。左右の壁は床から縁まで続く。
            for (var c = left; c <= right; c++)
            {
                Assert.That(level.TileAt(c, floor - 1), Is.EqualTo(TileKind.Solid), $"床 {c}");
                for (var r = floor; r < rim; r++)
                {
                    var kind = level.TileAt(c, r);
                    Assert.That(kind == TileKind.Empty || kind == TileKind.GreenSwitch, Is.True, $"穴の中 {c},{r} が {kind}");
                }
            }

            for (var r = floor; r < rim; r++)
            {
                Assert.That(level.TileAt(left - 1, r), Is.EqualTo(TileKind.Solid), $"左の壁 {r}");
                Assert.That(level.TileAt(right + 1, r), Is.EqualTo(TileKind.Solid), $"右の壁 {r}");
            }

            // 穴の中に緑のスイッチがあり、ゴールは穴の外。穴の上を動く物はない（乗って出られない）。
            var switches = 0;
            for (var c = left; c <= right; c++)
            {
                for (var r = floor; r < rim; r++)
                {
                    if (level.TileAt(c, r) == TileKind.GreenSwitch) { switches++; }
                }
            }

            Assert.That(switches, Is.GreaterThan(0), "穴の中に緑のスイッチがない");
            var trap = new Box(left * Units.Tile, floor * Units.Tile, (right - left + 1) * Units.Tile, (rim - floor) * Units.Tile);
            for (var c = 0; c < level.Width; c++)
            {
                for (var r = 0; r < level.Height; r++)
                {
                    if (level.TileAt(c, r) == TileKind.Goal) { Assert.That(Level.TileBox(c, r).Overlaps(trap), Is.False, "ゴールが穴の中"); }
                }
            }

            foreach (var m in level.Platforms)
            {
                var path = Box.Span(m.Start, m.End);
                Assert.That(path.Right <= trap.Left || path.Left >= trap.Right, Is.True, "穴の上を足場が通る");
            }

            // 穴の床から、跳び方・左右の入力の全ての組で跳んでも、足が縁の高さに届かない（二段跳びはない）。
            var best = 0;
            for (var h = -1; h <= 1; h++)
            {
                for (var x = trap.Left; x + Player.Width <= trap.Right; x += 16)
                {
                    best = Math.Max(best, HighestJump(level, config, new Box(x, trap.Bottom, Player.Width, Player.Height), h));
                }
            }

            TestContext.WriteLine($"問 {number}: 跳べる高さ {best / (double)Units.Tile:0.00} マス、縁まで {rim - floor} マス");
            Assert.That(trap.Bottom + best, Is.LessThan(rim * Units.Tile), "穴から跳び出せる");
        }

        /// <summary>
        /// 3 問目：崩れる床の島（トゲの上）で、巻き戻さずに生き延びられる時間には上限がある。その間に緑の足場は跳び移れる所まで来ない。
        /// 上限：島の床は乗ってから <c>CrumbleTicks</c> で消え、空中にいられるのは最長の滞空 A まで（島より下へ落ちたら戻れない）。
        /// 床 i に初めて乗る時刻は、前の床の消える時刻 + A 以内なので、生きていられるのは (床の数 + 1) × (CrumbleTicks + A) まで。
        /// その間に届く右端は、島の右端 + 自機の幅 + A × 最高速。
        /// </summary>
        [Test]
        public void 動く足場の問は_巻き戻さずに足場まで生き延びられない()
        {
            var level = Book.Levels[2];
            var config = new RewindConfig();
            Assert.That(level.Platforms.Count, Is.EqualTo(1));
            Assert.That(level.GreenCount, Is.EqualTo(0));

            var islandRow = level.StartBox.Y / Units.Tile - 1;
            var islandRight = 0;
            for (var c = 0; c < level.Width; c++)
            {
                if (level.TileAt(c, islandRow) == TileKind.Crumble) { islandRight = Math.Max(islandRight, (c + 1) * Units.Tile); }
            }

            // 足場より左の列は、最も上の物が崩れる床かトゲで、崩れる床の下はトゲ（他に立てる所がない）。
            for (var c = 0; c * Units.Tile < level.Platforms[0].End.Left; c++)
            {
                var top = TopKind(level, c, level.Height - 1, out var row);
                Assert.That(top == TileKind.Crumble || top == TileKind.Spike || top == TileKind.Empty, Is.True, $"列 {c} の上に {top}");
                if (top == TileKind.Crumble) { Assert.That(TopKind(level, c, row - 1, out _), Is.EqualTo(TileKind.Spike), $"列 {c} の崩れる床の下"); }
            }

            var airtime = Airtime(level, config, level.StartBox);
            var alive = (level.CrumbleCount + 1L) * (config.CrumbleTicks + airtime);
            var reach = islandRight + Player.Width + (airtime * config.MoveSpeed);
            var nearest = int.MaxValue;
            for (long t = 0; t <= alive; t++) { nearest = Math.Min(nearest, level.Platforms[0].At(t).Left); }

            TestContext.WriteLine($"滞空 {airtime} Tick、生きていられる {alive} Tick、届く右端 {reach / (double)Units.Tile:0.00}、足場の左端の最小 {nearest / (double)Units.Tile:0.00}");
            Assert.That(nearest, Is.GreaterThan(reach));
        }

        /// <summary>巻き戻しを使わない乱択の入力では、どの問もクリアできない（上の証明の取りこぼしを見張る）。</summary>
        [Test]
        public void 巻き戻さない乱択の入力ではクリアできない()
        {
            var book = Book;
            for (var n = 0; n < book.Levels.Count; n++)
            {
                for (var seed = 1u; seed <= 60; seed++)
                {
                    var rng = new Lab.Rng(seed * 7919u + (uint)n);
                    var run = Lab.Run(book.Levels[n]);
                    var input = PlayerInput.None;
                    for (var t = 0; t < 1200 && run.Status == RunStatus.Playing; t++)
                    {
                        if (rng.Next(6) == 0) { input = rng.Input(); }
                        run.Tick(input, false);
                    }

                    Assert.That(run.Status, Is.Not.EqualTo(RunStatus.Cleared), $"問 {n + 1} シード {seed}");
                }
            }
        }

        /// <summary>床に立ってから跳び、足が最も高く上がった量（立った高さからの差）。</summary>
        private static int HighestJump(Level level, RewindConfig config, Box start, int horizontal)
        {
            var terrain = new Terrain(level, new TimedState(level));
            var player = new Player(start);
            var ledges = Array.Empty<Ledge>();
            player.Step(terrain, config, new PlayerInput(horizontal, false), ledges);
            Assert.That(player.Grounded, Is.True, "床に立っていない");
            var best = 0;
            for (var t = 0; t < 600; t++)
            {
                player.Step(terrain, config, new PlayerInput(horizontal, true), ledges);
                best = Math.Max(best, player.Body.Bottom - start.Bottom);
                if (t > 0 && player.Grounded) { break; }
            }

            return best;
        }

        /// <summary>床から跳んで、足が元の高さより下がるまでの Tick（最長の滞空）。</summary>
        private static int Airtime(Level level, RewindConfig config, Box start)
        {
            // 島の床から真上に跳んで、同じ高さに戻るまで（それより下へ落ちたら、もう島には立てない）。
            var terrain = new Terrain(level, new TimedState(level));
            var player = new Player(start);
            var ledges = Array.Empty<Ledge>();
            player.Step(terrain, config, PlayerInput.None, ledges);
            Assert.That(player.Grounded, Is.True, "床に立っていない");
            var ticks = 0;
            while (ticks < 600)
            {
                player.Step(terrain, config, new PlayerInput(0, true), ledges);
                ticks++;
                if (player.Body.Bottom <= start.Bottom && ticks > 1) { break; }
            }

            return ticks;
        }

        private static TileKind TopKind(Level level, int column, int from, out int row)
        {
            for (row = from; row >= 0; row--)
            {
                var kind = level.TileAt(column, row);
                if (kind != TileKind.Empty) { return kind; }
            }

            return TileKind.Empty;
        }
    }
}
