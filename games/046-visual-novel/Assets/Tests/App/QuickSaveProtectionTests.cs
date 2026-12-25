using System;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>クイックセーブの保護（F06）：今の進行のものと分かっていないセーブを、確かめずに上書きしない。</summary>
    public sealed class QuickSaveProtectionTests
    {
        private static string A => SaveSteps.QuickAt(0);

        private static string B => SaveSteps.QuickAt(1);

        // ---- ふだんの保存は確かめない ----

        [Test]
        public void OrdinarySavesNeverAsk()
        {
            foreach (var start in new[] { null, A })
            {
                var quick = new ProbeStore(start);
                var f = SaveSteps.Started(quick);
                for (int i = 0; i < 3; i++)
                {
                    AppLab.Next(f);
                    SaveSteps.Key(f, InputButton.QuickSave);
                    Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
                    Assert.That(f.Notice, Is.EqualTo("クイックセーブしました"));
                    Assert.That(quick.Content, Is.EqualTo(SaveSteps.Story(f)));
                }

                Assert.That((quick.WriteCalls, quick.DeleteCalls, f.Cues.Save), Is.EqualTo((3, 0, 3)));
            }
        }

        // ---- 読めないセーブ ----

        [Test]
        public void LockedSaveIsKept_EvenAfterTheLockIsReleased([Values(true, false)] bool lockedFromTheStart)
        {
            var a = A;
            var quick = new ProbeStore(a) { ReadFailure = lockedFromTheStart ? SaveSteps.Locked : null };
            var f = SaveSteps.Started(quick);
            quick.ReadFailure = SaveSteps.Locked;
            SaveSteps.Key(f, InputButton.QuickSave);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading), "後で読めるかもしれないので、確かめても上書きさせない");
            Assert.That(f.Notice, Does.StartWith("クイックセーブできませんでした").And.Contain(SaveSteps.Locked));
            Assert.That(quick.WriteCalls, Is.Zero);

            quick.ReadFailure = null;
            SaveSteps.AskOverwrite(f);
            SaveSteps.Key(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
            Assert.That((quick.Content, quick.WriteCalls, f.Cues.Save), Is.EqualTo((a, 0, 0)));

            SaveSteps.AskOverwrite(f);
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            Assert.That(quick.Content, Is.EqualTo(SaveSteps.Story(f)));
            SaveSteps.Key(f, InputButton.QuickSave);
            Assert.That((f.Screen, quick.WriteCalls), Is.EqualTo((FlowScreen.Reading, 2)), "自分で書いた後は確かめない");
        }

        [TestCase("壊れている")]
        [TestCase("消えた")]
        [TestCase("後から現れた")]
        public void UnknownSaveIsOverwrittenOnlyAfterConfirming(string how)
        {
            var quick = new ProbeStore(how == "壊れている" ? SaveSteps.Broken : how == "消えた" ? A : null)
            {
                ReadFailure = how == "消えた" ? SaveSteps.Locked : null,
            };
            var f = SaveSteps.Started(quick);
            quick.ReadFailure = null;
            if (how == "消えた") { quick.Content = null; }
            if (how == "後から現れた") { quick.Content = A; }
            var before = quick.Content;
            SaveSteps.AskOverwrite(f);
            Assert.That(f.OverwriteMessage, Is.Not.Empty);
            SaveSteps.Key(f, InputButton.Cancel);
            Assert.That((f.Screen, quick.Content, quick.WriteCalls), Is.EqualTo((FlowScreen.Reading, before, 0)));

            // やめても保護は続く
            SaveSteps.AskOverwrite(f);
            SaveSteps.Key(f, InputButton.Down);
            SaveSteps.Now(f, InputButton.Confirm);
            Assert.That((f.Screen, quick.Content, quick.WriteCalls), Is.EqualTo((FlowScreen.Reading, SaveSteps.Story(f), 1)));
        }

        [TestCase("正常に戻る")]
        [TestCase("別に壊れる")]
        [TestCase("消える")]
        [TestCase("読めなくなる")]
        public void OldConfirmationDoesNotOverwriteAChangedSave(string change)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            var story = SaveSteps.Story(f);
            SaveSteps.AskOverwrite(f);
            quick.Content = change switch { "正常に戻る" => A, "別に壊れる" => SaveSteps.Broken2, "消える" => null, _ => quick.Content };
            quick.ReadFailure = change == "読めなくなる" ? SaveSteps.Locked : null;
            var now = quick.Content;
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            Assert.That((f.Screen, quick.Content, quick.WriteCalls, f.Cues.Save), Is.EqualTo((FlowScreen.Reading, now, 0, 0)));
            Assert.That(f.Notice, Does.StartWith("クイックセーブできませんでした"));
            Assert.That(SaveSteps.Story(f), Is.EqualTo(story));

            quick.ReadFailure = null;
            SaveSteps.AskOverwrite(f);
            Assert.That(quick.WriteCalls, Is.Zero, "改めて確かめる");
        }

        [Test]
        public void ConfirmationIsGoodForOneWriteOnly([Values(true, false)] bool throws)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            var story = SaveSteps.Story(f);
            SaveSteps.AskOverwrite(f);
            if (throws)
            {
                quick.ThrowAtWrite = 1;
                Assert.That(Assert.Throws<NotSupportedException>(() => SaveSteps.Click(f, NovelFlow.OverwriteYes)), Is.SameAs(quick.LastInjected));
            }
            else
            {
                quick.WriteFailure = "容量が足りません";
                SaveSteps.Click(f, NovelFlow.OverwriteYes);
                Assert.That(f.Notice, Is.EqualTo("クイックセーブできませんでした：容量が足りません"));
                quick.WriteFailure = null;
            }

            Assert.That((f.Screen, quick.Content, quick.WriteCalls, f.Cues.Save), Is.EqualTo((FlowScreen.Reading, SaveSteps.Broken, 1, 0)));
            Assert.That(SaveSteps.Story(f), Is.EqualTo(story));
            SaveSteps.AskOverwrite(f);
            Assert.That(quick.WriteCalls, Is.EqualTo(1));
        }

        // ---- 読み込み ----

        [Test]
        public void LoadAlwaysReadsTheFileAgain()
        {
            var quick = new ProbeStore(A);
            var f = SaveSteps.NewFlow(quick);
            var b = B;
            quick.Content = b;
            SaveSteps.Click(f, NovelFlow.TitleContinue);
            Assert.That(SaveSteps.Story(f), Is.EqualTo(b), "タイトルで読んだ古い中身を使わない");
            var a = A;
            quick.Content = a;
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That(SaveSteps.Story(f), Is.EqualTo(a));
        }

        [Test]
        public void ContinueRereadsAndTheTitleShowsWhatItFound()
        {
            var quick = new ProbeStore(A) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(quick);
            quick.ReadFailure = null;
            SaveSteps.Click(f, NovelFlow.TitleContinue);
            Assert.That((f.Screen, SaveSteps.Story(f)), Is.EqualTo((FlowScreen.Reading, A)), "起動時だけ読めなかったセーブ");

            SaveSteps.ToTitle(f);
            quick.ReadFailure = SaveSteps.Locked;
            SaveSteps.Key(f, InputButton.QuickLoad);
            var item = f.TitleItems[NovelFlow.TitleContinue];
            Assert.That((f.Screen, item.Enabled), Is.EqualTo((FlowScreen.Title, false)));
            Assert.That(item.Detail, Does.Contain(SaveSteps.Locked));
        }

        /// <summary>ロードの間に 2 回読み、2 回目で変わっても、タイトルには最後に読んだ結果を出す。余分には読まない。</summary>
        [TestCase("ロック")]
        [TestCase("消失")]
        [TestCase("破損")]
        [TestCase("例外")]
        public void TitleShowsTheLastReadWhenTheSaveChangesWhileLoading(string second)
        {
            var scripted = new ScriptedReadStore(new MemorySaveStore());
            scripted.Script(ScriptedRead.Failed(SaveSteps.Locked));
            var quick = new ProbeStore(scripted);
            var f = SaveSteps.NewFlow(quick);
            var good = ScriptedRead.Loaded(A);
            switch (second)
            {
                case "ロック": scripted.Script(good, ScriptedRead.Failed("また" + SaveSteps.Locked)); break;
                case "消失": scripted.Script(good, ScriptedRead.Missing); break;
                case "破損": scripted.Script(good, ScriptedRead.Loaded(SaveSteps.Broken)); break;
                default: scripted.Script(good); break;
            }

            var reads = quick.ReadCalls;
            if (second == "例外") { Assert.Throws<InvalidOperationException>(() => SaveSteps.Key(f, InputButton.QuickLoad)); }
            else { SaveSteps.Key(f, InputButton.QuickLoad); }
            var item = f.TitleItems[NovelFlow.TitleContinue];
            Assert.That((f.Screen, f.StoryHash, item.Enabled), Is.EqualTo((FlowScreen.Title, 0u, false)));
            Assert.That((quick.ReadCalls - reads, scripted.Remaining, quick.WriteCalls), Is.EqualTo((2, 0, 0)));
            if (second == "例外") { Assert.That(item.Detail, Does.Not.Contain(SaveSteps.Locked), "起動時の理由のまま"); }
            else { Assert.That(f.Notice, Is.EqualTo(item.Detail)); }
            if (second == "ロック") { Assert.That(item.Detail, Does.Contain("また" + SaveSteps.Locked)); }
        }

        [Test]
        public void LoadedSaveBelongsToTheStory()
        {
            var quick = new ProbeStore(A) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.Started(quick);
            quick.ReadFailure = null;
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That(f.Notice, Is.EqualTo("クイックロードしました"));
            AppLab.Next(f);
            SaveSteps.Key(f, InputButton.QuickSave);
            Assert.That((f.Screen, quick.Content), Is.EqualTo((FlowScreen.Reading, SaveSteps.Story(f))), "引き継いだセーブは確かめずに上書きする");
        }

        [Test]
        public void SavingAfterALoadDoesNotTouchTheRunnerInUse()
        {
            var quick = new ProbeStore(A);
            var f = SaveSteps.NewFlow(quick);
            SaveSteps.Click(f, NovelFlow.TitleContinue);
            var saved = quick.Content;
            for (int i = 0; i < 3; i++) { AppLab.Next(f); }
            Assert.That(quick.Content, Is.EqualTo(saved));
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That(SaveSteps.Story(f), Is.EqualTo(saved), "進めた実行器ではなく、ファイルの場面に戻る");
        }

        [TestCase("無い")]
        [TestCase("読めない")]
        [TestCase("壊れている")]
        [TestCase("例外")]
        public void FailedLoadChangesNothingInTheStory(string how)
        {
            var quick = new ProbeStore();
            var f = SaveSteps.Started(quick);
            AppLab.ToChoice(f);
            SaveSteps.Key(f, InputButton.Down);
            SaveSteps.Key(f, InputButton.SkipToggle);
            var before = (SaveSteps.Story(f), f.ChoiceCursor, f.SkipToggled, f.WindowHidden, f.Screen, f.Version, f.ReadCount, f.EndingsReached, f.Cues.Load);
            if (how == "読めない") { quick.ReadFailure = SaveSteps.Locked; }
            if (how == "壊れている") { quick.Content = SaveSteps.Broken; }
            if (how == "例外")
            {
                quick.ThrowAtRead = 1;
                Assert.Throws<NotSupportedException>(() => SaveSteps.Now(f, InputButton.QuickLoad));
            }
            else
            {
                SaveSteps.Now(f, InputButton.QuickLoad);
                Assert.That(f.Notice, Does.StartWith("クイックセーブ"));
            }

            Assert.That((SaveSteps.Story(f), f.ChoiceCursor, f.SkipToggled, f.WindowHidden, f.Screen, f.Version, f.ReadCount, f.EndingsReached, f.Cues.Load), Is.EqualTo(before));
            Assert.That(quick.WriteCalls + quick.DeleteCalls, Is.Zero);
        }

        [Test]
        public void SuccessfulLoadRestartsOnlyTheDisplay()
        {
            var quick = new ProbeStore(A);
            var f = SaveSteps.Started(quick);
            SaveSteps.Key(f, InputButton.SkipToggle);
            var read = f.ReadCount;
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That((SaveSteps.Story(f), f.SkipToggled, f.WindowHidden, f.ChoiceCursor, f.VisibleChars, f.ReadCount), Is.EqualTo((A, false, false, 0, 1, read)));
            Assert.That((f.Cues.Load, f.Cues.Save, quick.WriteCalls), Is.EqualTo((1, 0, 0)));
        }

        // ---- 確認の間と、閉じた後の入力 ----

        [TestCase("文字送り")]
        [TestCase("選択肢")]
        [TestCase("切り替えのスキップ")]
        [TestCase("押し続けのスキップ")]
        public void StoryWaitsWhileConfirming_AndGoesOnAfterCancelling(string how)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick, new ProbeStore(how.EndsWith("スキップ", StringComparison.Ordinal) ? SaveSteps.ReadAfter("truth") : null));
            if (how == "選択肢")
            {
                AppLab.ToChoice(f);
                SaveSteps.Now(f, InputButton.Down);
            }
            else
            {
                AppLab.Next(f);
            }

            if (how == "切り替えのスキップ") { SaveSteps.Now(f, InputButton.SkipToggle); }
            if (how == "押し続けのスキップ") { f.Press(InputButton.SkipHold, 1); }
            SaveSteps.Now(f, InputButton.QuickSave);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
            var before = (SaveSteps.Story(f), f.ChoiceCursor, f.VisibleChars, f.ReadCount, f.SkipToggled);
            f.StepTicks(600);
            foreach (var b in new[] { InputButton.QuickSave, InputButton.QuickLoad, InputButton.SkipToggle, InputButton.HideWindow }) { SaveSteps.Now(f, b); }
            f.Click(-1);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
            Assert.That((SaveSteps.Story(f), f.ChoiceCursor, f.VisibleChars, f.ReadCount, f.SkipToggled), Is.EqualTo(before));

            SaveSteps.Now(f, InputButton.Cancel);
            Assert.That((SaveSteps.Story(f), f.ChoiceCursor, f.SkipToggled), Is.EqualTo((before.Item1, before.ChoiceCursor, before.SkipToggled)));
            f.StepTicks(8);
            switch (how)
            {
                case "文字送り":
                    Assert.That(SaveSteps.Story(f), Is.EqualTo(before.Item1));
                    Assert.That(f.VisibleChars, Is.GreaterThan(before.VisibleChars), "続きから送る");
                    break;
                case "選択肢":
                    Assert.That((f.IsChoice, f.ChoiceCursor), Is.EqualTo((true, 1)));
                    break;
                default:
                    Assert.That(SaveSteps.Story(f), Is.Not.EqualTo(before.Item1), "スキップが続く");
                    break;
            }

            Assert.That((quick.Content, quick.WriteCalls), Is.EqualTo((SaveSteps.Broken, 0)));
        }

        [Test]
        public void SkipKeyReleasedWhileConfirmingStopsTheSkip()
        {
            var f = SaveSteps.Started(new ProbeStore(SaveSteps.Broken), new ProbeStore(SaveSteps.ReadAfter("truth")));
            f.Press(InputButton.SkipHold, 1);
            SaveSteps.Now(f, InputButton.QuickSave);
            f.Release(InputButton.SkipHold, 1);
            SaveSteps.Now(f, InputButton.Cancel);
            var story = SaveSteps.Story(f);
            f.StepTicks(60);
            Assert.That((SaveSteps.Story(f), f.SkipActive), Is.EqualTo((story, false)));
        }

        /// <summary>確認を閉じるとスキップは再開するので、直後でも止められる。止める連打で、止めたスキップを始め直さない。</summary>
        [Test]
        public void SkipCanBeStoppedRightAfterClosing([Values(1, 2, 5)] int presses, [Values(true, false)] bool overwrite)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = Skipping(quick);
            SaveSteps.Now(f, InputButton.QuickSave);
            if (overwrite) { SaveSteps.Click(f, NovelFlow.OverwriteYes); }
            else { SaveSteps.Now(f, InputButton.Cancel); }
            f.StepTicks(2);
            Assert.That((f.Screen, f.SkipActive), Is.EqualTo((FlowScreen.Reading, true)));
            var story = SaveSteps.Story(f);
            for (int i = 0; i < presses; i++)
            {
                SaveSteps.Now(f, InputButton.SkipToggle);
                Assert.That(f.SkipActive, Is.False, $"{i + 1} 回目");
                f.StepTicks(1);
            }

            f.StepTicks(120);
            Assert.That((SaveSteps.Story(f), f.SkipToggled), Is.EqualTo((story, false)));
            Assert.That(quick.WriteCalls, Is.EqualTo(overwrite ? 1 : 0));
        }

        /// <summary>スキップを止める操作は、ほかのキーを止める時間を延ばさず、縮めもしない。</summary>
        [Test]
        public void StoppingTheSkipLeavesTheGuardAsItWas()
        {
            var f = Skipping(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Now(f, InputButton.QuickSave);
            SaveSteps.Now(f, InputButton.Cancel);
            f.StepTicks(NovelFlow.GuardTicks - 1);
            SaveSteps.Now(f, InputButton.SkipToggle);
            SaveSteps.Now(f, InputButton.SkipToggle);
            var story = SaveSteps.Story(f);
            f.StepTicks(1);
            SaveSteps.Now(f, InputButton.Confirm);
            SaveSteps.Now(f, InputButton.Confirm);
            Assert.That(SaveSteps.Story(f), Is.Not.EqualTo(story), "閉じてから 30 Tick で送れる");

            var g = Skipping(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Now(g, InputButton.QuickSave);
            SaveSteps.Now(g, InputButton.Cancel);
            SaveSteps.Now(g, InputButton.SkipToggle);
            story = SaveSteps.Story(g);
            SaveSteps.Now(g, InputButton.Confirm);
            SaveSteps.Now(g, InputButton.Confirm);
            Assert.That(SaveSteps.Story(g), Is.EqualTo(story), "止めた直後の連打では送らない");
        }

        /// <summary>押し続けのスキップは、確認の前から押していても確認の間に押しても、押している間だけ効く。</summary>
        [Test]
        public void HeldSkipFollowsTheKeyRightAfterClosing([Values(true, false)] bool pressedBefore)
        {
            var f = SaveSteps.Started(new ProbeStore(SaveSteps.Broken), new ProbeStore(SaveSteps.ReadAfter("truth")));
            if (pressedBefore) { f.Press(InputButton.SkipHold, 1); }
            SaveSteps.Now(f, InputButton.QuickSave);
            if (!pressedBefore) { f.Press(InputButton.SkipHold, 1); }
            SaveSteps.Now(f, InputButton.Cancel);
            f.StepTicks(2);
            Assert.That(f.SkipActive, Is.True);
            f.Release(InputButton.SkipHold, 1);
            f.FlushIntents();
            var story = SaveSteps.Story(f);
            f.StepTicks(60);
            Assert.That((SaveSteps.Story(f), f.SkipActive), Is.EqualTo((story, false)));
        }

        /// <summary>確認で使わないキーは、連打として捨てない。</summary>
        [Test]
        public void HidingTheWindowWorksRightAfterClosing()
        {
            var f = SaveSteps.Started(new ProbeStore(SaveSteps.Broken));
            SaveSteps.AskOverwrite(f);
            SaveSteps.Now(f, InputButton.Cancel);
            SaveSteps.Now(f, InputButton.HideWindow);
            Assert.That(f.WindowHidden, Is.True);
        }

        private static NovelFlow Skipping(ProbeStore quick)
        {
            var f = SaveSteps.Started(quick, new ProbeStore(SaveSteps.ReadAfter("truth")));
            SaveSteps.Now(f, InputButton.SkipToggle);
            Assert.That(f.SkipActive, Is.True);
            return f;
        }

        [Test]
        public void MashingAroundTheConfirmationNeitherOverwritesNorAdvances([Values(true, false)] bool click)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            f.StepTicks(600);
            var story = SaveSteps.Story(f);
            SaveSteps.Now(f, InputButton.QuickSave);
            for (int i = 0; i < 40; i++)
            {
                // クリックは「上書きする」の上、キーは既定の項目の決定を、押し続けるように送る
                if (click) { f.Click(NovelFlow.OverwriteYes); }
                else { f.Press(InputButton.Confirm); }
                f.StepTicks(1);
            }

            Assert.That((SaveSteps.Story(f), quick.Content, quick.WriteCalls), Is.EqualTo((story, SaveSteps.Broken, 0)));
            Assert.That(f.Screen, Is.EqualTo(click ? FlowScreen.QuickOverwriteConfirm : FlowScreen.Reading));
            if (click) { return; }
            SaveSteps.Key(f, InputButton.Confirm);
            Assert.That(SaveSteps.Story(f), Is.Not.EqualTo(story), "間を置けば送れる");
        }

        [TestCase(InputButton.Confirm)]
        [TestCase(InputButton.Cancel)]
        [TestCase(InputButton.QuickSave)]
        [TestCase(InputButton.QuickLoad)]
        [TestCase(InputButton.Click)]
        public void InputRightAfterClosingIsDropped(InputButton button)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            f.StepTicks(600);
            SaveSteps.AskOverwrite(f);
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            var after = (SaveSteps.Story(f), f.Screen, quick.WriteCalls, f.Cues.Load, f.Version);
            Assert.That(quick.WriteCalls, Is.EqualTo(1));
            f.StepTicks(NovelFlow.GuardTicks - 1);
            if (button == InputButton.Click) { f.Click(-1); }
            else { f.Tap(button); }
            f.FlushIntents();
            Assert.That((SaveSteps.Story(f), f.Screen, quick.WriteCalls, f.Cues.Load, f.Version), Is.EqualTo(after));
        }

        [Test]
        public void EverythingInOneTickNeverOverwrites()
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            f.StepTicks(600);
            var story = SaveSteps.Story(f);
            var version = f.Version;
            f.Tap(InputButton.QuickSave);
            f.Enqueue(Intent.Click(NovelFlow.OverwriteYes, version));
            f.Enqueue(Intent.Click(NovelFlow.OverwriteYes, version + 1));
            f.Tap(InputButton.Down);
            f.Tap(InputButton.Confirm);
            f.Tap(InputButton.QuickLoad);
            f.Tap(InputButton.Cancel);
            f.Tap(InputButton.Confirm);
            f.StepTicks(1);
            Assert.That((SaveSteps.Story(f), f.Screen, quick.Content, quick.WriteCalls), Is.EqualTo((story, FlowScreen.Reading, SaveSteps.Broken, 0)));
        }

        [Test]
        public void ClickFromBeforeTheConfirmationIsDropped()
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            var version = f.Version;
            SaveSteps.AskOverwrite(f);
            SaveSteps.Rest(f);
            f.Enqueue(Intent.Click(NovelFlow.OverwriteYes, version));
            f.FlushIntents();
            Assert.That((f.Screen, quick.WriteCalls), Is.EqualTo((FlowScreen.QuickOverwriteConfirm, 0)));
        }

        [Test]
        public void LosingFocusWhileConfirmingKeepsTheQuestion()
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            SaveSteps.AskOverwrite(f);
            f.Tap(InputButton.Down);
            f.OnFocusChanged(false);
            f.Tap(InputButton.Confirm);
            f.StepTicks(60);
            f.OnFocusChanged(true);
            Assert.That((f.Screen, f.MenuCursor, quick.WriteCalls), Is.EqualTo((FlowScreen.QuickOverwriteConfirm, 0, 0)));
        }

        [Test]
        public void LongReasonsAreShortened()
        {
            var quick = new ProbeStore(A) { ReadFailure = new string('長', 500) };
            var f = SaveSteps.NewFlow(quick);
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Detail.Length, Is.LessThan(NovelFlow.MaxReason + 30));
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Detail, Does.EndWith("…"));
        }
    }
}
