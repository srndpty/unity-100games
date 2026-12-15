using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>編集した世界での復帰（R）、設定の境界、進行の複製、戻した状態の整合。</summary>
    public sealed class LifecycleTests
    {
        private const int Unit = VoxelConfig.UnitsPerBlock;

        private static VoxelInput Input(
            int forward = 0, bool jumpHeld = false, bool jumpPressed = false, bool respawn = false) =>
            new(0, forward, jumpHeld, jumpPressed, false, false, false, false, 0, 0, 0, respawn);

        /// <summary>シード 42 の世界に <paramref name="edits"/> を当て、生成時のスポーンに立たせた進行。</summary>
        private static VoxelRun RestoredAtSpawn(Dictionary<int, BlockKind> edits, VoxelConfig? config = null)
        {
            var world = TerrainGenerator.Generate(42);
            Assert.That(TerrainGenerator.TryFindSafeSpawn(world, out var x, out var y, out var z), Is.True);
            var run = VoxelRun.Restore(
                config ?? new VoxelConfig(), 42, edits, x, y, z, 0, 0, BlockKind.Grass,
                0, 0, false, new bool[BlockTiles.KindCount + 1], 0, -1);
            Assert.That(run.Inconsistency(), Is.Null);
            return run;
        }

        private static void AssertSafe(VoxelRun run, string label)
        {
            Assert.That(run.Inconsistency(), Is.Null, label);
            run.PlayerPosition(out var x, out var y, out var z);
            var body = new PlayerBody(x, y, z);
            Assert.That(body.InsideWorld(), Is.True, label);
            Assert.That(body.OverlapsSolid(run.World), Is.False, label);
            Assert.That(run.World.IsSolid(x / Unit, (y / Unit) - 1, z / Unit), Is.True, $"{label}：足元に支え");
        }

        /// <summary>スポーンの列を天井（y=31）まで、または y=30 まで積むと、その列の上には体が入らない。隣の列へ戻る。</summary>
        [TestCase(VoxelWorld.SizeY - 1)]
        [TestCase(VoxelWorld.SizeY - 2)]
        public void RespawnAvoidsSpawnColumnStackedToTheCeiling(int top)
        {
            var world = TerrainGenerator.Generate(42);
            var edits = new Dictionary<int, BlockKind>();
            for (var y = world.SurfaceY(TerrainGenerator.SpawnX, TerrainGenerator.SpawnZ) + 1; y <= top; y++)
            {
                edits[VoxelWorld.IndexOf(TerrainGenerator.SpawnX, y, TerrainGenerator.SpawnZ)] = BlockKind.Stone;
            }

            // 自機は柱から離れた列に置いてから戻す。
            var surface = world.SurfaceY(TerrainGenerator.SpawnX + 3, TerrainGenerator.SpawnZ);
            var run = VoxelRun.Restore(
                new VoxelConfig(), 42, edits,
                ((TerrainGenerator.SpawnX + 3) * Unit) + (Unit / 2), (surface + 1) * Unit, (TerrainGenerator.SpawnZ * Unit) + (Unit / 2),
                0, 0, BlockKind.Grass, 0, 0, false, new bool[BlockTiles.KindCount + 1], 0, -1);
            run.Step(Input(respawn: true));
            Assert.That(run.Events[0].Kind, Is.EqualTo(RunEventKind.Respawned));
            run.PlayerPosition(out var x, out _, out var z);
            Assert.That((x / Unit, z / Unit), Is.Not.EqualTo((TerrainGenerator.SpawnX, TerrainGenerator.SpawnZ)), "柱の上には置かない");
            Assert.That(System.Math.Max(System.Math.Abs((x / Unit) - TerrainGenerator.SpawnX), System.Math.Abs((z / Unit) - TerrainGenerator.SpawnZ)), Is.EqualTo(1), "近い輪から探す");
            AssertSafe(run, $"top={top}");
            for (var i = 0; i < 60; i++)
            {
                run.Step(VoxelInput.None);
                AssertSafe(run, $"top={top} 戻った後 {i}");
            }

            Assert.That(run.PlayerGrounded, Is.True);
        }

        /// <summary>頭の上がちょうど体の高さ（2 ブロック）だけ空いている列には立てる。</summary>
        [Test]
        public void RespawnStandsUnderTheCeilingWhenTheBodyFits()
        {
            var world = TerrainGenerator.Generate(42);
            var edits = new Dictionary<int, BlockKind>();
            var limit = VoxelWorld.SizeY - 3;
            for (var y = world.SurfaceY(TerrainGenerator.SpawnX, TerrainGenerator.SpawnZ) + 1; y <= limit; y++)
            {
                edits[VoxelWorld.IndexOf(TerrainGenerator.SpawnX, y, TerrainGenerator.SpawnZ)] = BlockKind.Dirt;
            }

            var run = VoxelRun.Restore(
                new VoxelConfig(), 42, edits, ((TerrainGenerator.SpawnX + 3) * Unit) + (Unit / 2),
                (world.SurfaceY(TerrainGenerator.SpawnX + 3, TerrainGenerator.SpawnZ) + 1) * Unit, (TerrainGenerator.SpawnZ * Unit) + (Unit / 2),
                0, 0, BlockKind.Grass, 0, 0, false, new bool[BlockTiles.KindCount + 1], 0, -1);
            run.Step(Input(respawn: true));
            run.PlayerPosition(out var x, out var y2, out var z);
            Assert.That((x / Unit, y2 / Unit, z / Unit), Is.EqualTo((TerrainGenerator.SpawnX, limit + 1, TerrainGenerator.SpawnZ)));
            AssertSafe(run, "天井の下");
        }

        /// <summary>全ての列が天井まで埋まっていたら、動かさずに理由付きで断る。</summary>
        [Test]
        public void RespawnIsRefusedWhenNoColumnFits()
        {
            var edits = new Dictionary<int, BlockKind>();
            for (var z = 0; z < VoxelWorld.SizeZ; z++)
            {
                for (var x = 0; x < VoxelWorld.SizeX; x++)
                {
                    edits[VoxelWorld.IndexOf(x, VoxelWorld.SizeY - 1, z)] = BlockKind.Stone;
                }
            }

            var run = RestoredAtSpawn(edits);
            run.PlayerPosition(out var x0, out var y0, out var z0);
            run.Step(Input(respawn: true));
            Assert.That(run.Events[0].Kind, Is.EqualTo(RunEventKind.Refused));
            Assert.That(run.Events[0].Refusal, Is.EqualTo(EditRefusal.NoSafeSpawn));
            run.PlayerPosition(out var x1, out var y1, out var z1);
            Assert.That((x1, z1), Is.EqualTo((x0, z0)));
            Assert.That(y1, Is.LessThanOrEqualTo(y0));
            Assert.That(TerrainGenerator.TryFindSafeSpawn(run.World, out _, out _, out _), Is.False);
        }

        /// <summary>空中で押したジャンプの先行入力を、戻った後の着地に持ち越さない。</summary>
        [Test]
        public void RespawnInMidAirDoesNotCarryJumpBuffer()
        {
            var run = RestoredAtSpawn(new Dictionary<int, BlockKind>());
            for (var i = 0; i < 120 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.Step(Input(jumpHeld: true, jumpPressed: true));
            for (var i = 0; i < 12; i++)
            {
                run.Step(Input(jumpHeld: true));
            }

            Assert.That(run.PlayerGrounded, Is.False);
            run.Step(Input(jumpHeld: true, jumpPressed: true)); // 空中で押す：先行入力だけが残る
            run.Step(Input(respawn: true));
            run.PlayerPosition(out _, out var spawnY, out _);
            for (var i = 0; i < 30; i++)
            {
                run.Step(VoxelInput.None);
                run.PlayerPosition(out _, out var y, out _);
                Assert.That(y, Is.LessThanOrEqualTo(spawnY), $"戻った後 {i} Tick で跳ばない");
            }

            Assert.That(run.PlayerGrounded, Is.True);
        }

        /// <summary>先行入力 0（とコヨーテ 0）でも、接地中に押せば跳べる。</summary>
        [TestCase(0, 0)]
        [TestCase(0, 6)]
        [TestCase(1, 0)]
        public void JumpWorksWithoutBuffer(int buffer, int coyote)
        {
            var config = new VoxelConfig { JumpBufferTicks = buffer, CoyoteTicks = coyote };
            var run = RestoredAtSpawn(new Dictionary<int, BlockKind>(), config);
            for (var i = 0; i < 120 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            run.PlayerPosition(out _, out var startY, out _);
            run.Step(Input(jumpHeld: true, jumpPressed: true));
            var peak = startY;
            for (var i = 0; i < 40; i++)
            {
                run.Step(Input(jumpHeld: true));
                run.PlayerPosition(out _, out var y, out _);
                peak = System.Math.Max(peak, y);
            }

            Assert.That(peak - startY, Is.GreaterThan(Unit), "1 ブロックより高く跳ぶ");
        }

        /// <summary>
        /// 接地・上昇・落下・段差に当たっている、のどの瞬間に複製しても、複製は元と同じ状態（接地を含む）で、
        /// 以後同じ入力で同じハッシュをたどる。比べる相手は同じ入力で進めた別の進行。
        /// </summary>
        [Test]
        public void CloneMatchesInEveryMotionState()
        {
            var a = new VoxelRun(new VoxelConfig(), 2026);
            var b = new VoxelRun(new VoxelConfig(), 2026);
            var random = new SeededRandom(7);
            var inputs = new List<VoxelInput>();
            for (var i = 0; i < 400; i++)
            {
                var jump = random.Next(9) == 0;
                inputs.Add(new VoxelInput(
                    random.Next(3) - 1, random.Next(4) == 0 ? 0 : 1, jump || random.Next(3) == 0, jump,
                    false, false, false, false, 0, random.Next(401) - 200, 0, false));
            }

            var grounded = 0;
            var airborne = 0;
            for (var i = 0; i < 360; i++)
            {
                a.Step(inputs[i]);
                b.Step(inputs[i]);
                if (i % 3 != 0) { continue; }
                var clone = a.Clone();
                Assert.That(clone.PlayerGrounded, Is.EqualTo(a.PlayerGrounded), $"Tick {i}");
                Assert.That(clone.StateHash(), Is.EqualTo(a.StateHash()), $"Tick {i}");
                if (a.PlayerGrounded) { grounded++; } else { airborne++; }
                var reference = b.Clone();
                for (var j = i + 1; j < i + 40; j++)
                {
                    clone.Step(inputs[j]);
                    reference.Step(inputs[j]);
                    Assert.That(clone.StateHash(), Is.EqualTo(reference.StateHash()), $"Tick {i} から {j}");
                }
            }

            Assert.That(grounded, Is.GreaterThan(10), "接地の瞬間も複製した");
            Assert.That(airborne, Is.GreaterThan(10), "空中の瞬間も複製した");
        }

        /// <summary>接地中の複製は、そのまま次の Tick も段差を登れる（接地を落とすと登れない）。</summary>
        [Test]
        public void GroundedCloneKeepsStepUp()
        {
            var a = new VoxelRun(new VoxelConfig(), 2026);
            var b = new VoxelRun(new VoxelConfig(), 2026);
            for (var i = 0; i < 300; i++)
            {
                var input = Input(forward: 1);
                a.Step(input);
                var clone = b.Clone();
                b.Step(input);
                clone.Step(input);
                Assert.That(clone.StateHash(), Is.EqualTo(b.StateHash()), $"Tick {i}");
                Assert.That(b.StateHash(), Is.EqualTo(a.StateHash()));
            }
        }

        [Test]
        public void InconsistencyFindsBodyAndGoalProblems()
        {
            var world = TerrainGenerator.Generate(42);
            Assert.That(TerrainGenerator.TryFindSafeSpawn(world, out var x, out var y, out var z), Is.True);
            var kinds = new bool[BlockTiles.KindCount + 1];
            VoxelRun Make(int px, int py, int pz, int mined = 0, int placed = 0, bool across = false, bool[]? minedKinds = null, long tick = 10, long goalTick = -1) =>
                VoxelRun.Restore(new VoxelConfig(), 42, new Dictionary<int, BlockKind>(), px, py, pz, 0, 0, BlockKind.Grass,
                    mined, placed, across, minedKinds ?? kinds, tick, goalTick);

            Assert.That(Make(x, y, z).Inconsistency(), Is.Null);
            Assert.That(Make(0, y, z).Inconsistency(), Is.Not.Null, "x=0 で体の半分が外");
            Assert.That(Make(x, 0, z).Inconsistency(), Is.Not.Null, "最下層に埋まる");
            Assert.That(Make(x, VoxelWorld.SizeY * Unit, z).Inconsistency(), Is.Not.Null, "天井より上");
            Assert.That(Make(x, y - Unit, z).Inconsistency(), Is.Not.Null, "地面の中");
            var one = new bool[BlockTiles.KindCount + 1];
            one[1] = true;
            one[2] = true;
            Assert.That(Make(x, y, z, mined: 1, minedKinds: one).Inconsistency(), Is.Not.Null, "種類が数より多い");
            Assert.That(Make(x, y, z, across: true).Inconsistency(), Is.Not.Null, "置かずに境界");
            Assert.That(Make(x, y, z, goalTick: 3).Inconsistency(), Is.Not.Null, "未達成なのに達成 Tick");
            var all = new bool[BlockTiles.KindCount + 1];
            for (var k = 1; k <= BlockTiles.KindCount; k++) { all[k] = true; }
            Assert.That(Make(x, y, z, 6, 20, true, all, 10, -1).Inconsistency(), Is.Not.Null, "達成したのに達成 Tick なし");
            Assert.That(Make(x, y, z, 6, 20, true, all, 10, 10).Inconsistency(), Is.Not.Null, "達成 Tick が今以後");
            Assert.That(Make(x, y, z, 6, 20, true, all, 10, 9).Inconsistency(), Is.Null);
        }
    }
}
