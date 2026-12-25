using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>問のクリアの自動保存：1 回だけ書く、数える、失敗しても進み方を変えない、次のクリアで取り戻す、失うクリアを示す。</summary>
    public sealed class StageAutoSaveTests
    {
        private const string DiskFull = "disk full";

        private static int Count(List<FlowEvent> events, FlowEvent kind) => events.FindAll(x => x == kind).Count;

        private static (int, int) Tally(EchoFlow flow) => (flow.AutoSaves, flow.AutoSaveFailures);

        // ---- 1 回だけ・何を書くか ----

        [Test]
        public void ClearIsSavedExactlyOnce()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            flow.TakeEvents();
            StepIntoTheGoal(flow);
            Assert.That((store.WriteCalls, Tally(flow), store.Memory.Content), Is.EqualTo((1, (1, 0), Encode(flow.Run!))));
            var events = flow.TakeEvents();
            Assert.That((Count(events, FlowEvent.StageClear), Count(events, FlowEvent.Saved)), Is.EqualTo((1, 1)));
            ToClearScreen(flow);
            Wait(flow, 100);
            Tap(flow, FlowKey.Confirm);
            Wait(flow, 100);
            Assert.That((flow.Screen, store.WriteCalls, Tally(flow)), Is.EqualTo((FlowScreen.Play, 1, (1, 0))));
            Assert.That(flow.TakeEvents().Exists(x => x is FlowEvent.StageClear or FlowEvent.Saved or FlowEvent.SaveFailed), Is.False);
        }

        /// <summary>続きから始めると、案内に書いた問の始めに戻り、そこから次の問も同じ数え方で保存する。</summary>
        [TestCase(0, "第 2 問の始め")]
        [TestCase(1, "第 3 問の始め")]
        [TestCase(2, "全 3 問クリア")]
        public void ContinuingRestoresTheStageThatWasSaved(int stage, string described)
        {
            var store = new ProbeStore(AlmostClear(stage));
            var flow = Continue(store);
            StepIntoTheGoal(flow);
            var saved = store.Memory.Content!;
            var run = flow.Run!;
            Assert.That(run.Stage, Is.EqualTo(stage + 1));

            var next = NewFlow(store);
            Pick(next, Texts.NewRun);
            Assert.That(next.ConfirmMessage.Contains("失うセーブ：" + described, StringComparison.Ordinal), Is.True, next.ConfirmMessage);
            No(next);
            Pick(next, Texts.Continue);
            Assert.That(next.Screen, Is.EqualTo(run.Finished ? FlowScreen.Result : FlowScreen.Play), "前のクリアの画面は出さない");
            Assert.That(SaveCodec.TryDecode(saved, Rules, out var decoded, out _), Is.True);
            if (!run.Finished) { decoded!.Step(default); }
            Assert.That((next.Run!.Stage, next.Run.Hash()), Is.EqualTo((stage + 1, decoded!.Hash())));
            Assert.That(Tally(next), Is.EqualTo((0, 0)));
            if (run.Finished) { return; }
            SolveStage(next);
            Assert.That((Tally(next), store.Memory.Content), Is.EqualTo(((1, 0), Encode(next.Run))));
        }

        // ---- 同じ Tick の入力・保存の結末 ----

        /// <summary>
        /// 同じ操作なら、保存できた・失敗した・保留した・例外で終わったのどれでも、時計・問・画面・操作の効き方が 1 Tick も違わない。
        /// どれでも 1 回だけ試し、成功か失敗のどちらか 1 つに数える。
        /// </summary>
        [Test]
        public void SaveResultNeverChangesTheStageOrTheClock(
            [Values("なし", "ピン", "視点", "補助", "Esc", "Esc 2 回", "クリック", "次の Tick の Esc", "次の Tick の Esc と Enter", "喪失", "音の再初期化")] string input,
            [Values(1, 3, 8)] int ticksPerFrame)
        {
            var results = new List<(string, (long, uint, FlowScreen, int, bool), int, string)>();
            foreach (var outcome in new[] { "成功", "失敗", "保留", "例外" })
            {
                var store = new ProbeStore(outcome == "保留" ? Broken : null);
                var flow = NewFlow(store);
                StartNew(flow);
                WalkBeforeTheGoal(flow);
                flow.TakeEvents();
                store.Memory.WriteFailure = outcome == "失敗" ? DiskFull : null;
                store.ThrowAtWrite = outcome == "例外" ? 1 : 0;

                var thrown = 0;
                var events = new List<FlowEvent>();
                var pings = 0;
                var start = flow.Tick;
                Send(flow, input);
                for (var due = start + ticksPerFrame; due <= start + 72; due += ticksPerFrame)
                {
                    if (due - ticksPerFrame < start + 24 && due >= start + 24)
                    {
                        if (input == "喪失") { flow.FocusLost(); }
                        if (input == "音の再初期化") { flow.AudioReset(); }
                    }

                    try
                    {
                        flow.Advance(flow.TimeOf(due) + 1e-6);
                    }
                    catch (NotSupportedException)
                    {
                        thrown++;
                    }

                    events.AddRange(flow.TakeEvents());
                    pings += flow.TakePings().Count;
                }

                flow.Advance(flow.TimeOf(start + 73) + 1e-6);
                Assert.That(thrown, Is.EqualTo(outcome == "例外" && flow.Run!.Stage == 1 ? 1 : 0), outcome);
                Assert.That(flow.AutoSaves + flow.AutoSaveFailures, Is.EqualTo(flow.Run!.Stage), outcome);
                Assert.That(Count(events, FlowEvent.StageClear), Is.EqualTo(flow.Run.Stage), "クリアの音は 1 回");
                var played = string.Join(",", events.FindAll(x => x is not (FlowEvent.Saved or FlowEvent.SaveFailed)));
                results.Add((outcome, (flow.Tick - start, flow.Run.Hash(), flow.Screen, flow.Cursor, flow.Assist), pings, played));
            }

            Assert.That(results[0].Item4.Contains("StageClear", StringComparison.Ordinal), Is.EqualTo(!input.StartsWith("Esc", StringComparison.Ordinal)), "同じ Tick の Esc は歩く前に効く");
            foreach (var result in results)
            {
                Assert.That((result.Item2, result.Item3, result.Item4), Is.EqualTo((results[0].Item2, results[0].Item3, results[0].Item4)), result.Item1);
            }
        }

        private static void Send(EchoFlow flow, string input)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            void Tap(FlowKey key, double after)
            {
                flow.Key(time + after, key, true, (int)key + 1);
                flow.Key(time + after, key, false, (int)key + 1);
            }

            flow.Key(time, FlowKey.Up, true, 90);
            flow.Key(time + 0.25, FlowKey.Up, false, 90);
            switch (input)
            {
                case "ピン": Tap(FlowKey.Ping, 0); break;
                case "視点": flow.Look(time, 40); break;
                case "補助": Tap(FlowKey.Assist, 0.002); break;
                case "Esc": Tap(FlowKey.Back, 0.002); break;
                case "Esc 2 回": Tap(FlowKey.Back, 0.002); Tap(FlowKey.Back, 0.004); break;
                case "クリック": flow.MenuClick(time, flow.ScreenVersion, 0); break;
                case "次の Tick の Esc": Tap(FlowKey.Back, 0.02); break;
                case "次の Tick の Esc と Enter": Tap(FlowKey.Back, 0.02); Tap(FlowKey.Confirm, 0.4); break;
            }
        }

        /// <summary>クリアする Tick の Esc は歩く前に効く。再開してからクリアし、そこで 1 回だけ書く。</summary>
        [Test]
        public void PauseOnTheGoalTickPostponesTheClear()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            Hold(flow, FlowKey.Up, true);
            Press(flow, FlowKey.Back, 0.002);
            Wait(flow, 5);
            Assert.That((flow.Screen, flow.Run!.Stage, store.WriteCalls, Tally(flow)), Is.EqualTo((FlowScreen.Paused, 0, 0, (0, 0))));
            Hold(flow, FlowKey.Up, false);
            Tap(flow, FlowKey.Back);
            StepIntoTheGoal(flow);
            Assert.That((store.WriteCalls, Tally(flow)), Is.EqualTo((1, (1, 0))));
        }

        /// <summary>クリアの待ちの間に止めても、もう一度書かず、待ちの残りから続く。手動で保存しても自動の数に入れない。</summary>
        [Test]
        public void PausingDuringTheClearWaitDoesNotSaveAgain()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            StepIntoTheGoal(flow);
            var saved = store.Memory.Content;
            Wait(flow, 10);
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.Resume);
            Assert.That((store.WriteCalls, flow.HasUnsaved), Is.EqualTo((1, false)));
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.Save);
            Assert.That((store.WriteCalls, Tally(flow), store.Memory.Content), Is.EqualTo((2, (1, 0), saved)));
            Pick(flow, Texts.Resume);
            ToClearScreen(flow);
            Assert.That((store.WriteCalls, Tally(flow)), Is.EqualTo((2, (1, 0))));
        }

        // ---- 集計 ----

        [TestCase("成功", 1, 0, 1)]
        [TestCase("失敗", 0, 1, 1)]
        [TestCase("例外", 0, 1, 1)]
        [TestCase("読めない", 0, 1, 0)]
        [TestCase("壊れた", 0, 1, 0)]
        [TestCase("別のセーブ", 0, 1, 0)]
        [TestCase("読む例外", 0, 1, 0)]
        public void EachClearIsCountedOnce(string outcome, int saves, int failures, int writes)
        {
            // 始める前に読めないので、始めた探索のものではないセーブが残っている
            var store = new ProbeStore(outcome == "壊れた" ? Broken : Fresh(7));
            store.Memory.ReadFailure = outcome is "壊れた" ? null : Locked;
            var flow = NewFlow(store);
            if (outcome is "成功" or "失敗" or "例外")
            {
                store.Memory.ReadFailure = null;
                store.Memory.Content = Fresh(42);
                Pick(flow, Texts.Reread);
                Pick(flow, Texts.Continue);
            }
            else
            {
                StartNew(flow);
            }

            store.Memory.ReadFailure = outcome == "読めない" ? Locked : null;
            store.Memory.WriteFailure = outcome == "失敗" ? DiskFull : null;
            store.ThrowAtWrite = outcome == "例外" ? 1 : 0;
            store.ThrowAtRead = outcome == "読む例外" ? 1 : 0;
            var disk = store.Memory.Content;
            if (outcome is "例外" or "読む例外") { Assert.Throws<NotSupportedException>(() => SolveStage(flow)); }
            else { SolveStage(flow); }
            Assert.That((Tally(flow), store.WriteCalls), Is.EqualTo(((saves, failures), writes)));
            Assert.That((flow.SaveFailed, flow.UnsavedClears), Is.EqualTo((failures == 1, failures == 1 ? "第 1 問" : string.Empty)));
            Assert.That(store.Memory.Content == disk, Is.EqualTo(failures == 1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "確認の画面を勝手に開かない");
            ToClearScreen(flow);
            Assert.That((Tally(flow), store.WriteCalls), Is.EqualTo(((saves, failures), writes)), "勝手に繰り返さない");
        }

        /// <summary>数は探索ごと。やり直しや手動の保存では変わらず、新しい探索と続きからで 0 に戻る。</summary>
        [Test]
        public void TallyIsKeptPerRunAndIgnoresManualSaves()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            Pick(flow, Texts.RetrySave);
            Assert.That(Tally(flow), Is.EqualTo((0, 1)));
            store.Memory.WriteFailure = null;
            Pick(flow, Texts.RetrySave);
            Assert.That((Tally(flow), flow.SaveFailed), Is.EqualTo(((0, 1), false)));
            Pick(flow, Texts.NextStage);
            Pause(flow, Texts.SaveAndTitle);
            Pick(flow, Texts.Continue);
            Assert.That(Tally(flow), Is.EqualTo((0, 0)));
        }

        // ---- 失敗と復旧 ----

        /// <summary>第 1 問の保存に失敗したまま第 2 問を解くと、その 1 回の保存で両方のクリアが残る。</summary>
        [Test]
        public void NextClearRecoversTheOneThatFailed()
        {
            var store = new ProbeStore(AlmostClear());
            var before = store.Memory.Content;
            var flow = Continue(store);
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            Assert.That((flow.UnsavedClears, store.Memory.Content), Is.EqualTo(("第 1 問", before)));
            ToClearScreen(flow);
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { Texts.NextStage, Texts.RetrySave }));
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.Screen, flow.SaveFailed, flow.SaveMessage.Contains(DiskFull, StringComparison.Ordinal)), Is.EqualTo((FlowScreen.Play, true, true)));
            store.Memory.WriteFailure = null;
            flow.TakeEvents();
            SolveStage(flow);
            Assert.That((flow.Run!.Stage, Tally(flow), store.Memory.Content), Is.EqualTo((2, (1, 1), Encode(flow.Run))));
            Assert.That((flow.SaveFailed, flow.UnsavedClears, flow.SaveMessage, flow.Notice), Is.EqualTo((false, "", "", Texts.Recovered)));
            Assert.That(Count(flow.TakeEvents(), FlowEvent.Saved), Is.EqualTo(1));
            ToClearScreen(flow);
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { Texts.NextStage }));
        }

        /// <summary>続けて失敗しても、残っていないクリアを全て覚えていて、結果の画面から 1 回で取り戻せる。</summary>
        [Test]
        public void AllClearsAreRecoveredFromTheResult([Values("失敗", "例外", "保留")] string outcome)
        {
            var store = new ProbeStore(outcome == "保留" ? Broken : null);
            var flow = NewFlow(store);
            StartNew(flow);
            store.Memory.WriteFailure = outcome == "失敗" ? DiskFull : null;
            foreach (var clears in new[] { "第 1 問", "第 1〜2 問", "第 1〜3 問" })
            {
                if (outcome == "例外")
                {
                    store.ThrowAtWrite = 1;
                    Assert.Throws<NotSupportedException>(() => SolveStage(flow));
                }
                else
                {
                    SolveStage(flow);
                }

                Assert.That(flow.UnsavedClears, Is.EqualTo(clears));
                ToClearScreen(flow);
                if (flow.Screen == FlowScreen.StageClear) { Pick(flow, Texts.NextStage); }
            }

            Assert.That((flow.Screen, Tally(flow)), Is.EqualTo((FlowScreen.Result, (0, 3))));
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { Texts.PlayAgain, Texts.ToTitle, Texts.RetrySave }));
            store.Memory.WriteFailure = null;
            Pick(flow, Texts.RetrySave);
            if (outcome == "保留") { Yes(flow); }
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved, flow.UnsavedClears), Is.EqualTo((FlowScreen.Result, false, false, "")));
            Assert.That((store.Memory.Content, Tally(flow), flow.Notice), Is.EqualTo((Encode(flow.Run!), (0, 3), Texts.Recovered)));
            Pick(flow, Texts.ToTitle);
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, flow.Run!.Finished), Is.EqualTo((FlowScreen.Result, true)));
        }

        // ---- 破棄の確認 ----

        /// <summary>破棄の確認は、最後に残っている所から後に解いた問だけを示す。</summary>
        [TestCase(0, 1, "失うクリア：第 1 問\n")]
        [TestCase(0, 2, "失うクリア：第 1〜2 問\n")]
        [TestCase(1, 1, "失うクリア：第 2 問\n")]
        [TestCase(1, 2, "失うクリア：第 2〜3 問\n")]
        public void DiscardQuestionNamesTheUnsavedClears(int from, int clears, string expected)
        {
            var store = new ProbeStore(AlmostClear(from));
            var disk = store.Memory.Content;
            var flow = Continue(store);
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            if (clears == 2)
            {
                ToClearScreen(flow);
                Pick(flow, Texts.NextStage);
                SolveStage(flow);
            }

            var run = flow.Run!;
            foreach (var item in run.Finished ? new[] { Texts.PlayAgain, Texts.ToTitle } : new[] { Texts.LeaveWithoutSaving })
            {
                if (run.Finished) { ToClearScreen(flow); Pick(flow, item); }
                else { Pause(flow, item); }
                AssertAsking(flow);
                Assert.That(flow.Confirming, Is.EqualTo(item == Texts.PlayAgain ? ConfirmKind.Restart : ConfirmKind.Leave));
                Assert.That(flow.ConfirmMessage.Contains(expected, StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
                No(flow);
                Assert.That((flow.Run, flow.SaveFailed), Is.EqualTo((run, true)));
            }

            if (run.Finished) { Pick(flow, Texts.ToTitle); }
            else { Pick(flow, Texts.LeaveWithoutSaving); }
            Yes(flow);
            Assert.That((flow.Screen, flow.Run, store.Memory.Content), Is.EqualTo((FlowScreen.Title, default(EchoRun), disk)));
            Assert.That((flow.Notice, flow.SaveFailed, flow.UnsavedClears), Is.EqualTo((Texts.LeftWithoutSaving, false, "")));
            Pick(flow, Texts.Continue);
            Assert.That(flow.Run!.Stage, Is.EqualTo(from), "失うと示した問の前に戻る");
        }

        /// <summary>取り戻した後のクリアだけ、解いた問がなければ時間だけを示す。</summary>
        [Test]
        public void DiscardQuestionOmitsWhatIsAlreadySaved()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            Tap(flow, FlowKey.Confirm);
            Wait(flow, 89);
            store.Memory.WriteFailure = DiskFull;
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.Save);
            Pick(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.ConfirmMessage.Contains("失うクリア", StringComparison.Ordinal), Is.False, flow.ConfirmMessage);
            Assert.That(flow.ConfirmMessage.Contains("失う時間：1.5 秒", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
        }

        /// <summary>結果の画面：保存できていれば確かめずに次へ進む。残したセーブは、次に保存するまで変わらない。</summary>
        [Test]
        public void SavedFinishNeedsNoQuestion([Values(Texts.PlayAgain, Texts.ToTitle)] string item)
        {
            var store = new ProbeStore(AlmostClear(2));
            var flow = Continue(store);
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            var saved = store.Memory.Content;
            Tap(flow, item == Texts.PlayAgain ? FlowKey.Confirm : FlowKey.Down);
            if (item == Texts.ToTitle) { Tap(flow, FlowKey.Confirm); }
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((item == Texts.ToTitle ? FlowScreen.Title : FlowScreen.Play, 1, saved)));
            Assert.That(flow.Run?.Stage, Is.EqualTo(item == Texts.ToTitle ? default(int?) : 0));
        }

        /// <summary>保存できていない全問クリアを捨てて始めても、続きから読んだセーブは残る。この周回が書いた物ではないので、確かめるまで置き換えない。</summary>
        [Test]
        public void RestartAfterAFailedFinishKeepsTheLoadedSaveUntilConfirmed()
        {
            var store = new ProbeStore(AlmostClear(2));
            var disk = store.Memory.Content;
            var flow = Continue(store);
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            Pick(flow, Texts.PlayAgain);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run!.Stage, flow.Run.Tick, flow.SaveFailed), Is.EqualTo((FlowScreen.Play, 0, 1L, true)));
            Assert.That((Tally(flow), store.Memory.Content), Is.EqualTo(((0, 0), disk)));
            store.Memory.WriteFailure = null;
            SolveStage(flow);
            Assert.That((Tally(flow), store.Memory.Content), Is.EqualTo(((0, 1), disk)));
            ToClearScreen(flow);
            Pick(flow, Texts.RetrySave);
            Yes(flow);
            Assert.That((flow.SaveFailed, store.Memory.Content), Is.EqualTo((false, Encode(flow.Run))));
        }

        // ---- 音と保存 ----

        /// <summary>音の再初期化・視点・補助表示・鳴らした記録の取り出し・音の計算は、未保存の変化にならない。</summary>
        [Test]
        public void SoundStateIsNotAnUnsavedChange()
        {
            var store = new ProbeStore(Fresh(42));
            var flow = Continue(store);
            Tap(flow, FlowKey.Ping);
            Pause(flow, Texts.Save);
            var saved = store.Memory.Content;
            void AssertUnchanged(string when)
            {
                Assert.That((flow.HasUnsaved, flow.SaveFailed, store.WriteCalls, Encode(flow.Run!)), Is.EqualTo((false, false, 1, saved)), when);
            }

            AssertUnchanged("保存の直後");
            Assert.That(flow.TakePings().Count, Is.EqualTo(1));
            flow.TakeEvents();
            flow.Run!.GoalCue();
            flow.Run.LandmarkCue(0);
            flow.Run.Echo(1000);
            AssertUnchanged("音の計算と取り出し");
            flow.AudioReset();
            AssertUnchanged("音の再初期化");
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 5000);
            Press(flow, FlowKey.Ping);
            Press(flow, FlowKey.Assist);
            Press(flow, FlowKey.Debug);
            Wait(flow, 100);
            AssertUnchanged("止めている間の視点・ピン・表示の切り替え");
            Assert.That((flow.TakePings().Count, flow.TakeEvents().Count), Is.EqualTo((0, 0)));
            Pick(flow, Texts.SaveAndTitle);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, saved)));
        }

        /// <summary>音の知らせと保存の知らせは別の欄。どちらが後でも、もう片方を消さない。</summary>
        [Test]
        public void AudioNoticeAndSaveMessageDoNotReplaceEachOther()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            flow.AudioReset();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Notice!.Contains("音声の出力", StringComparison.Ordinal), Is.True);
            Assert.That(flow.SaveMessage.Contains(DiskFull, StringComparison.Ordinal), Is.True);
            store.Memory.WriteFailure = null;
            Pick(flow, Texts.Save);
            Assert.That((flow.Notice, flow.SaveMessage), Is.EqualTo((Texts.Recovered, "")));
            Pick(flow, Texts.Resume);
            ToClearScreen(flow);
        }

        /// <summary>確認と一時停止の間は、押したままの W・Space・マウスで歩かず、鳴らさず、ぶつからない。戻っても押し直すまで効かない。</summary>
        [Test]
        public void NothingMovesOrSoundsBehindAQuestion()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Hold(flow, FlowKey.Up, true);
            Wait(flow, 5);
            Hold(flow, FlowKey.Ping, true);
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.Save);
            AssertAsking(flow);
            var asked = flow.Run!.Hash();
            flow.TakeEvents();
            flow.TakePings();
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 9000);
            Wait(flow, 90);
            Assert.That((flow.Run.Hash(), flow.TakePings().Count, flow.TakeEvents().Count), Is.EqualTo((asked, 0, 0)));
            Yes(flow);
            Pick(flow, Texts.Resume);
            var (x, z, yaw) = (flow.Run.PlayerX, flow.Run.PlayerZ, flow.Run.Yaw);
            Wait(flow, 10);
            Assert.That((flow.Run.PlayerX, flow.Run.PlayerZ, flow.Run.Yaw, flow.TakePings().Count), Is.EqualTo((x, z, yaw, 0)));
        }

        /// <summary>クリアした Tick の反響ピンは、保存が例外で終わっても 1 回だけ、鳴らした問のものとして届く。</summary>
        [Test]
        public void PingOnTheGoalTickIsHeardOnceEvenWhenTheSaveThrows()
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            flow.TakeEvents();
            store.ThrowAtWrite = 1;
            Press(flow, FlowKey.Ping);
            Assert.Throws<NotSupportedException>(() => StepIntoTheGoal(flow));
            var pings = flow.TakePings();
            Assert.That((pings.Count, pings[0].Stage), Is.EqualTo((1, 0)));
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.Ping, FlowEvent.StageClear }));
            ToClearScreen(flow);
            Assert.That((flow.TakePings().Count, flow.TakeEvents().Count), Is.EqualTo((0, 0)));
        }

        /// <summary>クリアの待ちがない設定では、クリアの画面に移った Tick に書く。失敗すれば、その画面にやり直しが出る。</summary>
        [Test]
        public void ClearWithoutAWaitStillShowsTheRetry([Values(0, 1)] int delay)
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store, new FlowSettings { StageClearDelayTicks = delay });
            store.Memory.WriteFailure = DiskFull;
            StepIntoTheGoal(flow);
            Assert.That((flow.Screen, flow.Cursor, Tally(flow)), Is.EqualTo((FlowScreen.StageClear, 0, (0, 1))));
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { Texts.NextStage, Texts.RetrySave }));
        }
    }
}
