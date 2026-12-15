using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SimulationTests
    {
        private static SandWorld Empty(int seed = 1) => new(new SandConfig(), seed);

        private static void Floor(SandWorld world, int y = 0)
        {
            for (var x = 0; x < SandWorld.Width; x++)
            {
                world.SetGenerated(x, y, Material.Stone);
            }
        }

        [Test]
        public void SandFallsAndPiles()
        {
            var world = Empty();
            Floor(world);
            world.SetGenerated(128, 60, Material.Sand);
            for (var i = 0; i < 120; i++)
            {
                world.Step();
            }

            Assert.That(world.At(128, 1), Is.EqualTo(Material.Sand));
            Assert.That(world.CountOf(Material.Sand), Is.EqualTo(1));
        }

        [Test]
        public void SandSinksInWater()
        {
            var world = Empty();
            Floor(world);
            for (var x = 120; x < 136; x++)
            {
                for (var y = 1; y <= 10; y++)
                {
                    world.SetGenerated(x, y, Material.Water);
                }

                world.SetGenerated(x, 0, Material.Stone);
            }

            for (var x = 119; x <= 136; x += 17)
            {
                for (var y = 1; y <= 12; y++)
                {
                    world.SetGenerated(x, y, Material.Stone);
                }
            }

            world.SetGenerated(128, 30, Material.Sand);
            for (var i = 0; i < 200; i++)
            {
                world.Step();
            }

            Assert.That(world.At(128, 1), Is.EqualTo(Material.Sand), "砂は水に沈む");
        }

        [Test]
        public void WaterFlowsAndLevels()
        {
            var world = Empty();
            Floor(world);
            for (var y = 1; y <= 20; y++)
            {
                world.SetGenerated(100, y, Material.Stone);
                world.SetGenerated(156, y, Material.Stone);
            }

            for (var x = 101; x < 128; x++)
            {
                for (var y = 1; y <= 12; y++)
                {
                    world.SetGenerated(x, y, Material.Water);
                }
            }

            var before = world.CountOf(Material.Water);
            for (var i = 0; i < 600; i++)
            {
                world.Step();
            }

            Assert.That(world.CountOf(Material.Water), Is.EqualTo(before), "水の総量は保存");
            var leftTop = TopOf(world, 110, Material.Water);
            var rightTop = TopOf(world, 146, Material.Water);
            Assert.That(Math.Abs(leftTop - rightTop), Is.LessThanOrEqualTo(1), "水面が平らになる");
        }

        [Test]
        public void FireBurnsWoodAndDiesOut()
        {
            var world = Empty();
            Floor(world);
            for (var x = 120; x < 136; x++)
            {
                for (var y = 1; y <= 8; y++)
                {
                    world.SetGenerated(x, y, Material.Wood);
                }
            }

            var wood = world.CountOf(Material.Wood);
            world.Paint(128, 8, 2, Material.Fire);
            for (var i = 0; i < 3000 && world.CountOf(Material.Fire) > 0; i++)
            {
                world.Step();
            }

            Assert.That(world.CountOf(Material.Fire), Is.Zero, "火は寿命で消える（無限発火しない）");
            Assert.That(world.BurnedWood, Is.GreaterThan(0), "木に燃え移った");
            Assert.That(world.CountOf(Material.Wood), Is.LessThan(wood));
        }

        [Test]
        public void WorldConfigIsACopy()
        {
            var world = new SandWorld(new SandConfig(), 1);
            world.Config.FireLifeMax = -1;
            world.Config.WaterDispersion = 0;
            Assert.That(world.Config.FireLifeMax, Is.EqualTo(new SandConfig().FireLifeMax));
            Assert.That(world.Config.WaterDispersion, Is.EqualTo(new SandConfig().WaterDispersion));
        }

        [Test]
        public void ReactionTableCannotBeCastAndChanged()
        {
            Assert.That(ReactionTable.All, Is.Not.InstanceOf<Reaction[]>());
            Assert.That(ReactionTable.All, Is.Not.InstanceOf<System.Collections.Generic.List<Reaction>>());
            Assert.Throws<System.NotSupportedException>(() =>
                ((System.Collections.Generic.IList<Reaction>)ReactionTable.All)[0] = ReactionTable.All[1]);
        }

        [Test]
        public void FireUsesLifeEvenWhenItSpreads()
        {
            var world = Empty();
            Floor(world);
            world.SetGenerated(128, 1, Material.Fire);
            world.SetGenerated(127, 1, Material.Wood);
            world.SetGenerated(129, 1, Material.Wood);
            world.SetGenerated(128, 2, Material.Wood);
            world.SetGenerated(127, 2, Material.Stone);
            world.SetGenerated(129, 2, Material.Stone);
            var spreadTicks = 0;
            for (var i = 0; i < 20 && world.LifeAt(128, 1) > 1; i++)
            {
                var life = world.LifeAt(128, 1);
                var burned = world.BurnedWood;
                world.Step();
                Assert.That(world.At(128, 1), Is.EqualTo(Material.Fire), "周りが木と石なので動かない");
                Assert.That(world.LifeAt(128, 1), Is.EqualTo(life - 1), $"{i} Tick 目も寿命を使う");
                if (world.BurnedWood > burned)
                {
                    spreadTicks++;
                }
            }

            Assert.That(spreadTicks, Is.GreaterThan(0), "燃え移った Tick を含めて確かめた");
        }

        [Test]
        public void SpreadFireGetsExactlyTheConfiguredLife()
        {
            var world = new SandWorld(new SandConfig { WoodBurnLife = short.MaxValue }, 1);
            Floor(world);
            world.SetGenerated(128, 1, Material.Fire);
            world.SetGenerated(129, 1, Material.Wood);
            world.SetGenerated(128, 2, Material.Wood);
            world.SetGenerated(127, 1, Material.Stone);
            world.SetGenerated(127, 2, Material.Stone);
            world.SetGenerated(129, 2, Material.Stone);
            for (var i = 0; i < 20 && world.BurnedWood == 0; i++)
            {
                world.Step();
            }

            Assert.That(world.BurnedWood, Is.GreaterThan(0));
            foreach (var (x, y) in new[] { (129, 1), (128, 2) })
            {
                if (world.At(x, y) == Material.Fire)
                {
                    Assert.That(world.LifeAt(x, y), Is.EqualTo(short.MaxValue), $"({x}, {y}) に燃え移った火");
                }
            }
            Assert.That(
                () => new SandConfig { WoodBurnLife = short.MaxValue + 1 }.Validate(),
                Throws.TypeOf<ArgumentOutOfRangeException>(),
                "short に入らない寿命は設定で拒否する（切り詰めない）");
        }

        [Test]
        public void WaterSpreadsIntoGapsNarrowerThanTheDispersion()
        {
            var config = new SandConfig();
            Assert.That(config.WaterDispersion, Is.GreaterThan(2), "既定の分散距離より狭い隙間で確かめる");
            var world = new SandWorld(config, 1);
            Floor(world);
            world.SetGenerated(99, 1, Material.Stone);
            world.SetGenerated(100, 1, Material.Water);
            world.SetGenerated(103, 1, Material.Stone);
            var visited = new bool[3];
            for (var i = 0; i < 20; i++)
            {
                world.Step();
                var found = 0;
                for (var x = 100; x <= 102; x++)
                {
                    if (world.At(x, 1) == Material.Water)
                    {
                        visited[x - 100] = true;
                        found++;
                    }
                }

                Assert.That(found, Is.EqualTo(1), "水は隙間の中に 1 セル");
            }

            Assert.That(visited[2], Is.True, "壁の手前（2 セル先）まで流れる");
            Assert.That(visited[0], Is.True, "戻ることもある");
        }

        [Test]
        public void FireAndWaterCancel()
        {
            var world = Empty();
            Floor(world);
            for (var x = 120; x < 136; x++)
            {
                world.SetGenerated(x, 1, Material.Water);
                world.SetGenerated(x, 2, Material.Fire);
            }

            for (var i = 0; i < 30; i++)
            {
                world.Step();
            }

            Assert.That(world.CountOf(Material.Fire), Is.Zero);
            Assert.That(world.CountOf(Material.Water), Is.LessThan(16));
        }

        [Test]
        public void TotalsAreConservedExceptReactions()
        {
            var run = new SandRun(new SandConfig(), 2026);
            var world = run.World;
            var initial = new int[6];
            for (var m = 1; m <= 5; m++)
            {
                initial[m] = world.CountOf((Material)m);
            }

            run.Paint(128, 80, 6, Material.Fire);
            run.Paint(60, 100, 6, Material.Water);
            run.Paint(200, 100, 6, Material.Sand);
            var edited = world.EditedCells;
            var afterEdit = new int[6];
            for (var m = 1; m <= 5; m++)
            {
                afterEdit[m] = world.CountOf((Material)m);
            }

            for (var i = 0; i < 900; i++)
            {
                run.Step();
            }

            for (var m = 1; m <= 5; m++)
            {
                var material = (Material)m;
                var expected = afterEdit[m] + world.Ledger.Created(material) - world.Ledger.Consumed(material);
                Assert.That(world.CountOf(material), Is.EqualTo(expected), $"{material} の総量");
            }

            Assert.That(edited, Is.GreaterThan(0));
            Assert.That(initial[(int)Material.Wood], Is.GreaterThan(0));
        }

        [Test]
        public void SameSeedSameHash()
        {
            var a = new SandRun(new SandConfig(), 42);
            var b = new SandRun(new SandConfig(), 42);
            var c = new SandRun(new SandConfig(), 43);
            foreach (var run in new[] { a, b, c })
            {
                run.Paint(128, 80, 5, Material.Fire);
                for (var i = 0; i < 300; i++)
                {
                    run.Step();
                }
            }

            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            Assert.That(a.Hash(), Is.Not.EqualTo(c.Hash()));
        }

        [Test]
        public void CloneContinuesIdentically()
        {
            var run = new SandRun(new SandConfig(), 7);
            run.Paint(128, 80, 5, Material.Fire);
            for (var i = 0; i < 100; i++)
            {
                run.Step();
            }

            var clone = run.Clone();
            for (var i = 0; i < 200; i++)
            {
                run.Step();
                clone.Step();
            }

            Assert.That(clone.Hash(), Is.EqualTo(run.Hash()));
        }

        [Test]
        public void ScanDirectionBiasIsSmall()
        {
            // 左右対称の砂の柱を崩し、左右の分布の差を測る。
            // 横走査を交互にし乱択を座標ハッシュにしたので、差は小さいはず。
            long totalDiff = 0;
            for (var seed = 1; seed <= 10; seed++)
            {
                var world = Empty(seed);
                Floor(world);
                for (var x = 124; x < 132; x++)
                {
                    for (var y = 1; y <= 40; y++)
                    {
                        world.SetGenerated(x, y, Material.Sand);
                    }
                }

                for (var i = 0; i < 400; i++)
                {
                    world.Step();
                }

                var left = 0;
                var right = 0;
                for (var x = 0; x < SandWorld.Width; x++)
                {
                    for (var y = 0; y < SandWorld.Height; y++)
                    {
                        if (world.At(x, y) != Material.Sand)
                        {
                            continue;
                        }

                        if (x < 128)
                        {
                            left++;
                        }
                        else
                        {
                            right++;
                        }
                    }
                }

                totalDiff += Math.Abs(left - right);
            }

            // 砂 320 個 × 10 シードで、平均の左右差が 5% 未満。
            Assert.That(totalDiff, Is.LessThan(320 * 10 / 20), $"左右差の合計 {totalDiff}");
        }

        [Test]
        public void TerrainHasAllMaterialsAndGoalsStartUnmet()
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                var run = new SandRun(new SandConfig(), seed);
                Assert.That(run.World.CountOf(Material.Sand), Is.GreaterThan(0), $"seed {seed}");
                Assert.That(run.World.CountOf(Material.Water), Is.GreaterThan(0), $"seed {seed}");
                Assert.That(run.World.CountOf(Material.Wood), Is.GreaterThan(0), $"seed {seed}");
                Assert.That(run.World.CountOf(Material.Stone), Is.GreaterThan(0), $"seed {seed}");
                Assert.That(run.Goal.All, Is.False, $"seed {seed} 開始時点で達成していない");
            }
        }

        [Test]
        public void SandPileHeightIgnoresFallingGrains()
        {
            var world = Empty();
            Floor(world);
            for (var y = 1; y <= 5; y++)
            {
                world.SetGenerated(99, y, Material.Stone);
                world.SetGenerated(100, y, Material.Sand);
                world.SetGenerated(101, y, Material.Stone);
            }

            Assert.That(world.SandPileHeight(), Is.EqualTo(6), "床から続く止まった砂の一番上");

            world.SetGenerated(100, 6, Material.Sand);
            world.SetGenerated(100, 7, Material.Sand);
            world.SetGenerated(100, 8, Material.Sand);
            Assert.That(world.SandPileHeight(), Is.EqualTo(7), "両脇の石で止まる砂は数え、斜め下に落ちられる砂の柱は数えない");

            world.SetGenerated(100, 50, Material.Sand);
            world.SetGenerated(140, 120, Material.Sand);
            Assert.That(world.SandPileHeight(), Is.EqualTo(7), "下に空気がある砂は数えない");

            for (var y = 1; y <= 8; y++)
            {
                world.SetGenerated(59, y, Material.Stone);
                world.SetGenerated(61, y, Material.Stone);
            }

            world.SetGenerated(60, 1, Material.Water);
            world.SetGenerated(60, 2, Material.Sand);
            world.SetGenerated(60, 3, Material.Stone);
            world.SetGenerated(60, 4, Material.Sand);
            world.SetGenerated(60, 5, Material.Sand);
            world.SetGenerated(60, 6, Material.Sand);
            world.SetGenerated(60, 7, Material.Sand);
            world.SetGenerated(60, 8, Material.Wood);
            Assert.That(world.SandPileHeight(), Is.EqualTo(8), "水や石をはさんでも続き、砂より上の物質は高さに数えない");
        }

        [Test]
        public void SandGoalNeedsAPileNotAGrainInTheAir()
        {
            var config = new SandConfig();
            var run = new SandRun(config, 2026);
            var x = 0;
            while (run.World.At(x, SandWorld.Height - 1) != Material.Air)
            {
                x++;
            }

            run.Paint(x, SandWorld.Height - 1, 0, Material.Sand);
            Assert.That(run.World.At(x, SandWorld.Height - 1), Is.EqualTo(Material.Sand));
            Assert.That(run.World.SandPileHeight(), Is.LessThan(config.SandGoalHeight));
            Assert.That(run.Goal.SandPiled, Is.False, "宙に塗った砂粒では砂山にならない");
            var before = run.World.SandPileHeight();
            for (var i = 0; i < 150; i++)
            {
                run.Paint(x, SandWorld.Height - 1, 0, Material.Sand);
                run.Step();
                Assert.That(run.Goal.SandPiled, Is.False, $"流れ落ちる砂の柱では砂山にならない（{i} Tick）");
            }

            Assert.That(run.World.At(x, SandWorld.Height / 2), Is.EqualTo(Material.Sand), "途切れない砂の柱がある");
            Assert.That(run.World.SandPileHeight(), Is.LessThanOrEqualTo(before), "柱の下の小さな山は初めの砂山より低い");
        }

        [Test]
        public void PaintOutsideAndRadiusValidation()
        {
            var world = Empty();
            Assert.That(world.Paint(-10, -10, 3, Material.Sand), Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Paint(0, 0, 99, Material.Sand));
            Assert.That(world.Paint(0, 0, 0, Material.Sand), Is.EqualTo(1));
            Assert.That(world.Paint(0, 0, 0, Material.Sand), Is.Zero, "同じ物質は数えない");
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SandWorld(new SandConfig { WaterDispersion = 0 }, 1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SandWorld(new SandConfig { FireLifeMin = 100, FireLifeMax = 50 }, 1));
        }

        private static int TopOf(SandWorld world, int x, Material material)
        {
            for (var y = SandWorld.Height - 1; y >= 0; y--)
            {
                if (world.At(x, y) == material)
                {
                    return y;
                }
            }

            return -1;
        }
    }
}
