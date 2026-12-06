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
                if (c.Furniture == shower) { found = c.Status == CandidateStatus.ReservedByOther && c.Seat == -1; }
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

        // 自分が予約したコンロで料理している住人が飢えて睡眠 0 になっても、料理を続ける（予約も進みも失わない）。
        // 始めた理由（指示・目標）と、歩く途中・使う途中に依らない（レビュー P1-1：自分の予約を「空いていない」と数えて中断していた）
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void ACookAtTheirOwnStoveContinuesWhenStarvingAndExhausted(bool queued, bool usingStove)
        {
            var c = Lab.QuietConfig();
            if (!queued) { c.Goals = new[] { "cook:1 bed", "bed" }; }
            var run = Lab.Create(c);
            Lab.Fill(run);
            var stove = Lab.FirstFurniture(run, FurnitureKind.Stove);
            var r = run.ResidentAt(0);
            if (queued) { run.Apply(LifeCommand.Queue(0, stove)); }
            Lab.StepUntil(run, () => r.Action == ActionKind.Cook && r.Using == usingStove);
            Assert.That(r.ActionReason, Is.EqualTo(queued ? ReasonKind.Queued : ReasonKind.Goal));
            var seat = r.ActionSeat;
            var progress = r.Progress;
            var ends = Ends(r);

            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 0);
            Lab.Step(run);
            Assert.That(Ends(r), Is.EqualTo(ends), "中断していない");
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(r.ActionReason, Is.EqualTo(queued ? ReasonKind.Queued : ReasonKind.Goal), "始めた理由は記録のまま");
            Assert.That(run.Reservations.OwnerOf(seat), Is.EqualTo(0));
            if (usingStove) { Assert.That(r.Progress, Is.EqualTo(progress + 1)); }

            // 飢えが解けても（睡眠 0 のまま）、食べ終えるまで続けて料理の数に入る
            Lab.StepUntil(run, () => r.Action != ActionKind.Cook || !r.HasActivity);
            Assert.That(Lab.LastEnd(r).Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Completed));
            Assert.That(r.CooksDone, Is.EqualTo(1));
        }

        // 飢えていない料理は、睡眠 0 でふだんどおり中断する（料理を特別扱いするのは飢えている間に続けた料理だけ）
        [Test]
        public void ACookThatNeverStarvedStopsWhenExhausted()
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var stove = Lab.FirstFurniture(run, FurnitureKind.Stove);
            var r = run.ResidentAt(0);
            run.Apply(LifeCommand.Queue(0, stove));
            Lab.StepUntil(run, () => r.Action == ActionKind.Cook && r.Using);
            var seat = r.ActionSeat;
            Lab.SetAfterDecay(run, 0, NeedKind.Energy, 0);
            Lab.Step(run);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.ExhaustedInterrupt));
            Assert.That(r.Action, Is.EqualTo(ActionKind.Nap));
            Assert.That(run.Reservations.IsFree(seat), Is.True);
        }

        // 飢えて始めた料理は、飢えが解けた後に出勤の呼び出しが来ても食べ終えてから出勤する
        [Test]
        public void AStarvingCookFinishesBeforeTheWorkCall()
        {
            var c = Lab.QuietConfig();
            c.Goals = new[] { "work bed", "bed" };
            var run = Lab.Create(c);
            Lab.Fill(run);
            var r = run.ResidentAt(0);
            Lab.StepUntil(run, () => run.Minute == run.Rules.WorkCallMinute - 5, 1000);
            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.Step(run);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Starving));
            while (run.Minute <= run.Rules.WorkCallMinute || run.Starving(r))
            {
                Assert.That(r.Action, Is.EqualTo(ActionKind.Cook), "呼び出しの間も料理を続ける");
                Lab.Step(run);
            }

            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook), "飢えが解けて呼び出しの間でも料理を続ける");
            Lab.StepUntil(run, () => r.Action != ActionKind.Cook);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.Completed));
            Lab.StepUntil(run, () => r.HasActivity);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Work));
        }

        // 優先の段は距離の費用に依らない：費用を検証の上限にして効用が負になっても、飢えた住人は料理を、指示はふだんの行動より先に選ぶ。
        // 割り込みの後の選択が割り込みの理由と一致し、次の Tick にまた中断しない（レビュー P1-2）
        [Test]
        public void PriorityClassesHoldWhateverTheDistanceCost()
        {
            var c = Lab.QuietConfig();
            c.DistanceCost = 10_000;
            Assert.That(c.Validate(), Is.Empty);
            var run = Lab.Create(c);
            Lab.Fill(run);
            var r = run.ResidentAt(0);
            var shelf = Lab.FirstFurniture(run, FurnitureKind.Bookshelf);
            run.Apply(LifeCommand.Queue(0, shelf));
            Lab.Step(run);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Read));
            Assert.That(Lab.LastStart(r).Candidates[0].Utility, Is.LessThan(0), "指示の効用は距離で負");
            Lab.StepUntil(run, () => r.Using);

            Lab.SetAfterDecay(run, 0, NeedKind.Hunger, run.Rules.StarvingBelow - 1);
            Lab.Step(run);
            Assert.That(Lab.LastEnd(r).Reason, Is.EqualTo(ReasonKind.StarvingInterrupt));
            Assert.That(r.Action, Is.EqualTo(ActionKind.Cook));
            var cook = Lab.LastStart(r).Candidates[0];
            Assert.That(cook.Priority, Is.EqualTo(PriorityClass.Emergency));
            Assert.That(cook.Utility, Is.LessThan(0), "飢餓の料理の効用は距離で負");
            var ends = Ends(r);
            Lab.StepUntil(run, () => r.Using);
            Assert.That(Ends(r), Is.EqualTo(ends), "コンロへ歩く間に中断し直さない");
        }

        // 2 人で見る加点は、行動の段の始めに 2 人ともそのテレビを使っていた Tick に 2 人とも受ける。
        // 同じ Tick に見終える・先に処理した住人が着く、の場面でも住人の処理の順に依らない（レビュー P2-1）
        [TestCase(0)]
        [TestCase(1)]
        public void BothViewersGetTheTogetherGainInTheSameTicks(int parity)
        {
            var run = Lab.Quiet();
            Lab.Fill(run);
            var tv = Lab.FirstFurniture(run, FurnitureKind.Tv);
            var a = run.ResidentAt(0);
            var b = run.ResidentAt(1);
            run.Apply(LifeCommand.Queue(0, tv));
            run.Apply(LifeCommand.Queue(1, tv));
            var together = 0;
            while (!(a.Using && b.Using) || run.Tick % 2 != parity)
            {
                together += CheckTvGain(run, tv);
            }

            // 2 人を同じ Tick に見終えさせる
            var duration = run.Rules.DurationOf(FurnitureKind.Tv);
            a.Activity!.Progress = duration - 1;
            b.Activity!.Progress = duration - 1;
            together += CheckTvGain(run, tv);
            Assert.That(a.Action == ActionKind.Watch || b.Action == ActionKind.Watch, Is.False, "2 人とも見終えた");
            Assert.That(Lab.LastEnd(a).Reason, Is.EqualTo(ReasonKind.Completed));
            Assert.That(Lab.LastEnd(b).Reason, Is.EqualTo(ReasonKind.Completed));
            Assert.That(together, Is.GreaterThan(0));
        }

        /// <summary>1 Tick 進め、テレビを使った住人の楽しみの増え方が「基本 ＋（段の始めにもう 1 人も使っていたら）加点」か確かめる。加点を受けた人数を返す。</summary>
        private static int CheckTvGain(LifeRun run, int tv)
        {
            var before = new int[run.ResidentCount];
            var using0 = new bool[run.ResidentCount];
            var decay = new int[run.ResidentCount];
            for (var i = 0; i < run.ResidentCount; i++)
            {
                var r = run.ResidentAt(i);
                r.SetNeed(NeedKind.Fun, 1000);
                before[i] = 1000;
                using0[i] = r.Using && r.ActionFurniture == tv;
                decay[i] = run.DecayAmount(r, NeedKind.Fun);
            }

            Lab.Step(run);
            var got = 0;
            for (var i = 0; i < run.ResidentCount; i++)
            {
                if (!using0[i]) { continue; }
                var other = using0[1 - i];
                var gain = run.ResidentAt(i).Need(NeedKind.Fun) - before[i] + decay[i];
                Assert.That(gain, Is.EqualTo(run.Rules.GainOf(FurnitureKind.Tv) + (other ? run.Rules.TogetherGain : 0)), $"Tick {run.Tick} 住人 {i}");
                if (other) { got++; }
            }

            return got;
        }

        private static int Ends(Resident r)
        {
            var n = 0;
            foreach (var e in r.Log)
            {
                if (e.IsEnd) { n++; }
            }

            return n;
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
