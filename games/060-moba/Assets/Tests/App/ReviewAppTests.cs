using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>コードレビュー（PR）の指摘の回帰テスト：CPU の状態と Core の命令の対応、撤退のスキル、塔の判断、突進の後のスキル、操縦役の集計と強化の画面、スキル入力のモードの版。</summary>
    public sealed class ReviewAppTests
    {
        private static readonly int[] _dashThenGuard = { 0, 1 };

        private static Vec2i C(double x, double y) => new((int)(x * Lane.Cell), (int)(y * Lane.Cell));

        private static Match Scene(Vec2i blue, Vec2i red, int blueHp = 0, int redHp = 0, HeroKind blueHero = HeroKind.Blade, HeroKind redHero = HeroKind.Mage, params (Team, MinionKind, Vec2i)[] minions)
        {
            var setup = new MatchSetup { BlueHero = blueHero, RedHero = redHero, Waves = false };
            setup.HeroAt[0] = blue;
            setup.HeroAt[1] = red;
            setup.HeroHp[0] = blueHp;
            setup.HeroHp[1] = redHp;
            setup.Minions.AddRange(minions);
            return new Match(GameRules.Default, 1, setup);
        }

        private static List<Command> Think(CpuHero cpu, Match m) => new(cpu.Think(m));

        // ---- P2-4：CPU の状態が替わったら、前の命令を残さない ----

        /// <summary>敵の英雄を追う命令のまま「稼ぐ」の立ち位置の近くにいると、止まる命令を出す（前の追跡を続けない）。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void FarmNearItsSpotStopsTheOldOrder(bool chasing)
        {
            // ミニオンがいなければ、稼ぐときは自陣の外塔の 2 マス前（青は (29, 6)）に立つ。
            var m = Scene(C(29, 6), C(60, 6));
            var red = m.Hero(Team.Red)!;
            Assert.That(m.Issue(Team.Blue, chasing ? Command.Attack(red.Id) : Command.Move(C(10, 6))), Is.EqualTo(Rejection.None));
            var cpu = new CpuHero(Team.Blue, new CpuSettings(), 1);
            var commands = Think(cpu, m);
            Assert.That(cpu.Mode, Is.EqualTo(CpuMode.Farm));
            Assert.That(commands.Count, Is.EqualTo(1));
            Assert.That(commands[0].Kind, Is.EqualTo(CommandKind.Stop));
            m.Issue(Team.Blue, commands[0]);
            Assert.That(m.Hero(Team.Blue)!.Order, Is.EqualTo(OrderKind.None));

            // 止まった後は、同じ所にいる限り何も出さない。
            for (var i = 0; i < 20; i++) { m.Step(); }
            Assert.That(Think(cpu, m), Is.Empty);
        }

        // ---- P2-5：撤退のスキル ----

        [TestCase(true)]
        [TestCase(false)]
        public void RetreatingBladeDashesHomeAndGuards(bool retreatSkills)
        {
            var m = Scene(C(30, 6), C(33, 6), blueHp: 150);
            var cpu = new CpuHero(Team.Blue, new CpuSettings { RetreatSkills = retreatSkills }, 1);
            var commands = Think(cpu, m);
            Assert.That(cpu.Mode, Is.EqualTo(CpuMode.Retreat));
            var casts = commands.FindAll(c => c.Kind == CommandKind.Cast);
            if (!retreatSkills)
            {
                Assert.That(casts, Is.Empty, "敵への効果のある移動のスキルは使わない（以前の動き）");
                return;
            }

            Assert.That(casts.ConvertAll(c => c.Slot), Is.EqualTo(_dashThenGuard), "突進斬りを家の方向へ、構え（盾と回復）");
            Assert.That(casts[0].Point.X, Is.LessThan(C(30, 6).X), "家（左）の方向");
            foreach (var c in commands) { Assert.That(m.Issue(Team.Blue, c), Is.EqualTo(Rejection.None), c.ToString()); }
            Assert.That(m.Hero(Team.Blue)!.Position.X, Is.LessThan(C(27, 6).X), "4 マス家へ近づいた");
        }

        // ---- P2-6：塔の判断は Core の本番の選び方で ----

        [Test]
        public void ExposedUsesTheTowersActualChoice()
        {
            // 敵の外塔（(45, 4)）の射程に 1 人でいる：塔は自分を撃つので下がる。
            var m = Scene(C(39.5, 4), C(66, 6));
            m.Step();
            var tower = m.Structure(Team.Red, ActorKind.OuterTower);
            Assert.That(tower.Target, Is.EqualTo(m.Hero(Team.Blue)!.Id));
            var cpu = new CpuHero(Team.Blue, new CpuSettings(), 1);
            var commands = Think(cpu, m);
            Assert.That(commands.Count, Is.EqualTo(1));
            Assert.That(commands[0].Kind, Is.EqualTo(CommandKind.Move));
            Assert.That(commands[0].Point.X, Is.LessThan(C(39.5, 4).X), "後ろへ");

            // 塔が味方のミニオンを撃っている間は、射程にいても撃たれない（今の標的を撃ち続ける）ので、下がらずに前へ出る。
            m = Scene(C(39.5, 4), C(66, 6), minions: (Team.Blue, MinionKind.Melee, C(43, 5)));
            m.Step();
            tower = m.Structure(Team.Red, ActorKind.OuterTower);
            Assert.That(m.Find(tower.Target)?.IsMinion, Is.True, $"塔の標的 {m.Find(tower.Target)}");
            cpu = new CpuHero(Team.Blue, new CpuSettings(), 1);
            commands = Think(cpu, m);
            Assert.That(commands.Exists(c => c.Kind == CommandKind.Move && c.Point.X < C(39.5, 4).X), Is.False, string.Join(", ", commands));
            Assert.That(commands.Exists(c => (c.Kind == CommandKind.Move && c.Point.X > C(39.5, 4).X) || (c.Kind == CommandKind.Attack && c.Target == tower.Id)), Is.True, string.Join(", ", commands));
        }

        // ---- P2-7：突進の後のスキルは次の判断へ ----

        [Test]
        public void FightStopsCastingAfterADash()
        {
            // 敵の英雄が敵の塔の射程の外（塔から 13 マス）にいる場面。
            var m = Scene(C(30, 6), C(32, 6), redHp: 100);
            var cpu = new CpuHero(Team.Blue, new CpuSettings { SkillChance = 100, AimError = 0 }, 1);
            var commands = Think(cpu, m);
            Assert.That(cpu.Mode, Is.EqualTo(CpuMode.Fight));
            var casts = commands.FindAll(c => c.Kind == CommandKind.Cast);
            Assert.That(casts.Count, Is.EqualTo(1), string.Join(", ", commands));
            Assert.That(casts[0].Slot, Is.EqualTo(0), "突進斬りの後の断ち切りは、突進の後の位置で次に決める");
            foreach (var c in commands) { Assert.That(m.Issue(Team.Blue, c), Is.EqualTo(Rejection.None), c.ToString()); }
        }

        // ---- P2-8・P2-9：操縦役の集計と強化の画面 ----

        private static MobaFlow PlayingFlow(int gold)
        {
            var c = GameRules.Default.ToConfig();
            c.StartGold = gold;
            var f = new MobaFlow(GameRules.From(c), new CpuSettings(), 1) { CpuEnabled = false };
            AppLab.Start(f, HeroKind.Blade);
            return f;
        }

        [Test]
        public void PilotClosesTheShopBeforeTheNextNonBuyCommand()
        {
            var f = PlayingFlow(2000);
            var pilot = new Pilot(new CpuSettings());
            pilot.Send(f, new[] { Command.Buy(UpgradeKind.Attack), Command.Buy(UpgradeKind.Health), Command.Move(C(10, 6)) });
            var hero = f.Match!.Hero(Team.Blue)!;
            Assert.That(pilot.Accepted, Is.EqualTo(3), "購入の後の移動も届く");
            Assert.That(hero.Order, Is.EqualTo(OrderKind.Move));
            Assert.That(f.ShopOpen, Is.False);

            pilot.Send(f, new[] { Command.Buy(UpgradeKind.Speed), Command.Cast(1, hero.Position) });
            Assert.That(pilot.Accepted, Is.EqualTo(5));
            Assert.That(hero.SkillReady(1), Is.GreaterThan(0));
            pilot.Send(f, new[] { Command.Buy(UpgradeKind.Attack), Command.Stop() });
            Assert.That(pilot.Accepted, Is.EqualTo(7));
            Assert.That(hero.Order, Is.EqualTo(OrderKind.None));
            Assert.That(f.ShopOpen, Is.False);
            Assert.That(pilot.Planned, Is.EqualTo(7));
        }

        [Test]
        public void PilotCountsRejectedCommandsSeparately()
        {
            var f = PlayingFlow(0);
            var pilot = new Pilot(new CpuSettings());
            var hero = f.Match!.Hero(Team.Blue)!;
            var enemy = f.Match.Hero(Team.Red)!;
            pilot.Send(f, new[]
            {
                Command.Cast(1, hero.Position),
                Command.Cast(1, hero.Position),
                Command.Buy(UpgradeKind.Attack),
                Command.Move(enemy.Position),
            });
            Assert.That(pilot.Accepted, Is.EqualTo(1));
            Assert.That(pilot.Rejected, Is.EqualTo(2), "待ち時間のスキルとゴールドの足りない購入は、届いたが拒否");
            Assert.That(pilot.Lost, Is.EqualTo(1), "敵の上への移動は右クリックにできない");
            Assert.That(pilot.Planned, Is.EqualTo(pilot.Accepted + pilot.Rejected + pilot.Mismatched + pilot.Lost));
        }

        // ---- P2-10：スキル入力のモードの版 ----

        [Test]
        public void SkillPressedWhileTheShopWasOpenIsDroppedAfterItCloses()
        {
            var f = PlayingFlow(0);
            var hero = f.Match!.Hero(Team.Blue)!;
            f.Press(InputButton.Shop);
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.True);
            var open = f.ModeVersion;
            var serial = f.CommandSerial;

            // 同じフレームに B（閉じる）と Q（開いている間に押した）が届く。
            f.Press(InputButton.Shop);
            f.Enqueue(Intent.Skill(1, hero.Position, open));
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.False);
            Assert.That(f.CommandSerial, Is.EqualTo(serial), "開いていた間の Q は使わない");

            f.Enqueue(Intent.Skill(1, hero.Position, f.ModeVersion));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial + 1));

            // 攻撃移動の構えは入力の意味を変えないので、A と同じフレームの Q は使える。
            var mode = f.ModeVersion;
            f.Press(InputButton.AttackMove);
            f.Enqueue(Intent.Skill(0, C(10, 6), mode));
            f.FlushIntents();
            Assert.That(f.AttackMoveArmed, Is.True);
            Assert.That(f.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Cast));
            Assert.That(f.LastCommand!.Value.Slot, Is.EqualTo(0));
        }
    }
}
