using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>ヒット部位の種別。</summary>
    public enum HitZone
    {
        None = 0,
        Obstacle = 1,
        Body = 2,
        Head = 3,
    }

    /// <summary>敵 1 体の 3D 部位別ヒットボックス（胴体と頭部）。</summary>
    public readonly struct TargetHitbox
    {
        public const int BodyHalfWidth = 77; // 0.30m（幅 0.60m）
        public const int BodyMaxZ = 346;     // 1.35m
        public const int HeadHalfWidth = 51; // 0.20m（幅 0.40m）
        public const int HeadMinZ = 346;     // 1.35m
        public const int HeadMaxZ = 461;     // 1.80m

        public TargetHitbox(int targetId, Vec2i positionXY)
        {
            TargetId = targetId;
            Body = Box3i.FromCenterXY(positionXY.X, positionXY.Y, BodyHalfWidth, 0, BodyMaxZ);
            Head = Box3i.FromCenterXY(positionXY.X, positionXY.Y, HeadHalfWidth, HeadMinZ, HeadMaxZ);
        }

        public int TargetId { get; }

        public Box3i Body { get; }

        public Box3i Head { get; }
    }

    /// <summary>
    /// 純粋な視線 Raycast の結果。反動・拡散を一切含まない幾何学的見通し情報。
    /// HUD の照準ターゲット表示・距離表示、および敵 AI の視認判定に使う。
    /// </summary>
    public readonly struct SightHit
    {
        public SightHit(HitZone zone, int targetId, Vec3i point, int distanceUnits)
        {
            Zone = zone;
            TargetId = targetId;
            Point = point;
            DistanceUnits = distanceUnits;
        }

        public HitZone Zone { get; }

        public int TargetId { get; }

        public Vec3i Point { get; }

        public int DistanceUnits { get; }

        public bool HitEnemy => Zone == HitZone.Head || Zone == HitZone.Body;
    }

    /// <summary>
    /// 視線 Raycast モジュール（射撃判定の 1 段目）。
    /// 3D 整数スラブ法（Liang–Barsky）で遮蔽物（フル壁・腰高カバー）と対象部位への見通しを判定する。
    /// </summary>
    public static class SightRaycast
    {
        /// <summary>2 点間（閉線分）がマップ上の遮蔽物で遮られずに見通せるか。</summary>
        public static bool HasClearLineOfSight(ArenaMap map, Vec3i from, Vec3i to)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            return !IntersectsAnyObstacle(map, from, to, out _, out _);
        }

        /// <summary>視点座標と純粋な照準角（Yaw, Pitch）から視線レイを飛ばし、最初に当たる遮蔽物または敵部位を返す。</summary>
        public static SightHit CastAimRay(
            ArenaMap map,
            Vec3i eyePos,
            int yaw,
            int pitch,
            int maxRangeUnits,
            IReadOnlyList<TargetHitbox> targets)
        {
            var dir = Angle3i.Direction(yaw, pitch);
            return CastRay(map, eyePos, dir, maxRangeUnits, targets);
        }

        /// <summary>
        /// 任意方向ベクトル（長さ <see cref="Trig.One"/> 相当）へレイを飛ばし、遮蔽物優先で最初の交点を返す。
        /// 遮蔽物と敵が同距離の場合は遮蔽物を優先（遮蔽越しの命中を構造上防止）。
        /// </summary>
        public static SightHit CastRay(
            ArenaMap map,
            Vec3i origin,
            Vec3i directionQ14,
            int maxRangeUnits,
            IReadOnlyList<TargetHitbox> targets)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            if (targets == null) { throw new ArgumentNullException(nameof(targets)); }
            if (maxRangeUnits <= 0)
            {
                return new(HitZone.None, -1, origin, 0);
            }

            var end = new Vec3i(
                origin.X + (int)((long)directionQ14.X * maxRangeUnits / Trig.One),
                origin.Y + (int)((long)directionQ14.Y * maxRangeUnits / Trig.One),
                origin.Z + (int)((long)directionQ14.Z * maxRangeUnits / Trig.One));

            var bestZone = HitZone.None;
            var bestTargetId = -1;
            long bestNum = 1;
            long bestDen = 1;

            // 1. 遮蔽物（フル壁・腰高カバー）との最小交差距離を先に確定する。
            if (IntersectsAnyObstacle(map, origin, end, out var wallNum, out var wallDen))
            {
                bestZone = HitZone.Obstacle;
                bestNum = wallNum;
                bestDen = wallDen;
            }

            // 2. 敵ヒットボックス（頭部優先、ただし遮蔽物より厳密に手前のみ有効）。
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (IntersectBox(origin, end, target.Head, out var headNum, out var headDen)
                    && IsStrictlyCloser(headNum, headDen, bestNum, bestDen, bestZone == HitZone.None))
                {
                    bestZone = HitZone.Head;
                    bestTargetId = target.TargetId;
                    bestNum = headNum;
                    bestDen = headDen;
                }

                if (IntersectBox(origin, end, target.Body, out var bodyNum, out var bodyDen)
                    && IsStrictlyCloser(bodyNum, bodyDen, bestNum, bestDen, bestZone == HitZone.None))
                {
                    bestZone = HitZone.Body;
                    bestTargetId = target.TargetId;
                    bestNum = bodyNum;
                    bestDen = bodyDen;
                }
            }

            if (bestZone == HitZone.None)
            {
                var fullDist = (int)IntMath.Sqrt((end - origin).LengthSquared);
                return new(HitZone.None, -1, end, fullDist);
            }

            var hitPoint = Interpolate(origin, end, bestNum, bestDen);
            var hitDist = (int)IntMath.Sqrt((hitPoint - origin).LengthSquared);
            return new(bestZone, bestTargetId, hitPoint, hitDist);
        }

        /// <summary>線分がマップ上の任意の遮蔽物に当たるか。当たる場合は最小パラメータ t = num/den を返す。</summary>
        public static bool IntersectsAnyObstacle(ArenaMap map, Vec3i from, Vec3i to, out long minNum, out long minDen)
        {
            minNum = 1;
            minDen = 1;
            var hit = false;

            var minCol = Units.FloorDiv(Math.Min(from.X, to.X) - 1, Units.Tile);
            var maxCol = Units.FloorDiv(Math.Max(from.X, to.X), Units.Tile);
            var minRow = Units.FloorDiv(Math.Min(from.Y, to.Y) - 1, Units.Tile);
            var maxRow = Units.FloorDiv(Math.Max(from.Y, to.Y), Units.Tile);

            for (var row = minRow; row <= maxRow; row++)
            {
                for (var col = minCol; col <= maxCol; col++)
                {
                    var height = map.GetObstacleHeight(col, row);
                    if (height <= 0) { continue; }
                    var x0 = col * Units.Tile;
                    var y0 = row * Units.Tile;
                    var box = new Box3i(x0, y0, 0, x0 + Units.Tile, y0 + Units.Tile, height);
                    if (IntersectBox(from, to, box, out var num, out var den))
                    {
                        if (!hit || (num * minDen) < (minNum * den))
                        {
                            hit = true;
                            minNum = num;
                            minDen = den;
                        }
                    }
                }
            }

            return hit;
        }

        /// <summary>3D 閉線分と 3D 閉直方体のスラブ交差判定。交差時は進入パラメータ t = num/den (0..1) を返す。</summary>
        public static bool IntersectBox(Vec3i from, Vec3i to, Box3i box, out long enterNum, out long enterDen)
        {
            long lowNum = 0;
            long lowDen = 1;
            long highNum = 1;
            long highDen = 1;

            var ok = ClipAxis(from.X, to.X, box.MinX, box.MaxX, ref lowNum, ref lowDen, ref highNum, ref highDen)
                && ClipAxis(from.Y, to.Y, box.MinY, box.MaxY, ref lowNum, ref lowDen, ref highNum, ref highDen)
                && ClipAxis(from.Z, to.Z, box.MinZ, box.MaxZ, ref lowNum, ref lowDen, ref highNum, ref highDen)
                && (lowNum * highDen) <= (highNum * lowDen);

            enterNum = lowNum;
            enterDen = lowDen;
            return ok;
        }

        private static bool IsStrictlyCloser(long candNum, long candDen, long bestNum, long bestDen, bool hasNoBest)
        {
            if (hasNoBest) { return true; }
            return (candNum * bestDen) < (bestNum * candDen);
        }

        private static Vec3i Interpolate(Vec3i from, Vec3i to, long num, long den)
        {
            if (den == 0) { return from; }
            var x = from.X + (int)((to.X - from.X) * num / den);
            var y = from.Y + (int)((to.Y - from.Y) * num / den);
            var z = from.Z + (int)((to.Z - from.Z) * num / den);
            return new(x, y, z);
        }

        private static bool ClipAxis(
            long a,
            long b,
            long min,
            long max,
            ref long lowNum,
            ref long lowDen,
            ref long highNum,
            ref long highDen)
        {
            var d = b - a;
            if (d == 0) { return a >= min && a <= max; }

            long lo;
            long hi;
            long den;
            if (d > 0)
            {
                lo = min - a;
                hi = max - a;
                den = d;
            }
            else
            {
                lo = a - max;
                hi = a - min;
                den = -d;
            }

            if (lo * lowDen > lowNum * den)
            {
                lowNum = lo;
                lowDen = den;
            }

            if (hi * highDen < highNum * den)
            {
                highNum = hi;
                highDen = den;
            }

            return true;
        }
    }
}
