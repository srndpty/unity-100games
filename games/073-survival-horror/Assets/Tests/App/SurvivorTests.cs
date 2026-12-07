using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と、ビルド前の遊べるかの検証。</summary>
    public sealed class SurvivorTests
    {
        [Test]
        public void EvaderEscapesWithoutFiring([Values(201, 202, 203)] int seed)
        {
            var result = Playability.Play(new HorrorConfig(), null, SurvivorStyle.Evade, seed);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.Escaped), result.ToString());
            Assert.That(result.Ledger.ShotsFired, Is.EqualTo(0));
            Assert.That(result.Ledger.KeysUsed, Is.EqualTo(2));
            Assert.That(result.Refusals, Is.EqualTo(0), result.ToString());
        }

        [Test]
        public void EvaderEscapesWithEmptyGun()
        {
            // 題材固有「弾切れでも進行可能な経路あり」の動的な確かめ：弾 0 で始めても、敵のいる本番の洋館から脱出できる。
            var config = new HorrorConfig { StartMagazine = 0 };
            var result = Playability.Play(config, null, SurvivorStyle.Evade, 204);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.Escaped), result.ToString());
            Assert.That(result.Ledger.ShotsFired, Is.Zero, result.ToString());
        }

        [Test]
        public void EvaderEscapesWithoutAnyAmmoInTheMansion([Values(201, 204, 206)] int seed)
        {
            // 弾を持たずに始め、館の弾の箱も全て除く：途中で拾って装填することもできない。
            var config = new HorrorConfig { StartMagazine = 0 };
            var result = Playability.Play(config, () => AppKit.Manor(item => item.Kind != ItemKind.Ammo), SurvivorStyle.Evade, seed);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.Escaped), result.ToString());
            Assert.That(result.Ledger.ShotsFired, Is.Zero);
            Assert.That(result.Ledger.AmmoPicked, Is.Zero);
            Assert.That(result.AmmoLeft, Is.Zero);
            Assert.That(result.Refusals, Is.Zero, result.ToString());
            Assert.That(result.Unchecked, Is.Zero, result.ToString());
        }

        [Test]
        public void DoorPressedOnTheLastTickIsChecked()
        {
            // 扉を開けた Tick がちょうど制限時間になる設定で、Flow を通して遊ばせる。最後の Tick の操作も照合する（069・071 の再発、073）。
            var tick = FirstDoorTick();
            var config = new HorrorConfig { TimeLimitTicks = (int)tick };
            var result = Playability.Play(config, AppKit.TwoRooms, SurvivorStyle.Evade, 1);
            Assert.That(result.Status, Is.EqualTo(MatchStatus.TimeUp), result.ToString());
            Assert.That(result.Ticks, Is.EqualTo(tick));
            Assert.That(result.Checked, Is.EqualTo(1), result.ToString());
            Assert.That(result.Unchecked, Is.Zero, result.ToString());
            Assert.That(result.Refusals, Is.Zero, result.ToString());
        }

        [Test]
        public void RefusalOnTheLastTickIsCountedByFinish()
        {
            var tick = FirstDoorTick();
            var config = new HorrorConfig { TimeLimitTicks = (int)tick };
            var run = new MansionRun(config, AppKit.TwoRooms(), 1);
            var pilot = new Survivor(SurvivorStyle.Evade, config, 1);
            var input = NextAction(run, pilot);
            Assert.That(input.Interact, Is.True);

            // 押した後に背を向けさせる：向いた先に扉がなく、拒否される。その Tick で時間切れになる。
            run.Player.Facing = Trig.Normalize(run.Player.Facing + (Trig.FullTurn / 2));
            run.Tick(input);
            Assert.That(run.View.Status, Is.EqualTo(MatchStatus.TimeUp));
            Assert.That(pilot.Unchecked, Is.EqualTo(1));
            Assert.That(pilot.Refusals, Is.Empty);

            pilot.Finish(run.View);
            Assert.That(pilot.Unchecked, Is.Zero);
            Assert.That(pilot.Refusals[nameof(Notice.NoDoor)], Is.EqualTo(1));
        }

        [Test]
        public void DoorChangedByOthersIsNotTakenAsSuccess()
        {
            // 押した扉が先に開いていると、押した操作は扉を閉める。扉の状態が変わっても、狙った「開ける」ではないので失敗に数える。
            var config = new HorrorConfig();
            var run = new MansionRun(config, AppKit.TwoRooms(), 1);
            var pilot = new Survivor(SurvivorStyle.Evade, config, 1);
            var input = NextAction(run, pilot);
            Assert.That(input.Interact, Is.True);
            var door = run.Mansion.Map.DoorIndexOf(Grid.Neighbor(run.Player.Cell, (Trig.Normalize(run.Player.Facing + (Trig.FullTurn / 8)) / (Trig.FullTurn / 4)) % 4));
            run.Doors.Open(door);
            run.Tick(input);
            pilot.InputFor(run.View);
            Assert.That(pilot.Refusals["Unconfirmed(Interact)"], Is.EqualTo(1));
        }

        [Test]
        public void HealReloadAndFireAreChecked()
        {
            var config = new HorrorConfig();

            // 回復：押した後に品を取り上げると拒否される。
            var heal = new MansionRun(config, AppKit.TwoRooms(), 1);
            heal.Player.Health = 1;
            heal.Player.Herbs = 1;
            var healer = new Survivor(SurvivorStyle.Evade, config, 1);
            Assert.That(healer.InputFor(heal.View).Heal, Is.True);
            heal.Player.Herbs = 0;
            heal.Tick(new PlayerInput(0, 0, heal: true));
            healer.Finish(heal.View);
            Assert.That(healer.Refusals[nameof(Notice.NoHerb)], Is.EqualTo(1));

            // 装填：押した後に予備の弾を取り上げると拒否される。
            var reload = new MansionRun(config, AppKit.TwoRooms(), 1);
            reload.Player.Magazine = 0;
            reload.Player.Reserve = 3;
            var loader = new Survivor(SurvivorStyle.Evade, config, 1);
            Assert.That(loader.InputFor(reload.View).Reload, Is.True);
            reload.Player.Reserve = 0;
            reload.Tick(new PlayerInput(0, 0, reload: true));
            loader.Finish(reload.View);
            Assert.That(loader.Refusals[nameof(Notice.NoReserve)], Is.EqualTo(1));

            // 撃つ：押した後に撃つ間隔を残すと、待ちで撃てなかったことを数える。弾が減らないことも事後条件で分かる。
            var fire = new MansionRun(config, Build(new Cell(5, 3)), 1);
            fire.PlacePlayer(new Cell(2, 3), Trig.Right);
            var shooter = new Survivor(SurvivorStyle.Fight, config, 1);
            var shot = shooter.InputFor(fire.View);
            Assert.That(shot.Fire, Is.True);
            fire.Player.FireCooldown = 5;
            fire.Tick(shot);
            shooter.Finish(fire.View);
            Assert.That(shooter.Refusals["Waiting(Fire)"], Is.EqualTo(1));
            Assert.That(shooter.Unchecked, Is.Zero);

            // 何もしなければ、どの操作も効いたと照合される。
            var clean = new MansionRun(config, Build(new Cell(5, 3)), 1);
            clean.PlacePlayer(new Cell(2, 3), Trig.Right);
            var calm = new Survivor(SurvivorStyle.Fight, config, 1);
            clean.Tick(calm.InputFor(clean.View));
            calm.Finish(clean.View);
            Assert.That(calm.Refusals, Is.Empty);
            Assert.That(calm.Checked, Is.EqualTo(1));
        }

        [Test]
        public void FighterShootsAndSpendsAmmo()
        {
            var config = new HorrorConfig();
            var wins = 0;
            var shots = 0;
            var hits = 0;
            foreach (var seed in new[] { 201, 202, 203 })
            {
                var result = Playability.Play(config, null, SurvivorStyle.Fight, seed);
                if (result.Status == MatchStatus.Escaped) { wins++; }
                shots += result.Ledger.ShotsFired;
                hits += result.Ledger.Hits;
                Assert.That(result.Refusals, Is.EqualTo(0), result.ToString());
            }

            Assert.That(wins, Is.GreaterThanOrEqualTo(2));
            Assert.That(shots, Is.GreaterThan(0));
            Assert.That(hits, Is.GreaterThan(0));
        }

        [Test]
        public void PilotReadsOnlyTheView()
        {
            // 操縦役は窓口だけを読む：同じ窓口の答えなら同じ入力（見えない敵の違いで入力が変わらない）。
            var config = new HorrorConfig();
            var a = new MansionRun(config, Mansion.Manor(), 1);
            var b = new MansionRun(config, Mansion.Manor(), 2);
            Assert.That(b.View.Digest(), Is.EqualTo(a.View.Digest()));
            var pa = new Survivor(SurvivorStyle.Fight, config, 7);
            var pb = new Survivor(SurvivorStyle.Fight, config, 7);
            for (var i = 0; i < 60 && a.View.Digest() == b.View.Digest(); i++)
            {
                var ia = pa.InputFor(a.View);
                var ib = pb.InputFor(b.View);

                // 動き・走り・撃つ・扉・装填・回復の全てが同じ。
                Assert.That(ib, Is.EqualTo(ia));
                a.Tick(ia);
                b.Tick(ib);
            }
        }

        [Test]
        public void DefaultSettingsArePlayable()
        {
            var problems = Playability.Problems(new HorrorConfig());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void TooMuchAmmoIsReported()
        {
            var config = new HorrorConfig { StartReserve = 1 };
            var problems = Playability.Problems(config);
            Assert.That(problems.Count, Is.GreaterThan(0));
            Assert.That(problems[0].Contains("全部は倒せない量", System.StringComparison.Ordinal), Is.True, problems[0]);
        }

        [Test]
        public void FightWithoutEffectIsReported()
        {
            // 敵のいない洋館では、撃つ操縦役は撃たず、当てず、倒さない：戦う道が成り立たないと報告する。
            var problems = Playability.Problems(new HorrorConfig(), () => AppKit.Manor(_ => true, enemies: false));
            var text = string.Join("\n", problems);
            Assert.That(text.Contains("一発も撃ちません", System.StringComparison.Ordinal), Is.True, text);
            Assert.That(text.Contains("一発も当たりません", System.StringComparison.Ordinal), Is.True, text);
            Assert.That(text.Contains("効き目がありません", System.StringComparison.Ordinal), Is.True, text);
            Assert.That(text.Contains("戦うと逃げ切れません", System.StringComparison.Ordinal), Is.True, text);
        }

        [Test]
        public void BrokenConfigIsReportedNotThrown()
        {
            var config = new HorrorConfig();
            config.Stalker.Health = 5;
            var problems = Playability.Problems(config);
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0].StartsWith("設定：", System.StringComparison.Ordinal), Is.True);
        }

        /// <summary>小さな 2 部屋で、撃たない操縦役が最初に扉を開ける Tick。</summary>
        private static long FirstDoorTick()
        {
            var config = new HorrorConfig();
            var run = new MansionRun(config, AppKit.TwoRooms(), 1);
            var pilot = new Survivor(SurvivorStyle.Evade, config, 1);
            for (var i = 0; i < 2000 && !run.IsOver; i++)
            {
                run.Tick(pilot.InputFor(run.View));
                foreach (var action in run.View.Actions)
                {
                    if (action.Action == ActionKind.Interact && action.Outcome == ActionOutcome.Done) { return run.Ticks; }
                }
            }

            throw new System.InvalidOperationException("扉を開けませんでした。");
        }

        /// <summary>操縦役が操作（扉など）を含む入力を返すまで進め、その入力を返す（その Tick はまだ進めない）。</summary>
        private static PlayerInput NextAction(MansionRun run, Survivor pilot)
        {
            for (var i = 0; i < 2000 && !run.IsOver; i++)
            {
                var input = pilot.InputFor(run.View);
                if (input.Interact || input.Fire || input.Reload || input.Heal) { return input; }
                run.Tick(input);
            }

            throw new System.InvalidOperationException("操作を送りませんでした。");
        }

        /// <summary>2 部屋の左の部屋に徘徊者を 1 体置いたもの。</summary>
        private static Mansion Build(Cell wanderer)
        {
            var two = AppKit.TwoRooms();
            var rooms = new System.Collections.Generic.List<(string, Cell)> { ("西", new Cell(1, 1)), ("東", new Cell(8, 1)) };
            var enemy = new EnemyPlan("徘徊者", EnemyKind.Wanderer, Trig.Left, new Waypoint(wanderer, 600, Trig.Left));
            return new Mansion(two.Map, two.Start, rooms, two.Items, new[] { enemy });
        }
    }
}
