using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// いつ・何を保存し、どこから再開するか。課題ごとの機械と達成が食い違わないこと、達成の演出の待ちの間の再開先、
    /// 未保存の判定、保存の結果で物理が変わらないこと。
    /// </summary>
    public sealed class ProgressSaveTests
    {
        // ---- 達成の自動保存と再開先 ----

        /// <summary>達成した Tick の終わりに 1 回だけ、待ちの後に移る課題を書く。待ちの間・次の課題へ移るときは書かない。</summary>
        [Test]
        public void GoalIsSavedOnceWithTheNextChallenge()
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            RunBeforeGoal(flow);
            Assert.That(store.WriteCalls, Is.Zero);
            var tick = flow.Tick;
            var written = -1L;
            store.BeforeWrite = () => written = flow.Tick;
            StepIntoTheGoal(flow);
            Assert.That((store.WriteCalls, written), Is.EqualTo((1, tick + 1)), "達成した Tick を終えてから書く");
            Assert.That(flow.Notice, Is.EqualTo("課題達成！"), "自動保存の成功で案内を替えない");
            LeaveGoal(flow);
            Assert.That((store.WriteCalls, flow.Challenge, flow.HasUnsaved), Is.EqualTo((1, 1, false)));
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow)), "移った先と、保存した再開先が同じ");
        }

        /// <summary>演出の待ちのどこで止めて手動で保存しても、再開先は待ちの後に移る課題。続けても物理は進まず、同じ課題へ移る。</summary>
        [Test]
        public void ManualSaveDuringTheGoalWaitResumesAtTheNextChallenge(
            [Values(0, 1, 58)] int waited, [Values(Texts.Save, Texts.SaveAndTitle)] string item)
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Solve(flow);
            Wait(flow, waited);
            var hash = flow.Simulation!.Hash();
            store.Memory.WriteFailure = null;
            Pause(flow, item);
            Assert.That(SaveCodec.TryDecode(store.Memory.Content, Rules, out _, out var cleared, out var challenge, out _, out _), Is.True);
            Assert.That((challenge, cleared![0], cleared[1], cleared[2]), Is.EqualTo((1, true, false, false)));
            if (item == Texts.SaveAndTitle)
            {
                Assert.That((flow.Screen, flow.GoalPending, flow.Simulation), Is.EqualTo((FlowScreen.Title, false, default(Simulation))));
                Pick(flow, Texts.Continue);
                Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 1)));
                return;
            }

            Pick(flow, Texts.Resume);
            Assert.That((flow.Screen, flow.Simulation!.Hash()), Is.EqualTo((FlowScreen.Run, hash)));
            Wait(flow, 60 - waited - 1);
            Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 1)));
        }

        /// <summary>最後に残った課題が今より前でも、最初の未達成へ移る。達成済みの課題をもう一度達成したときも、同じ再開先を書く。</summary>
        [TestCase(true, false, true, 1, -1)]
        [TestCase(false, true, false, 2, 0)]
        [TestCase(true, false, false, 0, 1)]
        public void NextChallengeSkipsClearedOnes(bool first, bool second, bool third, int solve, int next)
        {
            var store = new ProbeStore(Saved(first, second, third));
            var flow = Continue(store);
            while (flow.Challenge != solve) { Tap(flow, FlowKey.NextChallenge); }
            Solve(flow);
            LeaveGoal(flow);
            Assert.That(flow.Screen, Is.EqualTo(next < 0 ? FlowScreen.Result : FlowScreen.Edit));
            Assert.That(flow.Challenge, Is.EqualTo(next < 0 ? solve : next));
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow)));
            var restarted = NewFlow(store);
            Pick(restarted, Texts.Continue);
            Assert.That((restarted.Screen, restarted.Challenge), Is.EqualTo((flow.Screen, flow.Challenge)));
        }

        /// <summary>途中の保存に失敗しても次の課題へ進み、次の成功が前の課題の機械と達成もまとめて残す。</summary>
        [Test]
        public void LaterSaveCarriesTheEarlierChallenge([Values("失敗", "例外", "保留")] string first)
        {
            var store = new ProbeStore(first == "保留" ? null : Saved(false, false, false));
            var flow = NewFlow(store);
            if (first == "保留")
            {
                StartNew(flow);
                Build(flow, 0);
                store.Memory.Content = Broken;
            }
            else
            {
                Pick(flow, Texts.Continue);
                Place(flow, 12, 8, Part.Balloon);
                Cell(flow, 12, 8, erase: true);
                Place(flow, 1, 0, Part.Wood);
            }

            store.Memory.WriteFailure = first == "失敗" ? Full : null;
            store.ThrowAtWrite = first == "例外" ? 1 : 0;
            RunBeforeGoal(flow);
            if (first == "例外") { Assert.Throws<NotSupportedException>(() => StepIntoTheGoal(flow)); }
            else { StepIntoTheGoal(flow); }
            LeaveGoal(flow);
            Assert.That((flow.Screen, flow.Challenge, flow.SaveFailed, flow.UnsavedClears), Is.EqualTo((FlowScreen.Edit, 1, true, "課題 1")));
            store.Memory.WriteFailure = null;
            if (first == "保留") { store.Memory.Content = null; }
            Build(flow, 1);
            Solve(flow);
            if (first == "保留")
            {
                Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((true, 0)), "消えたセーブは、確かめるまで作らない");
                Pause(flow, Texts.Save);
                Yes(flow);
                Pick(flow, Texts.Resume);
            }

            LeaveGoalTicks(flow);
            Assert.That((flow.Challenge, flow.SaveFailed, flow.UnsavedClears, flow.SaveMessage), Is.EqualTo((2, false, "", "")));
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow)));
        }

        // ---- 画面ごとの保存 ----

        /// <summary>編集・実行のどちらで保存しても、全課題の機械・達成・課題・時間が戻る。実行中の物理は保存せず、続ければそのまま進む。</summary>
        [Test]
        public void SavingInEveryScreenRestoresEveryChallenge([Values(FlowScreen.Edit, FlowScreen.Run)] FlowScreen screen)
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Place(flow, 0, 0, Part.Wheel);
            Tap(flow, FlowKey.NextChallenge);
            Place(flow, 5, 2, Part.Iron);
            Tap(flow, FlowKey.NextChallenge);
            Place(flow, 15, 11, Part.Core);
            if (screen == FlowScreen.Run)
            {
                Tap(flow, FlowKey.ToggleRun);
                Wait(flow, 20);
            }

            Tap(flow, FlowKey.Back);
            var hash = flow.Simulation?.Hash();
            var expected = Encode(flow);
            Pick(flow, Texts.Save);
            Assert.That((store.Memory.Content, flow.Notice, flow.HasUnsaved), Is.EqualTo((expected, Texts.Saved, false)));
            Assert.That(flow.Simulation?.Hash(), Is.EqualTo(hash));
            Pick(flow, Texts.Resume);
            Assert.That(flow.Screen, Is.EqualTo(screen));

            var restarted = Continue(store);
            Assert.That((Encode(restarted), restarted.Challenge, restarted.Simulation), Is.EqualTo((expected, 2, default(Simulation))));
            Assert.That(restarted.TotalRunTicks, Is.EqualTo(screen == FlowScreen.Run ? 21 : 0));
        }

        /// <summary>保存・続きからの後の編集が、残した写しや別の課題の機械を書き換えない。</summary>
        [Test]
        public void KeptCopyIsNotSharedWithTheEditedMachine()
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            var (second, third) = (flow.MachineBytes(1), flow.MachineBytes(2));
            Assert.That(flow.HasUnsaved, Is.False);
            Place(flow, 12, 8, Part.Balloon);
            Assert.That(flow.HasUnsaved, Is.True, "続きからの写しと共有していない");
            Pause(flow, Texts.Save);
            Pick(flow, Texts.Resume);
            Place(flow, 13, 8, Part.Balloon);
            Assert.That(flow.HasUnsaved, Is.True, "保存した写しと共有していない");
            Assert.That(flow.MachineBytes(1), Is.EqualTo(second));
            Assert.That(flow.MachineBytes(2), Is.EqualTo(third));
        }

        // ---- 未保存の判定 ----

        /// <summary>保存する値を変える操作はどれも未保存になり、変えない操作はならない。</summary>
        [TestCase("置く", true)]
        [TestCase("消す", true)]
        [TestCase("コアを動かす", true)]
        [TestCase("課題の切替", true)]
        [TestCase("1 Tick 実行", true)]
        [TestCase("置いて消す", false)]
        [TestCase("同じ部品を置く", false)]
        [TestCase("空を消す", false)]
        [TestCase("盤の外", false)]
        [TestCase("部品の選択", false)]
        [TestCase("課題を一周", false)]
        [TestCase("一時停止", false)]
        public void OnlyChangesOfTheSavedValuesCount(string operation, bool unsaved)
        {
            var flow = Continue(new ProbeStore(Saved(false, false, false)));
            switch (operation)
            {
                case "置く": Place(flow, 12, 8, Part.Wood); break;
                case "消す": Cell(flow, 0, 0, erase: true); break;
                case "コアを動かす": Place(flow, 12, 8, Part.Core); break;
                case "課題の切替": Tap(flow, FlowKey.NextChallenge); break;
                case "1 Tick 実行": Tap(flow, FlowKey.ToggleRun); Tap(flow, FlowKey.ToggleRun); break;
                case "置いて消す": Place(flow, 12, 8, Part.Wood); Cell(flow, 12, 8, erase: true); break;
                case "同じ部品を置く": Place(flow, 0, 0, flow.Machine.At(0, 0)); break;
                case "空を消す": Cell(flow, 12, 8, erase: true); break;
                case "盤の外": Cell(flow, 16, 0); Cell(flow, -1, 0, erase: true); break;
                case "部品の選択": Tap(flow, FlowKey.Digit8); flow.Wheel(flow.TimeOf(flow.Tick), 1); break;
                case "課題を一周": for (var i = 0; i < 3; i++) { Tap(flow, FlowKey.NextChallenge); } break;
                default: Tap(flow, FlowKey.Back); break;
            }

            flow.StepOneTick();
            Assert.That(flow.HasUnsaved, Is.EqualTo(unsaved));
        }

        /// <summary>保存する値のどれか 1 つだけが違っても、同じとはみなさない（実行時間が上限で止まっていると、達成だけが変わりうる）。</summary>
        [Test]
        public void EachSavedValueAloneMakesADifference()
        {
            var machines = Enumerable.Range(0, 3).Select(SampleDesigns.For).ToArray();
            Progress With(bool third, int challenge, long ticks) => new(machines, new[] { true, true, third }, challenge, ticks);
            var kept = With(false, 2, SaveCodec.MaxRunTicks);
            Assert.That(kept.SameAs(With(false, 2, SaveCodec.MaxRunTicks)), Is.True);
            Assert.That(kept.SameAs(With(true, 2, SaveCodec.MaxRunTicks)), Is.False, "達成");
            Assert.That(kept.SameAs(With(false, 1, SaveCodec.MaxRunTicks)), Is.False, "再開する課題");
            Assert.That(kept.SameAs(With(false, 2, SaveCodec.MaxRunTicks - 1)), Is.False, "実行時間");
            for (var i = 0; i < 3; i++)
            {
                var original = machines[i];
                machines[i] = original.Clone();
                machines[i].Place(Machine.Width - 1, Machine.Height - 1, Part.Balloon);
                Assert.That(kept.SameAs(With(false, 2, SaveCodec.MaxRunTicks)), Is.False, $"課題 {i + 1} の機械");
                machines[i] = original;
            }
        }

        /// <summary>編集中の自動の保存で成否が変わっても、その前に押したクリック・押したままのキーを捨てない。</summary>
        [Test]
        public void SaveNowWhileEditingKeepsPendingInput([Values(true, false)] bool fails)
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            store.Memory.WriteFailure = fails ? null : Full;
            flow.SaveNow();
            Cell(flow, 12, 8);
            store.Memory.WriteFailure = fails ? Full : null;
            Assert.That(flow.SaveNow(), Is.EqualTo(!fails));
            flow.StepOneTick();
            Assert.That(flow.Machine.At(12, 8), Is.EqualTo(Part.Wood));
        }

        /// <summary>自動・手動とも、保存できたことを 1 回の保存につき 1 回だけ知らせる。</summary>
        [Test]
        public void EachSaveIsReportedOnce()
        {
            var flow = Continue(new ProbeStore(Saved(false, false, false)));
            RunBeforeGoal(flow);
            flow.TakeEvents();
            StepIntoTheGoal(flow);
            Assert.That(SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
            LeaveGoal(flow);
            Pause(flow, Texts.Save);
            Assert.That(SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
        }

        /// <summary>破棄の確認は、失う機械・達成・時間・課題を全て示す。</summary>
        [Test]
        public void DiscardQuestionNamesEverythingThatIsLost()
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Place(flow, 12, 8, Part.Wood);
            Cell(flow, 12, 8, erase: true);
            Solve(flow);
            var ran = flow.TotalRunTicks - 600;
            LeaveGoal(flow);
            Place(flow, 12, 8, Part.Wood);
            Tap(flow, FlowKey.NextChallenge);
            Place(flow, 12, 8, Part.Wood);
            Pause(flow, Texts.LeaveWithoutSaving);
            AssertAsking(flow);
            var lines = flow.ConfirmMessage.Split('\n');
            Assert.That(lines, Has.Member("失う機械の編集：課題 2・3"));
            Assert.That(lines, Has.Member("失う達成：課題 1"));
            Assert.That(lines, Has.Member($"失う実行時間：{ran / 60.0:0.0} 秒"));
            Assert.That(lines, Has.Member("再開する課題：課題 1 に戻ります"));
        }

        // ---- 物理 ----

        /// <summary>
        /// 3 課題の通しで、保存の成功・失敗・保留・例外のどれでも、全ての Tick の物理のハッシュ・画面・課題・達成・実行時間が同じ。
        /// </summary>
        [Test]
        public void SaveResultNeverChangesThePhysics([Values("失敗", "保留", "例外")] string kind)
        {
            Assert.That(Trace(kind), Is.EqualTo(Trace("成功")));
        }

        /// <summary>実行の途中で何度も止めて保存しても、保存せずに止めたときと、全ての Tick の物理が同じ。</summary>
        [Test]
        public void SavingInTheMiddleNeverChangesThePhysics([Values("止めて保存", "止めて保存に失敗")] string kind)
        {
            Assert.That(Trace(kind), Is.EqualTo(Trace("止める")));
        }

        private static List<string> Trace(string kind)
        {
            var store = new ProbeStore(kind == "保留" ? Broken : Saved(false, false, false, 0));
            var flow = NewFlow(store);
            if (kind == "保留")
            {
                // 壊れたセーブを守ったまま、同じ機械を組む
                StartNew(flow);
                for (var i = 0; i < 3; i++)
                {
                    Build(flow, i);
                    Tap(flow, FlowKey.NextChallenge);
                }
            }
            else
            {
                Pick(flow, Texts.Continue);
            }

            store.Memory.WriteFailure = kind is "失敗" or "止めて保存に失敗" ? Full : null;
            store.WriteThrows = kind == "例外";
            var trace = new List<string>();
            var thrown = 0;
            while (flow.Screen != FlowScreen.Result)
            {
                Assert.That(trace.Count, Is.LessThan(5000));
                Tap(flow, FlowKey.ToggleRun);
                Hold(flow, FlowKey.Right, true);
                while (flow.Screen == FlowScreen.Run)
                {
                    if (kind.StartsWith("止め", StringComparison.Ordinal) && flow.Simulation!.Tick % 97 == 50 && !flow.GoalPending)
                    {
                        flow.FocusLost();
                        if (kind != "止める") { Pick(flow, Texts.Save); }
                        Pick(flow, Texts.Resume);
                        Hold(flow, FlowKey.Right, true);
                    }

                    try
                    {
                        flow.StepOneTick();
                    }
                    catch (NotSupportedException)
                    {
                        thrown++;
                    }

                    trace.Add($"{flow.Simulation?.Tick} {flow.Simulation?.Hash()} {flow.Screen} {flow.Challenge} {flow.TotalRunTicks} {flow.GoalPending} " +
                        string.Concat(Enumerable.Range(0, 3).Select(x => flow.IsCleared(x) ? '1' : '0')));
                }

                Hold(flow, FlowKey.Right, false);
            }

            Assert.That(thrown, Is.EqualTo(kind == "例外" ? 3 : 0));
            Assert.That(flow.SaveFailed, Is.EqualTo(kind is "失敗" or "例外" or "保留" or "止めて保存に失敗"));
            return trace;
        }

        /// <summary>上限を超えて溜まったフレームでも、達成の自動保存は 1 回で、進む Tick の数は保存の成否で変わらない。</summary>
        [Test]
        public void FrameThatCrossesTheGoalSavesOnce([Values(true, false)] bool fails)
        {
            var store = new ProbeStore(Saved(false, false, false));
            var flow = Continue(store);
            RunBeforeGoal(flow);
            store.Memory.WriteFailure = fails ? Full : null;
            var start = flow.Tick;
            flow.Advance(flow.TimeOf(start + 8) + 1e-6);
            Assert.That((flow.Tick - start, store.WriteCalls, flow.GoalPending, flow.SaveFailed), Is.EqualTo((8L, 1, true, fails)));
            Hold(flow, FlowKey.Right, false);
            Wait(flow, 60 - 7);
            Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 1)));
        }

        /// <summary>今の課題に、見本の機械を実際のクリックで組む。</summary>
        private static void Build(ContraptionFlow flow, int challenge)
        {
            Assert.That(flow.Challenge, Is.EqualTo(challenge));
            var design = SampleDesigns.For(challenge);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    if (flow.Machine.At(x, y) == design.At(x, y)) { continue; }
                    if (design.At(x, y) != Part.Empty)
                    {
                        Place(flow, x, y, design.At(x, y));
                        continue;
                    }

                    Cell(flow, x, y, erase: true);
                    flow.StepOneTick();
                }
            }

            Assert.That(flow.MachineBytes(challenge), Is.EqualTo(design.ToBytes()));
        }

        private static void LeaveGoalTicks(ContraptionFlow flow)
        {
            for (var i = 0; i < 60 && flow.Screen == FlowScreen.Run; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }
    }
}
