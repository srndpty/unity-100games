using System;

namespace Game.Core
{
    /// <summary>
    /// 自機の体。位置は足元の中心（単位座標）、箱は幅 0.6 m・高さ 1.8 m。
    /// 移動は軸ごとに解決し、衝突は <see cref="VoxelWorld.IsSolid"/> だけを読む
    /// （Unity の物理には委譲しない）。1 Tick の移動は 1 ブロック未満に制限されるので、
    /// 移動先の重なりだけで止められる。
    /// </summary>
    public sealed class PlayerBody
    {
        /// <summary>体の半分の幅（0.3 m）。</summary>
        public const int HalfWidth = 1229;

        /// <summary>体の高さ（1.8 m）。</summary>
        public const int Height = 7373;

        /// <summary>目の高さ（1.62 m）。</summary>
        public const int EyeHeight = 6636;

        public PlayerBody(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>足元の中心（単位座標）。</summary>
        public int X { get; private set; }

        public int Y { get; private set; }

        public int Z { get; private set; }

        /// <summary>速度（単位/Tick）。</summary>
        public int VelocityX { get; set; }

        public int VelocityY { get; set; }

        public int VelocityZ { get; set; }

        /// <summary>直前の縦移動で下向きに止められたか。</summary>
        public bool Grounded { get; private set; }

        public int EyeY => Y + EyeHeight;

        /// <summary>そのブロックが体と重なるか（設置の拒否に使う）。</summary>
        public bool OverlapsBlock(int blockX, int blockY, int blockZ)
        {
            var unit = VoxelConfig.UnitsPerBlock;
            return X - HalfWidth < (blockX + 1) * unit && X + HalfWidth > blockX * unit &&
                Y < (blockY + 1) * unit && Y + Height > blockY * unit &&
                Z - HalfWidth < (blockZ + 1) * unit && Z + HalfWidth > blockZ * unit;
        }

        /// <summary>体が固体と重なっているか（不変条件の検査用）。</summary>
        public bool OverlapsSolid(VoxelWorld world)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            var unit = VoxelConfig.UnitsPerBlock;
            var minX = FloorDiv(X - HalfWidth, unit);
            var maxX = FloorDiv(X + HalfWidth - 1, unit);
            var minY = FloorDiv(Y, unit);
            var maxY = FloorDiv(Y + Height - 1, unit);
            var minZ = FloorDiv(Z - HalfWidth, unit);
            var maxZ = FloorDiv(Z + HalfWidth - 1, unit);
            for (var y = minY; y <= maxY; y++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    for (var x = minX; x <= maxX; x++)
                    {
                        if (world.IsSolid(x, y, z)) { return true; }
                    }
                }
            }

            return false;
        }

        /// <summary>位置を直接置く（スポーン・読み込み用）。速度と接地は消す。</summary>
        public void Teleport(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
            VelocityX = 0;
            VelocityY = 0;
            VelocityZ = 0;
            Grounded = false;
        }

        /// <summary>
        /// 速度ぶんだけ軸ごとに動かす（X → Z → Y）。当たった軸の速度は 0 になる。
        /// ワールドの側面は見えない壁として止める（外へ出られない）。
        /// 接地中に 1 ブロックの段差へ当たったら、跳ばずに登る（段差は 1 ブロックまで）。
        /// </summary>
        public void Move(VoxelWorld world)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            var wasGrounded = Grounded;
            var startX = X;
            var startZ = Z;
            X = MoveAxis(world, 0, X, VelocityX, out var hitX);
            Z = MoveAxis(world, 2, Z, VelocityZ, out var hitZ);
            if ((hitX || hitZ) && wasGrounded && VelocityY <= 0)
            {
                TryStepUp(world, startX, startZ, ref hitX, ref hitZ);
            }

