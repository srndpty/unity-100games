using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>音源 1 つの聞こえ方。パン・音量は千分率、カットオフは Hz。</summary>
    public readonly struct SoundCue
    {
        public SoundCue(int panPermille, int gainPermille, int cutoffHz, int occlusions, int distanceUnits, int relativeYaw)
        {
            RelativeYaw = relativeYaw;
            PanPermille = panPermille;
            GainPermille = gainPermille;
            CutoffHz = cutoffHz;
            Occlusions = occlusions;
            DistanceUnits = distanceUnits;
        }

        /// <summary>
        /// 聞き手の正面から見た音源の方位（65536 で 1 周、右回りが正、−32768〜32767）。
        /// パン（その sin）は前後の区別を失うので、方向を指す表示はこちらを使う。
        /// </summary>
        public int RelativeYaw { get; }

        /// <summary>-1000 = 左端、0 = 中央、1000 = 右端。</summary>
        public int PanPermille { get; }

        public int GainPermille { get; }

        public int CutoffHz { get; }

        /// <summary>音源までの間に貫いた壁セルの数。</summary>
        public int Occlusions { get; }

        public int DistanceUnits { get; }
    }

    /// <summary>
    /// 受け付けた反響ピン 1 回：受け付けた時点の問・向きと、そこで測った壁までの距離。
    /// 同じ Tick にゴールへ着いて次の問へ移っても、この値は受け付けた時点のまま残る。
    /// </summary>
    public readonly struct PingEvent
    {
        public PingEvent(int stage, int yaw, int distance)
        {
            Stage = stage;
            Yaw = yaw;
            Distance = distance;
        }

        public int Stage { get; }

        public int Yaw { get; }

        public int Distance { get; }

        public EchoReturn Echo => Acoustics.ReturnOf(Distance);
    }

    /// <summary>反響ピンの返りの音。届く壁がなければ鳴らない（音量 0）。</summary>
    public readonly struct EchoReturn
    {
        public EchoReturn(int delayMs, int gainPermille)
        {
            DelayMs = delayMs;
            GainPermille = gainPermille;
        }

        /// <summary>ピンを鳴らしてから返りの音が鳴るまで（ミリ秒）。</summary>
        public int DelayMs { get; }

        public int GainPermille { get; }

        public bool Audible => GainPermille > 0;
    }

    /// <summary>
    /// 空間音響の抽象化。距離減衰・定位（パン）・遮蔽による減衰と帯域を
    /// Core の純粋関数で計算する。Unity 層は結果を音量・パン・ローパスへ写すだけ。
    /// </summary>
    public static class Acoustics
    {
        /// <summary>固定小数点の 1m（1 セル = 2m = Maze.CellUnits）。</summary>
        public const int UnitsPerMeter = Maze.CellUnits / 2;

        /// <summary>反響ピンが届く距離（固定小数点、10m）。</summary>
        public const int PingRangeUnits = 40960;

        /// <summary>返りの音の最短の遅れ（ミリ秒）。</summary>
        public const int EchoBaseDelayMs = 80;

        /// <summary>壁が 1m 遠いごとに増える遅れ（ミリ秒）。実際の音速より大きく誇張して聞き分けやすくする。</summary>
        public const int EchoDelayPerMeterMs = 60;

        /// <summary>反響ピンの音（返りも同じ音）の長さ（ミリ秒）。Unity の合成音はこの長さで作る。</summary>
        public const int PingSoundMs = 250;

        /// <summary>最も遅い返り（届く範囲の端の壁）が鳴り終わるまで（ミリ秒）。</summary>
        public static int LongestEchoMs => ReturnOf(PingRangeUnits - 1).DelayMs + PingSoundMs;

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

            gain = Math.Max(gain, config.MinGainPermille);
            cutoff = Math.Max(cutoff, config.MinCutoffHz);
            return new SoundCue(pan, gain, cutoff, occlusions, distance, relative);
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

        /// <summary>
        /// 反響距離から返りの音を決める。近い壁ほど早く大きく返り、届かなければ鳴らない。
        /// </summary>
        public static EchoReturn ReturnOf(int distanceUnits)
        {
            if (distanceUnits < 0 || distanceUnits >= PingRangeUnits)
            {
                return new EchoReturn(0, 0);
            }

            var delay = EchoBaseDelayMs + (int)((long)distanceUnits * EchoDelayPerMeterMs / UnitsPerMeter);
            var gain = 1000 - (int)((long)distanceUnits * 750 / PingRangeUnits);
            return new EchoReturn(delay, gain);
        }

        private static int SignedAngle(int angle)
        {
            var normalized = Trig.Normalize(angle);
            return normalized >= Trig.FullTurn / 2 ? normalized - Trig.FullTurn : normalized;
        }
    }
}
