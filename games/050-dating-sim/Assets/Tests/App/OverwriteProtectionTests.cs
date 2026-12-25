using System;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>「はじめから」の保護：読めないセーブは、読み直して、まだ読めなければ確かめてから上書きする。</summary>
    public sealed class OverwriteProtectionTests
    {
        private const int Cancel = 0;
        private const int Overwrite = 1;

        /// <summary>何日か進めたセーブ。</summary>
        private static string Saved()
        {
            var store = new MemorySaveStore();
            var f = AppLab.Flow(store, 5);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            var pilot = new Autopilot(AppLab.Book, PilotPolicy.Drift, 5);
            for (int i = 0; i < 2000 && !(f.Day == 4 && f.View == PlayView.Morning); i++)
            {
                pilot.Drive(f);
                f.StepTicks(1);
            }

            Assert.That(f.Day, Is.EqualTo(4));
            return store.Content!;
        }

        /// <summary>版だけを違えた、復号できないセーブ。</summary>
        private static string Broken()
        {
            var text = Saved().Replace("version=2", "version=9", StringComparison.Ordinal);
            Assert.That(SummerSaveCodec.TryDecode(AppLab.Book, text, out _, out _, out _), Is.False);
            return text;
        }

        private static int DayOf(string? content)
        {
            Assert.That(SummerSaveCodec.TryDecode(AppLab.Book, content, out var s, out _, out var error), Is.True, error?.ToString());
            return s!.Day;
        }

        [Test]
        public void LockReleasedBeforeStarting_OffersTheOldSave()
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Flow(store);
            store.ReadFailure = null;
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(before), "読めるようになったセーブを上書きしない");
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True);
            SaveSteps.WaitGuard(f);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(f.Day, Is.EqualTo(4), "決定をもう一度押すと「つづきから」になる");
        }

        [Test]
        public void DoubleClickOnNew_AfterTheSaveRecovers_AsksFirst()
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Flow(store);
            store.ReadFailure = null;
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            AppLab.ClickNow(f, Overwrite);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(DayOf(store.Content), Is.EqualTo(1));
        }

        [Test]
        public void StillUnreadable_AsksFirst_AndCancelKeepsTheFile()
        {
            var before = Saved();
            foreach (var byKey in new[] { true, false })
            {
                var store = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
                var f = AppLab.Flow(store);
                AppLab.ClickNow(f, SummerFlow.TitleNew);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                Assert.That(f.OverwriteMessage.Contains("ロックされています", StringComparison.Ordinal), Is.True, f.OverwriteMessage);
                Assert.That(f.MenuCursor, Is.EqualTo(Cancel), "既定はやめる");
                if (byKey) { AppLab.Tap(f, InputButton.Cancel); }
                else { AppLab.ClickNow(f, Cancel); }
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(store.Content, Is.EqualTo(before));
                Assert.That(store.Writes, Is.EqualTo(0));

                // 前の確認は残らず、もう一度始めるときも確かめる。
                AppLab.ClickNow(f, SummerFlow.TitleNew);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            }
        }

        [Test]
        public void RejectedSave_IsOverwrittenOnlyAfterConfirming()
        {
            var broken = Broken();
            var store = new MemorySaveStore { Content = broken };
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(broken));
            AppLab.ClickNow(f, Overwrite);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(f.Day, Is.EqualTo(1));
            Assert.That(DayOf(store.Content), Is.EqualTo(1));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [Test]
        public void ConfirmedWriteFailure_KeepsTheFile_AndDoesNotStart()
        {
            var broken = Broken();
            var store = new MemorySaveStore { Content = broken, WriteFailure = "容量が足りません" };
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            AppLab.ClickNow(f, Overwrite);
            Assert.That(store.Content, Is.EqualTo(broken), "上書きの前に消さない");
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.Notice.Contains("容量が足りません", StringComparison.Ordinal), Is.True, f.Notice);

            // 失敗した確認は次に使い回さない。
            store.WriteFailure = null;
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(store.Content, Is.EqualTo(broken));
        }

        [Test]
        public void SaveThatVanishesAfterAReadFailure_StillAsks()
        {
            var store = new MemorySaveStore { Content = Saved(), ReadFailure = "ロックされています" };
            var f = AppLab.Flow(store);
            store.ReadFailure = null;
            store.Content = null;
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(store.Content, Is.Null);
            AppLab.ClickNow(f, Overwrite);
            Assert.That(DayOf(store.Content), Is.EqualTo(1));

            // 確かめて作った後は、ふつうに自動セーブできる。
            AppLab.DriveToResult(f, new Autopilot(AppLab.Book, PilotPolicy.Drift, 1));
            Assert.That(store.Content, Is.Null, "ED で消える");
        }

        [Test]
        public void RecoveryWhileAsking_DoesNotOverwrite()
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            store.ReadFailure = null;
            AppLab.ClickNow(f, Overwrite);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True);
        }

        /// <summary>読めない間に確認を開き、読めるようになってからタイトルへ戻った状態。</summary>
        private static SummerFlow CancelAfterRecovery(MemorySaveStore store, string how)
        {
            store.ReadFailure = "ロックされています";
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            store.ReadFailure = null;
            switch (how)
            {
                case "やめる": AppLab.Tap(f, InputButton.Confirm); break;
                case "Esc": AppLab.Tap(f, InputButton.Cancel); break;
                default: AppLab.ClickNow(f, Cancel); break;
            }

            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True, "続きからを選べる");
            return f;
        }

        [Test]
        public void RecoveryWhileAsking_ThenCancel_StillAsksBeforeOverwriting([Values("やめる", "Esc", "クリック")] string how)
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before };
            var f = CancelAfterRecovery(store, how);

            // 続けて何度「はじめから」を選んでも、確かめるまで書かない。
            for (int i = 0; i < 3; i++)
            {
                AppLab.ClickNow(f, SummerFlow.TitleNew);
                Assert.That(store.Content, Is.EqualTo(before), "復旧したセーブを確かめずに上書きしない");
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                AppLab.Tap(f, InputButton.Cancel);
            }

            Assert.That(store.Writes, Is.EqualTo(0));

            // 明示して選べば始められる。
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            AppLab.ClickNow(f, Overwrite);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(DayOf(store.Content), Is.EqualTo(1));
        }

        [Test]
        public void RecoveryWhileAsking_ThenCancel_ConfirmContinuesTheOldSave([Values("やめる", "Esc", "クリック")] string how)
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before };
            var f = CancelAfterRecovery(store, how);
            Assert.That(f.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue), "次の決定は「つづきから」");
            Assert.That(f.Notice.Contains("読めるようになりました", StringComparison.Ordinal), Is.True, f.Notice);
            SaveSteps.WaitGuard(f);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(f.Day, Is.EqualTo(4));

            // 続きから始めたら「見つけたセーブ」の保護は終わり。タイトルへ戻った後の「はじめから」は、ふつうのセーブと同じく確かめる。
            AppLab.Tap(f, InputButton.Cancel);
            AppLab.ClickNow(f, SummerFlow.PauseTitle);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue));
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.OverwriteConfirm, before)));
            Assert.That(f.OverwriteMessage, Does.StartWith("今のセーブ（4 日目の朝から）"));
        }

        [Test]
        public void RecoveryWhenAFailedOverwriteReturnsToTheTitle_StillAsks()
        {
            var before = Saved();
            var store = new FlakyStore(Broken()) { RecoverOnWrite = before };
            var f = new SummerFlow(AppLab.Book, store, 1, AppLab.Instant);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            AppLab.ClickNow(f, Overwrite);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True);
            Assert.That(f.Notice.Contains("使用中", StringComparison.Ordinal), Is.True, "失敗した理由は残す：" + f.Notice);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        [Test]
        public void RecoveryWhenReturningFromHowTo_StillAsks()
        {
            var before = Saved();
            var store = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleHowTo);
            store.ReadFailure = null;
            AppLab.Tap(f, InputButton.Cancel);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        [Test]
        public void ReadFailureWhenContinuing_ThenRecovery_StillAsks()
        {
            var before = Saved();
            var store = new FlakyStore(before);
            var f = new SummerFlow(AppLab.Book, store, 1, AppLab.Instant);

            // 「つづきから」の読み込みだけが失敗し、直後のタイトルの読み直しでは読める。
            store.FailedReads = 1;
            AppLab.ClickNow(f, SummerFlow.TitleContinue);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(f.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        [Test]
        public void RecoveredSaveThatIsLaterGone_LeavesNoConfirmation()
        {
            var store = new MemorySaveStore { Content = Saved() };
            var f = CancelAfterRecovery(store, "Esc");
            store.Content = null;
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing), "読めていたセーブが無くなったら、守るものはない");
        }

        [Test]
        public void RepeatedConfirm_OrClicksFromTheTitle_NeverOverwrite()
        {
            var broken = Broken();
            var store = new MemorySaveStore { Content = broken };
            var f = AppLab.Flow(store);
            for (int i = 0; i < 9; i++) { f.Press(InputButton.Confirm); }
            f.FlushIntents();
            Assert.That(store.Content, Is.EqualTo(broken), "同じフレームの決定の連打");
            for (int i = 0; i < 9; i++) { AppLab.Tap(f, InputButton.Confirm); f.StepTicks(1); }
            Assert.That(store.Content, Is.EqualTo(broken), "決定の連打");
            if (f.Screen == FlowScreen.OverwriteConfirm) { AppLab.Tap(f, InputButton.Cancel); }

            // タイトルで押したクリックは、開いた確認の項目に当たらない。
            f.Click(SummerFlow.TitleNew);
            f.Click(Overwrite);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(store.Content, Is.EqualTo(broken));
            f.Press(InputButton.Down);
            f.OnFocusChanged(false);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(store.Content, Is.EqualTo(broken), "フォーカスを失っている間の入力");
        }

        [Test]
        public void NoSave_StartsWithoutAsking()
        {
            var store = new MemorySaveStore();
            var f = AppLab.Flow(store);
            AppLab.ClickNow(f, SummerFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(DayOf(store.Content), Is.EqualTo(1));
        }

        /// <summary>決まった回数だけ読み込みに失敗する、または書き込みの失敗と同時に読めるようになる保存領域。</summary>
        private sealed class FlakyStore : ISaveStore
        {
            public FlakyStore(string content) => Content = content;

            public string? Content { get; private set; }

            public int FailedReads { get; set; }

            /// <summary>次の書き込みは失敗し、同時に中身がこれに替わる。</summary>
            public string? RecoverOnWrite { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                content = Content ?? "";
                failure = "";
                if (FailedReads > 0)
                {
                    FailedReads--;
                    content = "";
                    failure = "ロックされています";
                    return SaveReadStatus.Failed;
                }

                return Content == null ? SaveReadStatus.Missing : SaveReadStatus.Loaded;
            }

            public bool TryWrite(string content, out string failure)
            {
                failure = "";
                if (RecoverOnWrite != null)
                {
                    Content = RecoverOnWrite;
                    RecoverOnWrite = null;
                    failure = "使用中です";
                    return false;
                }

                Content = content;
                return true;
            }

            public bool TryDelete(out string failure)
            {
                Content = null;
                failure = "";
                return true;
            }
        }
    }
}
