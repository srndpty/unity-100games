using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>拾う・回復・扉・被弾・勝敗と時間。</summary>
    public sealed class RulesTests
    {
        private static readonly string[] _ammoHall = Swap(Hall, 6, "#Sa.........E#");

        private static readonly string[] _herbHall = Swap(Hall, 6, "#Sh.........E#");

        [Test]
        public void AmmoIsTakenUpToReserveCap()
        {
            var config = Config();
            config.ReserveCap = 3;
            config.StartReserve = 2;
            var run = Run(config, _ammoHall);
            StepTo(run, new Cell(2, 1));
            Assert.That(run.View.Reserve, Is.EqualTo(3));
            Assert.That(run.ItemLeft(0), Is.EqualTo(Mansion.AmmoPerBox - 1));
            Assert.That(run.View.Ledger.AmmoPicked, Is.EqualTo(1));
            Assert.That(run.View.Items.Count, Is.EqualTo(1), "残りがある品は見えたまま");
            Assert.That(run.View.Items[0].Amount, Is.EqualTo(Mansion.AmmoPerBox - 1));

            // 予備が満杯なら触れても拾わない。
            run.TakeEvents();
            StepTo(run, new Cell(3, 1));
            StepTo(run, new Cell(2, 1));
            Assert.That(run.TakeEvents() & HorrorEvents.Refused, Is.EqualTo(HorrorEvents.Refused));
            Assert.That(run.ItemLeft(0), Is.EqualTo(Mansion.AmmoPerBox - 1));
            Assert.That(Conserved(run, config), Is.True);
        }

        [Test]
        public void HerbHealsUpToMaxHealth()
        {
            var config = Config();
            var run = Run(config, _herbHall);
            run.Player.Health = 1;
            StepTo(run, new Cell(2, 1));
            Assert.That(run.View.Herbs, Is.EqualTo(1));
            Assert.That(run.View.Items.Count, Is.EqualTo(0), "拾った品は消える");

            run.Tick(new PlayerInput(0, 0, heal: true));
            Assert.That(run.View.Health, Is.EqualTo(1 + config.HerbHeal));
            Assert.That(run.View.Herbs, Is.EqualTo(0));

            run.Tick(new PlayerInput(0, 0, heal: true));
            Assert.That(run.View.RefusalOf(ActionKind.Heal), Is.EqualTo(Notice.NoHerb));

            run.Player.Herbs = 1;
            run.Player.Health = config.MaxHealth;
            run.Tick(new PlayerInput(0, 0, heal: true));
            Assert.That(run.View.RefusalOf(ActionKind.Heal), Is.EqualTo(Notice.HealthFull));
            Assert.That(run.View.Herbs, Is.EqualTo(1));

            // 上限までしか戻らない（戻した量だけ数える）。
            run.Player.Health = config.MaxHealth - 1;
            run.Tick(new PlayerInput(0, 0, heal: true));
            Assert.That(run.View.Health, Is.EqualTo(config.MaxHealth));
            Assert.That(run.View.Ledger.HealthRestored, Is.EqualTo(config.HerbHeal + 1));
            Assert.That(run.View.Ledger.HerbsUsed, Is.EqualTo(2));
        }

        [Test]
        public void HerbIsLeftWhenPouchIsFull()
        {
            var config = Config();
            config.HerbCap = 0;
            var run = Run(config, _herbHall);
            run.TakeEvents();
            StepTo(run, new Cell(2, 1));
            Assert.That(run.TakeEvents() & HorrorEvents.Refused, Is.EqualTo(HorrorEvents.Refused));
            Assert.That(run.ItemLeft(0), Is.EqualTo(1));
            Assert.That(run.View.Herbs, Is.EqualTo(0));
        }

        [Test]
        public void DoorCannotCloseOnBody()
        {
            var run = Run(TwoRooms);
            var door = run.Mansion.Map.DoorIndexOf(new Cell(7, 4));
            run.PlacePlayer(new Cell(6, 4), Trig.Right);
            Interact(run, Trig.Right);
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Open));

            // 体が扉のマスにかかったまま（マスはまだ手前）では閉まらない。
            Repeat(run, PlayerInput.Move(1, 0), 4);
            Assert.That(run.View.Cell, Is.EqualTo(new Cell(6, 4)));
            Interact(run, Trig.Right);
            Assert.That(run.View.RefusalOf(ActionKind.Interact), Is.EqualTo(Notice.Blocked));
            Assert.That(run.Doors[door], Is.EqualTo(DoorState.Open));
        }

        [Test]
        public void ClosedDoorStopsPlayer()
        {
            var run = Run(TwoRooms);
            run.PlacePlayer(new Cell(6, 4), Trig.Right);
            Repeat(run, PlayerInput.Move(1, 0), 30);
            Assert.That(run.View.Body.Right, Is.EqualTo(7 * T));
        }

        [Test]
        public void ContactHurtsOncePerInvulnerability()
        {
            var config = Config();
            var run = Run(config, Hall, Wanderer(new Cell(7, 1), Trig.Left));
            run.PlacePlayer(new Cell(6, 1), Trig.Right);
            var tick = 0;
            while (run.View.Ledger.DamageTaken == 0 && tick++ < 100) { run.Tick(PlayerInput.None); }
            Assert.That(run.View.Ledger.DamageTaken, Is.EqualTo(config.Wanderer.Damage));
            Assert.That(run.View.Invulnerable, Is.EqualTo(config.InvulnerableTicks));
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Recover), "触れた敵は止まる");
            Assert.That(run.View.KnockLeft, Is.EqualTo(config.KnockbackTicks));

            // 無敵の間（触れた敵はさらに長く止まる）は受けない。触れた敵は止まり続ける。
            Repeat(run, PlayerInput.None, config.InvulnerableTicks - 1);
            Assert.That(run.View.Ledger.DamageTaken, Is.EqualTo(config.Wanderer.Damage));
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Recover));
            Repeat(run, PlayerInput.None, 200);
            Assert.That(run.View.Ledger.DamageTaken, Is.GreaterThan(config.Wanderer.Damage));
            Assert.That(run.View.Health, Is.EqualTo(config.MaxHealth - run.View.Ledger.DamageTaken));
        }

        [Test]
        public void ContactKnocksPlayerAwayAndIgnoresInputMeanwhile()
        {
            var config = Config();
            var run = Run(config, Hall, Wanderer(new Cell(7, 1), Trig.Left));
            run.PlacePlayer(new Cell(6, 1), Trig.Right);
            var tick = 0;
            while (run.View.Ledger.DamageTaken == 0 && tick++ < 100) { run.Tick(PlayerInput.None); }
            var hitAt = run.View.Center;
            var facing = run.View.Facing;
            var magazine = run.View.Magazine;

            // 敵（右）から遠ざかる左へ、操作（右へ歩く・撃つ）に関わらず KnockbackTicks の間だけ押し出される。
            Repeat(run, new PlayerInput(1, 0, fire: true), config.KnockbackTicks);
            Assert.That(run.View.KnockLeft, Is.EqualTo(0));
            Assert.That(run.View.Center.X, Is.EqualTo(hitAt.X - (config.KnockbackTicks * config.KnockbackSpeed)));
            Assert.That(run.View.Center.Y, Is.EqualTo(hitAt.Y));
            Assert.That(run.View.Facing, Is.EqualTo(facing), "押し出されても向きは変わらない");
            Assert.That(run.View.Magazine, Is.EqualTo(magazine), "押し出されている間は撃てない");

            // 明けたら操作が効く。
            run.Tick(new PlayerInput(1, 0));
            Assert.That(run.View.Center.X, Is.EqualTo(hitAt.X - (config.KnockbackTicks * config.KnockbackSpeed) + config.WalkSpeed));
        }

        [Test]
        public void KnockbackStopsAtWalls()
        {
            var config = Config();

            // 左の壁際で右から触れられても、壁を抜けない。
            var run = Run(config, Hall, Wanderer(new Cell(2, 1), Trig.Left));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            var tick = 0;
            while (run.View.Ledger.DamageTaken == 0 && tick++ < 100) { run.Tick(PlayerInput.None); }
            Repeat(run, PlayerInput.None, config.KnockbackTicks);
            Assert.That(run.View.Body.X, Is.EqualTo(T), "壁の内側で止まる");
        }

        [Test]
        public void RecoverMustOutlastInvulnerability()
        {
            var config = Config();
            config.Stalker.RecoverTicks = config.InvulnerableTicks - 1;
            Assert.Catch<ArgumentException>(config.Validate);
            config.Stalker.RecoverTicks = config.InvulnerableTicks;
            Assert.DoesNotThrow(config.Validate);
            config.KnockbackTicks = config.InvulnerableTicks + 1;
            Assert.Catch<ArgumentException>(config.Validate);
        }

        [Test]
        public void TimeRunsOutAtLimit()
        {
            var config = Config();
            config.TimeLimitTicks = 100;
            var run = Run(config, Hall);
            Repeat(run, PlayerInput.None, 99);
            Assert.That(run.Status, Is.EqualTo(MatchStatus.Playing));
            Assert.That(run.View.RemainingTicks, Is.EqualTo(1));
            run.TakeEvents();
            run.Tick(PlayerInput.None);
            Assert.That(run.Status, Is.EqualTo(MatchStatus.TimeUp));
            Assert.That(run.View.RemainingTicks, Is.EqualTo(0));
            Assert.That(run.TakeEvents() & HorrorEvents.TimeUp, Is.EqualTo(HorrorEvents.TimeUp));
        }

        [Test]
        public void DefaultTimeLimitIsFifteenMinutes()
        {
            Assert.That(Config().TimeLimitTicks, Is.EqualTo(54000));
        }

        [Test]
        public void EscapeAtExit()
        {
            var run = Run(Hall);
            run.PlacePlayer(new Cell(11, 1), Trig.Right);
            run.TakeEvents();
            for (var i = 0; i < 20 && !run.IsOver; i++) { run.Tick(PlayerInput.Move(1, 0)); }
            Assert.That(run.Status, Is.EqualTo(MatchStatus.Escaped));
            Assert.That(run.TakeEvents() & HorrorEvents.Escaped, Is.EqualTo(HorrorEvents.Escaped));
        }

        [Test]
        public void DeathBeatsEscapeInSameTick()
        {
            // 通用口に入る Tick に無敵が切れて最後の体力を失う。同じ Tick なら敗北。
            var run = Run(Hall, Wanderer(new Cell(12, 1), Trig.Left));
            run.PlacePlayer(new Cell(11, 1), Trig.Right);
            run.Player.Health = 1;
            run.Player.Invulnerable = (T / 2) / run.Config.WalkSpeed;
            var ticks = 0;
            while (!run.IsOver && ticks++ < 20) { run.Tick(PlayerInput.Move(1, 0)); }
            Assert.That(run.View.Cell, Is.EqualTo(run.Mansion.Exit));
            Assert.That(run.Status, Is.EqualTo(MatchStatus.Dead));
            Assert.That(run.TakeEvents() & (HorrorEvents.Died | HorrorEvents.Escaped), Is.EqualTo(HorrorEvents.Died));
        }

        [Test]
        public void FinishedRunIgnoresInput()
        {
            var run = Run(Hall);
            run.PlacePlayer(new Cell(11, 1), Trig.Right);
            while (!run.IsOver) { run.Tick(PlayerInput.Move(1, 0)); }
            run.TakeEvents();
            var hash = run.Hash();
            var ticks = run.Ticks;
            run.Tick(new PlayerInput(-1, 0, fire: true, interact: true, reload: true, heal: true));
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(run.Ticks, Is.EqualTo(ticks));
            Assert.That(run.TakeEvents(), Is.EqualTo(HorrorEvents.None));
        }

        [Test]
        public void RunningIsFasterAndLouder()
        {
            var config = Config();
            var walk = Run(Hall);
            var run = Run(Hall);
            walk.Tick(PlayerInput.Move(1, 0));
            run.Tick(PlayerInput.Move(1, 0, run: true));
            Assert.That(run.View.Center.X - walk.View.Center.X, Is.EqualTo(config.RunSpeed - config.WalkSpeed));
            Assert.That(run.View.Running, Is.True);

            // 斜めは各軸 181/256 倍。
            var diagonal = Run(Hall);
            var start = diagonal.View.Center;
            diagonal.Tick(PlayerInput.Move(1, 1));
            Assert.That(diagonal.View.Center - start, Is.EqualTo(new Vec2i(HorrorConfig.DiagonalOf(config.WalkSpeed), HorrorConfig.DiagonalOf(config.WalkSpeed))));
        }

        private static string[] Swap(string[] rows, int index, string line)
        {
            var copy = (string[])rows.Clone();
            copy[index] = line;
            return copy;
        }
    }
}
