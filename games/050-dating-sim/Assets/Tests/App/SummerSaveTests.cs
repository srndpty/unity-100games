using System;
using Game.Core.Save;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>自動セーブ・ED の後の削除・確認の相手・保存領域の失敗と例外。</summary>
    public sealed class SummerSaveTests
    {
        private static readonly string _old = SaveSteps.Morning(4, 7);
        private static readonly string _other = SaveSteps.Morning(6, 8);

        // ---- 自動セーブ ----

        [Test]
        public void EachMorningIsWrittenOnce_AndContinuingWritesNothing()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)), "起動では書かない");
            SaveSteps.New(f);
            Assert.That(store.WriteCalls, Is.EqualTo(1), "1 日目");
            SaveSteps.NextMorning(f);
            Assert.That(store.WriteCalls, Is.EqualTo(2), "2 日目");
            SaveSteps.Leave(f);
            var text = store.Content;
            SaveSteps.Continue(f);
            Assert.That((f.Day, store.WriteCalls, store.Content), Is.EqualTo((2, 2, text)), "読んだものと同じ内容は書き直さない");
            SaveSteps.NextMorning(f);
            Assert.That(store.WriteCalls, Is.EqualTo(3));
        }

        [Test]
        public void ConfirmedStart_WritesTheFirstMorningOnce([Values(true, false)] bool broken)
        {
            var store = new ProbeStore(broken ? SaveSteps.Broken : _old);
            var f = SaveSteps.AskAbout(store);
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, f.Day, store.WriteCalls), Is.EqualTo((FlowScreen.Playing, 1, 1)));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Morning(1, 1)));
            SaveSteps.NextMorning(f);
            Assert.That(store.WriteCalls, Is.EqualTo(2), "確かめた後はふつうに自動セーブする");
        }

        [Test]
        public void FailedMorning_IsShownWhilePaused_AndClearedByTheNextSuccess()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            Assert.That(f.PauseMessage, Is.Empty);
            var first = store.Content;
            store.WriteFailure = "容量";
            SaveSteps.NextMorning(f);
            Assert.That(f.SaveProblem, Is.EqualTo("セーブできませんでした：容量"));
            Assert.That(f.Notice, Is.EqualTo(f.SaveProblem));
            Assert.That(f.PauseMessage, Does.Contain("最後にセーブできた朝"));
            Assert.That(store.Content, Is.EqualTo(first));
            store.WriteFailure = null;
            SaveSteps.NextMorning(f);
            Assert.That((f.SaveProblem, f.PauseMessage, f.Day), Is.EqualTo(("", "", 3)));
            Assert.That(f.Notice.StartsWith("セーブできません", StringComparison.Ordinal), Is.False);
            Assert.That(SummerSaveCodec.TryDecode(AppLab.Book, store.Content, out var saved, out _, out _), Is.True);
            Assert.That(saved!.Hash(), Is.EqualTo(f.SummerHash));
        }

        [Test]
        public void NeverSavedSummer_SaysWhatIsLost()
        {
            var store = new ProbeStore { WriteFailure = "容量" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            Assert.That(f.PauseMessage, Does.Contain("一度もセーブできていません"));
        }

        /// <summary>無かったはずのセーブが遊んでいる間に現れたら、朝の自動セーブは書かずに知らせ、遊び続けられる。</summary>
        [Test]
        public void SaveThatAppearsDuringPlay_IsNotOverwritten_AndTheRunGoesOn()
        {
            var store = new ProbeStore { WriteFailure = "容量" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            store.WriteFailure = null;
            store.Content = _old;
            SaveSteps.NextMorning(f);
            Assert.That(store.Content, Is.EqualTo(_old));
            Assert.That(f.SaveProblem, Does.StartWith("セーブを保留しています"));
            Assert.That((f.Day, f.Summer!.Seed), Is.EqualTo((2, 1)), "見つけたセーブで巻き戻さない");
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((_old, 0)), "ED でも消さない");
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((SaveSteps.CanContinue(f), f.MenuCursor), Is.EqualTo((true, SummerFlow.TitleContinue)));
        }

        // ---- ED の後の削除と所有権 ----

        [Test]
        public void SummerThatNeverSaved_LeavesTheOlderSaveAlone()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            store.WriteFailure = "容量";
            SaveSteps.New(f);
            store.Content = _old;
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((_old, 0)));
        }

        /// <summary>後の自動セーブに失敗しても、前に書けたセーブを消す権限は失わない。</summary>
        [Test]
        public void LaterFailures_KeepTheRightToDeleteTheLastSave([Values(true, false)] bool continued)
        {
            var store = new ProbeStore(continued ? _old : null);
            var f = SaveSteps.Open(store);
            if (continued) { SaveSteps.Continue(f); }
            else { SaveSteps.New(f); }
            store.WriteFailure = "容量";
            SaveSteps.Finish(f);
            Assert.That(store.Content, Is.Null);
            Assert.That(f.Notice, Is.Empty);
        }

        [Test]
        public void SaveReplacedBeforeTheEnd_IsNotDeleted([Values(true, false)] bool broken)
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.ToLastText(f);
            var foreign = broken ? SaveSteps.Broken : _old;
            store.Content = foreign;
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((foreign, 0)));
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(SaveSteps.CanContinue(f), Is.EqualTo(!broken));
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(store.Content, Is.EqualTo(foreign), "確かめるまで残す");
        }

        [Test]
        public void EndingIsReadToTheLastLine_BeforeAnythingIsDeleted()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.ToLastText(f);
            Assert.That((f.Screen, store.DeleteCalls), Is.EqualTo((FlowScreen.Playing, 0)));
            var again = SaveSteps.Open(store);
            SaveSteps.Continue(again);
            Assert.That(again.Day, Is.EqualTo(AppLab.Book.Days));
        }

        /// <summary>消せなかった夏休みは「つづきから」に出さず、タイトルへ戻る・操作説明から戻るたびに消し直す。</summary>
        [Test]
        public void FinishedSummer_IsNeverOffered_UntilItIsDeleted([Values("失敗", "例外", "消えたのに失敗", "消えたのに例外", "読めない")] string how)
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.ToLastText(f);
            store.DeleteLands = how.StartsWith("消えたのに", StringComparison.Ordinal);
            var throws = how.EndsWith("例外", StringComparison.Ordinal);
            if (throws) { store.DeleteThrows = true; }
            else if (how == "読めない") { store.ReadFailure = "ロック"; }
            else { store.DeleteFailure = "使用中"; }
            if (throws) { SaveSteps.Throws(store, () => AppLab.Tap(f, InputButton.Confirm)); }
            else
            {
                AppLab.Tap(f, InputButton.Confirm);
                Assert.That(f.Notice, Does.StartWith("セーブを消せませんでした"));
            }

            Assert.That((f.Screen, f.EndingIndex >= 0), Is.EqualTo((FlowScreen.Result, true)), "結果の画面へは必ず移る");
            if (throws && !store.DeleteLands) { SaveSteps.Throws(store, () => AppLab.Tap(f, InputButton.Confirm)); }
            else { AppLab.Tap(f, InputButton.Confirm); }
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(SaveSteps.CanContinue(f), Is.False);
            var left = !store.DeleteLands;
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Detail.StartsWith("終わった夏休み", StringComparison.Ordinal), Is.EqualTo(left));

            store.DeleteThrows = false;
            store.DeleteFailure = store.ReadFailure = null;
            SaveSteps.HowToAndBack(f);
            Assert.That(store.Content, Is.Null);
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Detail, Is.EqualTo("セーブがありません"));
            SaveSteps.New(f);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.Playing, SaveSteps.Morning(1, f.Summer!.Seed))));
        }

        [Test]
        public void SaveThatReplacesTheLeftover_IsKept()
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            store.DeleteFailure = null;
            store.Content = _old;
            var deletes = store.DeleteCalls;
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((store.Content, store.DeleteCalls, SaveSteps.CanContinue(f)), Is.EqualTo((_old, deletes, true)));
            Assert.That(f.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue));
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        /// <summary>消し残しがあっても次の夏休みは確かめずに始まり、書けたら消し残しは忘れる。次の夏休みのセーブを古い要求で消さない。</summary>
        [Test]
        public void NextSummer_ReplacesTheLeftover_AndForgetsTheOldRequest()
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            AppLab.Tap(f, InputButton.Confirm);
            SaveSteps.New(f);
            Assert.That((f.Screen, f.Day), Is.EqualTo((FlowScreen.Playing, 1)));
            store.DeleteFailure = null;
            SaveSteps.NextMorning(f);
            var deletes = store.DeleteCalls;
            var text = store.Content;
            SaveSteps.Leave(f);
            Assert.That((store.Content, store.DeleteCalls, SaveSteps.CanContinue(f)), Is.EqualTo((text, deletes, true)));
        }

        /// <summary>
        /// 次の夏休みが保存できたら（自動でも、確かめた上書きでも）、前の削除要求は終わる。
        /// その後に読めなくなっても、新しいセーブを「終わった夏休み」と扱わず、「つづきから」で再開できる。
        /// </summary>
        [Test]
        public void SavedNextSummer_IsNeverCalledFinished([Values(true, false)] bool confirmed)
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            if (confirmed) { store.ReadFailure = "ロック"; }
            AppLab.Tap(f, InputButton.Confirm);
            store.ReadFailure = null;
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(confirmed ? FlowScreen.OverwriteConfirm : FlowScreen.Playing));
            if (confirmed) { AppLab.ClickNow(f, SaveSteps.Yes); }
            var text = store.Content;
            Assert.That(text, Is.EqualTo(SaveSteps.Morning(1, f.Summer!.Seed)));
            store.DeleteFailure = null;
            store.ReadFailure = "ロック";
            SaveSteps.Leave(f);
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Detail, Does.StartWith("セーブを読めませんでした"));
            store.ReadFailure = null;
            SaveSteps.HowToAndBack(f);
            Assert.That((store.Content, SaveSteps.CanContinue(f)), Is.EqualTo((text, true)));
        }

        /// <summary>読めない間に「見つかった別のセーブ」に見えるようになった消し残しは、「つづきから」を勧めず、消し残しとして片付ける。</summary>
        [Test]
        public void LeftoverThatWasUnreadableForAWhile_IsStillALeftover()
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            var finished = store.Content;
            store.ReadFailure = "ロック";
            AppLab.Tap(f, InputButton.Confirm);
            store.ReadFailure = null;
            SaveSteps.HowToAndBack(f);
            Assert.That((SaveSteps.CanContinue(f), f.MenuCursor, store.Content), Is.EqualTo((false, SummerFlow.TitleNew, finished)));
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(f.OverwriteMessage, Does.StartWith("終わった夏休みのセーブが残っています"));
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.Playing, SaveSteps.Morning(1, f.Summer!.Seed))));
            store.DeleteFailure = null;
            SaveSteps.Leave(f);
            Assert.That(SaveSteps.CanContinue(f), Is.True, "新しい夏休みは消さない");
        }

        [Test]
        public void MorningSave_ClearsALeftoverThatLooksLikeAnotherSave()
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            AppLab.Tap(f, InputButton.Confirm);
            store.WriteFailure = "容量";
            SaveSteps.New(f);
            Assert.That(f.SaveProblem, Is.Not.Empty);
            store.ReadFailure = "ロック";
            SaveSteps.Leave(f);
            store.ReadFailure = null;
            SaveSteps.New(f);
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title), "書けないので始めない");
            store.WriteFailure = store.DeleteFailure = null;
            SaveSteps.New(f);
            Assert.That((f.Screen, f.SaveProblem, store.Content), Is.EqualTo((FlowScreen.Playing, "", SaveSteps.Morning(1, f.Summer!.Seed))));
        }

        // ---- 確認の相手 ----

        [Test]
        public void SaveChangedWhileAsking_IsNotOverwritten([Values(true, false)] bool brokenBefore, [Values("正常", "破損", "消えた", "読めない")] string after)
        {
            var store = new ProbeStore(brokenBefore ? SaveSteps.Broken : _old);
            var f = SaveSteps.AskAbout(store);
            var content = after switch { "正常" => _other, "破損" => SaveSteps.Broken + "2", "消えた" => null, _ => store.Content };
            store.Content = content;
            if (after == "読めない") { store.ReadFailure = "ロック"; }
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, content, 0)));
            Assert.That(f.Notice, Does.StartWith("セーブを上書きできなかったので、始めていません"));
            Assert.That((SaveSteps.CanContinue(f), f.MenuCursor == SummerFlow.TitleContinue), Is.EqualTo((after == "正常", after == "正常")));
            store.ReadFailure = null;

            // 許可は持ち越さない。読めていたセーブが消えたときだけは、守るものがないので始められる。
            SaveSteps.New(f);
            Assert.That(store.WriteCalls, Is.EqualTo(after == "消えた" && !brokenBefore ? 1 : 0));
        }

        /// <summary>読めない間は、確かめても書かない。読めるようになれば「つづきから」を勧める。</summary>
        [Test]
        public void UnreadableSave_IsNeverWritten_EvenAfterTheAnswer()
        {
            var store = new ProbeStore(_old) { ReadFailure = "ロック" };
            var f = SaveSteps.Open(store);
            for (int i = 0; i < 3; i++)
            {
                SaveSteps.New(f);
                Assert.That(f.OverwriteItems[SaveSteps.Yes].Label, Is.EqualTo("もう一度読む"));
                AppLab.ClickNow(f, SaveSteps.Yes);
                Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Title, 0)));
                Assert.That(f.Notice, Does.Contain("ロック"));
            }

            SaveSteps.New(f);
            store.ReadFailure = null;
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, f.MenuCursor, store.Content), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, _old)));
            SaveSteps.WaitGuard(f);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(f.Day, Is.EqualTo(4));
        }

        [Test]
        public void UnreadableSave_ThatTurnsOutBroken_IsAskedAgainBeforeOverwriting()
        {
            var store = new ProbeStore(SaveSteps.Broken) { ReadFailure = "ロック" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            store.ReadFailure = null;
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Title, 0)));
            SaveSteps.New(f);
            Assert.That(f.OverwriteItems[SaveSteps.Yes].Label, Is.EqualTo("上書きしてはじめる"));
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Morning(1, 1)));
        }

        [Test]
        public void SaveThatAppearsOnTheTitle_IsOffered_ThenAsked([Values(true, false)] bool viaHowTo)
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            store.Content = _old;
            if (viaHowTo) { SaveSteps.HowToAndBack(f); }
            else { SaveSteps.New(f); }
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, 0)));
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(f.OverwriteMessage, Does.Contain("4 日目の朝から"));
        }

        [Test]
        public void FailedOverwrite_DoesNotUseUpTheSeed()
        {
            var store = new ProbeStore(SaveSteps.Broken) { WriteFailure = "容量" };
            var f = SaveSteps.AskAbout(store);
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.Title, SaveSteps.Broken)));
            store.WriteFailure = null;
            SaveSteps.New(f);
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(f.Summer!.Seed, Is.EqualTo(1));
        }

        /// <summary>読み込み・確認の間は、遊んだ時間が進まない。</summary>
        [Test]
        public void TitleAndQuestion_DoNotCountPlayTime()
        {
            var store = new ProbeStore(SaveSteps.Morning(4, 7, 5000));
            var f = SaveSteps.AskAbout(store);
            f.UpdateFrame(3);
            AppLab.Tap(f, InputButton.Cancel);
            f.UpdateFrame(3);
            SaveSteps.Continue(f);
            Assert.That(f.PlaySeconds, Is.EqualTo(5));
        }

        // ---- 例外 ----

        /// <summary>
        /// 1 つの通し（始める → 2 日目 → タイトル → つづきから → ED → タイトル → 始める）で、何回目の読む・書く・消すが例外を投げても、
        /// 例外は伝わり、画面と項目は有効で、原因がなくなれば最後まで進め、別のセーブに触れない。
        /// </summary>
        [Test]
        public void AnyStoreCallMayThrow_AndTheGameCanStillBeFinished([Values("読む", "書く", "消す")] string what)
        {
            for (int n = 1; n < 60; n++)
            {
                var store = new ProbeStore();
                var f = SaveSteps.Open(store);
                if (what == "読む") { store.ThrowAtRead = n; }
                else if (what == "書く") { store.ThrowAtWrite = n; }
                else { store.ThrowAtDelete = n; }
                var thrown = 0;
                void Do(Action act)
                {
                    try { act(); }
                    catch (Exception e) when (ReferenceEquals(e, store.LastInjected)) { thrown++; }
                    Assert.That(f.TitleItems.Count, Is.EqualTo(4));
                    Assert.That(f.InSummer, Is.EqualTo(f.Summer != null && f.Screen != FlowScreen.Result), $"{what} {n}: {f.Screen}");
                    if (f.Screen == FlowScreen.OverwriteConfirm) { Assert.That(f.OverwriteMessage, Is.Not.Empty); }
                }

                void Start()
                {
                    for (int i = 0; i < 6 && !f.InSummer; i++)
                    {
                        if (f.Screen == FlowScreen.OverwriteConfirm) { Do(() => AppLab.ClickNow(f, SaveSteps.Yes)); }
                        else if (f.Screen == FlowScreen.Result) { Do(() => AppLab.Tap(f, InputButton.Confirm)); }
                        else if (SaveSteps.CanContinue(f)) { Do(() => SaveSteps.Continue(f)); }
                        else { Do(() => SaveSteps.New(f)); }
                    }

                    Assert.That(f.InSummer, Is.True, $"{what} {n}");
                }

                void Play(Func<bool> done)
                {
                    var pilot = new Autopilot(AppLab.Book, PilotPolicy.Drift, 1);
                    for (int i = 0; i < 3000 && !done(); i++)
                    {
                        Do(() =>
                        {
                            pilot.Drive(f);
                            f.StepTicks(1);
                        });
                    }

                    Assert.That(done(), Is.True, $"{what} {n}");
                }

                Start();
                Play(() => f.Day >= 2 && f.View == PlayView.Morning);
                Do(() => SaveSteps.Leave(f));
                Start();
                Play(() => f.Screen == FlowScreen.Result);
                Do(() => AppLab.Tap(f, InputButton.Confirm));
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(SaveSteps.CanContinue(f), Is.False, $"{what} {n}: 終わった夏休みを出さない");
                Start();
                Assert.That(f.Day, Is.EqualTo(1));
                if (thrown == 0)
                {
                    Assert.That(n, Is.GreaterThan(1), "例外の場面を通っている");
                    return;
                }

                Assert.That(thrown, Is.EqualTo(1), $"{what} {n}");
            }

            Assert.Fail("例外の起きない回まで届かない");
        }

        /// <summary>確認の答えの途中で例外が起きても、許可を使い切ってタイトルへ戻り、次も確かめる。</summary>
        [Test]
        public void ExceptionAfterTheAnswer_ReturnsToTheTitle_AndAsksAgain([Values(true, false)] bool reading)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AskAbout(store);
            if (reading) { store.ThrowAtRead = 1; }
            else { store.ThrowAtWrite = 1; }
            SaveSteps.Throws(store, () => AppLab.ClickNow(f, SaveSteps.Yes));
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.Title, SaveSteps.Broken)));
            SaveSteps.New(f);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Broken)));
        }

        /// <summary>自動セーブの例外でも「保存できた」と見せず、同じフレームの残りの入力は捨て、時計は進める。</summary>
        [Test]
        public void ExceptionWhileSaving_IsShownAsUnsaved_AndDropsTheRestOfTheFrame()
        {
            var store = new ProbeStore { WriteThrows = true };
            var f = SaveSteps.Open(store);
            f.Click(SummerFlow.TitleNew);
            f.Press(InputButton.Detail);
            SaveSteps.Throws(store, () => f.UpdateFrame(0.5));
            Assert.That((f.Screen, f.Day, f.DetailOpen), Is.EqualTo((FlowScreen.Playing, 1, false)));
            Assert.That(f.SaveProblem, Is.Not.Empty);
            Assert.That(f.Notice, Is.EqualTo(f.SaveProblem));
            Assert.That(f.PlaySeconds, Is.EqualTo(0.5));
            f.FlushIntents();
            Assert.That(f.DetailOpen, Is.False);
        }

        /// <summary>途中の朝の自動セーブが例外を投げたら、同じフレームに受け取っていた決定で、その朝の行動を選ばない。</summary>
        [Test]
        public void ExceptionInTheMorning_DoesNotChooseTheAction()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            store.WriteThrows = true;
            for (int i = 0; i < 40; i++) { f.Press(InputButton.Confirm); }
            SaveSteps.Throws(store, f.FlushIntents);
            Assert.That(f.Day, Is.EqualTo(2));
            var commands = f.Commands;
            f.FlushIntents();
            Assert.That((f.View, f.Commands), Is.EqualTo((PlayView.Morning, commands)));
        }

        // ---- 長い理由 ----

        [Test]
        public void LongReasons_AreShortenedToOneLine()
        {
            var store = new ProbeStore(_old) { ReadFailure = "始め\n" + new string('あ', 900) + "終わり" };
            var f = SaveSteps.Open(store);
            var detail = f.TitleItems[SummerFlow.TitleContinue].Detail;
            Assert.That(detail.Length, Is.LessThan(160));
            Assert.That(detail, Does.EndWith("終わり"));
            Assert.That(detail.IndexOf('\n'), Is.EqualTo(-1));
            SaveSteps.New(f);
            Assert.That(f.OverwriteMessage.Length, Is.LessThan(200));
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(f.Notice.Length, Is.LessThan(200));
        }
    }
}
