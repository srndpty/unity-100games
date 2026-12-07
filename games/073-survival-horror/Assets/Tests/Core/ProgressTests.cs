using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>
    /// 題材固有「弾切れでも進行可能な経路あり」と「鍵消費で進行不能にならない」。
    /// 弾を 1 発も撃たずに鍵を順に使って脱出でき、鍵はどう使っても詰まない地図だけが作れる。
    /// </summary>
    public sealed class ProgressTests
    {
        [Test]
        public void ManorEscapesWithoutAmmo()
        {
            // 弾 0 で始め、敵のいない本番の地図を鍵の順にたどる。
            var config = Config();
            config.StartMagazine = 0;
            var run = new MansionRun(config, Build(Mansion.ManorRows), 1);
            var map = run.Mansion.Map;

            Assert.That(Travel(run, Find(run, KeyKind.Copper)), Is.True, "銅の鍵へ");
            Assert.That(run.Player.KeysOf(KeyKind.Copper), Is.EqualTo(1));
            Assert.That(Travel(run, Below(LockedDoor(map, KeyKind.Copper))), Is.True, "銅の扉の前へ");
            Interact(run, Trig.Up);
            Assert.That(run.Doors[map.DoorIndexOf(LockedDoor(map, KeyKind.Copper))], Is.EqualTo(DoorState.Open));

            Assert.That(Travel(run, Find(run, KeyKind.Silver)), Is.True, "銀の鍵へ");
            Assert.That(Travel(run, Above(LockedDoor(map, KeyKind.Silver))), Is.True, "銀の扉の前へ");
            Interact(run, Trig.Down);
            Travel(run, run.Mansion.Exit);
            if (!run.IsOver) { run.Tick(PlayerInput.None); }

            Assert.That(run.Status, Is.EqualTo(MatchStatus.Escaped));
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(0));
            Assert.That(run.View.Ledger.KeysUsed, Is.EqualTo(2));
            Assert.That(run.Player.KeysOf(KeyKind.Copper) + run.Player.KeysOf(KeyKind.Silver), Is.EqualTo(0));
        }

        [Test]
        public void EnemyDoesNotBlockTheWay()
        {
            // 敵はプレイヤーの移動を遮らない。触れると被弾するが、通り抜けて脱出できる（弾がなくても詰まない）。
            var config = Config();
            config.StartMagazine = 0;
            var run = Run(config, Hall, Wanderer(new Cell(6, 1), Trig.Left));
            Travel(run, run.Mansion.Exit);
            if (!run.IsOver) { run.Tick(PlayerInput.None); }

            Assert.That(run.Status, Is.EqualTo(MatchStatus.Escaped));
            Assert.That(run.View.Ledger.DamageTaken, Is.GreaterThan(0));
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(0));
        }

        [Test]
        public void RoomWithoutLoopIsRejected()
        {
            // 出入口が 1 つで柱もない部屋は、敵をかわして回れないので作れない。
            var rows = new[]
            {
                "##########",
                "#....#...#",
                "#....+...#",
                "#.S..#..E#",
                "#....#...#",
                "#....#...#",
                "##########",
            };
            var error = Assert.Catch<ArgumentException>(() => Build(rows));
            Assert.That(error!.Message.Contains("回り込める柱", StringComparison.Ordinal), Is.True, error.Message);

            // 対照：出入口を 2 つにすると作れる。
            var looped = (string[])rows.Clone();
            looped[4] = "#....+...#";
            Assert.That(Build(looped).Map.RoomCount, Is.EqualTo(2));
        }

        [Test]
        public void ClosedDoorDelaysStalkerByOpenTicks()
        {
            var config = Config();
            var map = Build(TwoRooms).Map;
            var doors = new DoorSet(map);
            var door = map.DoorIndexOf(new Cell(7, 4));
            var stalker = new EnemyBody(config, config.Stalker, doors.StalkerPassage, new Cell(8, 4), Trig.Left);
            var order = Order.Walk(new Cell(5, 4), Pace.Chase, null);
            for (var i = 1; i < config.Stalker.OpenDoorTicks; i++)
            {
                Assert.That(stalker.Execute(order, doors, out _), Is.EqualTo(-1));
                Assert.That(doors[door], Is.EqualTo(DoorState.Closed), $"{i} Tick 目");
                Assert.That(stalker.Position, Is.EqualTo(new Cell(8, 4).Center));
            }

            Assert.That(stalker.Execute(order, doors, out _), Is.EqualTo(door), "開ける Tick 数ちょうどで開く");
            Assert.That(doors[door], Is.EqualTo(DoorState.Open));

            // 徘徊者は閉じた扉の前で行き詰まる（開けない）。
            var shut = new DoorSet(map);
            var wanderer = new EnemyBody(config, config.Wanderer, shut.WanderPassage, new Cell(8, 4), Trig.Left);
            for (var i = 0; i < 300; i++) { wanderer.Execute(order, shut, out _); }
            Assert.That(wanderer.Stuck, Is.True);
            Assert.That(wanderer.Position, Is.EqualTo(new Cell(8, 4).Center));
            Assert.That(shut[door], Is.EqualTo(DoorState.Closed));
        }

        [Test]
        public void ManorKeysCannotDeadlock()
        {
            var check = Mansion.Manor().KeyCheck;
            Assert.That(check.Ok, Is.True, check.Reason);
            Assert.That(check.States, Is.GreaterThan(4));
        }

        [Test]
        public void OneKeyForTwoDoorsIsRejected()
        {
            // 銅の鍵 1 本で銅の扉 2 枚のどちらも開けられる。行き止まりの側に使うと通用口へ届かない。
            var rows = new[]
            {
                "#############",
                "#...#...#...#",
                "#...1Sc.1..E#",
                "#...#...#...#",
                "#############",
            };
            var check = KeyCheck(rows);
            Assert.That(check.Ok, Is.False);
            Assert.That(check.Reason, Is.Not.Empty);
            var error = Assert.Catch<ArgumentException>(() => Build(rows));
            Assert.That(error!.Message.Contains("詰み", StringComparison.Ordinal), Is.True, error.Message);

            // 対照：鍵が 2 本あれば、どちらに先に使っても詰まない。
            var twoKeys = (string[])rows.Clone();
            twoKeys[2] = "#...1Scc1..E#";
            Assert.That(KeyCheck(twoKeys).Ok, Is.True, KeyCheck(twoKeys).Reason);
        }

        [Test]
        public void KeyBehindItsOwnDoorIsRejected()
        {
            // 鍵がその鍵の扉の向こうにしかない。
            var rows = new[]
            {
                "#########",
                "#...#...#",
                "#.S.1.c.#",
                "#...#..E#",
                "#########",
            };
            Assert.That(KeyCheck(rows).Ok, Is.False);
        }

        [Test]
        public void WrongOrMissingKeyIsRefusedWithoutConsuming()
        {
            var run = new MansionRun(Config(), Mansion.Manor(), 1);
            var copper = LockedDoor(run.Mansion.Map, KeyKind.Copper);
            var door = run.Mansion.Map.DoorIndexOf(copper);
            run.PlacePlayer(Below(copper), Trig.Up);

            Interact(run, Trig.Up);
            Assert.That(run.View.RefusalOf(ActionKind.Interact), Is.EqualTo(Notice.Locked));
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Locked));

            run.Player.AddKey(KeyKind.Silver);
            Interact(run, Trig.Up);
            Assert.That(run.View.RefusalOf(ActionKind.Interact), Is.EqualTo(Notice.WrongKey));
            Assert.That(run.Player.KeysOf(KeyKind.Silver), Is.EqualTo(1));
            Assert.That(run.View.Ledger.KeysUsed, Is.EqualTo(0));

            run.Player.AddKey(KeyKind.Copper);
            run.TakeEvents();
            Interact(run, Trig.Up);
            Assert.That(run.TakeEvents() & HorrorEvents.DoorUnlocked, Is.EqualTo(HorrorEvents.DoorUnlocked));
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Open));
            Assert.That(run.Player.KeysOf(KeyKind.Copper), Is.EqualTo(0));
            Assert.That(run.Player.KeysOf(KeyKind.Silver), Is.EqualTo(1));
            Assert.That(run.View.Ledger.KeysUsed, Is.EqualTo(1));

            // 開けた鍵の扉はふつうの扉になり、閉めても開け直しても鍵を使わない。
            Interact(run, Trig.Up);
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Closed));
            Interact(run, Trig.Up);
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Open));
            Assert.That(run.View.Ledger.KeysUsed, Is.EqualTo(1));
            Assert.That(run.Player.KeysOf(KeyKind.Silver), Is.EqualTo(1));
        }

        [Test]
        public void InteractWithoutDoorIsRefused()
        {
            var run = Run(Hall);
            Interact(run, Trig.Right);
            Assert.That(run.View.RefusalOf(ActionKind.Interact), Is.EqualTo(Notice.NoDoor));
            Assert.That(run.TakeEvents() & HorrorEvents.Refused, Is.EqualTo(HorrorEvents.Refused));
        }

        private static KeyGraph.Result KeyCheck(string[] rows)
        {
            var marks = new List<(char Mark, Cell Cell)>();
            var map = MansionMap.Parse(rows, "Sahcs", marks);
            var start = default(Cell);
            var keys = new List<(Cell, KeyKind)>();
            foreach (var (mark, cell) in marks)
            {
                if (mark == 'S') { start = cell; }
                if (mark == 'c') { keys.Add((cell, KeyKind.Copper)); }
                if (mark == 's') { keys.Add((cell, KeyKind.Silver)); }
            }

            return KeyGraph.Check(map, start, keys);
        }

        private static Cell Find(MansionRun run, KeyKind key)
        {
            foreach (var item in run.Mansion.Items)
            {
                if (item.Kind == ItemKind.Key && item.Key == key) { return item.Cell; }
            }

            throw new InvalidOperationException($"鍵 {key} がありません。");
        }

        private static Cell LockedDoor(MansionMap map, KeyKind key)
        {
            foreach (var door in map.Doors)
            {
                if (map[door] == TileKind.LockedDoor && map.LockOf(door) == key) { return door; }
            }

            throw new InvalidOperationException($"{key} の扉がありません。");
        }

        private static Cell Below(Cell cell) => new(cell.Column, cell.Row - 1);

        private static Cell Above(Cell cell) => new(cell.Column, cell.Row + 1);
    }
}
