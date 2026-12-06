using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>テストの道具。小さな洋館を文字の地図から作り、部屋には見つけた順に名前を付ける。</summary>
    internal static class TestKit
    {
        public const int T = Units.Tile;

        /// <summary>1 部屋（柱あり）。開始は左下、通用口は右下。</summary>
        public static readonly string[] Hall =
        {
            "##############",
            "#............#",
            "#............#",
            "#...##.......#",
            "#...##.......#",
            "#............#",
            "#S..........E#",
            "##############",
        };

        /// <summary>扉 2 枚でつながる 2 部屋。左の部屋で始め、右の部屋に通用口。扉は (7,4) と (7,2)。</summary>
        public static readonly string[] TwoRooms =
        {
            "###############",
            "#......#......#",
            "#......+......#",
            "#.S....#.....E#",
            "#......+......#",
            "#......#......#",
            "###############",
        };

        public static HorrorConfig Config() => new();

        public static Mansion Build(IReadOnlyList<string> rows, params EnemyPlan[] enemies)
        {
            var marks = new List<(char, Cell)>();
            var map = MansionMap.Parse(rows, "Sahcs", marks);
            var rooms = new List<(string, Cell)>();
            var named = new HashSet<int>();
            for (var i = 0; i < map.Count; i++)
            {
                var cell = map.CellAt(i);
                var room = map.RoomOf(cell);
                if (room < 0 || !named.Add(room)) { continue; }
                rooms.Add(($"部屋{room}", cell));
            }

            return Mansion.Parse(rows, rooms, enemies, Mansion.AmmoPerBox);
        }

        public static MansionRun Run(IReadOnlyList<string> rows, params EnemyPlan[] enemies) => new(Config(), Build(rows, enemies), 1);

        public static MansionRun Run(HorrorConfig config, IReadOnlyList<string> rows, params EnemyPlan[] enemies) => new(config, Build(rows, enemies), 1);

        public static EnemyPlan Wanderer(Cell cell, int facing = Trig.Right) => new("徘徊者", EnemyKind.Wanderer, facing, new Waypoint(cell, 600, facing));

        public static EnemyPlan Stalker(Cell cell, int facing = Trig.Right) => new("追跡者", EnemyKind.Stalker, facing, new Waypoint(cell, 600, facing));

        public static void Repeat(MansionRun run, PlayerInput input, int ticks)
        {
            for (var i = 0; i < ticks; i++) { run.Tick(input); }
        }

        /// <summary>プレイヤーを隣のマスの中心へ歩かせる（4 方向。残りが 1 Tick の移動以下になったら中心に置く）。</summary>
        public static void StepTo(MansionRun run, Cell next, bool runFast = false)
        {
            var speed = runFast ? run.Config.RunSpeed : run.Config.WalkSpeed;
            for (var i = 0; i < 200 && !run.IsOver; i++)
            {
                var d = next.Center - run.Player.Center;
                if (Math.Abs(d.X) + Math.Abs(d.Y) <= speed)
                {
                    run.PlacePlayer(next, run.Player.Facing);
                    return;
                }

                run.Tick(new PlayerInput(Math.Sign(d.X), d.X != 0 ? 0 : Math.Sign(d.Y), runFast));
            }
        }

        /// <summary>
        /// 目的のマスまで歩く。閉じた扉は向いて開けてから通る（鍵の扉は通らない）。経路は追跡者と同じ「閉じた扉も通る」経路。
        /// 着いたら true。
        /// </summary>
        public static bool Travel(MansionRun run, Cell goal, int maxSteps = 400)
        {
            var path = new PathField(run.Doors.StalkerPassage);
            for (var i = 0; i < maxSteps && !run.IsOver; i++)
            {
                var here = run.Player.Cell;
                if (here == goal) { return true; }
                var next = path.NextStep(here, goal);
                if (next == here) { return false; }
                var door = run.Mansion.Map.DoorIndexOf(next);
                if (door >= 0 && run.Doors[door] == DoorState.Closed)
                {
                    var d = next.Center - here.Center;
                    Interact(run, Trig.Atan2(d.Y, d.X, 0));
                }

                StepTo(run, next);
            }

            return run.Player.Cell == goal;
        }

        /// <summary>扉のある方を向いて操作する（その Tick は動かない）。</summary>
        public static void Interact(MansionRun run, int facing)
        {
            run.Player.Facing = Trig.Normalize(facing);
            run.Tick(new PlayerInput(0, 0, interact: true));
        }

        /// <summary>構えて <paramref name="facing"/> を向き、撃てるまで待って 1 発撃つ。</summary>
        public static void AimAndFire(MansionRun run, int facing)
        {
            run.Player.Facing = Trig.Normalize(facing);
            for (var i = 0; i < run.Config.AimReadyTicks + run.Config.FireIntervalTicks + 1 && !run.View.AimReady; i++) { run.Tick(new PlayerInput(0, 0, aim: true)); }
            while (run.Player.FireCooldown > 0) { run.Tick(new PlayerInput(0, 0, aim: true)); }
            run.Tick(new PlayerInput(0, 0, aim: true, fire: true));
        }

        /// <summary>弾と回復の保存則（台帳と持ち物が一致する）。</summary>
        public static bool Conserved(MansionRun run, HorrorConfig config)
        {
            var ledger = run.View.Ledger;
            var ammo = config.StartMagazine + config.StartReserve + ledger.AmmoPicked - ledger.ShotsFired;
            var herbs = config.StartHerbs + ledger.HerbsPicked - ledger.HerbsUsed;
            return ammo == run.Player.Magazine + run.Player.Reserve && herbs == run.Player.Herbs;
        }
    }
}
