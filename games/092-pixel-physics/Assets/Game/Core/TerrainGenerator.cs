using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// シードから決定的に初期地形を作る。
    /// 石の丘、木の小屋、砂の山、水のたまる石の器を置く。
    /// </summary>
    public static class TerrainGenerator
    {
        public static SandWorld Generate(SandConfig config, int seed)
        {
            var world = new SandWorld(config, seed);
            var rng = new SeededRandom(seed);

            // 石の地面。なだらかな丘（値ノイズの補間）。
            var heights = new int[SandWorld.Width];
            var lattice = new int[(SandWorld.Width / 32) + 2];
            for (var i = 0; i < lattice.Length; i++)
            {
                lattice[i] = 10 + rng.Range(0, 14);
            }

            for (var x = 0; x < SandWorld.Width; x++)
            {
                var cell = x / 32;
                var frac = (x % 32) / 32.0;
                var smooth = frac * frac * (3 - (2 * frac));
                var height = (int)(lattice[cell] + ((lattice[cell + 1] - lattice[cell]) * smooth));
                heights[x] = height;
                for (var y = 0; y < height; y++)
                {
                    world.SetGenerated(x, y, Material.Stone);
                }
            }

            // 水の器：左側に石の壁で囲んだ窪みを作り、水を少し入れる。
            var basinX = 18 + rng.Range(0, 10);
            var basinW = 44;
            var basinFloor = heights[basinX] + 2;
            for (var x = basinX; x < basinX + basinW; x++)
            {
                for (var y = 0; y < basinFloor; y++)
                {
                    world.SetGenerated(x, y, Material.Stone);
                }

                for (var y = basinFloor; y < basinFloor + 5; y++)
                {
                    world.SetGenerated(x, y, Material.Air);
                }
            }

            for (var y = basinFloor; y < basinFloor + 22; y++)
            {
                world.SetGenerated(basinX - 1, y, Material.Stone);
                world.SetGenerated(basinX + basinW, y, Material.Stone);
            }

            for (var x = basinX + 2; x < basinX + basinW - 2; x++)
            {
                for (var y = basinFloor; y < basinFloor + 4; y++)
                {
                    world.SetGenerated(x, y, Material.Water);
                }
            }

            // 木の小屋：中央付近に壁と屋根。
            var hutX = 104 + rng.Range(0, 16);
            var hutFloor = heights[hutX + 14];
            for (var x = hutX; x < hutX + 30; x++)
            {
                for (var y = 0; y < hutFloor; y++)
                {
                    world.SetGenerated(x, y, Material.Stone);
                }
            }

            for (var y = hutFloor; y < hutFloor + 20; y++)
            {
                world.SetGenerated(hutX, y, Material.Wood);
                world.SetGenerated(hutX + 29, y, Material.Wood);
            }

            for (var x = hutX - 2; x < hutX + 32; x++)
            {
                world.SetGenerated(x, hutFloor + 20, Material.Wood);
            }

            for (var x = hutX + 8; x < hutX + 22; x++)
            {
                for (var y = hutFloor; y < hutFloor + 4; y++)
                {
                    world.SetGenerated(x, y, Material.Wood);
                }
            }

            // 砂の山：右側に三角形に積む。
            var pileX = 196 + rng.Range(0, 16);
            var pileBase = heights[pileX];
            for (var dy = 0; dy < 18; dy++)
            {
                var half = 18 - dy;
                for (var x = pileX - half; x <= pileX + half; x++)
                {
                    if (SandWorld.Contains(x, pileBase + dy))
                    {
                        world.SetGenerated(x, pileBase + dy, Material.Sand);
                    }
                }
            }

            return world;
        }
    }
}
