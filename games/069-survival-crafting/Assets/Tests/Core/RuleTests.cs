using System;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証・時間・勝敗・終わった後の拒否・複製・ハッシュ・再現性。</summary>
    public class RuleTests
    {
        private static readonly int[] _oneLimit = { 1 };
        private static readonly string[] _blank = { "....", "....", "....", "...." };

        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new SurvivalConfig().Validate(), Is.Empty);
            Assert.That(Lab.Config().Validate(), Is.Empty);
        }

        [Test]
        public void InvalidConfigsAreRejectedWithReasons()
        {
            void Bad(Action<SurvivalConfig> change, string fragment)
            {
                var c = new SurvivalConfig();
                change(c);
                var errors = c.Validate();
                Assert.That(errors.Any(e => e.Contains(fragment, StringComparison.Ordinal)), Is.True, $"{fragment}：{string.Join(" / ", errors)}");
                Assert.Throws<ArgumentException>(() => SurvivalRules.Create(c));
            }

            Bad(c => c.NightStart = c.DuskStart, nameof(SurvivalConfig.NightStart));
            Bad(c => c.NightStart = c.DayTicks, nameof(SurvivalConfig.NightStart));
            Bad(c => c.DayTicks = int.MaxValue, "総 Tick");
            Bad(c => c.Slots = SurvivalConfig.MaxSlots, "枠の合計");
            Bad(c => c.StackLimits = _oneLimit, nameof(SurvivalConfig.StackLimits));
            Bad(c => c.FireStartFuel[0] = c.FireMaxFuel[0] + 1, "はじめの燃料");
            Bad(c => c.FireLowRadius[1] = c.FireRadius[1] + 1, "小さい明かり");
            Bad(c => c.GatherYields[3] = 30, "重ね上限");
            Bad(c => c.RegrowTicks[2] = 100, "再生しない");
            Bad(c => c.RegrowTicks[0] = 0, "再生の Tick");
            Bad(c => c.FoodValues[(int)ItemKind.Berry - 1] = 0, "木の実");
            Bad(c => c.FuelValues[(int)ItemKind.Torch - 1] = 5, "たいまつ");
            Bad(c => c.Recipes = c.Recipes.Take(9).ToArray(), "レシピは");
            Bad(c => c.Recipes[0].InputCounts[0] = 0, "数は 1 以上");
            Bad(c => c.Recipes[0].Inputs[1] = ItemKind.Twig, "重複");
            Bad(c => c.Recipes[2].Inputs[0] = ItemKind.Rope, "完成品を材料");
            Bad(c => c.Recipes[0].InputCounts[0] = 999, "入りきらない");
            Bad(c => c.Recipes[0].Item = ItemKind.None, "完成品の品目");
            Bad(c => c.Recipes[4].Fire = FireKind.None, "火の種類");
            Bad(c => c.Recipes[0].Output = RecipeOutput.Backpack, "枠を増やす");
            Bad(c => c.Recipes[0].Count = 2, "完成品の数");
            Bad(c => c.MapRows = _blank, "開始位置");
            Bad(c => c.MapRows[1] = c.MapRows[1] + ".", "幅");
            Bad(c => c.MapRows[1] = c.MapRows[1].Replace('.', 'x'), "不明");
            Bad(c => c.HungerDecay = 0, nameof(SurvivalConfig.HungerDecay));
            Bad(c => c.BerryMax = 0, nameof(SurvivalConfig.BerryMax));
        }

        [Test]
        public void RulesKeepTheirOwnCopyOfConfig()
        {
            var c = new SurvivalConfig();
            var rules = SurvivalRules.Create(c);
            var fingerprint = rules.Fingerprint;
            c.DarkDamage = 99;
            c.Recipes[0].InputCounts[0] = 9;
            var copy = rules.CopyConfig();
            copy.HealthMax = 1;
            Assert.That(rules.HealthMax, Is.EqualTo(new SurvivalConfig().HealthMax));
            Assert.That(rules.Recipes[0].Needs(ItemKind.Twig), Is.EqualTo(2));
            Assert.That(rules.Fingerprint, Is.EqualTo(fingerprint));
            Assert.That(SurvivalRules.Create(c).Fingerprint, Is.Not.EqualTo(fingerprint));
        }

        [Test]
        public void PhasesFollowTheClock()
        {
            var rules = SurvivalRules.Create(new SurvivalConfig());
            Assert.That(rules.PhaseAt(0), Is.EqualTo(DayPhase.Day));
            Assert.That(rules.PhaseAt(rules.DuskStart - 1), Is.EqualTo(DayPhase.Day));
            Assert.That(rules.PhaseAt(rules.DuskStart), Is.EqualTo(DayPhase.Dusk));
            Assert.That(rules.PhaseAt(rules.NightStart - 1), Is.EqualTo(DayPhase.Dusk));
            Assert.That(rules.PhaseAt(rules.NightStart), Is.EqualTo(DayPhase.Night));
            Assert.That(rules.PhaseAt(rules.DayTicks - 1), Is.EqualTo(DayPhase.Night));
            Assert.That(rules.PhaseAt(rules.DayTicks), Is.EqualTo(DayPhase.Day));
            Assert.That(rules.DayAt(rules.DayTicks - 1), Is.EqualTo(1));
            Assert.That(rules.DayAt(rules.DayTicks), Is.EqualTo(2));
            Assert.That(rules.DayAt(rules.TotalTicks), Is.EqualTo(rules.Days));
        }

        [Test]
        public void PhaseChangeIsAnnounced()
        {
            var run = Lab.Run();
            run.SetTick(run.Rules.NightStart);
            run.Step();
            Assert.That(run.Events, Has.Member(new SurvivalEvent(SurvivalEventKind.PhaseChanged, -1, ItemKind.None, (int)DayPhase.Night)));
            run.Step();
            Assert.That(run.Events.Any(e => e.Kind == SurvivalEventKind.PhaseChanged), Is.False);
        }

        [Test]
        public void SurvivingTheLastNightWinsAtExactlyTheLastTick()
        {
            var run = Lab.Run();
            run.Stand(5, 4, Facing.Down);
            run.SetFire(Lab.Cell(run, 5, 2), FireKind.Hearth, run.Rules.FireMaxFuel(FireKind.Hearth));
            run.SetTick(run.Rules.TotalTicks - 2);
            run.Step();
            Assert.That(run.Result, Is.EqualTo(RunResult.Playing));
            run.Step();
            Assert.That(run.Result, Is.EqualTo(RunResult.Won));
            Assert.That(run.Tick, Is.EqualTo(run.Rules.TotalTicks));
            Assert.That(run.Events.Any(e => e.Kind == SurvivalEventKind.Won), Is.True);
            Assert.That(run.Step(), Is.False);
            Assert.That(run.Events, Is.Empty, "決着後の Tick でも出来事を消す");
        }

        [Test]
        public void StarvingHurtsEveryIntervalAndKills()
        {
            var run = Lab.Run();
            var c = run.Rules.CopyConfig();
            run.SetBody(c.StarveDamage * 2, 0);
            Lab.Steps(run, c.StarveInterval - 1);
            Assert.That(run.Health, Is.EqualTo(c.StarveDamage * 2));
            run.Step();
            Assert.That(run.Health, Is.EqualTo(c.StarveDamage));
            Lab.Steps(run, c.StarveInterval);
            Assert.That(run.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(run.Cause, Is.EqualTo(LossCause.Starved));
            Assert.That(run.Health, Is.EqualTo(0));
        }

        [Test]
        public void DarknessKillCauseIsRecorded()
        {
            var run = Lab.Run();
            run.SetBody(1, run.Rules.HungerMax);
            run.SetTick(run.Rules.NightStart);
            while (!run.Finished) { run.Step(); }
            Assert.That(run.Cause, Is.EqualTo(LossCause.Darkness));
            Assert.That(run.Tick, Is.EqualTo(run.Rules.NightStart + run.Rules.DarkGrace + 1));
        }

        [Test]
        public void HealthRegeneratesWhenFedAndNotOverMax()
        {
            var run = Lab.Run();
            var c = run.Rules.CopyConfig();
            run.SetBody(50, c.RegenAbove);
            Lab.Steps(run, c.RegenInterval);
            Assert.That(run.Health, Is.EqualTo(50), "空腹が 1 減って閾値を下回った");
            run.SetBody(50, c.HungerMax);
            Lab.Steps(run, c.RegenInterval);
            Assert.That(run.Health, Is.EqualTo(51));
            run.SetBody(c.HealthMax, c.HungerMax);
            Lab.Steps(run, c.RegenInterval * 2);
            Assert.That(run.Health, Is.EqualTo(c.HealthMax));
        }

        [Test]
        public void FinishedRunRejectsEveryCommandAndMove()
        {
            var run = Lab.Run();
            run.Give(ItemKind.Berry, 3);
            run.SetBody(1, 0);
            while (!run.Finished) { run.Step(); }
            foreach (var command in new[] { SurvivalCommand.Gather(), SurvivalCommand.Craft(0), SurvivalCommand.Use(0), SurvivalCommand.Discard(0) })
            {
                Lab.AssertRejectedUnchanged(run, command, Reject.Finished);
            }

            var hash = run.StateHash();
            Assert.That(run.SetMove(1, 0), Is.False);
            Assert.That(run.Step(), Is.False);
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void CloneIsIndependent()
        {
            var run = Lab.Run();
            run.Give(ItemKind.Twig, 4);
            run.Stand(4, 4, Facing.Up);
            run.Apply(SurvivalCommand.Gather());
            var copy = run.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
            Lab.Steps(copy, 40);
            copy.Apply(SurvivalCommand.Discard(0));
            Assert.That(run.Inventory.Total(ItemKind.Twig), Is.EqualTo(4));
            Assert.That(run.GatherCell, Is.GreaterThanOrEqualTo(0));
            Assert.That(copy.StateHash(), Is.Not.EqualTo(run.StateHash()));
            Lab.Steps(run, 40);
            run.Apply(SurvivalCommand.Discard(0));
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
        }

        /// <summary>今は同じでも以後が分かれる状態（採集の進み・闇の Tick・たいまつ・歩く向き）はハッシュが違う（022）。</summary>
        [Test]
        public void HashCoversStateThatDecidesTheFuture()
        {
            var baseRun = Lab.Run();
            baseRun.Stand(4, 4, Facing.Up);
            var h = baseRun.StateHash();
            var moved = baseRun.Clone();
            moved.SetMove(1, 0);
            Assert.That(moved.StateHash(), Is.Not.EqualTo(h));
            var gathering = baseRun.Clone();
            gathering.Apply(SurvivalCommand.Gather());
            Assert.That(gathering.StateHash(), Is.Not.EqualTo(h));
            var torch = baseRun.Clone();
            torch.SetTorch(5);
            Assert.That(torch.StateHash(), Is.Not.EqualTo(h));
            var facing = baseRun.Clone();
            facing.Stand(4, 4, Facing.Down);
            Assert.That(facing.StateHash(), Is.Not.EqualTo(h));
            var other = new SurvivalRun(baseRun.Rules, baseRun.Seed + 1);
            other.Stand(4, 4, Facing.Up);
            Assert.That(other.StateHash(), Is.Not.EqualTo(h));
        }

        [Test]
        public void SameSeedAndCommandsGiveSameHash()
        {
            uint Play(int seed)
            {
                var run = new SurvivalRun(SurvivalRules.Create(new SurvivalConfig()), seed);
                var rng = new RandomSeries(seed);
                for (var t = 0; t < 4000; t++)
                {
                    if (t % 15 == 0) { run.SetMove(rng.Range(-1, 1), rng.Range(-1, 1)); }
                    if (t % 40 == 0) { run.Apply(SurvivalCommand.Gather()); }
                    if (t % 97 == 0) { run.Apply(SurvivalCommand.Craft(rng.Next(SurvivalConfig.RecipeCount))); }
                    run.Step();
                }

                return run.StateHash();
            }

            Assert.That(Play(5), Is.EqualTo(Play(5)));
            Assert.That(Play(5), Is.Not.EqualTo(Play(6)));
        }

        [Test]
        public void DefaultMapStartIsOpenAndAllNodesExist()
        {
            var run = new SurvivalRun(SurvivalRules.Create(new SurvivalConfig()), 1);
            Assert.That(run.Violations(), Is.Empty);
            var map = run.Rules.Map;
            for (var k = 1; k <= Kinds.NodeCount; k++)
            {
                var kind = (NodeKind)k;
                Assert.That(Enumerable.Range(0, map.CellCount).Any(c => run.NodeAt(c) == kind), Is.True, kind.ToString());
            }

            Assert.That(run.Health, Is.EqualTo(run.Rules.HealthMax));
            Assert.That(run.Inventory.SlotCount, Is.EqualTo(run.Rules.Slots));
        }
    }
}
