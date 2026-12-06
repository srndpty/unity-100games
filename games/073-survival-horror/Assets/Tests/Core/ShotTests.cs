using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>構えと射撃・装填。</summary>
    public sealed class ShotTests
    {
        [Test]
        public void ShotHitsWandererAndStuns()
        {
            var run = Run(Hall, Wanderer(new Cell(6, 1), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            run.TakeEvents();
            AimAndFire(run, Trig.Right);

            var events = run.TakeEvents();
            Assert.That(events & HorrorEvents.Gunshot, Is.EqualTo(HorrorEvents.Gunshot));
            Assert.That(events & HorrorEvents.Hit, Is.EqualTo(HorrorEvents.Hit));
            Assert.That(run.Enemies[0].Health, Is.EqualTo(run.Config.Wanderer.Health - 1));
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Stunned));
            Assert.That(run.View.LastShot!.Value.Hit, Is.True);
            Assert.That(run.View.Magazine, Is.EqualTo(run.Config.StartMagazine - 1));
            Assert.That(run.View.Ledger.Hits, Is.EqualTo(1));
        }

        [Test]
        public void WallStopsShot()
        {
            var run = Run(Hall, Wanderer(new Cell(7, 4), Trig.Right));
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            AimAndFire(run, Trig.Right);

            var shot = run.View.LastShot!.Value;
            Assert.That(shot.Hit, Is.False);
            Assert.That(shot.To.X, Is.LessThanOrEqualTo(4 * T), "柱の手前で止まる");
            Assert.That(run.Enemies[0].Health, Is.EqualTo(run.Config.Wanderer.Health));
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(1));
            Assert.That(run.View.Ledger.Hits, Is.EqualTo(0));
        }

        [Test]
        public void OnlyNearestEnemyIsHit()
        {
            // 番号の小さい敵が奥にいても、射線が先に触れる手前の敵に当たる。
            var run = Run(Hall, Wanderer(new Cell(9, 1), Trig.Right), Wanderer(new Cell(5, 1), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            AimAndFire(run, Trig.Right);
            Assert.That(run.Enemies[0].Health, Is.EqualTo(run.Config.Wanderer.Health));
            Assert.That(run.Enemies[1].Health, Is.EqualTo(run.Config.Wanderer.Health - 1));
        }

        [Test]
        public void WandererFallsOnLastHealthAndIsNotHitAgain()
        {
            var run = Run(Hall, Wanderer(new Cell(6, 1), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            var health = run.Config.Wanderer.Health;
            for (var i = 1; i < health; i++)
            {
                AimAndFire(run, Trig.Right);
                Assert.That(run.Enemies[0].IsDead, Is.False, $"{i} 発目");
            }

            run.TakeEvents();
            AimAndFire(run, Trig.Right);
            Assert.That(run.Enemies[0].IsDead, Is.True);
            Assert.That(run.TakeEvents() & HorrorEvents.Kill, Is.EqualTo(HorrorEvents.Kill));
            Assert.That(run.View.Ledger.Kills, Is.EqualTo(1));

            // 倒れた敵は射線を止めない。
            AimAndFire(run, Trig.Right);
            Assert.That(run.View.LastShot!.Value.Hit, Is.False);
            Assert.That(run.View.Ledger.Hits, Is.EqualTo(health));
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(health + 1));
        }

        [Test]
        public void StalkerIsOnlyStunned()
        {
            var config = Config();
            config.StartMagazine = config.MagazineSize;
            var run = Run(config, Hall, Stalker(new Cell(6, 1), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            for (var i = 0; i < config.MagazineSize; i++) { AimAndFire(run, Trig.Right); }

            Assert.That(run.Enemies[0].IsDead, Is.False);
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Stunned));
            Assert.That(run.View.Ledger.StalkerStuns, Is.EqualTo(config.MagazineSize));
            Assert.That(run.View.Ledger.Kills, Is.EqualTo(0));
            Assert.That(run.View.Magazine, Is.EqualTo(0));
        }

        [Test]
        public void FireNeedsAimReadyTicks()
        {
            var config = Config();

            // 構えて AimReadyTicks 目の Tick ではまだ撃てない。
            var early = Run(Hall);
            Repeat(early, new PlayerInput(0, 0, aim: true), config.AimReadyTicks - 1);
            early.Tick(new PlayerInput(0, 0, aim: true, fire: true));
            Assert.That(early.View.Notice, Is.EqualTo(Notice.NotReady));
            Assert.That(early.View.Magazine, Is.EqualTo(config.StartMagazine));

            // その次の Tick から撃てる。
            var ready = Run(Hall);
            Repeat(ready, new PlayerInput(0, 0, aim: true), config.AimReadyTicks);
            ready.Tick(new PlayerInput(0, 0, aim: true, fire: true));
            Assert.That(ready.View.Notice, Is.EqualTo(Notice.None));
            Assert.That(ready.View.Magazine, Is.EqualTo(config.StartMagazine - 1));

            // 構えを解くと待ち直し。
            ready.Tick(PlayerInput.None);
            Assert.That(ready.View.Aiming, Is.False);
            Assert.That(ready.View.AimReady, Is.False);
        }

        [Test]
        public void FireIntervalIsKept()
        {
            var config = Config();
            var run = Run(Hall);
            Repeat(run, new PlayerInput(0, 0, aim: true), config.AimReadyTicks);
            run.Tick(new PlayerInput(0, 0, aim: true, fire: true));
            for (var i = 1; i < config.FireIntervalTicks; i++) { run.Tick(new PlayerInput(0, 0, aim: true, fire: true)); }
            Assert.That(run.View.Magazine, Is.EqualTo(config.StartMagazine - 1));
            run.Tick(new PlayerInput(0, 0, aim: true, fire: true));
            Assert.That(run.View.Magazine, Is.EqualTo(config.StartMagazine - 2));
        }

        [Test]
        public void FireWithoutAimDoesNothing()
        {
            var run = Run(Hall);
            run.Tick(new PlayerInput(0, 0, fire: true));
            Assert.That(run.View.Magazine, Is.EqualTo(run.Config.StartMagazine));
            Assert.That(run.View.Notice, Is.EqualTo(Notice.None));
        }

        [Test]
        public void AimTurnsInPlace()
        {
            var config = Config();
            var run = Run(Hall);
            run.PlacePlayer(new Cell(6, 1), Trig.Up);
            var body = run.View.Body;
            run.Tick(new PlayerInput(1, 0, aim: true));
            Assert.That(run.View.Facing, Is.EqualTo(Trig.Normalize(Trig.Up - config.AimTurnSpeed)), "右キーで時計回り");
            run.Tick(new PlayerInput(-1, 1, aim: true));
            Assert.That(run.View.Facing, Is.EqualTo(Trig.Up));
            Assert.That(run.View.Body, Is.EqualTo(body), "構えている間は動かない");
        }

        [Test]
        public void EmptyMagazineClicks()
        {
            var config = Config();
            config.StartMagazine = 0;
            var run = Run(config, Hall);
            Repeat(run, new PlayerInput(0, 0, aim: true), config.AimReadyTicks);
            run.TakeEvents();
            run.Tick(new PlayerInput(0, 0, aim: true, fire: true));
            Assert.That(run.View.Notice, Is.EqualTo(Notice.Empty));
            Assert.That(run.TakeEvents() & (HorrorEvents.Empty | HorrorEvents.Gunshot), Is.EqualTo(HorrorEvents.Empty));
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(0));
        }

        [Test]
        public void ReloadTakesReloadTicks()
        {
            var config = Config();
            config.StartMagazine = 2;
            config.StartReserve = 6;
            var run = Run(config, Hall);
            run.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(run.View.ReloadLeft, Is.EqualTo(config.ReloadTicks));

            // 装填中は撃てず、もう一度押しても延びない。
            Repeat(run, new PlayerInput(0, 0, aim: true), config.AimReadyTicks);
            run.Tick(new PlayerInput(0, 0, aim: true, fire: true, reload: true));
            Assert.That(run.View.Notice, Is.EqualTo(Notice.Reloading));
            Repeat(run, PlayerInput.None, config.ReloadTicks - config.AimReadyTicks - 2);
            Assert.That(run.View.ReloadLeft, Is.EqualTo(1));
            Assert.That(run.View.Magazine, Is.EqualTo(2));

            run.TakeEvents();
            run.Tick(PlayerInput.None);
            Assert.That(run.TakeEvents() & HorrorEvents.Reloaded, Is.EqualTo(HorrorEvents.Reloaded));
            Assert.That(run.View.Magazine, Is.EqualTo(config.MagazineSize));
            Assert.That(run.View.Reserve, Is.EqualTo(2));
        }

        [Test]
        public void ReloadIsRefusedWhenFullOrNoReserve()
        {
            var config = Config();
            var full = Run(config, Hall);
            full.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(full.View.Notice, Is.EqualTo(Notice.MagazineFull));
            Assert.That(full.View.ReloadLeft, Is.EqualTo(0));

            config.StartMagazine = 1;
            var none = Run(config, Hall);
            none.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(none.View.Notice, Is.EqualTo(Notice.NoReserve));
            Assert.That(none.View.ReloadLeft, Is.EqualTo(0));
        }
    }
}
