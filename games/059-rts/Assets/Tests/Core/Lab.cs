using System;
using System.Collections.Generic;
using System.Text;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る補助。</summary>
    internal static class Lab
    {
        /// <summary>
        /// テストの数の計算の基準の設定（既定の値は試遊で替えるので、テストは固定の値で書く）。
        /// </summary>
        public static GameConfig Config()
        {
            var c = new GameConfig
            {
                StartOre = 200,
                StartWood = 100,
                StartWorkers = 4,
                MaxSupply = 50,
                QueueLimit = 5,
                CarryAmount = 8,
                GatherTicks = 40,
                OrePerNode = 800,
                WoodPerNode = 200,
                Reach = 256,
                AcquireRange = 7 * Space.Cell,
                GatherSearchRange = 8 * Space.Cell,
                StuckTicks = 20,
                StuckRepaths = 3,
                FoundationHpPercent = 10,
            };
            c.Worker = new UnitStats { Ore = 50, TrainTicks = 240, MaxHp = 40, Damage = 4, BuildingDamage = 4, Range = 96, Cooldown = 20, Speed = 140, Radius = 192, Pop = 1 };
            c.Infantry = new UnitStats { Ore = 60, TrainTicks = 300, MaxHp = 100, Damage = 10, BuildingDamage = 10, Range = 96, Cooldown = 20, Speed = 128, Radius = 224, Pop = 1 };
            c.Archer = new UnitStats { Ore = 40, Wood = 40, TrainTicks = 300, MaxHp = 55, Damage = 8, BuildingDamage = 8, Range = 4608, Cooldown = 24, Speed = 128, Radius = 192, Pop = 1 };
            c.Siege = new UnitStats { Ore = 100, Wood = 100, TrainTicks = 500, MaxHp = 150, Damage = 10, BuildingDamage = 90, Range = 6144, Cooldown = 60, Speed = 76, Radius = 320, Pop = 2 };
            c.Base = new BuildingStats { BuildTicks = 1, MaxHp = 1500, Size = 3, Supply = 10 };
            c.Barracks = new BuildingStats { Ore = 150, BuildTicks = 600, MaxHp = 800, Size = 3 };
            c.Depot = new BuildingStats { Ore = 75, Wood = 25, BuildTicks = 300, MaxHp = 400, Size = 2, Supply = 8 };
            return c;
        }

        public static GameRules Rules => GameRules.From(Config());

        /// <summary>全て草地の面（<paramref name="width"/> × <paramref name="height"/>）。<paramref name="marks"/> で文字を置く（x, y は y 上向き）。</summary>
        public static MapData Field(int width = 24, int height = 14, params (int X, int Y, char C)[] marks)
        {
            var rows = new char[height][];
            for (var row = 0; row < height; row++)
            {
                rows[row] = new string('.', width).ToCharArray();
            }

            foreach (var (x, y, c) in marks) { rows[height - 1 - y][x] = c; }
            var lines = new List<string>();
            foreach (var r in rows) { lines.Add(new string(r)); }
            return MapData.Parse(lines);
        }

        /// <summary>本拠地だけの場面（陣営 0 は左下 (1, 1)、陣営 1 は右上 (20, 10)。本拠地がないと始めの Tick で決着する）。</summary>
        public static MatchSetup Setup(MapData? map = null, int ore = 1000, int wood = 1000)
        {
            var s = new MatchSetup
            {
                Map = map ?? Field(),
                StartingWorkers = false,
                Ore = new[] { ore, ore },
                Wood = new[] { wood, wood },
            };
            if (s.Map.BaseOf(0) == null)
            {
                s.Buildings.Add((0, BuildingKind.Base, 1, 1, true));
                s.Buildings.Add((1, BuildingKind.Base, 20, 10, true));
            }

            return s;
        }

        public static Match Make(MatchSetup setup, GameConfig? config = null) => Match.Custom(GameRules.From(config ?? Config()), setup);

        /// <summary>マスの中心。</summary>
        public static Vec2i At(int x, int y) => Space.Center(x, y);

        public static int[] Ids(params Unit[] units)
        {
            var ids = new int[units.Length];
            for (var i = 0; i < units.Length; i++) { ids[i] = units[i].Id; }
            return ids;
        }

        public static Unit UnitOf(Match m, int side, UnitKind kind, int nth = 0)
        {
            foreach (var u in m.Units)
            {
                if (u.Side == side && u.Kind == kind && nth-- == 0) { return u; }
            }

            throw new InvalidOperationException($"陣営 {side} の {kind} がいない");
        }

        public static Building BuildingOf(Match m, int side, BuildingKind kind)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == side && b.Kind == kind) { return b; }
            }

            throw new InvalidOperationException($"陣営 {side} の {kind} がない");
        }

        public static void Ok(Match m, int side, Command c) => Assert.That(m.Issue(side, c), Is.EqualTo(Rejection.None), c.ToString());

        /// <summary>Tick を進めて、その間の出来事を全て集める。</summary>
        public static List<GameEvent> Run(Match m, int ticks, Action<Match>? each = null)
        {
            var all = new List<GameEvent>();
            for (var i = 0; i < ticks; i++)
            {
                m.Step();
                all.AddRange(m.Events);
                each?.Invoke(m);
            }

            return all;
        }

        /// <summary>条件が成り立つまで進める（上限を超えたら失敗）。</summary>
        public static List<GameEvent> RunUntil(Match m, Func<Match, bool> done, int max, string what)
        {
            var all = new List<GameEvent>();
            for (var i = 0; i < max; i++)
            {
                if (done(m)) { return all; }
                m.Step();
                all.AddRange(m.Events);
            }

            Assert.That(done(m), Is.True, $"{max} Tick で {what} にならない");
            return all;
        }

        public static List<GameEvent> Of(IEnumerable<GameEvent> events, GameEventKind kind)
        {
            var list = new List<GameEvent>();
            foreach (var e in events)
            {
                if (e.Kind == kind) { list.Add(e); }
            }

            return list;
        }

        /// <summary>中心が通れないマスに入っているユニットと、壁へ 2 単位より深くめり込んだユニットを返す（空なら良い）。</summary>
        public static string WallViolations(Match m)
        {
            var sb = new StringBuilder();
            foreach (var u in m.Units)
            {
                var r = m.Rules.Radius(u.Kind);
                var cx = Space.CellOf(u.Position.X);
                var cy = Space.CellOf(u.Position.Y);
                if (!m.Grid.Passable(cx, cy)) { sb.Append($"{u.Id} の中心が ({cx}, {cy}) に入った; "); continue; }
                for (var y = cy - 1; y <= cy + 1; y++)
                {
                    for (var x = cx - 1; x <= cx + 1; x++)
                    {
                        if (!m.Grid.Inside(x, y) || m.Grid.Passable(x, y)) { continue; }
                        var d = (long)r - 2;
                        if (new CellRect(x, y, 1, 1).DistanceSquared(u.Position) < d * d) { sb.Append($"{u.Id} が ({x}, {y}) にめり込んだ; "); }
                    }
                }
            }

            return sb.ToString();
        }
    }
}
