using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>題材固有「遮蔽中は敵の直接視認不可」。プレイヤーから敵も、敵からプレイヤーも、同じ視線の判定で遮られる。</summary>
    public sealed class VisibilityTests
    {
        [Test]
        public void PillarHidesBothWays()
        {
            // 柱（(4,3)〜(5,4)）をはさんだ敵は、懐中電灯の扇と距離の中でも見えず、敵からも見えない。
            var run = Run(Hall, Stalker(new Cell(7, 4), Trig.Left));
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            run.Tick(PlayerInput.None);

            Assert.That(run.View.Enemies.Count, Is.EqualTo(0));
            Assert.That(run.Enemies[0].Sees, Is.False);
            Assert.That(run.Enemies[0].Brain.Mode, Is.Not.EqualTo(EnemyMode.Chase));
        }

        [Test]
        public void OpenLineShowsBothWays()
        {
            // 対照：柱の上を通る線なら、同じ距離・角度の範囲で互いに見える。
            var run = Run(Hall, Stalker(new Cell(7, 6), Trig.Left));
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            run.Tick(PlayerInput.None);

            Assert.That(run.View.Enemies.Count, Is.EqualTo(1));
            Assert.That(run.Enemies[0].Sees, Is.True);
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Chase));
        }

        [Test]
        public void ClosedDoorHidesAndOpeningShowsInSameTick()
        {
            var run = Run(TwoRooms, Stalker(new Cell(10, 4), Trig.Left));
            var door = run.Mansion.Map.DoorIndexOf(new Cell(7, 4));
            run.PlacePlayer(new Cell(6, 4), Trig.Right);
            run.Tick(PlayerInput.None);
            Assert.That(run.View.Enemies.Count, Is.EqualTo(0));
            Assert.That(run.Enemies[0].Sees, Is.False);

            run.TakeEvents();
            Interact(run, Trig.Right);
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Open));
            Assert.That(run.TakeEvents() & HorrorEvents.DoorOpened, Is.EqualTo(HorrorEvents.DoorOpened));
            Assert.That(run.Enemies[0].Sees, Is.True, "扉を開けた Tick に敵から見える");
            Assert.That(run.View.Enemies.Count, Is.EqualTo(1), "扉を開けた Tick にプレイヤーから見える");
            Assert.That(run.View.KnownDoor(door), Is.EqualTo(DoorState.Open));

            // 一度見えた敵が、扉を閉めた Tick に窓口から消える。
            Interact(run, Trig.Right);
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Closed));
            Assert.That(run.View.Enemies.Count, Is.EqualTo(0));
            Assert.That(run.Enemies[0].Sees, Is.False);
        }

        [Test]
        public void GrazingCornerIsBlocked()
        {
            // 線 x + y = 4T は箱 (1,1) の角 (2T, 2T) にだけ触れる。触れたら遮る（保守的）。1 ずらすと通る。
            var grid = new Grid(4, 4);
            grid.Block(1, 1);
            Assert.That(LineOfSight.Clear(grid, new Vec2i(T, 3 * T), new Vec2i(3 * T, T)), Is.False);
            Assert.That(LineOfSight.Clear(grid, new Vec2i(3 * T, T), new Vec2i(T, 3 * T)), Is.False);
            Assert.That(LineOfSight.Clear(grid, new Vec2i(T, (3 * T) + 1), new Vec2i(3 * T, T + 1)), Is.True);
            Assert.That(LineOfSight.Clear(grid, new Vec2i(3 * T, T + 1), new Vec2i(T, (3 * T) + 1)), Is.True);
        }

        [Test]
        public void LineOfSightMatchesSeparatingAxisReference()
        {
            var random = new Random(73);
            for (var g = 0; g < 20; g++)
            {
                var grid = new Grid(8, 8);
                for (var row = 0; row < 8; row++)
                {
                    for (var column = 0; column < 8; column++)
                    {
                        if (random.Next(4) == 0) { grid.Block(column, row); }
                    }
                }

                for (var i = 0; i < 2000; i++)
                {
                    var a = RandomPoint(random);
                    var b = RandomPoint(random);
                    var expected = ReferenceClear(grid, a, b);
                    Assert.That(LineOfSight.Clear(grid, a, b), Is.EqualTo(expected), $"{a} → {b}");
                    Assert.That(LineOfSight.Clear(grid, b, a), Is.EqualTo(expected), $"{b} → {a}");
                }
            }
        }

        [Test]
        public void ViewIsSameWhenOnlyHiddenEnemyDiffers()
        {
            // 観測同値性：柱の陰の敵の位置と状態だけが違う 2 つの試合で、窓口の答えはすべて同じ（試合のハッシュは違う）。
            var a = Run(Hall, Stalker(new Cell(7, 4), Trig.Left));
            var b = Run(Hall, Stalker(new Cell(7, 4), Trig.Left));
            a.PlacePlayer(new Cell(2, 4), Trig.Right);
            b.PlacePlayer(new Cell(2, 4), Trig.Right);
            b.PlaceEnemy(0, new Cell(8, 4), Trig.Up);
            b.Enemies[0].Brain.Stun(new Cell(2, 4));
            for (var i = 0; i < 5; i++)
            {
                a.Tick(PlayerInput.None);
                b.Tick(PlayerInput.None);
                Assert.That(a.View.Enemies.Count, Is.EqualTo(0));
                Assert.That(b.View.Digest(), Is.EqualTo(a.View.Digest()));
                Assert.That(b.Hash(), Is.Not.EqualTo(a.Hash()));
            }
        }

        [Test]
        public void DigestSeesVisibleEnemy()
        {
            // 対照：見えている敵の位置が違えば窓口の答えも違う（Digest が敵を写している）。
            var a = Run(Hall, Stalker(new Cell(7, 6), Trig.Left));
            var b = Run(Hall, Stalker(new Cell(6, 6), Trig.Left));
            a.PlacePlayer(new Cell(2, 4), Trig.Right);
            b.PlacePlayer(new Cell(2, 4), Trig.Right);
            Assert.That(a.View.Enemies.Count, Is.EqualTo(1));
            Assert.That(b.View.Enemies.Count, Is.EqualTo(1));
            Assert.That(b.View.Digest(), Is.Not.EqualTo(a.View.Digest()));
        }

        [Test]
        public void ItemBehindPillarIsUnknownUntilSeen()
        {
            var rows = new[]
            {
                "##############",
                "#............#",
                "#............#",
                "#...##.a.....#",
                "#...##.......#",
                "#............#",
                "#S..........E#",
                "##############",
            };
            var run = Run(rows);
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            Assert.That(run.View.Items.Count, Is.EqualTo(0));
            run.PlacePlayer(new Cell(7, 2), Trig.Up);
            Assert.That(run.View.Items.Count, Is.EqualTo(1));

            // 一度見た品は、見えなくなっても覚えている。
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            Assert.That(run.View.Items.Count, Is.EqualTo(1));
        }

        private static Vec2i RandomPoint(Random random)
        {
            // 半分はマスの境目・角に乗る値にして、かすめる線を多く作る。
            if (random.Next(2) == 0) { return new Vec2i(random.Next(-4, 37) * (T / 4), random.Next(-4, 37) * (T / 4)); }
            return new Vec2i(random.Next(-T, 9 * T), random.Next(-T, 9 * T));
        }

        /// <summary>参照実装：閉じた線分と閉じた箱の分離軸（x・y・線分の法線）で、遮るマスのどれかに触れたら見えない。</summary>
        private static bool ReferenceClear(Grid grid, Vec2i a, Vec2i b)
        {
            for (var row = 0; row < grid.Height; row++)
            {
                for (var column = 0; column < grid.Width; column++)
                {
                    if (grid.BlocksSight(column, row) && ReferenceTouches(a, b, new Cell(column, row).Box)) { return false; }
                }
            }

            return true;
        }

        private static bool ReferenceTouches(Vec2i a, Vec2i b, Box box)
        {
            if (Math.Max(a.X, b.X) < box.Left || Math.Min(a.X, b.X) > box.Right) { return false; }
            if (Math.Max(a.Y, b.Y) < box.Bottom || Math.Min(a.Y, b.Y) > box.Top) { return false; }
            long dx = b.X - a.X;
            long dy = b.Y - a.Y;
            var positive = 0;
            var negative = 0;
            foreach (var (x, y) in new[] { (box.Left, box.Bottom), (box.Right, box.Bottom), (box.Left, box.Top), (box.Right, box.Top) })
            {
                var cross = (dx * (y - a.Y)) - (dy * (x - a.X));
                if (cross > 0) { positive++; }
                else if (cross < 0) { negative++; }
            }

            return positive != 4 && negative != 4;
        }

        private sealed class Grid : ISightGrid
        {
            private readonly bool[] _blocked;

            public Grid(int width, int height)
            {
                Width = width;
                Height = height;
                _blocked = new bool[width * height];
            }

            public int Width { get; }

            public int Height { get; }

            public void Block(int column, int row) => _blocked[(row * Width) + column] = true;

            public bool BlocksSight(int column, int row) => column >= 0 && row >= 0 && column < Width && row < Height && _blocked[(row * Width) + column];
        }
    }
}
