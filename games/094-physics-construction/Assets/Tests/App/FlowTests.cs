using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static ContraptionFlow NewFlow(MemorySaveStore? store = null)
        {
            var flow = new ContraptionFlow(
                new ContraptionConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(ContraptionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleEditRunAndBack()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Machine.HasCore, Is.True);
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run));
            var tick = flow.Simulation!.Tick;
            flow.StepOneTick();
            Assert.That(flow.Simulation.Tick, Is.GreaterThan(tick));
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Simulation, Is.Null, "編集に戻ると実行は破棄される");
        }

        [Test]
        public void RunLineCountsDownToTheGoal()
        {
            var config = new ContraptionConfig();
            var simulation = new Simulation(config, SampleDesigns.For(0), 0);
            var start = Texts.RemainingMeters(simulation);
            Assert.That(start, Is.EqualTo(34), "コアは 6.5m、ゴールは 40m");
            while (!simulation.ReachedGoal)
            {
                simulation.Step(new DriveIntent(1, false));
            }

            Assert.That(Texts.RemainingMeters(simulation), Is.EqualTo(0));
            Assert.That(Texts.RunLine(simulation), Is.EqualTo("ゴールまで 0m"));
        }

        [Test]
        public void PlaceSelectAndErase()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit4);
            Assert.That(flow.Selected, Is.EqualTo(Part.Wheel));
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.CellClick(time, 2, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(2, 0), Is.EqualTo(Part.Wheel));
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.CellClick(time, 2, 0, true);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(2, 0), Is.EqualTo(Part.Empty));
        }

        [Test]
        public void PaletteClickSelectsOnlyInEdit()
        {
            var flow = NewFlow();
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.PartClick(time, Part.Balloon);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Part.Wood), "タイトルでは効かない");
            Tap(flow, FlowKey.Confirm);
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.PartClick(time, Part.Balloon);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Part.Balloon));

            // 部品を選んでから同じ Tick に置くと、選んだ部品が置かれる（列の順に当たる）。
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.PartClick(time, Part.Wheel);
            flow.CellClick(time, 6, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(6, 0), Is.EqualTo(Part.Wheel));

            // 実行に移った後に届いた、編集画面で押したクリックは効かない。
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.PartClick(time, Part.Iron);
            flow.Key(time, FlowKey.ToggleRun, true, 1);
            flow.Key(time, FlowKey.ToggleRun, false, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run));
            Assert.That(flow.Selected, Is.EqualTo(Part.Iron), "実行の前に押した分は編集で効く");
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.PartClick(time, Part.Spring);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Part.Iron), "実行中は効かない");
            Assert.That(flow.Simulation, Is.Not.Null);
        }

        [Test]
        public void OverBudgetCannotRun()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit8);
            for (var x = 0; x < 8; x++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                flow.CellClick(time, x, 5, false);
                flow.StepOneTick();
            }

            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Notice, Does.Contain("予算"));
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }

        [Test]
        public void CorruptSaveIsRefused()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("読めません"));
        }
    }

    /// <summary>処理落ち・課題の切り替え・達成の待ちの境目。</summary>
    public sealed class FlowBoundaryTests
    {
        private static ContraptionFlow NewFlow(MemorySaveStore store)
        {
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        private static void Tap(ContraptionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        /// <summary>操縦役で最初の課題を組んで走らせ、ゴールした（演出の待ちに入った）ところで止める。</summary>
        private static ContraptionFlow AtFirstGoal(MemorySaveStore store)
        {
            var flow = NewFlow(store);
            var pilot = new Pilot(flow, store);
            var guard = 0;
            while (!flow.GoalPending)
            {
                Assert.That(++guard, Is.LessThan(10000));
                pilot.Step();
            }

            return flow;
        }

        /// <summary>
        /// 1 秒の処理落ちでは上限の 8 Tick だけ進め、時計の原点を残りの分だけずらす。
        /// 直後のフレームで止まらずに 1 Tick 進み、飛ばした区間のクリックは当てず、離しは当てる。
        /// </summary>
        [Test]
        public void StallAdvancesOnlyTheCapAndDropsSkippedClicks()
        {
            var flow = NewFlow(new MemorySaveStore());
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            var start = flow.Tick;
            flow.CellClick(0.5, 6, 0, false);
            flow.PartClick(0.5, Part.Balloon);
            flow.Key(0.5, FlowKey.Digit3, true, 9);
            flow.Key(0.6, FlowKey.Digit3, false, 9);
            flow.Advance(1.0);
            Assert.That(flow.Tick, Is.EqualTo(start + 8), "上限まで");
            Assert.That(flow.Machine.At(6, 0), Is.EqualTo(Part.Empty), "飛ばした区間のクリックは置かない");
            Assert.That(flow.Selected, Is.EqualTo(Part.Wood), "飛ばした区間の部品の選択と押下は当てない");
            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(1.0).Within(1.0 / 60), "時計は実時間に合う");

            flow.Advance(1.0 + (1.0 / 60) + 0.0001);
            Assert.That(flow.Tick, Is.EqualTo(start + 9), "直後のフレームで止まらない");
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Digit3, true, 9);
            flow.StepOneTick();
            Assert.That(flow.Selected, Is.EqualTo(Part.Iron), "飛ばした区間の離しは当たっていて、押し直しが効く");
        }

        /// <summary>課題の切り替えは入力の境目：同じ Tick の後のクリックは、どの課題の機械にも当てない。</summary>
        [Test]
        public void ChallengeSwitchDropsClicksMadeOnThePreviousChallenge()
        {
            var flow = NewFlow(new MemorySaveStore());
            Tap(flow, FlowKey.Confirm);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.NextChallenge, true, 1);
            flow.Key(time, FlowKey.NextChallenge, false, 1);
            flow.CellClick(time, 6, 0, false);
            flow.CellClick(time, 4, 2, true);
            flow.StepOneTick();
            Assert.That(flow.Challenge, Is.EqualTo(1));
            Assert.That(flow.MachineBytes(1), Is.EqualTo(flow.MachineBytes(0)), "どちらの機械も変わらない");
            Assert.That(flow.Machine.At(6, 0), Is.EqualTo(Part.Empty), "置かない");
            Assert.That(flow.Machine.At(4, 2), Is.EqualTo(Part.Core), "右クリックで消さない");

            // 同じ Tick の 2 回目の Tab も、1 回目より前（課題 2 を見る前）に押したものなので当てない。
            time = flow.TimeOf(flow.Tick) + 0.001;
            for (var i = 0; i < 2; i++)
            {
                flow.Key(time, FlowKey.NextChallenge, true, 1);
                flow.Key(time, FlowKey.NextChallenge, false, 1);
            }

            flow.StepOneTick();
            Assert.That(flow.Challenge, Is.EqualTo(2));
            Tap(flow, FlowKey.NextChallenge);
            Assert.That(flow.Challenge, Is.EqualTo(0), "次の Tick の Tab は効く");
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.CellClick(time, 6, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(6, 0), Is.EqualTo(Part.Wood), "切り替えた後のクリックは効く");
        }

        /// <summary>達成の演出の待ちの間は物理と実行時間を止め、R で取り消さずに次の課題へ移る。</summary>
        [Test]
        public void GoalWaitFreezesPhysicsAndCannotBeCancelled()
        {
            var flow = AtFirstGoal(new MemorySaveStore());
            var runTicks = flow.TotalRunTicks;
            var simulationTick = flow.Simulation!.Tick;
            var hash = flow.Simulation.Hash();
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run), "R で取り消さない");
            var guard = 0;
            while (flow.Screen == FlowScreen.Run)
            {
                Assert.That(++guard, Is.LessThanOrEqualTo(60));
                Assert.That(flow.Simulation!.Tick, Is.EqualTo(simulationTick), "物理を進めない");
                Assert.That(flow.Simulation.Hash(), Is.EqualTo(hash));
                flow.StepOneTick();
            }

            Assert.That(flow.TotalRunTicks, Is.EqualTo(runTicks), "待ちは実行時間に数えない");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Challenge, Is.EqualTo(1), "次の課題へ");
        }

        /// <summary>達成の自動保存は、待ちの後に移る課題と実行時間の合計を書く。</summary>
        [Test]
        public void AutosaveRecordsTheNextChallengeAndRunTicks()
        {
            var store = new MemorySaveStore();
            var flow = AtFirstGoal(store);
            Assert.That(store.TryRead(out var text, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(
                SaveCodec.TryDecode(
                    text, flow.Config, out var machines, out var cleared, out var challenge,
                    out var runTicks, out var reason),
                Is.True, reason);
            Assert.That(challenge, Is.EqualTo(1));
            Assert.That(runTicks, Is.EqualTo(flow.TotalRunTicks));
            Assert.That(cleared![0] && !cleared[1] && !cleared[2], Is.True, "課題 1 だけ達成");
            Assert.That(machines![0].ToBytes(), Is.EqualTo(flow.MachineBytes(0)));
        }

        /// <summary>全課題を達成して終え、新しい Flow で同じ保存から再開しても、結果の画面に同じ合計時間が出る。</summary>
        [Test]
        public void ResultKeepsRunTimeAfterRestart()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow, store);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            var total = flow.TotalRunTicks;
            Assert.That(total, Is.GreaterThan(0));

            var restarted = NewFlow(store);
            Assert.That(restarted.HasSave, Is.True);
            Tap(restarted, FlowKey.Confirm);
            Assert.That(restarted.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(restarted.TotalRunTicks, Is.EqualTo(total));
            Assert.That(Texts.ResultLines(restarted.TotalRunTicks), Is.EqualTo(Texts.ResultLines(total)));
            for (var i = 0; i < Challenges.Count; i++)
            {
                Assert.That(restarted.MachineBytes(i), Is.EqualTo(flow.MachineBytes(i)), $"課題 {i + 1}");
            }
        }
    }

    /// <summary>自動保存の失敗からの立て直しと、実行時間の上限。</summary>
    public sealed class SaveFailureTests
    {
        private static void Tap(ContraptionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static bool Clears(ContraptionFlow flow, int count) =>
            (flow.IsCleared(0) ? 1 : 0) + (flow.IsCleared(1) ? 1 : 0) + (flow.IsCleared(2) ? 1 : 0) >= count;

        /// <summary>
        /// 途中の課題で書き込みに失敗すると、次の課題へ移っても知らせが残る。最後の課題でも失敗したら、
        /// 結果の画面に「保存し直す」が出て、書き込みが直った後に全ての達成と実行時間を保存できる。
        /// </summary>
        [Test]
        public void FailedAutosaveCanBeRetriedFromTheResult()
        {
            var store = new MemorySaveStore();
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), store);
            flow.Start(0);
            // 照合は別の領域で行う（このテストでは書き込みを失敗させるので、操縦役の照合は使わない）。
            var pilot = new Pilot(flow, new MemorySaveStore());
            var guard = 0;
            store.WriteFailure = "ディスクがいっぱいです";
            while (!(flow.Screen == FlowScreen.Edit && Clears(flow, 1)))
            {
                Assert.That(++guard, Is.LessThan(20000));
                pilot.Step();
            }

            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(flow.SaveMessage, Does.Contain("保存できていません"), "次の課題へ移っても知らせを消さない");

            store.WriteFailure = null;
            while (!(flow.Screen == FlowScreen.Edit && Clears(flow, 2)))
            {
                Assert.That(++guard, Is.LessThan(20000));
                pilot.Step();
            }

            Assert.That(flow.SaveFailed, Is.False, "保存できたら知らせを出さない");
            Assert.That(flow.Notice, Is.Null);

            store.WriteFailure = "ディスクがいっぱいです";
            while (flow.Screen != FlowScreen.Result)
            {
                Assert.That(++guard, Is.LessThan(20000));
                pilot.Step();
            }

            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(flow.SaveMessage, Does.Contain("失われます"), "タイトルへ戻ると失われることを知らせる");
            Assert.That(flow.CurrentItems[0], Is.EqualTo(Texts.RetrySave));
            Assert.That(flow.Cursor, Is.EqualTo(0));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.SaveFailed, Is.True, "まだ書き込めない");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));

            store.WriteFailure = null;
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.SaveFailed, Is.False);
            Assert.That(flow.CurrentItems, Has.No.Member(Texts.RetrySave));
            Assert.That(flow.Notice, Is.EqualTo("保存しました。"));
            Assert.That(store.TryRead(out var text, out _), Is.EqualTo(SaveReadStatus.Loaded));
            Assert.That(
                SaveCodec.TryDecode(text, flow.Config, out _, out var cleared, out _, out var runTicks, out var reason),
                Is.True, reason);
            Assert.That(cleared![0] && cleared[1] && cleared[2], Is.True, "全ての達成を保存し直した");
            Assert.That(runTicks, Is.EqualTo(flow.TotalRunTicks));
        }

        [Test]
        public void RunTicksOutsideTheRangeAreRejected()
        {
            var config = new ContraptionConfig();
            var machines = new[] { new Machine(), new Machine(), new Machine() };
            foreach (var ticks in new[] { long.MaxValue, SaveCodec.MaxRunTicks + 1, -1L })
            {
                var text = SaveCodec.Encode(config, machines, new bool[3], 0, ticks);
                Assert.That(SaveCodec.TryDecode(text, config, out _, out _, out _, out _, out _), Is.False, $"{ticks}");
            }
        }

        /// <summary>上限ちょうどで読み込んで実行しても桁あふれせず、上限のまま保存して読み直せる。</summary>
        [Test]
        public void RunTicksSaturateAtTheLimit()
        {
            var config = new ContraptionConfig();
            var machines = new[] { SampleDesigns.For(0), new Machine(), new Machine() };
            var store = new MemorySaveStore
            {
                Content = SaveCodec.Encode(config, machines, new bool[3], 0, SaveCodec.MaxRunTicks),
            };
            var flow = new ContraptionFlow(config, new FlowSettings(), store);
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.TotalRunTicks, Is.EqualTo(SaveCodec.MaxRunTicks));
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run));
            for (var i = 0; i < 30; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.TotalRunTicks, Is.EqualTo(SaveCodec.MaxRunTicks), "上限で止まる");
            Assert.That(flow.SaveNow(), Is.True);
            var restarted = new ContraptionFlow(config, new FlowSettings(), store);
            restarted.Start(0);
            Tap(restarted, FlowKey.Confirm);
            Assert.That(restarted.Screen, Is.EqualTo(FlowScreen.Edit), restarted.Notice);
            Assert.That(restarted.TotalRunTicks, Is.EqualTo(SaveCodec.MaxRunTicks));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTripReproducesEveryCell()
        {
            var config = new ContraptionConfig();
            var machines = new[] { SampleDesigns.For(0), SampleDesigns.For(1), SampleDesigns.For(2) };
            var cleared = new[] { true, false, true };
            var text = SaveCodec.Encode(config, machines, cleared, 1, 123456789012L);
            Assert.That(
                SaveCodec.TryDecode(
                    text, config, out var loaded, out var flags, out var challenge, out var runTicks,
                    out var reason),
                Is.True, reason);
            Assert.That(challenge, Is.EqualTo(1));
            Assert.That(flags, Is.EqualTo(cleared));
            Assert.That(runTicks, Is.EqualTo(123456789012L));
            for (var i = 0; i < machines.Length; i++)
            {
                Assert.That(loaded![i].ToBytes(), Is.EqualTo(machines[i].ToBytes()), $"課題 {i + 1} の全セル");
            }

            // 同じコストで構造だけ違う機械も区別する。
            var moved = SampleDesigns.For(2);
            moved.Erase(0, 0);
            moved.Place(2, 0, Part.Wheel);
            Assert.That(moved.TotalCost(), Is.EqualTo(machines[2].TotalCost()));
            Assert.That(moved.ToBytes(), Is.Not.EqualTo(loaded![2].ToBytes()));
        }

        [Test]
        public void NegativeRunTicksAreRejected()
        {
            var config = new ContraptionConfig();
            var text = SaveCodec.Encode(
                config, new[] { new Machine(), new Machine(), new Machine() }, new bool[3], 0, -1);
            Assert.That(SaveCodec.TryDecode(text, config, out _, out _, out _, out _, out _), Is.False);
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new ContraptionConfig();
            var text = SaveCodec.Encode(
                config, new[] { new Machine(), new Machine(), new Machine() },
                new bool[3], 0, 600);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _, out _, out _, out _),
                    Is.False, $"length {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotClearsAllChallenges()
        {
            var store = new MemorySaveStore();
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void FinishBeforeDoneFails()
        {
            var store = new MemorySaveStore();
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow, store);
            pilot.Step();
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Some.Contains("終わっていない"));
        }

        /// <summary>Flow が書いた保存領域と違う領域を照合させると失敗する（照合が実際に読んでいる）。</summary>
        [Test]
        public void PilotVerifiesTheRealStore()
        {
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow, new MemorySaveStore());
            pilot.RunToEnd();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures, Has.Some.Contains("保存を読めない"));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new ContraptionConfig()), Is.Empty);
        }
    }
}
