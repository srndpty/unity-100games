using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>射撃（照準の補助）と装填。</summary>
    public sealed class ShotTests
    {
        [Test]
        public void ShotHitsWandererAndStuns()
        {
            var run = Run(Hall, Wanderer(new Cell(6, 1), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            run.TakeEvents();
            FireAt(run, Trig.Right);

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
            FireAt(run, Trig.Right);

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
            FireAt(run, Trig.Right);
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
                FireAt(run, Trig.Right);
                Assert.That(run.Enemies[0].IsDead, Is.False, $"{i} 発目");
            }

            run.TakeEvents();
            FireAt(run, Trig.Right);
            Assert.That(run.Enemies[0].IsDead, Is.True);
            Assert.That(run.TakeEvents() & HorrorEvents.Kill, Is.EqualTo(HorrorEvents.Kill));
            Assert.That(run.View.Ledger.Kills, Is.EqualTo(1));

            // 倒れた敵は射線を止めない。
            FireAt(run, Trig.Right);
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
            for (var i = 0; i < config.MagazineSize; i++) { FireAt(run, Trig.Right); }

            Assert.That(run.Enemies[0].IsDead, Is.False);
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Stunned));
            Assert.That(run.View.Ledger.StalkerStuns, Is.EqualTo(config.MagazineSize));
            Assert.That(run.View.Ledger.Kills, Is.EqualTo(0));
            Assert.That(run.View.Magazine, Is.EqualTo(0));
        }

        [Test]
        public void FireIsImmediateAndWorksWhileWalking()
        {
            var config = Config();

            // 構えはなく、押した Tick に撃てる。
            var run = Run(Hall);
            run.Tick(new PlayerInput(0, 0, fire: true));
            Assert.That(run.View.RefusalOf(ActionKind.Fire), Is.EqualTo(Notice.None));
            Assert.That(run.View.Magazine, Is.EqualTo(config.StartMagazine - 1));

            // 歩きながら撃てる。歩いた向きへ撃ち、体は歩いた分だけ動く。
            var walking = Run(Hall);
            walking.PlacePlayer(new Cell(6, 1), Trig.Up);
            var before = walking.View.Center;
            walking.Tick(new PlayerInput(1, 0, fire: true));
            Assert.That(walking.View.Magazine, Is.EqualTo(config.StartMagazine - 1));
            Assert.That(walking.View.Facing, Is.EqualTo(Trig.Right));
            Assert.That(walking.View.Center.X, Is.EqualTo(before.X + config.WalkSpeed));
            Assert.That(walking.View.LastShot!.Value.To.Y, Is.EqualTo(walking.View.LastShot!.Value.From.Y), "歩いた向き（右）へ撃つ");
        }

        [Test]
        public void FireIntervalIsKept()
        {
            var config = Config();
            var run = Run(Hall);
            run.Tick(new PlayerInput(0, 0, fire: true));
            for (var i = 1; i < config.FireIntervalTicks; i++) { run.Tick(new PlayerInput(0, 0, fire: true)); }
            Assert.That(run.View.Magazine, Is.EqualTo(config.StartMagazine - 1));
            run.Tick(new PlayerInput(0, 0, fire: true));
            Assert.That(run.View.Magazine, Is.EqualTo(config.StartMagazine - 2));
        }

        [Test]
        public void AimAssistTurnsToVisibleEnemyNearFacing()
        {
            // 右から 11° ほどずれた徘徊者。補助があれば当たり、向きもその敵へ向く。
            var run = Run(Hall, Wanderer(new Cell(6, 2), Trig.Right));
            run.PlacePlayer(new Cell(1, 1), Trig.Right);
            FireAt(run, Trig.Right);
            Assert.That(run.View.LastShot!.Value.Hit, Is.True);
            Assert.That(run.Enemies[0].Health, Is.EqualTo(run.Config.Wanderer.Health - 1));
            Assert.That(run.View.Facing, Is.Not.EqualTo(Trig.Right));

            // 補助なしなら、同じ向きでは外れる。
            var config = Config();
            config.AimAssistHalfAngle = 0;
            var plain = Run(config, Hall, Wanderer(new Cell(6, 2), Trig.Right));
            plain.PlacePlayer(new Cell(1, 1), Trig.Right);
            FireAt(plain, Trig.Right);
            Assert.That(plain.View.LastShot!.Value.Hit, Is.False);
            Assert.That(plain.View.Facing, Is.EqualTo(Trig.Right));
        }

        [Test]
        public void AimAssistIgnoresEnemiesOutsideAngleOrSight()
        {
            // 補助の角度の外（右から 45°）。
            var wide = Run(Hall, Wanderer(new Cell(5, 5), Trig.Right));
            wide.PlacePlayer(new Cell(1, 1), Trig.Right);
            FireAt(wide, Trig.Right);
            Assert.That(wide.View.Facing, Is.EqualTo(Trig.Right));
            Assert.That(wide.Enemies[0].Health, Is.EqualTo(wide.Config.Wanderer.Health));

            // 角度の中でも、明かりが届かず見えていない敵には向かない（見えない敵の有無を撃つ向きから漏らさない）。
            var config = Config();
            config.LightRange = config.AmbientSight;
            var dark = Run(config, Hall, Wanderer(new Cell(6, 2), Trig.Right));
            dark.PlacePlayer(new Cell(1, 1), Trig.Right);
            Assert.That(dark.View.Enemies.Count, Is.EqualTo(0));
            FireAt(dark, Trig.Right);
            Assert.That(dark.View.Facing, Is.EqualTo(Trig.Right));
            Assert.That(dark.View.LastShot!.Value.Hit, Is.False);
        }

        [Test]
        public void EmptyMagazineClicks()
        {
            var config = Config();
            config.StartMagazine = 0;
            var run = Run(config, Hall);
            run.TakeEvents();
            run.Tick(new PlayerInput(0, 0, fire: true));
            Assert.That(run.View.RefusalOf(ActionKind.Fire), Is.EqualTo(Notice.Empty));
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
            run.Tick(new PlayerInput(0, 0, fire: true, reload: true));
            Assert.That(run.View.RefusalOf(ActionKind.Fire), Is.EqualTo(Notice.Reloading));
            Repeat(run, PlayerInput.None, config.ReloadTicks - 2);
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
            Assert.That(full.View.RefusalOf(ActionKind.Reload), Is.EqualTo(Notice.MagazineFull));
            Assert.That(full.View.ReloadLeft, Is.EqualTo(0));

            config.StartMagazine = 1;
            var none = Run(config, Hall);
            none.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(none.View.RefusalOf(ActionKind.Reload), Is.EqualTo(Notice.NoReserve));
            Assert.That(none.View.ReloadLeft, Is.EqualTo(0));
        }
    }
}
