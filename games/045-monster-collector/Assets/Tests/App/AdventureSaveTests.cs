using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>冒険のセーブの保護：今の冒険のものと分からないセーブは、確かめたときだけ 1 回上書きする。</summary>
    public sealed class AdventureSaveTests
    {
        private static readonly string _other = SaveSteps.Adventure(seed: 7);
        private static readonly string _third = SaveSteps.Adventure(seed: 8);

        [Test]
        public void SaveThatWasLockedAtStart_IsNotReplacedWithoutAsking()
        {
            var save = new ProbeStore(_other) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.AtCenter(save);
            save.ReadFailure = null;
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(save.Content, Is.EqualTo(_other), "黙って置き換えない");
            Assert.That((save.WriteCalls, save.DeleteCalls), Is.EqualTo((0, 0)));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.SaveOverwriteConfirm));

            // 既定の「やめる」
            SaveSteps.Key(f, InputButton.Confirm);
            Assert.That((f.Screen, save.Content, save.WriteCalls), Is.EqualTo((FlowScreen.CenterMenu, _other, 0)));
        }

        [Test]
        public void WhileUnreadable_NothingIsWrittenAndNoConfirmationIsOffered()
        {
            var save = new ProbeStore(_other) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.AtCenter(save);
            for (int i = 0; i < 3; i++)
            {
                SaveSteps.Choose(f, SaveSteps.SaveItem);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
                Assert.That(f.Dialogue.Contains(SaveSteps.Locked, StringComparison.Ordinal), Is.True, f.Dialogue);
                SaveSteps.Read(f);
            }

            Assert.That((save.WriteCalls, save.DeleteCalls, f.Cues.Save, f.Cues.Reject), Is.EqualTo((0, 0, 0, 3)));
        }

        [Test]
        public void SaveThatBecomesUnreadableAfterStart_IsProtected()
        {
            var save = new ProbeStore(_other);
            var f = SaveSteps.AtCenter(save);
            save.ReadFailure = SaveSteps.Locked;
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(save.WriteCalls, Is.Zero, "記録するたびに読み直す");
            SaveSteps.Read(f);
            save.ReadFailure = null;
            SaveSteps.AskOverwrite(f);
        }

        [Test]
        public void KnownStates_DecideWhetherToAsk([Values("無い", "読めた", "壊れた", "消えた", "現れた")] string state)
        {
            var save = new ProbeStore(state is "読めた" or "消えた" ? _other : state == "壊れた" ? SaveSteps.BrokenSave : null);
            if (state == "消えた") { save.ReadFailure = SaveSteps.Locked; }
            var f = SaveSteps.AtCenter(save);
            save.ReadFailure = null;
            if (state == "消えた") { save.Content = null; }
            if (state == "現れた") { save.Content = _other; }
            var before = save.Content;
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            if (state is "無い" or "読めた")
            {
                Assert.That(save.Content, Is.EqualTo(SaveSteps.Text(f.World!)), "前からの仕様：確かめずに記録する");
                Assert.That((f.Cues.Save, f.Dialogue), Is.EqualTo((1, "冒険を 記録した。")));
                return;
            }

            Assert.That((f.Screen, save.Content, save.WriteCalls), Is.EqualTo((FlowScreen.SaveOverwriteConfirm, before, 0)));
            SaveSteps.Choose(f, state == "消えた" ? SaveSteps.OverwriteMissing : SaveSteps.Overwrite);
            Assert.That((f.Screen, f.Dialogue, f.Cues.Save), Is.EqualTo((FlowScreen.CenterMenu, "冒険を 記録した。", 1)));
            SaveSteps.Read(f);
            Assert.That(save.Content, Is.Not.EqualTo(before));

            // 自分のものになったので、次からは確かめない
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That((f.Dialogue, f.Cues.Save), Is.EqualTo(("冒険を 記録した。", 2)));
        }

        [Test]
        public void SaveThatChangesWhileAsking_IsKept([Values("別のセーブ", "壊れた", "消えた", "読めない")] string change)
        {
            var save = new ProbeStore(_other) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.AtCenter(save);
            save.ReadFailure = null;
            SaveSteps.AskOverwrite(f);
            save.Content = change switch { "別のセーブ" => _third, "壊れた" => SaveSteps.BrokenSave, "消えた" => null, _ => _other };
            if (change == "読めない") { save.ReadFailure = SaveSteps.Locked; }
            var (before, hash) = (save.Content, f.World!.Hash());
            SaveSteps.Choose(f, SaveSteps.Overwrite);
            Assert.That((save.Content, save.WriteCalls, f.Cues.Save), Is.EqualTo((before, 0, 0)));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            Assert.That(f.Dialogue.Contains("記録できませんでした", StringComparison.Ordinal), Is.True, f.Dialogue);
            Assert.That(f.World.Hash(), Is.EqualTo(hash), "今の冒険はそのまま");
            SaveSteps.Read(f);
            save.ReadFailure = null;
            if (change == "消えた")
            {
                // 読めたセーブが消えたと分かったので、守るものがない
                SaveSteps.Choose(f, SaveSteps.SaveItem);
                Assert.That(f.Cues.Save, Is.EqualTo(1));
                return;
            }

            SaveSteps.AskOverwrite(f);
        }

        [Test]
        public void FailedOverwrite_AsksAgainNextTime([Values] bool throws)
        {
            var save = new ProbeStore(SaveSteps.BrokenSave) { WriteFailure = throws ? null : SaveSteps.Full, WriteThrows = throws };
            var f = SaveSteps.AtCenter(save);
            SaveSteps.AskOverwrite(f);
            var hash = f.World!.Hash();
            SaveSteps.MoveTo(f, SaveSteps.Overwrite);
            f.Press(InputButton.Confirm);
            if (throws) { Assert.That(Assert.Throws<NotSupportedException>(f.FlushIntents), Is.SameAs(save.LastInjected)); }
            else { f.FlushIntents(); }
            Assert.That((save.WriteCalls, save.Content, f.Cues.Save, f.Cues.Reject), Is.EqualTo((1, SaveSteps.BrokenSave, 0, 1)));
            Assert.That((f.Screen, f.InDialogue, f.World.Hash()), Is.EqualTo((FlowScreen.CenterMenu, true, hash)));
            (save.WriteFailure, save.WriteThrows) = (null, false);
            SaveSteps.Read(f);
            SaveSteps.AskOverwrite(f);
            Assert.That(save.Content, Is.EqualTo(SaveSteps.BrokenSave), "前の許可を使わない");
        }

        [Test]
        public void CancellingInAnyWay_KeepsTheProtection([Values(InputButton.Confirm, InputButton.Cancel)] InputButton button)
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            for (int i = 0; i < 4; i++)
            {
                SaveSteps.AskOverwrite(f);
                SaveSteps.Key(f, button);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            }

            // ボックスとフィールドを通っても守る
            SaveSteps.Choose(f, "ボックス");
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.OpenCenter(f);
            SaveSteps.AskOverwrite(f);
            Assert.That((save.WriteCalls, save.DeleteCalls, save.Content), Is.EqualTo((0, 0, SaveSteps.BrokenSave)));
        }

        [Test]
        public void ConfirmingStopsTheGame_AndLeaksNoMovement()
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            SaveSteps.AskOverwrite(f);
            var (hash, ticks) = (f.World!.Hash(), f.World.PlayTicks);
            f.Press(InputButton.Down);
            f.Press(InputButton.Pause);
            f.StepTicks(500);
            f.UpdateFrame(3);
            Assert.That((f.World.Hash(), f.World.PlayTicks, f.IsPaused), Is.EqualTo((hash, ticks, false)), "探索も時計も進まない");

            // ↓ を押したまま閉じて、フィールドへ戻る
            SaveSteps.Now(f, InputButton.Cancel);
            SaveSteps.Now(f, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Field));
            var (x, y) = (f.World.Explorer.X, f.World.Explorer.Y);
            f.StepTicks(60);
            Assert.That((f.World.Explorer.X, f.World.Explorer.Y, f.World.Explorer.IsMoving), Is.EqualTo((x, y, false)), "押したままのキーで歩き出さない");
            f.Release(InputButton.Down);
            f.Press(InputButton.Down);
            f.StepTicks(60);
            Assert.That(f.World.Explorer.Y, Is.Not.EqualTo(y), "押し直せば歩く");
        }

        [Test]
        public void FocusLossWhileAsking_KeepsTheQuestionAndDropsKeys()
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            SaveSteps.AskOverwrite(f);
            SaveSteps.MoveTo(f, SaveSteps.Overwrite);
            f.Press(InputButton.Confirm);
            f.OnFocusChanged(false);
            f.Press(InputButton.Confirm);
            f.StepTicks(60);
            f.OnFocusChanged(true);
            f.StepTicks(1);
            Assert.That((f.Screen, f.IsPaused, save.WriteCalls), Is.EqualTo((FlowScreen.SaveOverwriteConfirm, false, 0)));
        }

        // ---- 連打・長押し・同じ Tick ----

        [Test]
        public void MashingConfirmNeverOverwrites([Values(1, 2, 3, 7)] int every)
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            for (int i = 0; i < 600; i++)
            {
                if (i % every == 0) { f.Tap(InputButton.Confirm); }
                f.StepTicks(1);
            }

            Assert.That((save.Content, save.WriteCalls), Is.EqualTo((SaveSteps.BrokenSave, 0)));
        }

        [Test]
        public void DoubleTap_LeavesTheQuestionOnTheScreen()
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            SaveSteps.MoveTo(f, SaveSteps.SaveItem);
            f.Tap(InputButton.Confirm);
            f.Tap(InputButton.Confirm);
            f.StepTicks(KeeperFlow.GuardTicks - 1);
            f.Tap(InputButton.Confirm);
            f.StepTicks(1);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.SaveOverwriteConfirm), "開いた決定の連打で、読む前に閉じない");

            // 方向キーで選び直せば、待たずに決められる。Esc はいつでも効く。
            f.Tap(InputButton.Confirm);
            f.StepTicks(1);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            SaveSteps.AskOverwrite(f);
            SaveSteps.Now(f, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            SaveSteps.AskOverwrite(f);
            SaveSteps.Now(f, InputButton.Down);
            SaveSteps.Now(f, InputButton.Confirm);
            Assert.That((f.Dialogue, save.WriteCalls), Is.EqualTo(("冒険を 記録した。", 1)));
            SaveSteps.Now(f, InputButton.Confirm);
            Assert.That(f.InDialogue, Is.True, "閉じた直後の連打で結果を読み飛ばさない");
        }

        [Test]
        public void HoldingConfirm_CountsAsOnePress()
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.AtCenter(save);
            f.StepTicks(60);
            f.Press(InputButton.Confirm);
            f.StepTicks(300);
            Assert.That((f.Screen, save.WriteCalls), Is.EqualTo((FlowScreen.SaveOverwriteConfirm, 0)));
        }

        // ---- つづきから ----

        [Test]
        public void ContinueReadsTheFileAgain_AndOwnsWhatItRead()
        {
            var save = new ProbeStore(_other);
            var f = SaveSteps.NewFlow(save);
            save.Content = _third;
            SaveSteps.Choose(f, SaveSteps.Continue);
            Assert.That(f.World!.Seed, Is.EqualTo(8), "案内した後に変わった方を読む");
            SaveSteps.OpenCenter(f);
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(f.Cues.Save, Is.EqualTo(1), "引き継いだセーブは確かめずに書く");
        }

        [Test]
        public void ContinueThatFails_StaysOnTheTitleAndShowsTheLastRead([Values("読めない", "壊れた", "消えた", "例外")] string change)
        {
            var save = new ProbeStore(_other);
            var f = SaveSteps.NewFlow(save);
            if (change == "読めない") { save.ReadFailure = SaveSteps.Locked; }
            if (change == "壊れた") { save.Content = SaveSteps.BrokenSave; }
            if (change == "消えた") { save.Content = null; }
            save.ReadThrows = change == "例外";
            f.StepTicks(KeeperFlow.GuardTicks);
            f.Tap(InputButton.Confirm);
            if (change == "例外") { Assert.That(Assert.Throws<NotSupportedException>(f.FlushIntents), Is.SameAs(save.LastInjected)); }
            else { f.FlushIntents(); }
            Assert.That((f.Screen, f.World, f.HasSave), Is.EqualTo((FlowScreen.Title, (World?)null, false)));
            Assert.That(SaveSteps.Has(f, SaveSteps.Continue), Is.False);
            Assert.That(f.TitleNotice.Length > 0, Is.EqualTo(change != "消えた"), f.TitleNotice);
            Assert.That(f.Cues.Reject, Is.EqualTo(1));
        }

        [Test]
        public void SaveFoundLater_CanBeContinuedFromTheTitle()
        {
            var save = new ProbeStore(_other) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(save);
            Assert.That((f.HasSave, f.TitleNotice.Contains(SaveSteps.Locked, StringComparison.Ordinal)), Is.EqualTo((false, true)));
            save.ReadFailure = null;
            f.RefreshTitle();
            Assert.That((f.HasSave, f.TitleNotice), Is.EqualTo((true, "")));
            SaveSteps.Choose(f, SaveSteps.Continue);
            Assert.That(f.World!.Seed, Is.EqualTo(7));
            Assert.That(save.WriteCalls, Is.Zero);
        }

        [Test]
        public void LoadedWorld_IsNotSharedWithTheSave()
        {
            var save = new ProbeStore(_other);
            var f = SaveSteps.NewFlow(save);
            SaveSteps.Choose(f, SaveSteps.Continue);
            var first = f.World!;
            SaveSteps.OpenCenter(f);
            first.Roster.Party[0].Hp = 1;
            Assert.That(save.Content, Is.EqualTo(_other), "遊んでも、記録するまでファイルは変わらない");
            SaveSteps.Read(f);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.Finish(f);
            SaveSteps.Choose(f, SaveSteps.ToTitle);
            SaveSteps.Choose(f, SaveSteps.Continue);
            Assert.That(f.World, Is.Not.SameAs(first));
            Assert.That(f.World!.Hash(), Is.EqualTo(Load(_other).Hash()));
        }

        private static World Load(string text)
        {
            Assert.That(SaveCodec.TryDecode(AppLab.Data, text, out var w, out _), Is.True);
            return w!;
        }

        /// <summary>符号化できない（回復所の前にいない）なら、保存先に触れない。</summary>
        [Test]
        public void UnencodableState_DoesNotTouchTheStore()
        {
            var save = new ProbeStore();
            var f = SaveSteps.AtCenter(save);
            f.World!.WarpForTest("town", 10, 5, Direction.Up);
            var reads = save.ReadCalls;
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That((save.ReadCalls, save.WriteCalls, f.Cues.Save), Is.EqualTo((reads, 0, 0)));
            Assert.That(f.Dialogue, Is.EqualTo("回復所でしか記録できません"));
        }

        [Test]
        public void AutopilotLeavesTheQuestionWithoutOverwriting()
        {
            var save = new ProbeStore(SaveSteps.BrokenSave);
            var f = SaveSteps.NewFlow(save);
            AppLab.RunUntil(f, new Autopilot { SaveAtCenter = true }, x => x.Screen == FlowScreen.Result, AutopilotTests.MaxTicks);
            Assert.That((save.Content, save.WriteCalls), Is.EqualTo((SaveSteps.BrokenSave, 0)));
        }
    }
}
