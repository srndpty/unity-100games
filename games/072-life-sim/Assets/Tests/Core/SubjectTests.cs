using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有テスト：使用中家具を二重利用しない／飢餓時に行動優先度が変化／行動中断で予約解放。</summary>
    public sealed class SubjectTests
    {
        // ---- 使用中家具を二重利用しない ----

        [TestCase(0)]
        [TestCase(1)]
        public void TwoResidentsWantingTheShowerInTheSameTickGetItOnce(int firstThinker)
        {
            var run = Lab.Quiet();
            Lab.Fill(run);

            // Tick 0 は住人 0、Tick 1 は住人 1 が先に考える
            if (firstThinker == 1)
            {
                Lab.Step(run);
                Lab.Clear(run, 0);
                Lab.Clear(run, 1);
                Lab.Fill(run);
            }

            Lab.SetAfterDecay(run, 0, NeedKind.Hygiene, 1000);
            Lab.SetAfterDecay(run, 1, NeedKind.Hygiene, 1000);
            Lab.Step(run);

            var winner = run.ResidentAt(firstThinker);
            var loser = run.ResidentAt(1 - firstThinker);
            var shower = Lab.FirstFurniture(run, FurnitureKind.Shower);
            Assert.That(winner.Action, Is.EqualTo(ActionKind.Shower));
            Assert.That(run.Reservations.OwnerOf(winner.ActionSeat), Is.EqualTo(winner.Id));
            Assert.That(loser.Action, Is.Not.EqualTo(ActionKind.Shower));

            // 負けた側の記録には、シャワーが「予約済み」の候補として残る
            var found = false;
            foreach (var c in Lab.LastStart(loser).Candidates)
            {
                if (c.Furniture == shower) { found = c.Status == CandidateStatus.Reserved && c.Seat == -1; }
            }

            Assert.That(found, Is.True, "シャワーが予約済みの候補として記録されていない");

            // 使い終わるまで負けた側はシャワーを使わない
            Lab.StepUntil(run, () => winner.Action != ActionKind.Shower);
            Assert.That(loser.Action == ActionKind.Shower && loser.Using, Is.False);
        }

        [Test]
        public void TheTvSeatsTwoButNeverTheSameSeat()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var tv = Lab.FirstFurniture(run, FurnitureKind.Tv);
            run.Apply(LifeCommand.Queue(0, tv));
            run.Apply(LifeCommand.Queue(1, tv));
            Lab.StepUntil(run, () => run.ResidentAt(0).Using && run.ResidentAt(1).Using);
            var a = run.ResidentAt(0);
            var b = run.ResidentAt(1);
            Assert.That(a.ActionFurniture, Is.EqualTo(tv));
            Assert.That(b.ActionFurniture, Is.EqualTo(tv));
            Assert.That(a.ActionSeat, Is.Not.EqualTo(b.ActionSeat));
            Assert.That(a.Cell, Is.Not.EqualTo(b.Cell));
        }

        [Test]
        public void AReservedSeatCannotBeTakenAndReleaseTwiceIsHarmless()
        {
            var res = new Reservations(3);
            Assert.That(res.TryReserve(0, 1), Is.True);
            Assert.That(res.TryReserve(1, 1), Is.False, "他の人の席");
            Assert.That(res.TryReserve(0, 2), Is.False, "1 人は同時に 1 席まで");
            Assert.That(res.OwnerOf(1), Is.EqualTo(0));
            Assert.That(res.ReleaseOwner(0), Is.EqualTo(1));
            Assert.That(res.ReleaseOwner(0), Is.EqualTo(0));
            Assert.That(res.IsFree(1), Is.True);
            Assert.That(res.TryReserve(1, 1), Is.True);
        }

        [Test]
        public void RandomQueuesAndCancelsNeverDoubleBookASeat([Range(1, 8)] int seed)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            var rng = new IntGeometry.SeededRandom(seed * 7919);
            var furniture = run.Rules.Map.FurnitureCount;
            while (!run.Finished)
            {
                var roll = rng.Next(100);
                var who = rng.Next(2);
                if (roll < 6) { run.Apply(LifeCommand.Queue(who, rng.Next(furniture))); }
                else if (roll < 9 && run.ResidentAt(who).Queue.Count > 0)
                {
                    var q = run.ResidentAt(who).Queue;
                    run.Apply(LifeCommand.Cancel(who, q[rng.Next(q.Count)].Id));
                }

                Assert.That(run.Violations(), Is.Empty, $"命令の後 Tick {run.Tick}");
                Lab.Step(run);
            }
        }

        // ---- 飢餓時に行動優先度が変化 ----

        [Test]
        public void HungryFinishesTheCurrentActionThenCooks()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            run.Apply(LifeCommand.Queue(0, shelf));
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => r.Using && r.Action == ActionKind.Read);

            // 空腹（飢餓の閾値ちょうど＝飢餓ではない）：読み終えるまで続ける
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow);
            Lab.Step(run);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Read));

            // 読み続けて飢餓にならないよう、空腹（低い側の閾値）に戻す
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.LowBelow);
            Lab.StepUntil(run, () => r.Action != ActionKind.Read);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Completed));
            Lab.StepUntil(run, () => r.HasActivity);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Need));
        }

        [Test]
        public void StarvingInterruptsInTheSameTickAndKeepsReadingProgress()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            run.Apply(LifeCommand.Queue(0, shelf));
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => r.Using && r.Progress >= 5);
            var read = r.ReadTicks;
            var seat = r.ActionSeat;
            var entry = r.Queue[0].Id;

            // 飢餓の閾値の 1 下
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.Step(run);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Starving));
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.StarvingInterrupt));
            Assert.That(Lab.LastEnd(r).Action, Is.EqualTo(ActionKind.Read));
            Assert.That(r.ReadTicks, Is.EqualTo(read), "読んだ量は住人の側に残る");
            Assert.That(run.Reservations.IsFree(seat), Is.True);
            Assert.That(r.Queue.Count, Is.EqualTo(1));
            Assert.That(r.Queue[0].Id, Is.EqualTo(entry), "中断ではキューに残る");

            // 料理の候補の効用は飢餓の固定値
            var cook = Lab.LastStart(r).Candidates[0];
            Assert.That(cook.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(cook.Parts.Need, Is.EqualTo(run.Rules.StarvingUtility));

            // 食べ終えると、キューの読書に戻る
            Lab.StepUntil(run, () => r.Action == ActionKind.Read);
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Queued));
            Assert.That(r.ActionQueueEntry, Is.EqualTo(entry));
            Lab.StepUntil(run, () => r.Using);
            Lab.Step(run);
            Assert.That(r.ReadTicks, Is.EqualTo(read + 1));
        }

        [Test]
        public void StarvingWakesASleeper()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 1000);
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => r.Using && r.Action == ActionKind.Sleep);
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.Step(run);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.StarvingInterrupt));
        }

        [Test]
        public void StarvingWaitsWhileTheStoveIsTakenThenInterrupts()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var stove = Lab.FirstFurniture(run, FurnitureKind.Stove);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            run.Apply(LifeCommand.Queue(0, shelf));
            run.Apply(LifeCommand.Queue(1, stove));
            var reader = run.ResidentAt(0);
            var cook = run.ResidentAt(1);
            Lab.StepUntil(run, () => reader.Using && cook.Using && cook.Action == ActionKind.Cook);
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);

            // コンロの席が空くまで、飢餓でも読書を中断しない（料理できない割り込みはしない）
            while (cook.Action == ActionKind.Cook)
            {
                Assert.That(reader.Action, Is.EqualTo(ActionKind.Read));
                Lab.Step(run);
            }

            Lab.StepUntil(run, () => reader.Action == ActionKind.Cook, 2);
            Assert.That(Lab.LastEnd(reader).Reason, Is.EqualTo(ReasonKind.StarvingInterrupt));
        }

        // ---- 行動中断で予約解放 ----

        [Test]
        public void AnInterruptedSeatIsTakenByTheOtherResidentInTheSameTick()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var shower = Lab.FirstFurniture(run, FurnitureKind.Shower);
            run.Apply(LifeCommand.Queue(0, shower));
            var a = run.ResidentAt(0);
            var b = run.ResidentAt(1);
            Lab.StepUntil(run, () => a.Using && a.Action == ActionKind.Shower);
            var seat = a.ActionSeat;

            // 住人 1 も同じシャワーを積む。空いていないのでうろうろする
            run.Apply(LifeCommand.Queue(1, shower));
            Lab.StepUntil(run, () => b.HasActivity && run.Tick % 2 == 0);
            Assert.That(b.Action, Is.Not.EqualTo(ActionKind.Shower));

            // 住人 0 が先に考える Tick に飢餓で中断 → 同じ Tick に住人 1 がその席を取る
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.Step(run);
            Assert.That(Lab.LastEnd(a).Reason, Is.EqualTo(ReasonKind.StarvingInterrupt));
            Assert.That(run.Reservations.OwnerOf(seat), Is.EqualTo(1));
            Assert.That(b.Action, Is.EqualTo(ActionKind.Shower));
            Assert.That(b.ActionReason, Is.EqualTo(ReasonKind.Queued));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CancelReleasesTheSeatImmediately(bool whileUsing)
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            run.Apply(LifeCommand.Queue(0, shelf));
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => r.Action == ActionKind.Read && r.Using == whileUsing);
            var seat = r.ActionSeat;
            Assert.That(run.Reservations.OwnerOf(seat), Is.EqualTo(0));

            Assert.That(run.Apply(LifeCommand.Cancel(0, r.Queue[0].Id)), Is.EqualTo(Refusal.None));
            Assert.That(run.Reservations.IsFree(seat), Is.True);
            Assert.That(r.HasActivity, Is.False);
            Assert.That(r.Queue, Is.Empty);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.CancelledByPlayer));
            Assert.That(run.Violations(), Is.Empty);
        }

        [Test]
        public void WorkTimeInterruptsSleepAndReleasesTheBed()
        {
            var c = Lab.QuietConfig();
            c.Goals = new[] { "work", "bed" };
            var run = Lab.Create(c);
            Lab.Fill(run);
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 2000);
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => r.Using && r.Action == ActionKind.Sleep);
            var seat = r.ActionSeat;

            // 呼び出しの直前まで眠らせる（満ちて起きないよう睡眠を低く保つ）
            while (run.Minute < run.Rules.WorkCallMinute)
            {
                Lab.SetAfterDecay(run, 0, NeedKind.Energy, 2000);
                Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.NeedMax);
                Assert.That(r.Action, Is.EqualTo(ActionKind.Sleep));
                Lab.Step(run);
            }

            Lab.Step(run);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.WorkInterrupt));
            Assert.That(run.Reservations.IsFree(seat), Is.True);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Work));
            Lab.StepUntil(run, () => r.Away);
            Assert.That(r.LeftForWork, Is.True);
            Assert.That(run.Minute, Is.LessThanOrEqualTo(run.Rules.WorkStartMinute));
        }
    }
}
