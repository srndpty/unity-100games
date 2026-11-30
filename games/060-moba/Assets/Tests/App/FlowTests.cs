using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・入力の意図・強化の画面・一時停止とフォーカス・結果と再戦。</summary>
    public sealed class FlowTests
    {
        private static Vec2i C(double x, double y) => new((int)(x * Lane.Cell), (int)(y * Lane.Cell));

        [Test]
        public void TitleHowToSelectAndStart([Values] HeroKind hero)
        {
            var f = AppLab.Flow();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            f.Press(InputButton.Down);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HowTo));
            f.Press(InputButton.Cancel);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.MenuCursor, Is.EqualTo(MobaFlow.TitleHowTo), "戻っても項目の位置は残る");
            f.Press(InputButton.Up);
            f.Press(InputButton.Up);
            f.FlushIntents();
            Assert.That(f.MenuCursor, Is.EqualTo(MobaFlow.TitleQuit), "上の端から下の端へ回る");
            f.Press(InputButton.Down);
            f.FlushIntents();
            Assert.That(f.MenuCursor, Is.EqualTo(MobaFlow.TitleStart));

            AppLab.Start(f, hero);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(f.HumanHero, Is.EqualTo(hero));
            Assert.That(f.Match!.Hero(Team.Blue)!.HeroKind, Is.EqualTo(hero));
            Assert.That(f.Match.Hero(Team.Red)!.HeroKind, Is.EqualTo(MobaFlow.Opponent(hero)), "CPU はもう一方");
        }

        [Test]
        public void HeroSelectBackReturnsToTitle()
        {
            var f = AppLab.Flow();
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HeroSelect));
            f.Ui(UiAction.Menu, MobaFlow.SelectBack);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.Match, Is.Null);
        }

        [Test]
        public void RightClickMovesOnGroundAndAttacksEnemies()
        {
            var f = AppLab.Flow();
            AppLab.Start(f, HeroKind.Blade);
            f.CpuEnabled = false;
            f.Enqueue(Intent.Right(C(10, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Move));
            Assert.That(f.LastRejection, Is.EqualTo(Rejection.None));
            var tower = f.Match!.Structure(Team.Red, ActorKind.OuterTower);
            f.Enqueue(Intent.Right(tower.Position + new Vec2i(tower.Radius, 0), f.Version));
            f.FlushIntents();
            Assert.That(f.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.Attack));
            Assert.That(f.LastCommand!.Value.Target, Is.EqualTo(tower.Id));
            Assert.That(f.Match.Hero(Team.Blue)!.Order, Is.EqualTo(OrderKind.Attack));

            // 無敵の内塔をクリックしても攻撃は拒否（移動にもしない）。
            var inner = f.Match.Structure(Team.Red, ActorKind.InnerTower);
            Assert.That(f.EnemyAt(inner.Position), Is.Null, "無敵の建物は選ばない");
        }

        [Test]
        public void AttackMoveArmsTheNextLeftClickAndCancelsWithEscape()
        {
            var f = AppLab.Flow();
            AppLab.Start(f, HeroKind.Mage);
            f.CpuEnabled = false;
            var stale = f.Version;
            f.Press(InputButton.AttackMove);
            f.FlushIntents();
            Assert.That(f.AttackMoveArmed, Is.True);
            f.Enqueue(Intent.Down(C(20, 6), stale));
            f.FlushIntents();
            Assert.That(f.AttackMoveArmed, Is.True, "モードの前に押したクリック（古い版）は捨てる");
            f.Enqueue(Intent.Down(C(20, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.AttackMove));
            Assert.That(f.AttackMoveArmed, Is.False);

            f.Press(InputButton.AttackMove);
            f.Press(InputButton.Cancel);
            f.FlushIntents();
            Assert.That(f.AttackMoveArmed, Is.False);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing), "Esc はまずモードを取り消す");
            f.Enqueue(Intent.Down(C(20, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.LastCommand!.Value.Kind, Is.EqualTo(CommandKind.AttackMove), "モードでない左クリックは何もしない");
            Assert.That(f.CommandSerial, Is.EqualTo(1));
        }

        [Test]
        public void SkillKeyCastsAtTheMouseAndCooldownIsRejected()
        {
            var f = AppLab.Flow();
            AppLab.Start(f, HeroKind.Mage);
            f.CpuEnabled = false;
            var hero = f.Match!.Hero(Team.Blue)!;
            f.Enqueue(Intent.Skill(0, hero.Position + C(3, 0), f.ModeVersion));
            f.FlushIntents();
            Assert.That(f.LastRejection, Is.EqualTo(Rejection.None));
            Assert.That(f.Match.Projectiles.Count, Is.EqualTo(1));
            Assert.That(f.Cues.Skill, Is.EqualTo(1), "スキルは命令の時点で使われるので、その場で合図を数える");
            var rejects = f.Cues.Reject;
            f.Enqueue(Intent.Skill(0, hero.Position + C(3, 0), f.ModeVersion));
            f.FlushIntents();
            Assert.That(f.LastRejection, Is.EqualTo(Rejection.OnCooldown));
            Assert.That(f.Cues.Reject, Is.EqualTo(rejects + 1));
            Assert.That(f.Log[f.Log.Count - 1], Does.Contain("待ち時間"));
        }

        /// <summary>命令の時点で起きたとどめ（即時のスキル）も、出来事の欄と音の合図に出る（次の Step で出来事が消える前に拾う）。</summary>
        [Test]
        public void KillBySkillIsReportedAtTheCommand()
        {
            var f = AppLab.Flow();
            f.MatchFactory = (seed, hero) =>
            {
                var setup = new MatchSetup { BlueHero = hero, RedHero = MobaFlow.Opponent(hero), Waves = false };
                setup.HeroAt[0] = C(36, 6);
                setup.HeroAt[1] = C(38, 6);
                setup.HeroHp[1] = 10;
                return new Match(GameRules.Default, seed, setup);
            };
            AppLab.Start(f, HeroKind.Blade);
            f.CpuEnabled = false;
            var deaths = f.Cues.Death;
            f.Enqueue(Intent.Skill(0, C(40, 6), f.ModeVersion));
            f.FlushIntents();
            Assert.That(f.Match!.Hero(Team.Red)!.Down, Is.True);
            Assert.That(f.Cues.Death, Is.EqualTo(deaths + 1));
            Assert.That(f.Cues.Hit, Is.EqualTo(1));
            Assert.That(string.Join(" / ", f.Log), Does.Contain("敵の英雄を倒した"));
            f.StepTicks(1);
            Assert.That(f.Cues.Death, Is.EqualTo(deaths + 1), "次の Step で二重に数えない");
        }

        [Test]
        public void ShopOpensOnlyInTheFountainAndIsModal()
        {
            var c = GameRules.Default.ToConfig();
            c.StartGold = 1000;
            var f = AppLab.Flow(1, GameRules.From(c));
            AppLab.Start(f, HeroKind.Blade);
            f.CpuEnabled = false;
            f.Press(InputButton.Shop);
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.True);
            var hero = f.Match!.Hero(Team.Blue)!;

            // 開いている間は移動・スキルを受け付けない。
            var serial = f.CommandSerial;
            f.Enqueue(Intent.Skill(1, hero.Position, f.ModeVersion));
            f.Enqueue(Intent.Right(C(30, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial));

            f.Ui(UiAction.Buy, (int)UpgradeKind.Attack);
            f.FlushIntents();
            Assert.That(hero.Tier(UpgradeKind.Attack), Is.EqualTo(1));
            Assert.That(hero.Gold, Is.EqualTo(700));
            Assert.That(f.Cues.Buy, Is.EqualTo(1));

            f.Press(InputButton.Cancel);
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.False);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing), "Esc は強化の画面を閉じる（一時停止しない）");

            // 泉を出ると開けない・開いていたら閉じる。
            f.Press(InputButton.Shop);
            f.FlushIntents();
            f.Press(InputButton.Shop);
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.False, "B で閉じる");
            f.Enqueue(Intent.Right(C(20, 6), f.Version));
            f.StepTicks(80);
            f.Press(InputButton.Shop);
            f.FlushIntents();
            Assert.That(f.ShopOpen, Is.False);
            Assert.That(f.Log[f.Log.Count - 1], Does.Contain("泉"));
        }

        [Test]
        public void PauseStopsTimeAndFocusLossPausesAndDropsTheReturningClick()
        {
            var f = AppLab.Flow();
            AppLab.Start(f, HeroKind.Blade);
            for (var i = 0; i <= 20; i++) { f.Advance(i * 0.05); }
            var tick = f.Match!.Tick;
            Assert.That(tick, Is.EqualTo(20));
            f.Press(InputButton.Cancel, 1);
            f.Advance(1.0);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            f.Advance(3);
            Assert.That(f.Match.Tick, Is.EqualTo(tick), "一時停止の間は Tick も止まる");
            f.Press(InputButton.Cancel, 3);
            f.Advance(3);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));

            f.OnFocusChanged(false);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            f.OnFocusChanged(true);

            // 戻った直後のキーは捨てない。マウスの押下（ウィンドウの選び直し）は 1 回だけ捨てる。
            f.Press(InputButton.Cancel);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            var serial = f.CommandSerial;
            f.Enqueue(Intent.Right(C(20, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial), "選び直しのクリック");
            f.Enqueue(Intent.Right(C(20, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial + 1));
        }

        [Test]
        public void ClickWhileUnfocusedIsTheReselectClickAndNothingElseIsDropped()
        {
            var f = AppLab.Flow();
            AppLab.Start(f, HeroKind.Blade);
            f.CpuEnabled = false;
            f.OnFocusChanged(false);
            f.Enqueue(Intent.Right(C(20, 6), f.Version));
            f.OnFocusChanged(true);
            f.Press(InputButton.Cancel);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            var serial = f.CommandSerial;
            f.Enqueue(Intent.Right(C(20, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial + 1));
        }

        [Test]
        public void TimedIntentsGiveTheSameMatchForAnyFrameSplit()
        {
            uint Run(double[] frames)
            {
                var f = AppLab.Flow(7);
                AppLab.Start(f, HeroKind.Mage);
                var inputs = new (double T, Intent I)[]
                {
                    (0.33, Intent.Right(C(20, 4), f.Version)),
                    (0.41, Intent.Skill(1, C(14, 6), f.ModeVersion)),
                    (1.07, Intent.Right(C(26, 7), f.Version)),
                    (1.93, Intent.Skill(0, C(40, 6), f.ModeVersion)),
                    (2.52, Intent.Press(InputButton.Stop)),
                };
                var next = 0;
                foreach (var now in frames)
                {
                    while (next < inputs.Length && inputs[next].T <= now)
                    {
                        f.Enqueue(inputs[next].I.At(inputs[next].T));
                        next++;
                    }

                    f.Advance(now);
                }

                Assert.That(f.Match!.Tick, Is.EqualTo(60));
                return f.Match.Hash();
            }

            double[] Frames(double step)
            {
                var n = (int)(3.0 / step);
                var r = new double[n + 2];
                r[0] = 0;
                for (var i = 1; i <= n; i++) { r[i] = i * step; }
                r[n + 1] = 3.0;
                return r;
            }

            var a = Run(Frames(1.0 / 30));
            Assert.That(Run(Frames(1.0 / 144)), Is.EqualTo(a));
            Assert.That(Run(new[] { 0, 0.2, 0.35, 0.6, 0.9, 1.2, 1.5, 1.51, 1.8, 2.0, 2.3, 2.6, 2.9, 3.0 }), Is.EqualTo(a));
        }

        [Test]
        public void FinishedMatchGoesToResultThenRematchesWithANewSeed()
        {
            var f = AppLab.Flow(5);
            f.MatchFactory = (seed, hero) =>
            {
                var setup = new MatchSetup { BlueHero = hero, RedHero = MobaFlow.Opponent(hero), Waves = false };
                setup.HeroAt[0] = Lane.Mirror(Lane.BasePosition(Team.Blue)) - new Vec2i(2400, 0);
                setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 0));
                setup.StructureHp.Add((Team.Red, ActorKind.InnerTower, 0));
                setup.StructureHp.Add((Team.Red, ActorKind.Base, 30));
                return new Match(GameRules.Default, seed, setup);
            };
            AppLab.Start(f, HeroKind.Blade);
            var firstSeed = f.MatchSeed;
            f.CpuEnabled = false;
            f.Enqueue(Intent.Right(f.Match!.Base(Team.Red).Position, f.Version));
            f.StepTicks(30);
            Assert.That(f.Match.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(f.Cues.End, Is.EqualTo(1));
            var serial = f.CommandSerial;
            f.Enqueue(Intent.Right(C(30, 6), f.Version));
            f.FlushIntents();
            Assert.That(f.CommandSerial, Is.EqualTo(serial), "決着の後の操作は受け付けない");
            f.StepTicks(60);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(f.Outcome, Is.EqualTo(Outcome.Win));

            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(f.MatchSerial, Is.EqualTo(2));
            Assert.That(f.MatchSeed, Is.Not.EqualTo(firstSeed));
            Assert.That(f.Match!.Tick, Is.EqualTo(0));
            Assert.That(f.Log.Count, Is.EqualTo(1), "前の試合の出来事を持ち越さない");

            foreach (var b in new[] { InputButton.Cancel, InputButton.Down, InputButton.Confirm })
            {
                f.Press(b);
                f.FlushIntents();
            }

            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.Match, Is.Null);
        }

        [Test]
        public void IntentsQueuedForAnOldScreenAreDropped()
        {
            var f = AppLab.Flow();
            f.Press(InputButton.Confirm);
            f.Press(InputButton.Confirm);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HeroSelect), "画面が替わったら残りの意図は捨てる");
        }

        [Test]
        public void SettingsAreValidated()
        {
            Assert.That(new FlowSettings().Validate(), Is.Empty);
            Assert.That(new CpuSettings().Validate(), Is.Empty);
            Assert.That(CpuSettings.Sharp().Validate(), Is.Empty);
            Assert.That(new FlowSettings { MaxTicksPerFrame = 0 }.Validate(), Is.Not.Empty);
            Assert.That(new CpuSettings { ReturnHpPercent = 10, RetreatHpPercent = 20 }.Validate(), Is.Not.Empty);
            Assert.That(() => new MobaFlow(GameRules.Default, new CpuSettings { ThinkInterval = 0 }, 1), Throws.ArgumentException);
        }
    }
}
