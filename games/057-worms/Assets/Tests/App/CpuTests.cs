using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>CPU：撃ち方の評価が本番の結果と一致する・回数で止める・統計。</summary>
    public sealed class CpuTests
    {
        [Test]
        public void 選んだ撃ち方を本番で撃つと評価と同じ結果になる([Range(1, 6)] int seed)
        {
            var battle = Battle.Create(new BattleConfig(), seed);
            var settings = new CpuSettings { Candidates = 40 };
            var planner = new ShotPlanner(battle, settings, seed);
            planner.Run(int.MaxValue);
            var plan = planner.Best;
            if (plan.Weapon == Weapon.Dynamite) { Assert.Ignore("ダイナマイトは退避の歩きを含むので照合しない"); }

            // 本番：同じ命令を Battle に出し、落ち着くまで進めて同じ式で点を数える
            var before = new int[battle.World.Worms.Count];
            for (var i = 0; i < before.Length; i++) { before[i] = battle.World.Worms[i].Hp; }
            var worm = battle.ActiveWorm;
            var team = battle.ActiveTeam;
            Assert.That(battle.Face(worm, plan.Facing), Is.EqualTo(Rejection.None));
            Assert.That(battle.Select(worm, plan.Weapon), Is.EqualTo(Rejection.None));
            Assert.That(battle.SetAim(worm, plan.Aim), Is.EqualTo(Rejection.None));
            Assert.That(battle.Fire(worm, plan.Power), Is.EqualTo(Rejection.None));
            if (plan.Weapon == Weapon.Shotgun) { Assert.That(battle.Fire(worm, plan.Power), Is.EqualTo(Rejection.None)); }
            for (var t = 0; t < settings.SimTicks && !(battle.World.Projectiles.Count == 0 && battle.World.IsQuiet); t++) { battle.Step(); }

            long score = 0;
            foreach (var w in battle.World.Worms)
            {
                var lost = w.Gone || w.Hp == 0;
                var value = (long)(before[w.Id] - (w.Gone ? 0 : w.Hp)) + (lost ? settings.KillBonus : 0);
                score += w.Team == team ? -value * settings.AllyPercent / 100 : value;
            }

            Assert.That(score, Is.EqualTo(plan.Score), plan.ToString());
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
            Assert.That(a.Turns, Is.LessThanOrEqualTo(new BattleConfig().MaxTurns));

            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(a.Hash, Is.EqualTo(0xEB4C2EB9u), $"{a.Turns} ターン、{a.Ticks} Tick、勝者 {a.Winner}");
            Assert.That(a.Ticks, Is.EqualTo(11081));
            Assert.That(a.Winner, Is.EqualTo(1), "60 ターンの上限で、残りの体力の合計で決まった");
        }

        [Test]
        public void CPUの設定を検証する()
        {
            Assert.That(new CpuSettings().Validate(), Is.Empty);
            Assert.That(new CpuSettings { Candidates = 0, EvalPerTick = 0, SimTicks = 10 }.Validate().Count, Is.EqualTo(3));
        }
    }
}
