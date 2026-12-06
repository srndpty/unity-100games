using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>敵の判断（地図なしで Percept だけを与える）と、知覚（音の届き方）。</summary>
    public sealed class EnemyTests
    {
        private static readonly Cell _home = new(5, 5);
        private static readonly Func<Cell, RandomSeries, Cell> _nextColumn = (center, _) => new Cell(center.Column + 1, center.Row);

        [Test]
        public void RoamWalksToWaypointAndLooks()
        {
            var brain = Brain(EnemyKind.Wanderer);
            var order = brain.Think(Percept.Nothing(new Cell(0, 0), Trig.Up), _nextColumn);
            Assert.That(order.Kind, Is.EqualTo(OrderKind.Walk));
            Assert.That(order.Goal, Is.EqualTo(_home));
            Assert.That(order.Pace, Is.EqualTo(Pace.Roam));

            order = brain.Think(Percept.Nothing(_home, Trig.Up), _nextColumn);
            Assert.That(order.Kind, Is.EqualTo(OrderKind.Look));
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Roam));
        }

        [Test]
        public void HeardSoundIsInvestigatedThenRoamResumes()
        {
            var config = Config();
            var brain = Brain(EnemyKind.Wanderer);
            var noise = new Cell(9, 5);
            var order = brain.Think(new Percept(null, noise, _home, false, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Investigate));
            Assert.That(order.Goal, Is.EqualTo(noise));
            Assert.That(order.Pace, Is.EqualTo(Pace.Investigate));
            Assert.That(brain.StartedChase, Is.False, "聞こえただけでは追わない");

            // 着いたら見回し、終わったら巡回へ戻る。
            for (var i = 0; i < config.InvestigateLookTicks; i++)
            {
                Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Investigate), $"{i}");
                Assert.That(brain.Think(Percept.Nothing(noise, Trig.Up), _nextColumn).Kind, Is.EqualTo(OrderKind.Look));
            }

            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Roam));
        }

        [Test]
        public void SeenStartsChaseOnceAndLostLeadsToSearchThenRoam()
        {
            var config = Config();
            var brain = Brain(EnemyKind.Stalker);
            var spot = new Cell(8, 5);
            var order = brain.Think(new Percept(spot.Center, null, _home, false, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Chase));
            Assert.That(brain.StartedChase, Is.True);
            Assert.That(order.Goal, Is.EqualTo(spot));
            Assert.That(order.Pace, Is.EqualTo(Pace.Chase));

            brain.Think(new Percept(spot.Center, null, null, false, Trig.Up), _nextColumn);
            Assert.That(brain.StartedChase, Is.False, "追い続けている間は追い始めを出さない");

            // 見失っても最後に見た位置までは追う。着いたら捜索（中心は見失った位置）。
            Assert.That(brain.Think(Percept.Nothing(null, Trig.Up), _nextColumn).Goal, Is.EqualTo(spot));
            brain.Think(Percept.Nothing(spot, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Search));
            Assert.That(brain.SearchCenter, Is.EqualTo(spot));
            Assert.That(brain.Goal, Is.EqualTo(new Cell(9, 5)));

            // 捜索中に見えたら追跡へ戻る。
            brain.Think(new Percept(spot.Center, null, null, false, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Chase));
            Assert.That(brain.StartedChase, Is.True);

            // 見失って捜索が時間切れになると巡回へ戻る。
            brain.Think(Percept.Nothing(spot, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Search));
            for (var i = 0; i < config.Stalker.SearchTicks && brain.Mode == EnemyMode.Search; i++) { brain.Think(Percept.Nothing(null, Trig.Up), _nextColumn); }
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Roam));
        }

        [Test]
        public void StuckCountsAsArrived()
        {
            var brain = Brain(EnemyKind.Wanderer);
            brain.Think(new Percept(null, new Cell(9, 5), _home, false, Trig.Up), _nextColumn);
            var order = brain.Think(new Percept(null, null, _home, true, Trig.Up), _nextColumn);
            Assert.That(order.Kind, Is.EqualTo(OrderKind.Look), "届かない音の位置は着いたものとして見回す");
        }

        [Test]
        public void StunHoldsExactlyStunTicksThenChasesShooter()
        {
            var config = Config();
            var brain = Brain(EnemyKind.Stalker);
            var shooter = new Cell(2, 2);
            brain.Stun(shooter);
            Assert.That(brain.IsHarmless, Is.True);
            for (var i = 1; i < config.Stalker.StunTicks; i++)
            {
                Assert.That(brain.Think(new Percept(new Cell(9, 9).Center, null, _home, false, Trig.Up), _nextColumn).Kind, Is.EqualTo(OrderKind.Stay), $"{i}");
            }

            var order = brain.Think(Percept.Nothing(_home, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Chase));
            Assert.That(brain.StartedChase, Is.True);
            Assert.That(order.Goal, Is.EqualTo(shooter));
            Assert.That(brain.IsHarmless, Is.False);
        }

        [Test]
        public void RecoverHoldsThenChases()
        {
            var config = Config();
            var brain = Brain(EnemyKind.Wanderer);
            brain.Recover(new Cell(3, 3));
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Recover));
            for (var i = 1; i < config.Wanderer.RecoverTicks; i++) { brain.Think(Percept.Nothing(_home, Trig.Up), _nextColumn); }
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Recover));
            brain.Think(Percept.Nothing(_home, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Chase));
            Assert.That(brain.Goal, Is.EqualTo(new Cell(3, 3)));
        }

        [Test]
        public void DeadStaysDead()
        {
            var brain = Brain(EnemyKind.Wanderer);
            brain.Kill();
            brain.Stun(_home);
            brain.Recover(_home);
            var order = brain.Think(new Percept(_home.Center, _home, _home, false, Trig.Up), _nextColumn);
            Assert.That(brain.Mode, Is.EqualTo(EnemyMode.Dead));
            Assert.That(order.Kind, Is.EqualTo(OrderKind.Stay));
            Assert.That(brain.IsHarmless, Is.True);
        }

        [Test]
        public void ClosedDoorMufflesSound()
        {
            var config = Config();
            var map = Build(TwoRooms).Map;
            var doors = new DoorSet(map);
            var hearing = new Hearing(doors, config.DoorMuffle);
            var door = map.DoorIndexOf(new Cell(7, 4));
            hearing.Spread(new Cell(6, 4), 10);
            Assert.That(hearing.DistanceTo(new Cell(8, 4)), Is.EqualTo(2 + config.DoorMuffle));

            doors.Open(door);
            hearing.Spread(new Cell(6, 4), 10);
            Assert.That(hearing.DistanceTo(new Cell(8, 4)), Is.EqualTo(2));

            // 届く距離ちょうどまで聞こえ、1 足りなければ聞こえない。
            hearing.Spread(new Cell(6, 4), 2);
            Assert.That(hearing.Hears(new Cell(8, 4)), Is.True);
            hearing.Spread(new Cell(6, 4), 1);
            Assert.That(hearing.Hears(new Cell(8, 4)), Is.False);

            // 壁は回り込む（壁越しの直線距離ではなく経路の距離）。
            doors.Close(door);
            hearing.Spread(new Cell(6, 3), 20);
            Assert.That(hearing.DistanceTo(new Cell(8, 3)), Is.EqualTo(4 + config.DoorMuffle));
        }

        [Test]
        public void GunshotCallsWandererThroughClosedDoorButStepsDoNot()
        {
            var run = Run(TwoRooms, Wanderer(new Cell(10, 3), Trig.Right));
            run.PlacePlayer(new Cell(2, 3), Trig.Left);
            for (var i = 0; i < 60; i++) { run.Tick(PlayerInput.Move(0, i % 40 < 20 ? 1 : -1)); }
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Roam), "遠い足音は届かない");

            AimAndFire(run, Trig.Left);
            Assert.That(run.View.Ledger.ShotsFired, Is.EqualTo(1));
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Investigate));
            Assert.That(run.Enemies[0].Brain.Goal, Is.EqualTo(run.Player.Cell));
        }

        [Test]
        public void StalkerIgnoresStepsAndDoorsButHearsGunshot()
        {
            var run = Run(TwoRooms, Stalker(new Cell(9, 3), Trig.Right));
            run.PlacePlayer(new Cell(6, 4), Trig.Right);
            for (var i = 0; i < 40; i++) { run.Tick(PlayerInput.Move(i % 20 < 10 ? -1 : 1, 0, run: true)); }
            Interact(run, Trig.Right);
            Interact(run, Trig.Right);
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Roam));

            AimAndFire(run, Trig.Down);
            Assert.That(run.Enemies[0].Brain.Mode, Is.EqualTo(EnemyMode.Investigate));
        }

        [Test]
        public void PlayerHearsOnlyDirectionOfHiddenSteps()
        {
            // 柱の陰を歩く徘徊者は見えないが、足音の向きだけが聞こえる。
            var config = Config();
            config.Wanderer.StepNoise = 8;
            var run = Run(config, Hall, Wanderer(new Cell(7, 4), Trig.Up));
            run.Enemies[0].Brain.Recover(new Cell(7, 3));
            run.PlacePlayer(new Cell(2, 4), Trig.Right);
            var heard = false;
            for (var i = 0; i < 120 && !heard; i++)
            {
                run.Tick(PlayerInput.None);
                Assert.That(run.View.Enemies.Count, Is.EqualTo(0));
                heard = run.View.Heard.Count > 0;
            }

            Assert.That(heard, Is.True);
        }

        private static EnemyBrain Brain(EnemyKind kind)
        {
            var config = Config();
            return new EnemyBrain(config, config.StatsOf(kind), new[] { new Waypoint(_home, 30, Trig.Up) }, RandomSeries.Derive(1, 0, 1));
        }
    }
}
