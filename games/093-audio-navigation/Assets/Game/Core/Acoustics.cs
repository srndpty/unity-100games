using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>音源 1 つの聞こえ方。パン・音量は千分率、カットオフは Hz。</summary>
    public readonly struct SoundCue
    {
        public SoundCue(int panPermille, int gainPermille, int cutoffHz, int occlusions, int distanceUnits)
        {
            PanPermille = panPermille;
            GainPermille = gainPermille;
            CutoffHz = cutoffHz;
            Occlusions = occlusions;
            DistanceUnits = distanceUnits;
        }

        /// <summary>-1000 = 左端、0 = 中央、1000 = 右端。</summary>
        public int PanPermille { get; }

        public int GainPermille { get; }

        public int CutoffHz { get; }

        /// <summary>音源までの間に貫いた壁セルの数。</summary>
        public int Occlusions { get; }

        public int DistanceUnits { get; }
    }

    /// <summary>
    /// 空間音響の抽象化。距離減衰・定位（パン）・遮蔽による減衰と帯域を
    /// Core の純粋関数で計算する。Unity 層は結果を音量・パン・ローパスへ写すだけ。
    /// </summary>
    public static class Acoustics
    {
        /// <summary>
        /// 聞き手（位置と向き yaw。0 = +Z、右回り）から見た音源の聞こえ方。
        /// </summary>
        public static SoundCue Cue(
            EchoConfig config, Maze maze,
            int listenerX, int listenerZ, int yaw,
            int sourceX, int sourceZ)
        {
            var dx = sourceX - listenerX;
            var dz = sourceZ - listenerZ;
            var distance = (int)Math.Sqrt(((long)dx * dx) + ((long)dz * dz));

            // 相対方位：前 = 0、右 = +1/4 回転。
            var bearing = Trig.Atan2(dx, dz, yaw);
            var relative = SignedAngle(bearing - yaw);
            var pan = Trig.Sin(relative) * 1000 / Trig.One;

            // 距離減衰：1m で最大、距離に反比例（下限あり）。
            var gain = distance <= 4096 ? 1000 : (int)(4096000L / distance);
            gain = Math.Max(gain, 20);

            // 前後は帯域の微差で表す（後ろは少しこもる）。
            var frontness = Trig.Cos(relative);
            var cutoff = config.OpenCutoffHz * (3 * Trig.One + frontness) / (4 * Trig.One);

            var occlusions = CountOcclusions(maze, listenerX, listenerZ, sourceX, sourceZ);
            for (var i = 0; i < occlusions; i++)
            {
                gain = gain * config.OcclusionGainPermille / 1000;
                cutoff = cutoff * config.OcclusionCutoffPermille / 1000;
            }

            cutoff = Math.Max(cutoff, 200);
            return new SoundCue(pan, gain, cutoff, occlusions, distance);
        }

        /// <summary>
        /// 聞き手から音源へ引いた線が貫く壁セルの数（DDA）。
        /// 聞き手と音源のいるセルは数えない。
        /// </summary>
        public static int CountOcclusions(Maze maze, int fromX, int fromZ, int toX, int toZ)
        {
            var startCellX = Maze.CellOf(fromX);
            var startCellZ = Maze.CellOf(fromZ);
            var endCellX = Maze.CellOf(toX);
            var endCellZ = Maze.CellOf(toZ);
            if (startCellX == endCellX && startCellZ == endCellZ)
            {
                return 0;
            }

            var dx = toX - fromX;
            var dz = toZ - fromZ;
            var stepX = Math.Sign(dx);
            var stepZ = Math.Sign(dz);
            var cellX = startCellX;
            var cellZ = startCellZ;
            var count = 0;
            var guard = maze.Size * 4;
            while ((cellX != endCellX || cellZ != endCellZ) && guard-- > 0)
            {
                // 次の格子境界までのパラメータを分数のまま比べる。
                var nextX = stepX > 0 ? (cellX + 1) * Maze.CellUnits : cellX * Maze.CellUnits;
                var nextZ = stepZ > 0 ? (cellZ + 1) * Maze.CellUnits : cellZ * Maze.CellUnits;
                var crossX = stepX != 0 && (stepZ == 0 ||
                    Math.Abs((long)(nextX - fromX) * dz) <= Math.Abs((long)(nextZ - fromZ) * dx));
                if (crossX)
                {
                    cellX += stepX;
                }
                else
                {
                    cellZ += stepZ;
                }

                if ((cellX != endCellX || cellZ != endCellZ) && maze.IsWall(cellX, cellZ))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// 反響ピン：向きの先の壁までの距離（固定小数点）。届かなければ上限を返す。
        /// </summary>
        public static int EchoDistance(Maze maze, int x, int z, int yaw, int maxUnits)
        {
            var dirX = Trig.Sin(yaw);
            var dirZ = Trig.Cos(yaw);
            var step = 256;
            for (var travelled = step; travelled <= maxUnits; travelled += step)
            {
                var px = x + (int)((long)dirX * travelled / Trig.One);
                var pz = z + (int)((long)dirZ * travelled / Trig.One);
                if (maze.IsWall(Maze.CellOf(px), Maze.CellOf(pz)))
                {
                    return travelled;
                }
            }

            return maxUnits;
        }

        private static int SignedAngle(int angle)
        {
            var normalized = Trig.Normalize(angle);
            return normalized >= Trig.FullTurn / 2 ? normalized - Trig.FullTurn : normalized;
        }
    }
}
