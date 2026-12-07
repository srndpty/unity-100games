using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>設定の検証・本番の洋館・保存則・再現性。</summary>
    public sealed class MatchTests
    {
        /// <summary>本番の洋館・シード 7 で、決まった乱択の入力を 3000 Tick 与えた最後の状態のハッシュ（.NET と Mono で同じ）。</summary>
        private const uint FixedHash = 2916684766u;

        [Test]
        public void DefaultConfigIsValidAndManorIsBuilt()
        {
            var config = Config();
            config.Validate();
            var manor = Mansion.Manor();
            Assert.That(manor.Map.RoomCount, Is.EqualTo(6));
            Assert.That(manor.Map.Doors.Count, Is.GreaterThanOrEqualTo(8));
            Assert.That(manor.Enemies.Count, Is.EqualTo(6));
            for (var room = 0; room < manor.Map.RoomCount; room++)
            {
                Assert.That(manor.DoorsOf(room) >= 2 || manor.HasPillar(room), Is.True, manor.RoomName(room));
            }
        }

        [Test]
        public void ManorAmmoCannotKillEveryWanderer()
        {
            var config = Config();
            var manor = Mansion.Manor();
            Assert.That(manor.AmmoProblem(config), Is.Null);
            Assert.That(manor.TotalAmmo(config), Is.EqualTo(14));

            // 境界：全部を倒せる数ちょうどになったら拒否する。
            var needed = 0;
            foreach (var enemy in manor.Enemies)
            {
                if (enemy.Kind == EnemyKind.Wanderer) { needed += config.Wanderer.Health; }
            }

            config.StartReserve = needed - (int)manor.TotalAmmo(Config());
            Assert.That(manor.TotalAmmo(config), Is.EqualTo(needed));
            Assert.That(manor.AmmoProblem(config), Is.Not.Null);
        }

        [Test]
        public void BrokenEnemyRulesAreRejected()
        {
            AssertRejected(c => c.Wanderer.ChaseSpeed = c.WalkSpeed);
            AssertRejected(c => c.Stalker.ChaseSpeed = c.WalkSpeed);
            AssertRejected(c => c.Stalker.ChaseSpeed = c.RunSpeed);
            AssertRejected(c => c.Wanderer.Health = 0);
            AssertRejected(c => c.Stalker.Health = 1);
            AssertRejected(c => c.Stalker.OpenDoorTicks = 0);
            AssertRejected(c => c.Wanderer.Damage = c.MaxHealth + 1);
            AssertRejected(c => c.RunSpeed = c.WalkSpeed);
            AssertRejected(c => c.StartMagazine = c.MagazineSize + 1);
            AssertRejected(c => c.StartReserve = c.ReserveCap + 1);
            AssertRejected(c => c.LightRange = c.AmbientSight - 1);
            AssertRejected(c => c.TimeLimitTicks = 0);
            AssertRejected(c => c.Stalker = null!);

            // 境界の内側は通る。
            AssertAccepted(c => c.Wanderer.ChaseSpeed = c.WalkSpeed - 1);
            AssertAccepted(c => c.Stalker.ChaseSpeed = c.RunSpeed - 1);
            AssertAccepted(c => c.Stalker.ChaseSpeed = c.WalkSpeed + 1);
        }

        [Test]
        public void RunKeepsItsOwnConfig()
        {
            var config = Config();
            var run = new MansionRun(config, Mansion.Manor(), 1);
            config.MaxHealth = 1;
            config.Stalker.Damage = 4;
            run.Config.WalkSpeed = 1;
            Assert.That(run.View.MaxHealth, Is.EqualTo(Config().MaxHealth));
            Assert.That(run.Config.WalkSpeed, Is.EqualTo(Config().WalkSpeed));
            Assert.That(run.Config.Stalker.Damage, Is.EqualTo(Config().Stalker.Damage));
        }

        [Test]
        public void ResourcesAreConservedInRandomPlay([Values(1, 2, 3)] int seed)
        {
            var config = Config();
            config.StartReserve = 6;
            config.StartHerbs = 1;
            var run = new MansionRun(config, Mansion.Manor(), seed);
            var random = new RandomSeries(seed);
            for (var i = 0; i < 3000 && !run.IsOver; i++)
            {
                run.Tick(RandomInput(random));
                Assert.That(Conserved(run, config), Is.True, $"{run.Ticks} Tick");
                Assert.That(run.View.Magazine, Is.InRange(0, config.MagazineSize));
                Assert.That(run.View.Reserve, Is.InRange(0, config.ReserveCap));
                Assert.That(run.View.Herbs, Is.InRange(0, config.HerbCap));
                Assert.That(run.View.Health, Is.InRange(0, config.MaxHealth));
                var ledger = run.View.Ledger;
                Assert.That(ledger.Hits, Is.LessThanOrEqualTo(ledger.ShotsFired));
                Assert.That(ledger.Kills + ledger.StalkerStuns, Is.LessThanOrEqualTo(ledger.Hits));
                Assert.That(ledger.DamageTaken - ledger.HealthRestored, Is.EqualTo(config.MaxHealth - run.View.Health));
                Assert.That(ledger.KeysUsed, Is.LessThanOrEqualTo(ledger.KeysPicked));
            }
        }

        [Test]
        public void SameSeedAndInputGiveSameHash()
        {
            Assert.That(Play(7, 3000).Hash(), Is.EqualTo(Play(7, 3000).Hash()));
            Assert.That(Play(8, 3000).Hash(), Is.Not.EqualTo(Play(7, 3000).Hash()));
        }

        [Test]
        public void FixedHashOnBothRuntimes()
        {
            Assert.That(Play(7, 3000).Hash(), Is.EqualTo(FixedHash));
        }

        [Test]
        public void CloneContinuesIdenticallyAndIndependently()
        {
            var config = Config();
            config.StartReserve = 6;
            var run = new MansionRun(config, Mansion.Manor(), 5);
            var random = new RandomSeries(5);
            for (var i = 0; i < 1500; i++) { run.Tick(RandomInput(random)); }
            var copy = run.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            Assert.That(copy.View.Digest(), Is.EqualTo(run.View.Digest()));

            var inputs = new RandomSeries(55);
            var original = run.Hash();
            copy.Tick(new PlayerInput(1, 0, run: true));
            Assert.That(run.Hash(), Is.EqualTo(original), "複製を進めても元は変わらない");
            copy = run.Clone();
            for (var i = 0; i < 1500; i++)
            {
                var input = RandomInput(inputs);
                run.Tick(input);
                copy.Tick(input);
            }

            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            Assert.That(copy.View.Digest(), Is.EqualTo(run.View.Digest()));
        }

        [Test]
        public void HashSeesFutureDeterminingState()
        {
            // 位置が同じでも、ノックバックの残り・無敵・装填の途中・敵の扉を開ける途中が違えば以後が分かれるので、ハッシュも違う。
            var baseline = new MansionRun(Config(), Mansion.Manor(), 1);
            var hash = baseline.Hash();
            Assert.That(Changed(r => r.Player.KnockLeft = 3), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Player.Knock = new Vec2i(3, 0)), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Player.Invulnerable = 3), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Player.ReloadLeft = 3), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Player.FireCooldown = 3), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Enemies[0].Brain.Stun(new Cell(1, 1))), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Doors.Open(0)), Is.Not.EqualTo(hash));
            Assert.That(Changed(r => r.Enemies[1].Health--), Is.Not.EqualTo(hash));
            Assert.That(Changed(_ => { }), Is.EqualTo(hash));
        }

        [Test]
        public void HashSeesConfigAndMansionData()
        {
            // 今の状態が同じでも、歩く速さだけが違えば次の Tick から分かれる。作ったときのハッシュで区別する。
            var slow = new MansionRun(Config(), Mansion.Manor(), 1);
            var fastConfig = Config();
            fastConfig.WalkSpeed++;
            var fast = new MansionRun(fastConfig, Mansion.Manor(), 1);
            Assert.That(fast.Hash(), Is.Not.EqualTo(slow.Hash()));
            slow.Tick(PlayerInput.Move(1, 0));
            fast.Tick(PlayerInput.Move(1, 0));
            Assert.That(fast.View.Center, Is.Not.EqualTo(slow.View.Center));

            // 洋館のデータ：品の種類・敵の巡回だけを変えた洋館も区別する。部屋の名前は表示だけなので区別しない。
            var hall = new MansionRun(Config(), Build(Hall), 1).Hash();
            Assert.That(new MansionRun(Config(), Build(Hall), 1).Hash(), Is.EqualTo(hall));
            Assert.That(new MansionRun(Config(), Build(WithItem('a')), 1).Hash(), Is.Not.EqualTo(new MansionRun(Config(), Build(WithItem('h')), 1).Hash()));
            var a = new MansionRun(Config(), Build(Hall, new EnemyPlan("徘徊者", EnemyKind.Wanderer, Trig.Right, new Waypoint(new Cell(8, 2), 600, Trig.Right))), 1);
            var b = new MansionRun(Config(), Build(Hall, new EnemyPlan("徘徊者", EnemyKind.Wanderer, Trig.Right, new Waypoint(new Cell(8, 2), 600, Trig.Right), new Waypoint(new Cell(10, 2), 600, Trig.Right))), 1);
            Assert.That(b.Hash(), Is.Not.EqualTo(a.Hash()));
        }

        [Test]
        public void EveryConfigValueChangesTheFingerprint()
        {
            // 設定の項目を足して指紋に混ぜ忘れると、ここで落ちる。
            var mansion = Build(Hall);
            var baseline = MansionRun.Fingerprint(Config(), mansion);
            var checkedCount = 0;
            foreach (var field in typeof(HorrorConfig).GetFields())
            {
                if (field.IsLiteral || field.IsStatic) { continue; }
                if (field.FieldType == typeof(EnemyStats))
                {
                    foreach (var stat in typeof(EnemyStats).GetFields())
                    {
                        var config = Config();
                        Bump(stat, (EnemyStats)field.GetValue(config)!);
                        Assert.That(MansionRun.Fingerprint(config, mansion), Is.Not.EqualTo(baseline), field.Name + "." + stat.Name);
                        checkedCount++;
                    }

                    continue;
                }

                var changed = Config();
                Bump(field, changed);
                Assert.That(MansionRun.Fingerprint(changed, mansion), Is.Not.EqualTo(baseline), field.Name);
                checkedCount++;
            }

            Assert.That(checkedCount, Is.GreaterThan(40));
        }

        private static void Bump(System.Reflection.FieldInfo field, object target)
        {
            if (field.FieldType == typeof(int)) { field.SetValue(target, (int)field.GetValue(target)! + 1); }
            else if (field.FieldType == typeof(bool)) { field.SetValue(target, !(bool)field.GetValue(target)!); }
            else { Assert.Fail($"{field.Name} の型 {field.FieldType} を指紋のテストが扱えません。"); }
        }

        private static string[] WithItem(char mark)
        {
            var rows = (string[])Hall.Clone();
            rows[6] = "#S" + mark + ".........E#";
            return rows;
        }

        private static uint Changed(Action<MansionRun> change)
        {
            var run = new MansionRun(Config(), Mansion.Manor(), 1);
            change(run);
            return run.Hash();
        }

        private static MansionRun Play(int seed, int ticks)
        {
            var config = Config();
            config.StartReserve = 6;
            config.StartHerbs = 1;
            var run = new MansionRun(config, Mansion.Manor(), seed);
            var random = new RandomSeries(1000 + seed);
            for (var i = 0; i < ticks; i++) { run.Tick(RandomInput(random)); }
            return run;
        }

        /// <summary>乱択の入力。歩きながら撃ち、扉を操作する。</summary>
        private static PlayerInput RandomInput(RandomSeries random)
        {
            return new PlayerInput(
                random.Range(-1, 1),
                random.Range(-1, 1),
                run: random.Chance(20),
                fire: random.Chance(12),
                interact: random.Chance(8),
                reload: random.Chance(5),
                heal: random.Chance(5));
        }

        private static void AssertRejected(Action<HorrorConfig> change)
        {
            var config = Config();
            change(config);
            Assert.Catch<ArgumentException>(config.Validate);
            Assert.Catch<ArgumentException>(() => new MansionRun(config, Mansion.Manor(), 1));
        }

        private static void AssertAccepted(Action<HorrorConfig> change)
        {
            var config = Config();
            change(config);
            Assert.DoesNotThrow(config.Validate);
        }
    }
}
