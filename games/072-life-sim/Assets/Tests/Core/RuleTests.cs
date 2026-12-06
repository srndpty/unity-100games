using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証・間取り・効用の曲線・命令の受付。</summary>
    public sealed class RuleTests
    {
        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new LifeConfig().Validate(), Is.Empty);
            var map = LifeRules.Default.Map;
            Assert.That(map.FurnitureCount, Is.EqualTo(6), "コンロ・ベッド 2・シャワー・テレビ・本棚");
            Assert.That(map.SeatCount, Is.EqualTo(7));
            foreach (var f in map.Furniture)
            {
                Assert.That(f.Seats.Count, Is.EqualTo(f.Kind == FurnitureKind.Tv ? 2 : 1), f.Kind.ToString());
            }
        }

        [Test]
        public void MapErrorsAreReported()
        {
            var rows = (string[])new LifeConfig().MapRows.Clone();
            Assert.That(HouseMap.Errors(rows), Is.Empty);

            Assert.That(HouseMap.Errors(Replace(rows, 'E', '#')), Is.Not.Empty, "玄関なし");
            Assert.That(HouseMap.Errors(Replace(rows, 'h', '.')), Is.Not.Empty, "シャワーの席なし");
            Assert.That(HouseMap.Errors(Replace(rows, 'k', 'b')), Is.Not.Empty, "席の隣に同じ種類の家具がない");
            Assert.That(HouseMap.Errors(Replace(rows, 'H', '.')), Is.Not.Empty, "シャワーなし");

            var walled = (string[])rows.Clone();
            walled[7] = "#.......################";
            Assert.That(HouseMap.Errors(walled), Is.Not.Empty, "寝室へ届かない");

            var ragged = (string[])rows.Clone();
            ragged[3] = ragged[3] + ".";
            Assert.That(HouseMap.Errors(ragged), Is.Not.Empty, "幅が揃わない");
        }

        private static string[] Replace(string[] rows, char from, char to)
        {
            var copy = (string[])rows.Clone();
            for (var i = 0; i < copy.Length; i++) { copy[i] = copy[i].Replace(from, to); }
            return copy;
        }

        [Test]
        public void UtilitiesArePositiveAndHungerThresholdsOrdered()
        {
            foreach (var bad in new[] { new LifeConfig { QueueUtility = 0 }, new LifeConfig { WorkUtility = 0 }, new LifeConfig { StarvingUtility = 0 } })
            {
                Assert.That(bad.Validate(), Is.Not.Empty);
            }

            // 段の順は効用の大きさに依らないので、キューの効用が出勤より大きくても受け付ける
            Assert.That(new LifeConfig { QueueUtility = 5000 }.Validate(), Is.Empty);
            var c = new LifeConfig { StarvingBelow = new LifeConfig().LowBelow };
            Assert.That(c.Validate(), Is.Not.Empty, "飢餓は空腹より下");
        }

        [Test]
        public void GoalsAreParsedAndChecked()
        {
            var e = new List<string>();
            var goals = LifeConfig.ParseGoals("work cook:2 read:100 bed", e);
            Assert.That(e, Is.Empty);
            Assert.That(goals, Is.EqualTo(new[] { new GoalSpec(GoalKind.Work, 1), new GoalSpec(GoalKind.Cook, 2), new GoalSpec(GoalKind.Read, 100), new GoalSpec(GoalKind.Bedtime, 1) }));

            foreach (var bad in new[] { "", "cook", "work:1", "cook:0", "cook:-1", "cook:+2", "read:10001", "swim", "cook:1 cook:2", "cook:1 read:1 work bed cook:2" })
            {
                Assert.That(LifeConfig.ParseGoals(bad, new List<string>()), Is.Null, bad);
            }

            var c = new LifeConfig { Goals = new[] { "cook:30", "bed" } };
            Assert.That(c.Validate(), Is.Not.Empty, "料理 30 回は 1 日に収まらない");
        }

        [Test]
        public void WorkMustBeReachableBeforeItStarts()
        {
            var c = new LifeConfig { WorkStartMinute = new LifeConfig().WorkCallMinute + 5 };
            Assert.That(c.Validate(), Is.Not.Empty);
        }

        [Test]
        public void SleepMustOutpaceTheEnergyDecay()
        {
            // 回復が減り以下だと、眠り込みが睡眠 3000 に・眠るが満タンに届かない
            var c = new LifeConfig();
            var maxEnergyDecay = System.Math.Max(c.Decay[(int)NeedKind.Energy], c.Decay[Kinds.NeedCount + (int)NeedKind.Energy]);
            c.NapGain = maxEnergyDecay;
            Assert.That(c.Validate(), Is.Not.Empty);
            c.NapGain = maxEnergyDecay + 1;
            Assert.That(c.Validate(), Is.Empty);
            c.Gain = (int[])c.Gain.Clone();
            c.Gain[(int)FurnitureKind.Bed] = maxEnergyDecay;
            Assert.That(c.Validate(), Is.Not.Empty);
            c = new LifeConfig { SleepDecayPercent = 101 };
            Assert.That(c.Validate(), Is.Not.Empty);
        }

        [Test]
        public void SleepSlowsTheOtherNeedsButNotEnergy()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var r = run.ResidentAt(0);
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 1000);
            Lab.StepUntil(run, () => r.Using && r.Action == ActionKind.Sleep);
            for (var n = 0; n < Kinds.NeedCount; n++) { r.SetNeed((NeedKind)n, 5000); }
            Lab.Step(run);
            var rules = run.Rules;
            Assert.That(r.Need(NeedKind.Hunger), Is.EqualTo(5000 - (rules.DecayOf(0, NeedKind.Hunger) * rules.SleepDecayPercent / 100)));
            Assert.That(r.Need(NeedKind.Fun), Is.EqualTo(5000 - (rules.DecayOf(0, NeedKind.Fun) * rules.SleepDecayPercent / 100)));
            Assert.That(r.Need(NeedKind.Energy), Is.EqualTo(5000 - rules.DecayOf(0, NeedKind.Energy) + rules.GainOf(FurnitureKind.Bed)));

            // 起きている住人はふだんどおり減る
            var b = run.ResidentAt(1);
            Assert.That(b.Action, Is.Not.EqualTo(ActionKind.Sleep));
            Assert.That(run.DecayAmount(b, NeedKind.Hunger), Is.EqualTo(rules.DecayOf(1, NeedKind.Hunger)));
        }

        [Test]
        public void SumsAndProductsAreCheckedInLong()
        {
            var c = new LifeConfig { StartMinute = 1000, DayTicks = 1000 };
            Assert.That(c.Validate(), Is.Not.Empty, "1 日の終わりが 24 時を超える");
            c = new LifeConfig { ZeroLimit = int.MaxValue };
            Assert.That(c.Validate(), Is.Not.Empty);
        }

        [Test]
        public void CurveBoundaries()
        {
            var r = LifeRules.Default;
            Assert.That(r.Curve(r.NeedMax), Is.EqualTo(0));
            Assert.That(r.Curve(r.ContentAbove), Is.EqualTo(0));
            Assert.That(r.Curve(r.ContentAbove - 1), Is.GreaterThanOrEqualTo(0));
            Assert.That(r.Curve(r.LowBelow), Is.EqualTo(r.CurveLow));
            Assert.That(r.Curve(0), Is.EqualTo(r.CurveMax));
            for (var v = 1; v <= r.NeedMax; v++)
            {
                Assert.That(r.Curve(v), Is.LessThanOrEqualTo(r.Curve(v - 1)), $"低いほど大きい（{v}）");
            }
        }

        [Test]
        public void RefusalsLeaveTheStateUnchanged()
        {
            var run = new LifeRun(LifeRules.Default, 3);
            run.Step();
            var hash = run.StateHash();
            Assert.That(run.Apply(LifeCommand.Queue(2, 0)), Is.EqualTo(Refusal.NoResident));
            Assert.That(run.Apply(LifeCommand.Queue(-1, 0)), Is.EqualTo(Refusal.NoResident));
            Assert.That(run.Apply(LifeCommand.Queue(0, run.Rules.Map.FurnitureCount)), Is.EqualTo(Refusal.NoFurniture));
            Assert.That(run.Apply(LifeCommand.Queue(0, -1)), Is.EqualTo(Refusal.NoFurniture));
            Assert.That(run.Apply(LifeCommand.Cancel(0, 1)), Is.EqualTo(Refusal.NoEntry));
            Assert.That(run.StateHash(), Is.EqualTo(hash));

            for (var i = 0; i < run.Rules.QueueCapacity; i++) { Assert.That(run.Apply(LifeCommand.Queue(0, 0)), Is.EqualTo(Refusal.None)); }
            hash = run.StateHash();
            Assert.That(run.Apply(LifeCommand.Queue(0, 0)), Is.EqualTo(Refusal.QueueFull));
            Assert.That(run.StateHash(), Is.EqualTo(hash));

            // 同じ番号の二重取消
            var id = run.ResidentAt(0).Queue[1].Id;
            Assert.That(run.Apply(LifeCommand.Cancel(0, id)), Is.EqualTo(Refusal.None));
            Assert.That(run.Apply(LifeCommand.Cancel(0, id)), Is.EqualTo(Refusal.NoEntry));
            Assert.That(run.Apply(LifeCommand.Cancel(1, run.ResidentAt(0).Queue[0].Id)), Is.EqualTo(Refusal.NoEntry), "他の住人のキュー");
        }

        [Test]
        public void QueueIdsStopBeforeOverflow()
        {
            var run = new LifeRun(LifeRules.Default, 3);
            run.NextQueueId = LifeRun.MaxQueueId - 1;
            Assert.That(run.Apply(LifeCommand.Queue(0, 0)), Is.EqualTo(Refusal.None));
            Assert.That(run.ResidentAt(0).Queue[0].Id, Is.EqualTo(LifeRun.MaxQueueId - 1));
            var hash = run.StateHash();
            Assert.That(run.Apply(LifeCommand.Queue(1, 0)), Is.EqualTo(Refusal.NoMoreIds));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
            Assert.That(run.NextQueueId, Is.EqualTo(LifeRun.MaxQueueId));
        }

        [Test]
        public void AfterTheDayCommandsAndStepsAreRefused()
        {
            var run = new LifeRun(LifeRules.Default, 5);
            while (run.Step()) { }
            Assert.That(run.Finished, Is.True);
            Assert.That(run.Tick, Is.EqualTo(run.Rules.DayTicks));
            var hash = run.StateHash();
            Assert.That(run.Apply(LifeCommand.Queue(0, 0)), Is.EqualTo(Refusal.Finished));
            Assert.That(run.Step(), Is.False);
            Assert.That(run.Events, Is.Empty, "決着の後の Step は出来事を消す");
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void QueueSupersedesAnAutonomousActionAndCompletesOutOfTheQueue()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var r = run.ResidentAt(0);
            Lab.Step(run);
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Idle));
            var tv = Lab.FirstFurniture(run, FurnitureKind.Tv);
            run.Apply(LifeCommand.Queue(0, tv));
            Lab.Step(run);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Superseded));
            Assert.That(r.Action, Is.EqualTo(ActionKind.Watch));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Queued));
            Lab.StepUntil(run, () => r.Action != ActionKind.Watch);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Completed));
            Assert.That(r.Queue, Is.Empty);
        }

        // 自分が予約している席は「予約済み」ではなく使える席に数える（レビュー P2-5）。自分で読んでいる本棚を指示に積むと、
        // その場で指示の行動に切り替わる（以前は予約済みとみなして切り替えず、読み終えた後にもう一度読んでいた）
        [Test]
        public void QueuingTheFurnitureInUseSwitchesInPlace()
        {
            var c = Lab.QuietConfig();
            c.Goals = new[] { "read:100 bed", "bed" };
            var run = Lab.Create(c);
            Lab.Fill(run);
            var r = run.ResidentAt(0);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            Lab.StepUntil(run, () => r.Action == ActionKind.Read && r.Using);
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Goal));
            var seat = r.ActionSeat;
            var read = r.ReadTicks;
            run.Apply(LifeCommand.Queue(0, shelf));
            Lab.Step(run);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Superseded));
            Assert.That(r.Action, Is.EqualTo(ActionKind.Read));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Queued));
            Assert.That(r.ActionSeat, Is.EqualTo(seat));
            Assert.That(r.ReadTicks, Is.GreaterThanOrEqualTo(read), "読んだ量は残る");
            var candidate = Lab.LastStart(r).Candidates.First(x => x.Furniture == shelf);
            Assert.That(candidate.Status, Is.EqualTo(CandidateStatus.Available));
            Assert.That(candidate.Priority, Is.EqualTo(PriorityClass.Queued));
            Lab.StepUntil(run, () => r.Action != ActionKind.Read);
            Assert.That(r.Queue, Is.Empty, "指示は 1 回の読書で済む");
        }

        [Test]
        public void AQueuedBedFallsBackToTheOtherBed()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var bed = Lab.FirstFurniture(run, FurnitureKind.Bed);
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 1000);
            run.Apply(LifeCommand.Queue(0, bed));
            Lab.StepUntil(run, () => run.ResidentAt(0).Using);
            run.Apply(LifeCommand.Queue(1, bed));
            var b = run.ResidentAt(1);
            Lab.StepUntil(run, () => b.Action == ActionKind.Sleep);
            Assert.That(b.ActionFurniture, Is.Not.EqualTo(bed));
            Assert.That(run.Rules.Map.Furniture[b.ActionFurniture].Kind, Is.EqualTo(FurnitureKind.Bed));
            Assert.That(b.ActionReason, Is.EqualTo(ReasonKind.Queued));
        }
    }
}
