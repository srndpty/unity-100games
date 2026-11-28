using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>CPU：撃ち方の評価が本番のターンの結果と一致する・始めの状態を複製して持つ・打ち切りの扱い・勝ちを優先する・回数で止める・統計。</summary>
    public sealed class CpuTests
    {
        /// <summary>本番のターンが終わった後に、評価と同じ式で点を数える（取り除いた人物は物理から外れて Gone）。</summary>
        private static int RealScore(Battle b, int[] before, bool[] goneBefore, int team, CpuSettings s)
        {
            long score = 0;
            foreach (var w in b.World.Worms)
            {
                if (goneBefore[w.Id]) { continue; }
                var lost = w.Gone || w.Hp == 0;
                var value = (long)(before[w.Id] - (w.Gone ? 0 : w.Hp)) + (lost ? s.KillBonus : 0);
                score += w.Team == team ? -value * s.AllyPercent / 100 : value;
            }

            if (b.IsOver) { score += b.Winner == team ? ShotPlanner.WinScore : b.Winner < 0 ? ShotPlanner.DrawScore : -ShotPlanner.WinScore; }
            return (int)score;
        }

        private static (int[] Hp, bool[] Gone) Snapshot(Battle b)
        {
            var hp = new int[b.World.Worms.Count];
            var gone = new bool[hp.Length];
            for (var i = 0; i < hp.Length; i++)
            {
                hp[i] = b.World.Worms[i].Hp;
                gone[i] = b.World.Worms[i].Gone;
            }

            return (hp, gone);
        }

        /// <summary>平らな地面：チーム 0 の 0（x 300、今の人物）・3（x 800）、チーム 1 の 1（x 322、すぐ隣）・2（x 520）。</summary>
        private static Battle Close(BattleConfig? config = null)
        {
            var rules = BattleRules.From(config ?? new BattleConfig());
            var sketch = new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 100);
            var worms = new List<(int, int, int)>();
            foreach (var (team, x) in new[] { (0, 300), (1, 322), (1, 520), (0, 800) }) { worms.Add((team, x, World.PlaceAbove(rules, sketch, x))); }
            return Battle.FromWorld(World.FromSketch(rules, sketch, worms), 1);
        }

        [Test]
        public void CPUが本番で撃ったターンの結果は評価と同じ点になる([Range(1, 6)] int seed)
        {
            var battle = Battle.Create(new BattleConfig(), seed);
            var settings = new CpuSettings { Candidates = 40, AimError = 0, PowerError = 0 };
            var team = battle.ActiveTeam;
            var (before, gone) = Snapshot(battle);
            var gunner = new CpuGunner(team, settings, seed);
            for (var t = 0; t < 10000 && battle.Turn == 1 && !battle.IsOver; t++)
            {
                gunner.Act(battle);
                battle.Step();
            }

            Assert.That(battle.Turn > 1 || battle.IsOver, Is.True, "ターンが終わる");
            if (gunner.Plan is not { } plan)
            {
                Assert.That(gunner.Planner!.Best.Score, Is.LessThan(1), "撃たないのは良い撃ち方が無いときだけ");
                return;
            }

            Assert.That(plan.Settled, Is.True, plan.ToString());
            Assert.That(gunner.Replans, Is.Zero);
            Assert.That(RealScore(battle, before, gone, team, settings), Is.EqualTo(plan.Score), plan.ToString());
        }

        [Test]
        public void 四つの武器の評価は本番の受付と1Tickに1発と退避の打ち切りを含めて一致する([Values] Weapon weapon, [Values(1, 2, 3)] int shotgunShots)
        {
            var config = new BattleConfig { ShotgunShots = shotgunShots };
            var settings = new CpuSettings();
            var aim = weapon switch { Weapon.Bazooka => 20, Weapon.Grenade => 30, _ => 0 };
            var sim = new ShotPlanner(Close(config), settings, 1).Simulate(weapon, 1, aim, 60);
            Assert.That(sim, Is.Not.Null);
            Assert.That(sim!.Value.Settled, Is.True);

            // 本番：CpuGunner と同じ順（向き → 武器 → 狙いを 1 度ずつ → 撃つ、ショットガンの残りは 1 Tick に 1 発、ダイナマイトは退避の間に反対へ歩く）
            var b = Close(config);
            var (before, gone) = Snapshot(b);
            var shots = 0;
            for (var t = 0; t < 5000 && b.Turn == 1 && !b.IsOver; t++)
            {
                if (b.Phase == TurnPhase.Aiming)
                {
                    var me = b.World.Worms[0];
                    if (me.Facing != 1) { Assert.That(b.Face(0, 1), Is.EqualTo(Rejection.None)); }
                    else if (b.Weapon != weapon && b.ShotsFired == 0) { Assert.That(b.Select(0, weapon), Is.EqualTo(Rejection.None)); }
                    else if (b.Aim != aim) { Assert.That(b.SetAim(0, b.Aim + System.Math.Sign(aim - b.Aim)), Is.EqualTo(Rejection.None)); }
                    else if (b.Fire(0, 60) == Rejection.None) { shots++; }
                }
                else if (b.Phase == TurnPhase.Retreat && weapon == Weapon.Dynamite)
                {
                    b.Walk(0, -1);
                }

                b.Step();
            }

            Assert.That(b.Turn > 1 || b.IsOver, Is.True);
            if (weapon == Weapon.Shotgun) { Assert.That(shots, Is.LessThanOrEqualTo(shotgunShots), "設定の発数まで"); }
            Assert.That(RealScore(b, before, gone, 0, settings), Is.EqualTo(sim.Value.Score), sim.Value.ToString());
        }

        [Test]
        public void 探索の途中で本番が進んでも考え始めた時点の状態と設定で評価する()
        {
            var battle = Battle.Create(new BattleConfig(), 4);
            var settings = new CpuSettings { Candidates = 30 };
            var whole = new ShotPlanner(battle.Clone(), settings, 4);
            whole.Run(int.MaxValue);

            var split = new ShotPlanner(battle, settings, 4);
            split.Run(7);
            var w = battle.World.Worms[battle.ActiveWorm];
            battle.World.Explode(w.Px + 20, w.Py, Weapon.Dynamite);
            for (var i = 0; i < 30; i++) { battle.Step(); }
            settings.SimTicks = 31;
            settings.KillBonus = 0;
            while (!split.Done) { split.Run(7); }
            Assert.That(split.Best.ToString(), Is.EqualTo(whole.Best.ToString()));
        }

        [Test]
        public void 撃つ前に本番の世界が変わっていたら1回だけ考え直す()
        {
            var battle = Battle.Create(new BattleConfig(), 5);
            var settings = new CpuSettings { Candidates = 6, EvalPerTick = 6, ThinkTicks = 0 };
            var gunner = new CpuGunner(battle.ActiveTeam, settings, 5);
            gunner.Act(battle);
            battle.Step();
            var first = gunner.Planner;
            Assert.That(first!.Done, Is.True);

            battle.World.Explode(4, 4, Weapon.Shotgun); // 人物から遠い地形だけを削る
            Assert.That(battle.World.IsQuiet, Is.True);
            gunner.Act(battle);
            Assert.That(gunner.Replans, Is.EqualTo(1));
            Assert.That(gunner.Planner, Is.Not.SameAs(first), "今の世界から考え直す");

            battle.Step();
            battle.World.Explode(30, 4, Weapon.Shotgun);
            for (var t = 0; t < 5000 && battle.Turn == 1; t++)
            {
                gunner.Act(battle);
                battle.Step();
            }

            Assert.That(gunner.Replans, Is.EqualTo(1), "考え直すのは 1 回まで");
            Assert.That(battle.Turn, Is.GreaterThan(1), "ターンは終わる");
        }

        [Test]
        public void 結果まで評価できなかった撃ち方は確かめた撃ち方より後に選ぶ()
        {
            var planner = new ShotPlanner(Battle.Create(new BattleConfig(), 1), new CpuSettings { SimTicks = 30 }, 1);
            var grenade = planner.Simulate(Weapon.Grenade, 1, 45, 50);
            Assert.That(grenade!.Value.Settled, Is.False, "導火線 180 Tick は 30 Tick で届かない");

            var sure = new ShotPlan(Weapon.Bazooka, 1, 30, 50, 5, true);
            var unsure = new ShotPlan(Weapon.Grenade, 1, 30, 50, 50, false);
            var none = new ShotPlan(Weapon.Bazooka, 1, 30, 50, 0, true);
            Assert.That(sure.IsBetterThan(unsure), Is.True);
            Assert.That(unsure.IsBetterThan(none), Is.True);
            Assert.That(unsure.IsBetterThan(sure), Is.False);
        }

        [Test]
        public void 最後の相手を倒せる撃ち方は味方を巻き込んでも勝ちとして選ぶ()
        {
            // チーム 0：0（x 300、今の人物）・1（x 516、相手のすぐ隣）、チーム 1：2（x 500、ショットガン 3 発分を受けて体力 25）
            var rules = BattleRules.From(new BattleConfig());
            var sketch = new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 100);
            var world = World.FromSketch(rules, sketch, new[] { (0, 300, World.PlaceAbove(rules, sketch, 300)), (0, 516, World.PlaceAbove(rules, sketch, 516)), (1, 500, World.PlaceAbove(rules, sketch, 500)) });
            var enemy = world.Worms[2];
            for (var i = 0; i < 3; i++)
            {
                world.Explode(enemy.Px, enemy.Py, Weapon.Shotgun);
                for (var t = 0; t < 2000 && !world.IsQuiet; t++) { world.Step(); }
            }

            Assert.That(enemy.Hp, Is.InRange(1, 25));
            var planner = new ShotPlanner(Battle.FromWorld(world, 1), new CpuSettings(), 1);
            planner.Run(int.MaxValue);
            Assert.That(planner.Best.Settled, Is.True);
            Assert.That(planner.Best.Score, Is.GreaterThan(ShotPlanner.WinScore / 2), planner.Best.ToString());
        }

        [Test]
        public void 評価は回数で止まり分け方に依らず同じ撃ち方になる()
        {
            var battle = Battle.Create(new BattleConfig(), 4);
            var settings = new CpuSettings { Candidates = 30 };
            var whole = new ShotPlanner(battle, settings, 4);
            whole.Run(int.MaxValue);
            foreach (var chunk in new[] { 1, 7 })
            {
                var split = new ShotPlanner(battle, settings, 4);
                while (!split.Done) { split.Run(chunk); }
                Assert.That(split.Best.ToString(), Is.EqualTo(whole.Best.ToString()), $"{chunk} 個ずつ");
                Assert.That(split.Evaluated, Is.EqualTo(whole.Total));
            }

            Assert.That(battle.World.Projectiles, Is.Empty, "評価は複製で行い、本番の世界は変えない");
            Assert.That(battle.Phase, Is.EqualTo(TurnPhase.Aiming));
        }

        [Test]
        public void CPUは素朴な砲手にどちらの座席でも勝ち越し自傷が少ない()
        {
            var cpu = new CpuSettings();
            int cpuWins = 0, naiveWins = 0, cpuSelf = 0, cpuShots = 0;
            for (var seed = 1; seed <= 4; seed++)
            {
                foreach (var cpuTeam in new[] { 0, 1 })
                {
                    var teams = cpuTeam == 0 ? new[] { cpu, null } : new[] { null, cpu };
                    var t = AppLab.Play(seed, teams);
                    Assert.That(t.Decided, Is.True, "Tick の上限の前に決着する");
                    if (t.Winner == cpuTeam) { cpuWins++; }
                    else if (t.Winner >= 0) { naiveWins++; }
                    cpuSelf += t.SelfDamage[cpuTeam];
                    cpuShots += t.Shots[cpuTeam];
                }
            }

            TestContext.Progress.WriteLine($"CPU {cpuWins} 勝・素朴 {naiveWins} 勝、CPU の自傷 {cpuSelf} / {cpuShots} 撃");
            Assert.That(cpuWins, Is.GreaterThanOrEqualTo(7));
            Assert.That(cpuSelf, Is.LessThan(cpuShots * 5), "1 撃あたりの自傷が 5 未満");
        }

        [Test]
        public void CPUどうしの試合は決着し最終ハッシュは固定値()
        {
            var cpu = new CpuSettings();
            var a = AppLab.Play(2026, new[] { cpu, cpu });
            var b = AppLab.Play(2026, new[] { cpu, cpu });
            Assert.That(a.Hash, Is.EqualTo(b.Hash));
            Assert.That(a.Decided, Is.True);
            Assert.That(a.Turns, Is.LessThanOrEqualTo(new BattleConfig().MaxTurns));

            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(a.Hash, Is.EqualTo(0x68054E75u), $"{a.Turns} ターン、{a.Ticks} Tick、勝者 {a.Winner}");
            Assert.That(a.Ticks, Is.EqualTo(9368));
            Assert.That(a.Winner, Is.EqualTo(1), "44 ターンで全滅");
        }

        [Test]
        public void CPUの設定を検証する()
        {
            Assert.That(new CpuSettings().Validate(), Is.Empty);
            Assert.That(new CpuSettings { Candidates = 0, EvalPerTick = 0, SimTicks = 10 }.Validate().Count, Is.EqualTo(3));
        }
    }
}
