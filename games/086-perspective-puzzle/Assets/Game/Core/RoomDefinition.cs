using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>置かれた箱（立方体）の初期値。</summary>
    public readonly struct BoxSpawn
    {
        public BoxSpawn(Vec3i center, int half)
        {
            Center = center;
            Half = half;
        }

        public Vec3i Center { get; }

        public int Half { get; }

        public Box3i Box => Box3i.Cube(Center, Half);
    }

    /// <summary>受け皿：上面が <see cref="Surface"/> の高さの領域。最小半辺以上の箱が乗っている間だけ働く。</summary>
    public readonly struct PlateDefinition
    {
        public PlateDefinition(int minX, int minZ, int maxX, int maxZ, int surface, int minHalf)
        {
            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
            Surface = surface;
            MinHalf = minHalf;
        }

        public int MinX { get; }

        public int MinZ { get; }

        public int MaxX { get; }

        public int MaxZ { get; }

        public int Surface { get; }

        public int MinHalf { get; }

        /// <summary>箱の中心が受け皿の上にあり、受け皿の高さに乗っていて、十分に大きい。</summary>
        public bool Supports(Box3i box)
        {
            var half = (box.Max.X - box.Min.X) / 2;
            var centerX = box.Min.X + half;
            var centerZ = box.Min.Z + half;
            return box.Min.Y == Surface && half >= MinHalf
                && centerX >= MinX && centerX <= MaxX && centerZ >= MinZ && centerZ <= MaxZ;
        }
    }

    /// <summary>受け皿で開く扉。閉じている間は壁と同じく固い。</summary>
    public readonly struct DoorDefinition
    {
        public DoorDefinition(Box3i box, int plate)
        {
            Box = box;
            Plate = plate;
        }

        public Box3i Box { get; }

        public int Plate { get; }
    }

    /// <summary>1 区画の定義。座標は整数単位。</summary>
    public sealed class RoomDefinition
    {
        public RoomDefinition(
            string id,
            string title,
            string lead,
            string hint,
            Vec3i start,
            int startYaw,
            IEnumerable<Box3i> solids,
            IEnumerable<BoxSpawn> boxes,
            IEnumerable<PlateDefinition> plates,
            IEnumerable<DoorDefinition> doors,
            Box3i exit,
            int killY)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Lead = lead ?? throw new ArgumentNullException(nameof(lead));
            Hint = hint ?? throw new ArgumentNullException(nameof(hint));
            Start = start;
            StartYaw = startYaw;
            Solids = Array.AsReadOnly(new List<Box3i>(solids).ToArray());
            Boxes = Array.AsReadOnly(new List<BoxSpawn>(boxes).ToArray());
            Plates = Array.AsReadOnly(new List<PlateDefinition>(plates).ToArray());
            Doors = Array.AsReadOnly(new List<DoorDefinition>(doors).ToArray());
            Exit = exit;
            KillY = killY;
        }

        public string Id { get; }

        public string Title { get; }

        public string Hint { get; }

        /// <summary>区画の紹介に出す遠回しな一言（解き方は書かない。解き方は <see cref="Hint"/>）。</summary>
        public string Lead { get; }

        /// <summary>足元の中心。</summary>
        public Vec3i Start { get; }

        public int StartYaw { get; }

        public ReadOnlyCollection<Box3i> Solids { get; }

        public ReadOnlyCollection<BoxSpawn> Boxes { get; }

        public ReadOnlyCollection<PlateDefinition> Plates { get; }

        public ReadOnlyCollection<DoorDefinition> Doors { get; }

        /// <summary>体が触れると区画クリアになる領域。</summary>
        public Box3i Exit { get; }

        /// <summary>足元がこの高さより下へ落ちると失敗。</summary>
        public int KillY { get; }

        public static Box3i BodyAt(Vec3i feet, PerspectiveConfig config) => new(
            new(feet.X - config.BodyHalfWidth, feet.Y, feet.Z - config.BodyHalfWidth),
            new(feet.X + config.BodyHalfWidth, feet.Y + config.BodyHeight, feet.Z + config.BodyHalfWidth));

        /// <summary>定義の誤りの理由。空なら有効。</summary>
        public IReadOnlyList<string> Validate(PerspectiveConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            List<string> errors = new();
            List<Box3i> all = new(Solids);
            foreach (var door in Doors)
            {
                all.Add(door.Box);
            }

            all.Add(Exit);
            all.Add(BodyAt(Start, config));
            foreach (var box in Boxes)
            {
                all.Add(box.Box);
            }

            foreach (var box in all)
            {
                if (!InLimit(box.Min) || !InLimit(box.Max))
                {
                    errors.Add($"{Id}: {box} が座標の上限 ±{PerspectiveConfig.CoordinateLimit} を超えています。");
                }
            }

            if (KillY <= -PerspectiveConfig.CoordinateLimit / 2 || KillY >= Start.Y)
            {
                errors.Add($"{Id}: 落下の高さ {KillY} は開始の足元より下で、座標の範囲内にしてください。");
            }

            var body = BodyAt(Start, config);
            List<Box3i> solidOrDoor = new(Solids);
            foreach (var door in Doors)
            {
                solidOrDoor.Add(door.Box);
            }

            if (Collides(body, solidOrDoor))
            {
                errors.Add($"{Id}: 開始位置で体が壁に食い込んでいます。");
            }

            for (var i = 0; i < Boxes.Count; i++)
            {
                var box = Boxes[i];
                if (box.Half < config.MinHalf || box.Half > config.MaxHalf)
                {
                    errors.Add($"{Id}: 箱 {i} の半辺 {box.Half} が上限・下限の外です。");
                }

                if (Collides(box.Box, solidOrDoor) || box.Box.Overlaps(body))
                {
                    errors.Add($"{Id}: 箱 {i} が壁か体に食い込んでいます。");
                }

                for (var j = 0; j < i; j++)
                {
                    if (box.Box.Overlaps(Boxes[j].Box))
                    {
                        errors.Add($"{Id}: 箱 {j} と {i} が重なっています。");
                    }
                }
            }

            for (var i = 0; i < Doors.Count; i++)
            {
                if (Doors[i].Plate < 0 || Doors[i].Plate >= Plates.Count)
                {
                    errors.Add($"{Id}: 扉 {i} の受け皿 {Doors[i].Plate} がありません。");
                }
            }

            foreach (var plate in Plates)
            {
                if (plate.MinHalf < config.MinHalf || plate.MinHalf > config.MaxHalf || plate.MinX > plate.MaxX || plate.MinZ > plate.MaxZ)
                {
                    errors.Add($"{Id}: 受け皿の範囲か必要な大きさが不正です。");
                }
            }

            if (Exit.Overlaps(body))
            {
                errors.Add($"{Id}: 開始位置が出口に入っています。");
            }

            return errors;
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Id.Length);
            foreach (var c in Id)
            {
                hash.Mix(c);
            }

            Start.MixInto(ref hash);
            hash.Mix(StartYaw);
            hash.Mix(KillY);
            Exit.MixInto(ref hash);
            hash.Mix(Solids.Count);
            foreach (var solid in Solids)
            {
                solid.MixInto(ref hash);
            }

            hash.Mix(Boxes.Count);
            foreach (var box in Boxes)
            {
                box.Center.MixInto(ref hash);
                hash.Mix(box.Half);
            }

            hash.Mix(Plates.Count);
            foreach (var plate in Plates)
            {
                hash.Mix(plate.MinX);
                hash.Mix(plate.MinZ);
                hash.Mix(plate.MaxX);
                hash.Mix(plate.MaxZ);
                hash.Mix(plate.Surface);
                hash.Mix(plate.MinHalf);
            }

            hash.Mix(Doors.Count);
            foreach (var door in Doors)
            {
                door.Box.MixInto(ref hash);
                hash.Mix(door.Plate);
            }
        }

        private static bool InLimit(Vec3i point) =>
            Math.Abs(point.X) <= PerspectiveConfig.CoordinateLimit
            && Math.Abs(point.Y) <= PerspectiveConfig.CoordinateLimit
            && Math.Abs(point.Z) <= PerspectiveConfig.CoordinateLimit;

        private static bool Collides(Box3i box, List<Box3i> others)
        {
            foreach (var other in others)
            {
                if (box.Overlaps(other))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
