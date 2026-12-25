using System;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>F23：保存の途中で保存領域が例外を投げても、保存できていないことが分かる。クイックセーブと既読の記録は混ぜない。</summary>
    public sealed class SaveExceptionTests
    {
        private const string Unsaved = "クイックセーブを終えられませんでした";
        private const string ReadUnsaved = "既読の記録を保存できませんでした";
        private const string Saved = "クイックセーブしました";

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        private static void Throws(ProbeStore store, Action operation)
        {
            var error = Assert.Throws<NotSupportedException>(() => operation());
            Assert.That(error, Is.SameAs(store.LastInjected), "元の例外をそのまま伝える");
        }

        private static void Break(ProbeStore store, bool reading, bool on)
        {
            store.ReadThrows = on && reading;
            store.WriteThrows = on && !reading;
        }

        /// <summary>F5 の途中（読み直し・書き込み）の例外。前の成功の案内を残さず、音も出さず、場面も既読も変えない。</summary>
        [Test]
        public void QuickSaveException_SaysItIsNotSaved([Values] bool reading, [Values("なし", "成功", "失敗", "例外")] string before)
        {
            var quick = new ProbeStore();
            var f = SaveSteps.Started(quick);
            switch (before)
            {
                case "成功":
                    SaveSteps.Key(f, InputButton.QuickSave);
                    break;
                case "失敗":
                    quick.WriteFailure = "満杯";
                    SaveSteps.Key(f, InputButton.QuickSave);
                    Assert.That(Has(f.Notice, "満杯"), Is.True);
                    quick.WriteFailure = null;
                    break;
                case "例外":
                    Break(quick, reading, on: true);
                    Throws(quick, () => SaveSteps.Key(f, InputButton.QuickSave));
                    Break(quick, reading, on: false);
                    break;
            }

            var (story, read, content, saves) = (SaveSteps.Story(f), f.ReadCount, quick.Content, f.Cues.Save);
            Break(quick, reading, on: true);
            Throws(quick, () => SaveSteps.Key(f, InputButton.QuickSave));
            Assert.That(f.Notice.StartsWith(Unsaved, StringComparison.Ordinal), Is.True, $"「{f.Notice}」");
            Assert.That(Has(f.Notice, "満杯"), Is.False);
            Assert.That((f.Screen, SaveSteps.Story(f), f.ReadCount, quick.Content, f.Cues.Save), Is.EqualTo((FlowScreen.Reading, story, read, content, saves)));

            Break(quick, reading, on: false);
            SaveSteps.Key(f, InputButton.QuickSave);
            if (reading)
            {
                // 読み直しを終えられなかった後は、今あるセーブが自分のものか分からないので確かめる（これまでどおりの守り）
                Assert.That((f.Screen, quick.Content), Is.EqualTo((FlowScreen.QuickOverwriteConfirm, content)));
                SaveSteps.Click(f, NovelFlow.OverwriteYes);
            }

            Assert.That((f.Notice, quick.Content, f.Cues.Save), Is.EqualTo((Saved, story, saves + 1)));
        }

        /// <summary>「上書きする」の後の例外。読む画面へ戻って未保存と分かり、同意は使い切る。</summary>
        [Test]
        public void ExceptionAfterYes_SaysItIsNotSaved_AndAsksAgain([Values] bool reading)
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Started(quick);
            var story = SaveSteps.Story(f);
            SaveSteps.AskOverwrite(f);
            Assert.That(Has(f.Notice, Unsaved), Is.False, "確かめている間は、まだ試していない");
            Break(quick, reading, on: true);
            Throws(quick, () => SaveSteps.Click(f, NovelFlow.OverwriteYes));
            Assert.That(Has(f.Notice, Unsaved), Is.True, $"「{f.Notice}」");
            Assert.That((f.Screen, SaveSteps.Story(f), quick.Content, f.Cues.Save), Is.EqualTo((FlowScreen.Reading, story, SaveSteps.Broken, 0)));

            Break(quick, reading, on: false);
            SaveSteps.AskOverwrite(f);
            Assert.That(quick.SuccessfulWrites, Is.Zero, "前の同意では書かない");
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            Assert.That((f.Notice, quick.Content), Is.EqualTo((Saved, story)));
        }

        [Test]
        public void CancellingTheQuestionAfterAnException_LeavesNoStaleNotice()
        {
            var quick = new ProbeStore();
            var f = SaveSteps.Started(quick);
            quick.WriteThrows = true;
            Throws(quick, () => SaveSteps.Key(f, InputButton.QuickSave));
            quick.WriteThrows = false;
            quick.Content = SaveSteps.QuickAt(0);
            SaveSteps.AskOverwrite(f);
            SaveSteps.Key(f, InputButton.Cancel);
            Assert.That((f.Screen, f.Notice, quick.WriteCalls), Is.EqualTo((FlowScreen.Reading, "", 1)), "確かめたうえでやめたので、失敗とは出さない");
        }

        /// <summary>クイックセーブの例外の後でも、F9 とタイトル復帰と既読の記録はこれまでどおり動く。</summary>
        [Test]
        public void OtherOperationsWorkAfterAQuickSaveException([Values(InputButton.QuickLoad, InputButton.Cancel)] InputButton next)
        {
            var saved = SaveSteps.QuickAt(0);
            var (quick, read) = (new ProbeStore(saved), new ProbeStore());
            var f = SaveSteps.Started(quick, read);
            AppLab.ToChoice(f);
            var seen = f.ReadCount;
            quick.WriteThrows = true;
            Throws(quick, () => SaveSteps.Key(f, InputButton.QuickSave));
            quick.WriteThrows = false;
            if (next == InputButton.QuickLoad)
            {
                SaveSteps.Key(f, InputButton.QuickLoad);
                Assert.That((SaveSteps.Story(f), f.ReadCount), Is.EqualTo((saved, seen)));
            }

            SaveSteps.ToTitle(f);
            Assert.That(SaveSteps.Decode(read.Content).ReadCount, Is.EqualTo(seen), "既読は失わない");
            Assert.That(quick.Content, Is.EqualTo(saved));
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Enabled, Is.True);
        }

        // ---- 既読の記録 ----

        /// <summary>既読の記録の例外は、クイックセーブの案内とは別の行に出し、書けたら消す。</summary>
        [Test]
        public void ReadLogException_HasItsOwnNotice([Values] bool reading)
        {
            var (quick, read) = (new ProbeStore(), new ProbeStore());
            var first = SaveSteps.Started(new ProbeStore(), read);
            AppLab.Next(first);
            SaveSteps.ToTitle(first); // 少しだけ読んだ記録
            var f = SaveSteps.Started(quick, read);
            AppLab.ToChoice(f);
            SaveSteps.Key(f, InputButton.QuickSave);
            Assert.That(f.Notice, Is.EqualTo(Saved));
            Break(read, reading, on: true);
            var story = SaveSteps.Story(f);
            Throws(read, () => AppLab.Choose(f, 0));
            Assert.That((Has(f.Notice, Saved), Has(f.Notice, ReadUnsaved), Has(f.Notice, Unsaved)), Is.EqualTo((true, true, false)), $"「{f.Notice}」");
            Assert.That(SaveSteps.Story(f), Is.Not.EqualTo(story), "選んだ分岐へは進む");

            Break(read, reading, on: false);
            var seen = f.ReadCount;
            SaveSteps.ToTitle(f);
            Assert.That((Has(f.Notice, ReadUnsaved), SaveSteps.Decode(read.Content).ReadCount), Is.EqualTo((false, seen)));
        }

        /// <summary>読めない記録を守っている間の例外でも、元の記録を書き換えず、読めたら和集合にする。</summary>
        [Test]
        public void ReadLogException_KeepsTheProtection_AndTheUnion()
        {
            var old = SaveSteps.ReadAfter(AppLab.Script.Endings[0].Id);
            var read = new ProbeStore(old) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.Started(new ProbeStore(), read);
            AppLab.ToChoice(f);
            read.ReadFailure = null;
            read.WriteThrows = true;
            Throws(read, () => AppLab.Choose(f, 1));
            Assert.That((read.Content, Has(f.Notice, ReadUnsaved)), Is.EqualTo((old, true)), $"「{f.Notice}」");
            read.WriteThrows = false;
            SaveSteps.ToTitle(f);
            var log = SaveSteps.Decode(read.Content);
            Assert.That((log.ReadCount, log.EndingsReached), Is.EqualTo((f.ReadCount, 1)));
        }

        // ---- 例外で抜けたフレームに残っていた入力 ----

        private static NovelFlow Before(string at, out ProbeStore quick, out ProbeStore read)
        {
            (quick, read) = (new ProbeStore(), new ProbeStore());
            if (at == "上書きの確認") { quick.Content = SaveSteps.Broken; }
            if (at == "作り直しの確認") { read.Content = "kind=read\nbroken\n"; }
            var f = SaveSteps.NewFlow(quick, read);
            if (at == "作り直しの確認")
            {
                SaveSteps.Click(f, NovelFlow.TitleRemake);
                SaveSteps.Now(f, InputButton.Down);
                SaveSteps.Rest(f);
                return f;
            }

            SaveSteps.Click(f, NovelFlow.TitleNew);
            if (at == "上書きの確認")
            {
                AppLab.Next(f);
                SaveSteps.AskOverwrite(f);
                SaveSteps.Now(f, InputButton.Down);
                SaveSteps.Rest(f);
                return f;
            }

            SaveSteps.Key(f, InputButton.QuickSave); // F9 が戻す先の、古いクイックセーブ
            if (at == "選択肢") { AppLab.ToChoice(f); }
            else { for (int i = 0; i < 3; i++) { AppLab.Next(f); } }
            SaveSteps.Rest(f);
            return f;
        }

        private static string Everything(NovelFlow f, ProbeStore quick, ProbeStore read) =>
            $"{f.Screen} {f.MenuCursor} {f.IsChoice} {f.SkipToggled} {f.SkipActive} {f.VisibleChars} {f.ReadCount} {f.Notice} {(f.Runner == null ? "" : SaveSteps.Story(f))} {quick.Content} {read.Content} {quick.WriteCalls} {read.WriteCalls} {f.Cues.Save}";

        /// <summary>保存の例外で抜けたフレームの残りの押下は、次のフレームに当たらない（古いクイックセーブへ戻る・もう一度保存する・話を送る、をしない）。</summary>
        [Test]
        public void PressesLeftBehindByAnException_DoNothingInTheNextFrame(
            [Values("読む", "選択肢", "上書きの確認", "作り直しの確認")] string at,
            [Values("読", "存", "決", "消", "下決", "飛", "押", "読決", "消決", "存読", "決読消押")] string left)
        {
            string Play(string keys)
            {
                var f = Before(at, out var quick, out var read);
                var store = at is "選択肢" or "作り直しの確認" ? read : quick;
                store.WriteThrows = true;
                f.Tap(at == "読む" ? InputButton.QuickSave : InputButton.Confirm);
                foreach (var key in keys)
                {
                    if (key == '押') { f.Click(0); }
                    else { f.Tap(key switch { '読' => InputButton.QuickLoad, '存' => InputButton.QuickSave, '決' => InputButton.Confirm, '消' => InputButton.Cancel, '下' => InputButton.Down, _ => InputButton.SkipToggle }); }
                }

                Throws(store, () => f.UpdateFrame(0));
                store.WriteThrows = false;
                f.UpdateFrame(0);
                return Everything(f, quick, read);
            }

            Assert.That(Play(left), Is.EqualTo(Play("")));
        }

        /// <summary>例外の後も、Ctrl の押し続けと解放は受け取ったとおりになる。次に押したキーはすぐ効く。</summary>
        [Test]
        public void HeldSkipSurvivesAnException([Values("押す", "離す", "押し続け", "押して離す")] string ctrl)
        {
            var quick = new ProbeStore();
            var f = SaveSteps.Started(quick, new ProbeStore(SaveSteps.ReadAfter(AppLab.Script.Endings[0].Id)));
            if (ctrl is "離す" or "押し続け") { f.Press(InputButton.SkipHold, 1); }
            f.FlushIntents();
            quick.WriteThrows = true;
            f.Tap(InputButton.QuickSave);
            f.Tap(InputButton.Cancel);
            if (ctrl is "押す" or "押して離す") { f.Press(InputButton.SkipHold, 1); }
            if (ctrl is "離す" or "押して離す") { f.Release(InputButton.SkipHold, 1); }
            Throws(quick, () => f.UpdateFrame(0));
            Assert.That((f.Screen, f.SkipActive), Is.EqualTo((FlowScreen.Reading, ctrl is "押す" or "押し続け")));
            f.UpdateFrame(0);
            Assert.That((f.Screen, f.SkipActive), Is.EqualTo((FlowScreen.Reading, ctrl is "押す" or "押し続け")));
            f.Release(InputButton.SkipHold, 1);
            f.Tap(InputButton.Cancel);
            f.UpdateFrame(0);
            Assert.That((f.Screen, f.SkipActive), Is.EqualTo((FlowScreen.Paused, false)), "例外の後に押したキーは当てる");
        }
    }
}
