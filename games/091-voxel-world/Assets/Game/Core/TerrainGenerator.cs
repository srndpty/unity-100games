using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// シードから決定的に地形を作る。高さはワールド座標の関数（格子点の値を補間）なので、
    /// チャンク境界をまたいでも連続する。木もワールド全体に置くので、境界で欠けない。
    /// </summary>
    public static class TerrainGenerator
    {
        /// <summary>地表の高さの下限・上限（ブロック座標の y）。</summary>
        public const int MinHeight = 7;
        public const int MaxHeight = 19;

        /// <summary>この高さ以下の地表は砂になる。</summary>
        public const int SandHeight = 9;

        /// <summary>高さの格子の間隔（ブロック）。</summary>
        private const int Lattice = 12;

        /// <summary>スポーン地点の列。ワールドの中央。</summary>
        public const int SpawnX = VoxelWorld.SizeX / 2;
        public const int SpawnZ = VoxelWorld.SizeZ / 2;

        /// <summary>スポーンの周りで木を置かない半径。</summary>
        private const int SpawnClearRadius = 3;

        public static VoxelWorld Generate(int seed)
        {
            var world = new VoxelWorld();
            for (var z = 0; z < VoxelWorld.SizeZ; z++)
            {
                for (var x = 0; x < VoxelWorld.SizeX; x++)
                {
                    var height = HeightAt(seed, x, z);
                    for (var y = 0; y <= height; y++)
                    {
                        world.SetGenerated(x, y, z, LayerKind(height, y));
                    }
                }
            }

            PlantTrees(seed, world);
            EnsureAllKinds(seed, world);
            return world;
        }

        /// <summary>地表の高さ。チャンク境界でも連続する（ワールド座標だけの関数）。</summary>
        public static int HeightAt(int seed, int x, int z)
        {
            var lx = FloorDiv(x, Lattice);
            var lz = FloorDiv(z, Lattice);
            var fx = x - (lx * Lattice);
            var fz = z - (lz * Lattice);
            var v00 = LatticeValue(seed, lx, lz);
            var v10 = LatticeValue(seed, lx + 1, lz);
            var v01 = LatticeValue(seed, lx, lz + 1);
            var v11 = LatticeValue(seed, lx + 1, lz + 1);
            // 滑らかな補間（smoothstep を整数で）。fx は 0..Lattice-1。
            var sx = Smooth(fx);
            var sz = Smooth(fz);
            var top = Lerp(v00, v10, sx);
            var bottom = Lerp(v01, v11, sx);
            var value = Lerp(top, bottom, sz);
            // value は 0..255。MinHeight..MaxHeight へ写す。
            return MinHeight + ((value * (MaxHeight - MinHeight + 1)) / 256);
        }

        /// <summary>
        /// 安全なスポーン位置（足元の単位座標）。編集した世界でも、体が世界の中に収まり、固体と重ならず、
        /// 足元に固体がある所だけを返す。スポーンの列から近い順（チェビシェフ距離の輪、輪の中は z → x の昇順）に
        /// 列を調べ、列の一番上の固体の上に体が入る最初の列の中央に立たせる。体の幅は 1 ブロックより狭いので、
        /// 列の上が空気なら他の列とは重ならない。どの列も天井まで埋まっていたら false（位置は 0）。
        /// </summary>
        public static bool TryFindSafeSpawn(VoxelWorld world, out int x, out int y, out int z)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            var unit = VoxelConfig.UnitsPerBlock;
            var radiusLimit = Math.Max(VoxelWorld.SizeX, VoxelWorld.SizeZ);
            for (var radius = 0; radius <= radiusLimit; radius++)
            {
                for (var dz = -radius; dz <= radius; dz++)
                {
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != radius) { continue; }
                        var column = SpawnX + dx;
                        var row = SpawnZ + dz;
                        if (!VoxelWorld.Contains(column, 0, row)) { continue; }
                        var feet = (world.SurfaceY(column, row) + 1) * unit;
                        if (feet <= 0 || feet + PlayerBody.Height > VoxelWorld.SizeY * unit) { continue; }
                        x = (column * unit) + (unit / 2);
                        y = feet;
                        z = (row * unit) + (unit / 2);
                        return true;
                    }
                }
            }

            x = 0;
            y = 0;
            z = 0;
            return false;
        }

        private static BlockKind LayerKind(int height, int y)
        {
            if (y == height)
            {
                return height <= SandHeight ? BlockKind.Sand : BlockKind.Grass;
            }

            if (y >= height - 3)
            {
                return height <= SandHeight ? BlockKind.Sand : BlockKind.Dirt;
            }

            return BlockKind.Stone;
        }

        private static void PlantTrees(int seed, VoxelWorld world)
        {
            for (var z = 2; z < VoxelWorld.SizeZ - 2; z++)
            {
                for (var x = 2; x < VoxelWorld.SizeX - 2; x++)
                {
                    if (Math.Abs(x - SpawnX) <= SpawnClearRadius && Math.Abs(z - SpawnZ) <= SpawnClearRadius)
                    {
                        continue;
                    }

                    var height = HeightAt(seed, x, z);
                    if (world.Get(x, height, z) != BlockKind.Grass) { continue; }
                    var roll = Hash(seed, x, z, 0x7E57);
                    if (roll % 90 != 0) { continue; }
                    PlantTree(world, x, height + 1, z, 4 + (int)((roll >> 8) % 2));
                }
            }
        }

        private static void PlantTree(VoxelWorld world, int x, int baseY, int z, int trunkHeight)
        {
            var top = baseY + trunkHeight - 1;
            for (var dy = -2; dy <= 1; dy++)
            {
                var radius = dy <= -1 ? 2 : 1;
                for (var dz = -radius; dz <= radius; dz++)
                {
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (dx == 0 && dz == 0 && dy <= 0) { continue; }
                        if (Math.Abs(dx) == radius && Math.Abs(dz) == radius && dy == 1) { continue; }
                        var px = x + dx;
                        var py = top + dy;
                        var pz = z + dz;
                        if (world.Get(px, py, pz) == BlockKind.Air)
                        {
                            world.SetGenerated(px, py, pz, BlockKind.Leaves);
                        }
                    }
                }
            }

            for (var y = baseY; y <= top; y++)
            {
                world.SetGenerated(x, y, z, BlockKind.Log);
            }
        }

        /// <summary>
        /// 目標「6 種すべてを採掘する」がどのシードでも達成できるよう、欠けた種類を補う。
        /// 砂が無ければ一番低い列の地表を砂にし、木が無ければスポーンの近くに 1 本植える。
        /// </summary>
        private static void EnsureAllKinds(int seed, VoxelWorld world)
        {
            var counts = world.CountByKind();
            if (counts[(int)BlockKind.Sand] == 0)
            {
                var bestX = SpawnX;
                var bestZ = SpawnZ;
                var bestHeight = int.MaxValue;
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x++)
                    {
                        var height = HeightAt(seed, x, z);
                        if (height < bestHeight)
                        {
                            bestHeight = height;
                            bestX = x;
                            bestZ = z;
                        }
                    }
                }

                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var x = bestX + dx;
                        var z = bestZ + dz;
                        if (!VoxelWorld.Contains(x, 0, z)) { continue; }
                        var surface = world.SurfaceY(x, z);
                        if (surface > 0 && world.Get(x, surface, z) == BlockKind.Grass)
                        {
                            world.SetGenerated(x, surface, z, BlockKind.Sand);
                        }
                    }
                }
            }

            counts = world.CountByKind();
            if (counts[(int)BlockKind.Log] == 0 || counts[(int)BlockKind.Leaves] == 0)
            {
                var x = SpawnX + SpawnClearRadius + 2;
                var z = SpawnZ;
                var surface = world.SurfaceY(x, z);
                PlantTree(world, x, surface + 1, z, 4);
            }
        }

        private static int LatticeValue(int seed, int lx, int lz) =>
            (int)(Hash(seed, lx, lz, 0x1A77) & 0xFF);

        /// <summary>smoothstep。t は 0..Lattice-1、結果は 0..256。</summary>
        private static int Smooth(int t)
        {
            // s = t / Lattice、3s² - 2s³ を 256 倍して整数で。
            var s = (t * 256) / Lattice;
            return (s * s * (768 - (2 * s))) / 65536;
        }

        private static int Lerp(int a, int b, int t256) => a + (((b - a) * t256) / 256);

        private static int FloorDiv(int value, int divisor) =>
            value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

        /// <summary>座標とシードからの決定的なハッシュ（用途ごとに salt を変える）。</summary>
        private static uint Hash(int seed, int x, int z, int salt)
        {
            var random = new SeededRandom(unchecked(seed ^ (x * 0x1F123BB5) ^ (z * 0x5F356495) ^ salt));
            return random.NextUInt();
        }
    }
}