            if (hitX) { VelocityX = 0; }
            if (hitZ) { VelocityZ = 0; }
            var falling = VelocityY < 0;
            Y = MoveAxis(world, 1, Y, VelocityY, out var hitY);
            Grounded = falling && hitY;
            if (hitY) { VelocityY = 0; }
        }

        /// <summary>1 ブロック持ち上げて水平移動をやり直し、進めたら段差を登ったことにする。</summary>
        private void TryStepUp(VoxelWorld world, int startX, int startZ, ref bool hitX, ref bool hitZ)
        {
            var unit = VoxelConfig.UnitsPerBlock;
            var blockedX = X;
            var blockedZ = Z;
            var raisedY = Y + unit;
            if (raisedY + Height > VoxelWorld.SizeY * unit || OverlapsAt(world, startX, raisedY, startZ))
            {
                return;
            }

            var savedY = Y;
            Y = raisedY;
            X = startX;
            Z = startZ;
            X = MoveAxis(world, 0, X, VelocityX, out var stepHitX);
            Z = MoveAxis(world, 2, Z, VelocityZ, out var stepHitZ);
            var progressed = Math.Abs(X - startX) + Math.Abs(Z - startZ) >
                Math.Abs(blockedX - startX) + Math.Abs(blockedZ - startZ);
            if (!progressed)
            {
                X = blockedX;
                Z = blockedZ;
                Y = savedY;
                return;
            }

            hitX = stepHitX;
            hitZ = stepHitZ;
            // 登った段差の上に着地する（最大 1 ブロック下げる）。
            Y = MoveAxis(world, 1, Y, -unit, out _);
        }

        /// <summary>位置・速度・接地をそのまま写す（進行の複製用）。</summary>
        public void CopyFrom(PlayerBody other)
        {
            if (other == null) { throw new ArgumentNullException(nameof(other)); }
            X = other.X;
            Y = other.Y;
            Z = other.Z;
            VelocityX = other.VelocityX;
            VelocityY = other.VelocityY;
            VelocityZ = other.VelocityZ;
            Grounded = other.Grounded;
        }

        /// <summary>体が世界の中に収まっているか（側面・床・天井）。</summary>
        public bool InsideWorld()
        {
            var unit = VoxelConfig.UnitsPerBlock;
            return X >= HalfWidth && X <= (VoxelWorld.SizeX * unit) - HalfWidth &&
                Y >= 0 && Y <= (VoxelWorld.SizeY * unit) - Height &&
                Z >= HalfWidth && Z <= (VoxelWorld.SizeZ * unit) - HalfWidth;
        }

        public PlayerBody Clone()
        {
            var copy = new PlayerBody(X, Y, Z)
            {
                VelocityX = VelocityX,
                VelocityY = VelocityY,
                VelocityZ = VelocityZ,
                Grounded = Grounded,
            };
            return copy;
        }

        private int MoveAxis(VoxelWorld world, int axis, int position, int delta, out bool hit)
        {
            hit = false;
            if (delta == 0)
            {
                // 縦は、静止していても足元に固体があれば接地として扱うため、下向きに 1 単位だけ試す。
                if (axis == 1 && OverlapsAt(world, X, Y - 1, Z))
                {
                    hit = true;
                }

                return position;
            }

            var next = position + delta;
            var x = axis == 0 ? next : X;
            var y = axis == 1 ? next : Y;
            var z = axis == 2 ? next : Z;
            // ワールドの境界（側面と天井）で止める。
            var unit = VoxelConfig.UnitsPerBlock;
            if (axis == 0)
            {
                var clamped = Clamp(next, HalfWidth, (VoxelWorld.SizeX * unit) - HalfWidth);
                if (clamped != next) { hit = true; }
                next = clamped;
                x = next;
            }
            else if (axis == 2)
            {
                var clamped = Clamp(next, HalfWidth, (VoxelWorld.SizeZ * unit) - HalfWidth);
                if (clamped != next) { hit = true; }
                next = clamped;
                z = next;
            }
            else if (next + Height > VoxelWorld.SizeY * unit)
            {
                next = (VoxelWorld.SizeY * unit) - Height;
                y = next;
                hit = true;
            }

            if (!OverlapsAt(world, x, y, z))
            {
                return next;
            }

            hit = true;
            return ClampToBlocks(world, axis, position, delta);
        }

        /// <summary>移動先で重なったブロックの手前まで戻す。</summary>
        private int ClampToBlocks(VoxelWorld world, int axis, int position, int delta)
        {
            var unit = VoxelConfig.UnitsPerBlock;
            var next = position + delta;
            var x = axis == 0 ? next : X;
            var y = axis == 1 ? next : Y;
            var z = axis == 2 ? next : Z;
            var minX = FloorDiv(x - HalfWidth, unit);
            var maxX = FloorDiv(x + HalfWidth - 1, unit);
            var minY = FloorDiv(y, unit);
            var maxY = FloorDiv(y + Height - 1, unit);
            var minZ = FloorDiv(z - HalfWidth, unit);
            var maxZ = FloorDiv(z + HalfWidth - 1, unit);
            var limit = next;
            for (var by = minY; by <= maxY; by++)
            {
                for (var bz = minZ; bz <= maxZ; bz++)
                {
                    for (var bx = minX; bx <= maxX; bx++)
                    {
                        if (!world.IsSolid(bx, by, bz)) { continue; }
                        if (axis == 0)
                        {
                            limit = delta > 0
                                ? Math.Min(limit, (bx * unit) - HalfWidth)
                                : Math.Max(limit, ((bx + 1) * unit) + HalfWidth);
                        }
                        else if (axis == 2)
                        {
                            limit = delta > 0
                                ? Math.Min(limit, (bz * unit) - HalfWidth)
                                : Math.Max(limit, ((bz + 1) * unit) + HalfWidth);
                        }
                        else
                        {
                            limit = delta > 0
                                ? Math.Min(limit, (by * unit) - Height)
                                : Math.Max(limit, (by + 1) * unit);
                        }
                    }
                }
            }

            // 進む向きと逆へは戻さない（もともと重なっていた場合の保険）。
            return delta > 0 ? Math.Max(position, Math.Min(next, limit)) : Math.Min(position, Math.Max(next, limit));
        }

        private static bool OverlapsAt(VoxelWorld world, int x, int y, int z)
        {
            var unit = VoxelConfig.UnitsPerBlock;
            var minX = FloorDiv(x - HalfWidth, unit);
            var maxX = FloorDiv(x + HalfWidth - 1, unit);
            var minY = FloorDiv(y, unit);
            var maxY = FloorDiv(y + Height - 1, unit);
            var minZ = FloorDiv(z - HalfWidth, unit);
            var maxZ = FloorDiv(z + HalfWidth - 1, unit);
            for (var by = minY; by <= maxY; by++)
            {
                for (var bz = minZ; bz <= maxZ; bz++)
                {
                    for (var bx = minX; bx <= maxX; bx++)
                    {
                        if (world.IsSolid(bx, by, bz)) { return true; }
                    }
                }
            }

            return false;
        }

        private static int Clamp(int value, int min, int max) =>
            value < min ? min : value > max ? max : value;

        private static int FloorDiv(int value, int divisor) =>
            value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);
    }
}
