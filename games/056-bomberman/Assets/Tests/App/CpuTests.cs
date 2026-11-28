using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>題材固有：CPU が自爆の確率を下げる移動をする。危険の地図と、決まった場面・多数シードの統計。</summary>
    public sealed class CpuTests
    {
        private static CpuProfile Profile(CpuLevel level) => new CpuConfig().Of(level);

        private static Match Map(params string[] rows) => Match.FromMap(new MatchConfig(), rows);

        /// <summary>座席 0 だけを CPU で動かす（他の座席は入力なし）。</summary>
        private static (int Placed, int Broken) Run(Match match, CpuLevel level, int ticks)
        {
            var brain = new CpuBrain(0, Profile(level), 1);
            var inputs = new FighterInput[Match.Seats];
            int placed = 0, broken = 0;
            for (var t = 0; t < ticks && !match.IsOver; t++)
            {
                inputs[0] = brain.Decide(match);
                match.Step(inputs);
                foreach (var e in match.Events)
                {
                    if (e.Kind == MatchEventKind.BombPlaced) { placed++; }
                    if (e.Kind == MatchEventKind.WallBroken) { broken++; }
                }
            }

            return (placed, broken);
        }

        [Test]
        public void 連鎖を見る危険の地図は届いた爆弾が早く爆発するとみなす()
        {
            var match = Map(
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0.....1#",
                "#########");
            match.AddBomb(1, 5, 3, 600, 2);
            match.AddBomb(1, 6, 3, 60, 1);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            var below = match.Arena.Index(5, 1);
            Assert.That(danger.Start(below), Is.EqualTo(60), "連鎖で 60 Step 目");
            Assert.That(danger.End(below), Is.EqualTo(60 + match.Config.FireTicks - 1));
            danger.Compute(match, chain: false);
            Assert.That(danger.Start(below), Is.EqualTo(600), "連鎖を見ないなら導火線どおり");
            Assert.That(danger.IsDangerous(match.Arena.Index(1, 1)), Is.False);
        }

        [Test]
        public void 危険の地図は今の炎と仮定の爆弾も数える()
        {
            var match = Map(
                "#######",
                "#0...1#",
                "#######");
            match.AddBomb(1, 3, 1, 1, 1);
            match.Step(new FighterInput[Match.Seats]);
            var danger = new DangerMap();
            danger.Compute(match, chain: true);
            var fire = match.Arena.Index(3, 1);
            Assert.That(danger.Start(fire), Is.EqualTo(1));
            Assert.That(danger.End(fire), Is.EqualTo(match.Config.FireTicks - 1), "今 FireTicks 残り → Step FireTicks − 1 まで");
            danger.Compute(match, chain: true, extraCell: match.Arena.Index(1, 1), extraRange: 1);
            Assert.That(danger.Start(match.Arena.Index(1, 1)), Is.EqualTo(match.Config.FuseTicks), "仮定の爆弾のマス");
        }

        [TestCase(CpuLevel.Weak)]
        [TestCase(CpuLevel.Normal)]
        [TestCase(CpuLevel.Strong)]
        public void 置いた後に安全なマスへ逃げて生き残る(CpuLevel level)
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#+#",
                "#0......#",
                "#########");
            var (placed, broken) = Run(match, level, 600);
            Assert.That(placed, Is.GreaterThanOrEqualTo(1));
            Assert.That(broken, Is.EqualTo(1));
            Assert.That(match.Fighters[0].Alive, Is.True);
        }

        [TestCase(CpuLevel.Weak)]
        [TestCase(CpuLevel.Normal)]
        [TestCase(CpuLevel.Strong)]
        public void 逃げ道の無い場面では置かない(CpuLevel level)
        {
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#0+.....#",
                "#########");
            var (placed, _) = Run(match, level, 600);
            Assert.That(placed, Is.Zero);
            Assert.That(match.Fighters[0].Alive, Is.True);
        }

        [TestCase(CpuLevel.Weak, false)]
        [TestCase(CpuLevel.Normal, true)]
        [TestCase(CpuLevel.Strong, true)]
        public void 連鎖を見る段階は連鎖で燃えるマスに入らない(CpuLevel level, bool survives)
        {
            // (7,1) のアイテムへの道 (5,1) は、(6,3) の爆弾が (5,3) の爆弾を連鎖させると 60 Step 目から燃える
            var match = Map(
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0.....f#",
                "#########");
            match.AddBomb(1, 5, 3, 600, 2);
            match.AddBomb(1, 6, 3, 60, 1);
            Run(match, level, 200);
            Assert.That(match.Fighters[0].Alive, Is.EqualTo(survives));
            if (survives)
            {
                Run(match, level, 300);
                Assert.That(match.Fighters[0].Range, Is.EqualTo(3), "燃え終わった後にアイテムを取る");
            }
        }

        [TestCase(CpuLevel.Weak)]
        [TestCase(CpuLevel.Normal)]
        [TestCase(CpuLevel.Strong)]
        public void 多数のシードで自爆の率が素朴な爆弾魔より十分低い(CpuLevel level)
        {
            int cpuPlaced = 0, cpuSelf = 0, rawPlaced = 0, rawSelf = 0;
            for (var seed = 1; seed <= 8; seed++)
            {
                var p = Profile(level);
                var cpu = AppLab.Play(seed, new[] { p, p, p, p });
                var raw = AppLab.Play(seed, new CpuProfile?[] { null, null, null, null });
                for (var s = 0; s < Match.Seats; s++)
                {
                    cpuPlaced += cpu.Placed[s];
                    cpuSelf += cpu.SelfKills[s];
                    rawPlaced += raw.Placed[s];
                    rawSelf += raw.SelfKills[s];
                }
            }

            TestContext.Progress.WriteLine($"{level}: CPU 自爆 {cpuSelf}/{cpuPlaced}、素朴 {rawSelf}/{rawPlaced}");
            Assert.That(cpuPlaced, Is.GreaterThan(rawPlaced), "CPU も爆弾を置いている");

            // 爆弾 1 個あたりの自爆の率を、素朴な爆弾魔の 1/10 未満にする（cpuSelf / cpuPlaced < rawSelf / rawPlaced / 10）
            Assert.That((long)cpuSelf * rawPlaced * 10, Is.LessThan((long)rawSelf * cpuPlaced));
        }

        [Test]
        public void 強いは弱いに勝ち越す()
        {
            var config = new CpuConfig();
            int strong = 0, weak = 0;
            for (var seed = 1; seed <= 10; seed++)
            {
                var flip = seed % 2 == 0;
                var p = flip ? new[] { config.Strong, config.Weak, config.Strong, config.Weak } : new[] { config.Weak, config.Strong, config.Weak, config.Strong };
                var t = AppLab.Play(seed, p);
                if (t.Winner < 0) { continue; }
                if ((t.Winner % 2 == 0) == flip) { strong++; }
                else { weak++; }
            }

            TestContext.Progress.WriteLine($"強い 対 弱い: {strong} - {weak}");
            Assert.That(strong, Is.GreaterThan(weak * 2));
        }

        [Test]
        public void CPU4人の試合は決まった結果になり最終ハッシュは固定値()
        {
            var p = Profile(CpuLevel.Normal);
            var a = AppLab.Play(2026, new[] { p, p, p, p });
            var b = AppLab.Play(2026, new[] { p, p, p, p });
            Assert.That(a.Hash, Is.EqualTo(b.Hash));
            Assert.That(a.Ticks, Is.EqualTo(b.Ticks));

            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(a.Hash, Is.EqualTo(0x0EE8D649u), $"{a.Ticks} Tick、勝者 {a.Winner}");
            Assert.That(a.Ticks, Is.EqualTo(4123));
            Assert.That(a.Winner, Is.EqualTo(2));
        }

        [Test]
        public void 判断の設定を検証する()
        {
            Assert.That(new CpuConfig().Validate(), Is.Empty);
            var bad = new CpuConfig();
            bad.Strong.ThinkInterval = 0;
            bad.Weak.BombChance = 101;
            bad.Normal.HuntDistance = -1;
            Assert.That(bad.Validate().Count, Is.EqualTo(3));
            var missing = new CpuConfig { Normal = null! };
            Assert.That(missing.Validate(), Is.Not.Empty);
        }
    }
}
