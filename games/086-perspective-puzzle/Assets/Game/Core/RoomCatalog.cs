using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>5 区画の定義。単位はメートルで書き、整数単位へ変換する。床の上面は y = 0。</summary>
    public static class RoomCatalog
    {
        public const double WallHeight = 7.0;
        public const double WallThickness = 0.3;

        private static readonly ReadOnlyCollection<RoomDefinition> _rooms = new(new[]
        {
            Climb(),
            Window(),
            Weight(),
            Bridge(),
            Finale(),
        });

        public static ReadOnlyCollection<RoomDefinition> Rooms => _rooms;

        public static int Count => _rooms.Count;

        /// <summary>1：小さな箱を奥へ押して大きくし、踏み台にして段へ登る。</summary>
        private static RoomDefinition Climb()
        {
            List<Box3i> solids = Shell(-4, 4, 0, 18);
            solids.Add(Box3i.Meters(-4, 0, 11, 4, 2.0, 18));
            return new(
                "climb",
                "高い棚",
                "見上げるほどの段。手の届く道具は、小さな箱がひとつ。",
                "箱を掴んだまま遠くを見ると、見えている大きさのまま大きくなる。段の前に大きく置いて踏み台にしよう。",
                Vec3i.Meters(0, 0, 1.5),
                0,
                solids,
                new[] { new BoxSpawn(Vec3i.Meters(1.5, 0.25, 5), Vec3i.ToUnits(0.25)) },
                Array.Empty<PlateDefinition>(),
                Array.Empty<DoorDefinition>(),
                Box3i.Meters(-1, 2.0, 16, 1, 4.0, 18),
                Vec3i.ToUnits(-2));
        }

        /// <summary>2：近くで掴み直して見かけを小さくし、小窓越しに奥の受け皿へ送る。</summary>
        private static RoomDefinition Window()
        {
            List<Box3i> solids = Shell(-5, 5, 0, 22);
            const double z0 = 9;
            const double z1 = z0 + WallThickness;

            // 小窓（x -0.35..0.35、y 1.2..1.8）と扉の開口（x 3..4.5、y 0..2.5）を残した壁。
            solids.Add(Box3i.Meters(-5, 0, z0, -0.35, WallHeight, z1));
            solids.Add(Box3i.Meters(-0.35, 0, z0, 0.35, 1.2, z1));
            solids.Add(Box3i.Meters(-0.35, 1.8, z0, 0.35, WallHeight, z1));
            solids.Add(Box3i.Meters(0.35, 0, z0, 3, WallHeight, z1));
            solids.Add(Box3i.Meters(3, 2.5, z0, 4.5, WallHeight, z1));
            solids.Add(Box3i.Meters(4.5, 0, z0, 5, WallHeight, z1));
            return new(
                "window",
                "のぞき窓",
                "向こうの部屋は、壁の小さな窓からしか見えない。",
                "大きな箱は小窓を通らない。足元の近くに置いてから離れて掴み直すと、見かけが小さくなる。小窓越しに奥の受け皿を見て離そう。",
                Vec3i.Meters(0, 0, 1.5),
                0,
                solids,
                new[] { new BoxSpawn(Vec3i.Meters(-2, 0.5, 4), Vec3i.ToUnits(0.5)) },
                new[] { Plate(-2.5, 13, 2.5, 19, 0, 0.55) },
                new[] { new DoorDefinition(Box3i.Meters(3, 0, z0, 4.5, 2.5, z1), 0) },
                Box3i.Meters(3, 0, 20, 5, 2.5, 22),
                Vec3i.ToUnits(-2));
        }

        /// <summary>3：受け皿は大きな箱でないと沈まない。</summary>
        private static RoomDefinition Weight()
        {
            List<Box3i> solids = Shell(-6, 6, 0, 26);
            const double z0 = 17;
            const double z1 = z0 + WallThickness;
            solids.Add(Box3i.Meters(-6, 0, z0, -1, WallHeight, z1));
            solids.Add(Box3i.Meters(-1, 2.5, z0, 1, WallHeight, z1));
            solids.Add(Box3i.Meters(1, 0, z0, 6, WallHeight, z1));
            return new(
                "weight",
                "重い扉",
                "皿は、軽いものでは見向きもしない。",
                "受け皿は辺 2 m 以上の箱でないと沈まない。箱を掴んだまま、受け皿の奥の遠い壁を見て離そう。",
                Vec3i.Meters(0, 0, 1.5),
                0,
                solids,
                new[] { new BoxSpawn(Vec3i.Meters(2, 0.3, 3.5), Vec3i.ToUnits(0.3)) },
                new[] { Plate(-2.5, 9, 2.5, 14, 0, 1.0) },
                new[] { new DoorDefinition(Box3i.Meters(-1, 0, z0, 1, 2.5, z1), 0) },
                Box3i.Meters(-2, 0, 23, 2, 2.5, 26),
                Vec3i.ToUnits(-2));
        }

        /// <summary>4：穴に大きな箱を落として足場にする。</summary>
        /// <summary>第4区画の穴の奥の端（手前の端は z 7 m）。幅 5 m は、箱なしでは踏み切りをどう選んでも跳び越せない幅。</summary>
        public const double PitFarZ = 12;

        private static RoomDefinition Bridge()
        {
            List<Box3i> solids = new()
            {
                Box3i.Meters(-4, -1, 0, 4, 0, 7),
                Box3i.Meters(-4, -1, PitFarZ, 4, 0, 20),
                Box3i.Meters(-4, -3.5, 7, 4, -2.5, PitFarZ),
            };
            solids.AddRange(Walls(-4, 4, 0, 20, -3.5));
            return new(
                "bridge",
                "裂け目",
                "向こう岸は、跳ぶには少し遠い。",
                "大きな箱を穴の奥寄りに落として足場にし、箱の上から向こう岸へ跳ぼう。穴に落ちたら R でやり直す。",
                Vec3i.Meters(0, 0, 1.5),
                0,
                solids,
                new[] { new BoxSpawn(Vec3i.Meters(2, 0.3, 3.5), Vec3i.ToUnits(0.3)) },
                Array.Empty<PlateDefinition>(),
                Array.Empty<DoorDefinition>(),
                Box3i.Meters(-2, 0, 18, 2, 2.5, 20),
                Vec3i.ToUnits(-1.6));
        }

        /// <summary>5：小窓越しに受け皿を沈めて段の上の扉を開け、もう 1 つの箱で段に登る。</summary>
        private static RoomDefinition Finale()
        {
            List<Box3i> solids = Shell(-5, 5, 0, 26);
            const double z0 = 8;
            const double z1 = z0 + WallThickness;

            // 左側（x -5..1）を小窓の壁で仕切り、奥を受け皿の部屋にする。
            solids.Add(Box3i.Meters(-5, 0, z0, -2.35, WallHeight, z1));
            solids.Add(Box3i.Meters(-2.35, 0, z0, -1.65, 1.2, z1));
            solids.Add(Box3i.Meters(-2.35, 1.8, z0, -1.65, WallHeight, z1));
            solids.Add(Box3i.Meters(-1.65, 0, z0, 1, WallHeight, z1));
            solids.Add(Box3i.Meters(1, 0, z0, 1 + WallThickness, WallHeight, 16));
            solids.Add(Box3i.Meters(-5, 0, 16, 1 + WallThickness, WallHeight, 16 + WallThickness));

            // 右奥の段と、段の上の扉。
            solids.Add(Box3i.Meters(-5, 0, 16 + WallThickness, 5, 2.0, 26));
            solids.Add(Box3i.Meters(-5, 2.0, 21, 2, WallHeight, 21 + WallThickness));
            solids.Add(Box3i.Meters(4, 2.0, 21, 5, WallHeight, 21 + WallThickness));
            solids.Add(Box3i.Meters(2, 4.5, 21, 4, WallHeight, 21 + WallThickness));
            return new(
                "finale",
                "アトリエ",
                "ここまでに覚えたことを、ぜんぶ。",
                "大きい箱は小窓越しに奥の受け皿へ置くと、段の上の扉が開く。小さい箱は段の前で大きくして踏み台に。",
                Vec3i.Meters(3, 0, 1.5),
                0,
                solids,
                new[]
                {
                    new BoxSpawn(Vec3i.Meters(-3, 0.5, 4), Vec3i.ToUnits(0.5)),
                    new BoxSpawn(Vec3i.Meters(3.5, 0.25, 6), Vec3i.ToUnits(0.25)),
                },
                new[] { Plate(-4.5, 10.5, 0.5, 15.5, 0, 0.5) },
                new[] { new DoorDefinition(Box3i.Meters(2, 2.0, 21, 4, 4.5, 21 + WallThickness), 0) },
                Box3i.Meters(2, 2.0, 24, 4, 4.5, 26),
                Vec3i.ToUnits(-2));
        }

        private static PlateDefinition Plate(double minX, double minZ, double maxX, double maxZ, double surface, double minHalf) => new(
            Vec3i.ToUnits(minX), Vec3i.ToUnits(minZ), Vec3i.ToUnits(maxX), Vec3i.ToUnits(maxZ), Vec3i.ToUnits(surface), Vec3i.ToUnits(minHalf));

        /// <summary>床（上面 y = 0）と四方の壁。</summary>
        private static List<Box3i> Shell(double minX, double maxX, double minZ, double maxZ)
        {
            List<Box3i> solids = new() { Box3i.Meters(minX, -1, minZ, maxX, 0, maxZ) };
            solids.AddRange(Walls(minX, maxX, minZ, maxZ, -1));
            return solids;
        }

        private static IEnumerable<Box3i> Walls(double minX, double maxX, double minZ, double maxZ, double bottom)
        {
            const double t = WallThickness;
            yield return Box3i.Meters(minX - t, bottom, minZ - t, minX, WallHeight, maxZ + t);
            yield return Box3i.Meters(maxX, bottom, minZ - t, maxX + t, WallHeight, maxZ + t);
            yield return Box3i.Meters(minX, bottom, minZ - t, maxX, WallHeight, minZ);
            yield return Box3i.Meters(minX, bottom, maxZ, maxX, WallHeight, maxZ + t);
        }
    }
}
