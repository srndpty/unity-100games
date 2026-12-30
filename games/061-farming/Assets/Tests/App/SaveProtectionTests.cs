using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>既存のセーブを、確認なしに上書き・削除しないこと。消すのは、終わった試合が最後に保存したセーブだけ。</summary>
    public sealed class SaveProtectionTests
    {
        private const string Locked = "他のプロセスが使用中です";
        private const string Broken = "kind=farm-061\nversion=2\nこわれた本文\n";
        private const string Broken2 = "kind=farm-061\nversion=2\n別のこわれた本文\n";

        /// <summary>3 日目の朝のセーブ。A と B はシードが違う。</summary>
        private static readonly string _a = OverwriteRegressionTests.ProgressedSave(11);
        private static readonly string _b = OverwriteRegressionTests.ProgressedSave(12);

        private static string? Text(string? name) => name == "A" ? _a : name == "B" ? _b : name;

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        internal static FarmState Read(FarmFlow flow, string? content)
        {
            Assert.That(FarmSaveCodec.TryDecode(flow.Rules, content, out var s, out var error), Is.True, error?.ToString());
            return s!;
        }

        internal static void Choose(FarmFlow flow, int item)
        {
            for (var i = 0; flow.MenuCursor != item; i++)
            {
                Assert.That(i, Is.LessThan(8), "項目がない");
                AppLab.Tap(flow, InputButton.Down);
            }

            AppLab.Tap(flow, InputButton.Confirm);
        }

        internal static void Pause(FarmFlow flow)
        {
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        private static void SaveAndTitle(FarmFlow flow)
        {
            Pause(flow);
            Choose(flow, FarmFlow.PauseSaveTitle);
        }

        /// <summary>結果の画面からタイトルへ。</summary>
        private static void ResultToTitle(FarmFlow flow)
        {
            Choose(flow, FarmFlow.ResultTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        // ---- 起動・新規開始 ----

        [TestCase(null, null, false, "")]
        [TestCase("A", null, true, "")]
        [TestCase("A", Locked, false, Locked)]
        [TestCase(Broken, null, false, "セーブを読めません")]
        public void Launch_ReportsTheSaveWithoutTouchingIt(string? content, string? failure, bool canContinue, string notice)
        {
            var store = new ProbeStore { Content = Text(content), ReadFailure = failure };
            var flow = AppLab.NewFlow(store: store);
            Assert.That(flow.CanContinue, Is.EqualTo(canContinue));
            Assert.That(notice.Length == 0 ? flow.Notice.Length == 0 : Has(flow.Notice, notice), Is.True, flow.Notice);
            Assert.That((store.ReadCalls, store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0, 0)));
        }

        /// <summary>起動の時の状態 → 新規開始を選ぶ時の状態。失うかもしれないセーブがあれば確かめ、やめれば何も変わらない。</summary>
        [TestCase("A", null, "A")]
        [TestCase("A", null, "B")]
        [TestCase("A", null, Broken)]
        [TestCase("A", Locked, "A")]
        [TestCase("A", Locked, Broken)]
        [TestCase("A", Locked, null)]
        [TestCase(Broken, null, Broken)]
        [TestCase(Broken, null, "A")]
        [TestCase(Broken, null, null)]
        [TestCase(null, null, "A")]
        public void StartNew_AsksBeforeReplacingAnything(string? first, string? failure, string? now)
        {
            var store = new ProbeStore { Content = Text(first), ReadFailure = failure };
            var flow = AppLab.NewFlow(store: store);
            store.ReadFailure = null;
            store.Content = Text(now);
            foreach (var cancel in new[] { InputButton.Cancel, InputButton.Confirm })
            {
                AppLab.StartFarm(flow);
                Assert.That((flow.Screen, flow.Confirming, flow.MenuCursor, flow.State), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.StartNew, FarmFlow.ConfirmNo, (FarmState?)null)));
                Assert.That(flow.ConfirmQuestion, Is.Not.Empty);
                AppLab.Tap(flow, cancel);
                Assert.That((flow.Screen, flow.Confirming, store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, ConfirmKind.None, Text(now), 0, 0)));
            }

            AppLab.StartOver(flow);
            Assert.That((flow.Screen, flow.SaveProblem, flow.Notice, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Farm, "", "", 1, 0)));
            var saved = Read(flow, store.Content);
            Assert.That((saved.Seed, saved.Day), Is.EqualTo((flow.State!.Seed, 1)));
            Assert.That(saved.Seed, Is.EqualTo(7), "やめてもシードを使わない");
        }

        [TestCase("A", "B")]
        [TestCase("A", Broken)]
        [TestCase("A", null)]
        [TestCase("A", Locked)]
        [TestCase(Broken, "A")]
        [TestCase(Broken, Broken2)]
        [TestCase(Broken, null)]
        [TestCase(Broken, Locked)]
        public void SaveReplacedWhileConfirming_IsNotOverwritten_AndTheAnswerIsNotReused(string first, string? then)
        {
            var store = new ProbeStore { Content = Text(first) };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            var content = then == Locked ? store.Content : Text(then);
            store.BeforeRead = () =>
            {
                store.Content = content;
                store.ReadFailure = then == Locked ? Locked : null;
            };
            AppLab.AnswerYes(flow);
            Assert.That((flow.Screen, flow.State, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, (FarmState?)null, content, 0)));
            Assert.That(Has(flow.Notice, "始めませんでした"), Is.True, flow.Notice);
            store.ReadFailure = null;
            if (content == null) { return; }
            AppLab.StartFarm(flow);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, content)), "もう一度確かめる");
        }

        [TestCase("A")]
        [TestCase(Broken)]
        public void ConfirmedStartThatCannotWrite_DoesNotStart_AndAsksAgain(string first)
        {
            var store = new ProbeStore { Content = Text(first), WriteFailure = "容量が足りません" };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartOver(flow);
            Assert.That((flow.Screen, flow.State, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, (FarmState?)null, Text(first), 1)));
            Assert.That(Has(flow.Notice, "容量が足りません"), Is.True);
            store.WriteFailure = null;
            AppLab.StartFarm(flow);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, Text(first))));
            AppLab.AnswerYes(flow);
            Assert.That((flow.Screen, flow.State!.Seed), Is.EqualTo((FlowScreen.Farm, 7)));
        }

        // ---- 続きから ----

        [Test]
        public void Continue_ReadsTheSaveThatIsThereNow_InOneRead()
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            store.Content = _b;
            Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, flow.State!.Seed, flow.State.Day, store.ReadCalls, store.WriteCalls), Is.EqualTo((FlowScreen.Farm, 12, 3, 2, 0)));
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That((Read(flow, store.Content).Seed, Read(flow, store.Content).Day, store.ReadCalls), Is.EqualTo((12, 4, 2)));
        }

        [Test]
        public void Continue_IsTheWayToReread_AndFailureStaysOnTheTitle()
        {
            var store = new ProbeStore { Content = _a, ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            store.ReadFailure = "まだ使用中です";
            Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, flow.State), Is.EqualTo((FlowScreen.Title, (FarmState?)null)));
            Assert.That(Has(flow.Notice, "まだ使用中です"), Is.True, "今の理由に替わる");
            store.ReadFailure = null;
            Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, flow.State!.Seed, flow.Notice), Is.EqualTo((FlowScreen.Farm, 11, "")));

            // 引き継いだので、以後は確かめずに保存でき、終わったら消える
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That(Read(flow, store.Content).Day, Is.EqualTo(4));
            OverwriteRegressionTests.SleepToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo(((string?)null, 1)));
        }

        // ---- 保留・未保存 ----

        [Test]
        public void StartWhileLocked_PlaysWithoutTouchingTheFile_AndSaysSo()
        {
            var store = new ProbeStore { Content = _a, ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(Has(flow.SaveProblem, "保留") && Has(flow.SaveProblem, Locked) && Has(flow.Notice, "保留"), Is.True);
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That((flow.Screen, flow.State!.Day, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Farm, 2, _a, 0)));

            // 手動でも、読めない間は書かず、今の農場も捨てない
            var state = flow.State;
            SaveAndTitle(flow);
            Assert.That((flow.Screen, flow.State, store.Content, store.WriteCalls, flow.PauseItems), Is.EqualTo((FlowScreen.Paused, state, _a, 0, 3)));

            // 読めるようになったら確かめる。やめれば一時停止へ戻る
            store.ReadFailure = null;
            Choose(flow, FarmFlow.PauseSaveTitle);
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.SaveTitle)));
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That((flow.Screen, flow.MenuCursor, flow.State, store.Content), Is.EqualTo((FlowScreen.Paused, FarmFlow.PauseSaveTitle, state, _a)));
            Choose(flow, FarmFlow.PauseSaveTitle);
            AppLab.AnswerYes(flow);
            Assert.That((flow.Screen, flow.CanContinue, flow.Notice, store.WriteCalls), Is.EqualTo((FlowScreen.Title, true, "", 1)));
            Assert.That((Read(flow, store.Content).Seed, Read(flow, store.Content).Day), Is.EqualTo((7, 2)));
        }

        [Test]
        public void SaveTitleConfirm_ThatFails_KeepsTheFarm()
        {
            var store = new ProbeStore { Content = Broken };
            var flow = AppLab.NewFlow(store: store);
            store.ReadFailure = Locked;
            AppLab.StartFarm(flow);
            store.ReadFailure = null;
            store.WriteFailure = "容量が足りません";
            SaveAndTitle(flow);
            var state = flow.State;
            AppLab.AnswerYes(flow);
            Assert.That((flow.Screen, flow.State, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, state, Broken, 1)));
            Assert.That(Has(flow.SaveProblem, "容量が足りません"), Is.True);
            store.WriteFailure = null;
            Choose(flow, FarmFlow.PauseSaveTitle);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, Broken)), "許可は残らない");
        }

        [Test]
        public void FailedAutosave_IsRetriedNextMorning_AndTheNoticeIsCleared()
        {
            var store = new ProbeStore { WriteFailure = "容量が足りません" };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Assert.That(Has(flow.SaveProblem, "容量が足りません"), Is.True);
            AppLab.Sleep(flow);
            Assert.That(Has(flow.Notice, "容量が足りません"), Is.True);
            store.WriteFailure = null;
            AppLab.Tap(flow, InputButton.Confirm);
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That((flow.SaveProblem, flow.Notice, Read(flow, store.Content).Day, store.WriteCalls), Is.EqualTo(("", "", 3, 3)));

            // 一時停止で失敗 → 成功。古い失敗をタイトルへ持ち越さない
            store.WriteFailure = "容量が足りません";
            SaveAndTitle(flow);
            Assert.That(flow.Notice, Is.Not.Empty);
            store.WriteFailure = null;
            Choose(flow, FarmFlow.PauseSaveTitle);
            Assert.That((flow.Screen, flow.Notice, flow.SaveProblem), Is.EqualTo((FlowScreen.Title, "", "")));
        }

        /// <summary>失敗の案内が時間で消える前に寝て、今度は保存できた。夜の報告に古い失敗を残さない。</summary>
        [Test]
        public void SuccessfulSave_RemovesTheNoticeThatIsStillShown()
        {
            var store = new ProbeStore { WriteFailure = "容量が足りません" };
            var flow = new FarmFlow(new FarmConfig(), store, 7, new FlowSettings { NoticeTicks = 600 });
            AppLab.StartFarm(flow);
            Assert.That(flow.Notice, Is.Not.Empty);
            store.WriteFailure = null;
            AppLab.Sleep(flow);
            Assert.That((flow.Screen, flow.Notice, flow.SaveProblem), Is.EqualTo((FlowScreen.Night, "", "")));
        }

        [Test]
        public void LeavingWithoutSaving_AsksFirst_AndKeepsTheLastSave()
        {
            var store = new ProbeStore();
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            OverwriteRegressionTests.SleepToMorning(flow);
            var saved = store.Content;
            Pause(flow);
            Assert.That(flow.PauseItems, Is.EqualTo(2), "保存できている間は出さない");
            store.WriteFailure = "容量が足りません";
            Choose(flow, FarmFlow.PauseSaveTitle);
            var state = flow.State;
            Choose(flow, FarmFlow.PauseLeave);
            Assert.That((flow.Confirming, flow.MenuCursor), Is.EqualTo((ConfirmKind.LeaveTitle, FarmFlow.ConfirmNo)));
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That((flow.Screen, flow.State, flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, state, FarmFlow.PauseLeave)));
            AppLab.Tap(flow, InputButton.Confirm);
            AppLab.AnswerYes(flow);
            Assert.That((flow.Screen, flow.CanContinue, store.Content, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, true, saved, 0)));
        }

        // ---- 終わった試合のセーブの削除 ----

        /// <summary>1 度も保存できていない試合が終わっても、読めなかった・後から現れた・復旧したセーブを消さない。</summary>
        [TestCase("A", Locked, true)]
        [TestCase("A", Locked, false)]
        [TestCase(null, null, true)]
        [TestCase(Broken, Locked, true)]
        public void FinishingWithoutASave_DeletesNothing(string? first, string? failure, bool recovers)
        {
            var store = new ProbeStore { Content = Text(first), ReadFailure = failure, WriteFailure = "容量が足りません" };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            OverwriteRegressionTests.SleepToMorning(flow);
            var old = Text(first) ?? _a;
            store.Content = old;
            if (recovers) { store.ReadFailure = null; }
            OverwriteRegressionTests.SleepToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((old, 0)));
            store.ReadFailure = null;
            store.WriteFailure = null;
            ResultToTitle(flow);
            Assert.That((flow.CanContinue, store.Content), Is.EqualTo((old == _a, old)));
        }

        /// <summary>最後の保存の後、寝る直前に別のセーブへ差し替わった。消さずに、続きからで遊べる。</summary>
        [TestCase("B")]
        [TestCase(Broken)]
        public void SaveReplacedBeforeFinishing_IsNotDeleted(string replacement)
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            Choose(flow, FarmFlow.TitleContinue);
            while (flow.State!.Day < 7) { OverwriteRegressionTests.SleepToMorning(flow); }
            store.BeforeRead = () => store.Content = Text(replacement);
            OverwriteRegressionTests.SleepToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((Text(replacement), 0)));

            // 「もう一度」でも、確かめるまで上書きしない
            Choose(flow, FarmFlow.ResultAgain);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, Text(replacement))));
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That((flow.Screen, flow.State!.Finished), Is.EqualTo((FlowScreen.Result, true)));
            ResultToTitle(flow);
            Assert.That((flow.CanContinue, store.Content), Is.EqualTo((replacement == "B", Text(replacement))));
        }

        internal static FarmFlow FinishWithUndeletable(ProbeStore store)
        {
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            while (flow.State!.Day < 7) { OverwriteRegressionTests.SleepToMorning(flow); }
            store.DeleteFailure = "消せません";
            OverwriteRegressionTests.SleepToResult(flow);
            Assert.That(Has(flow.Notice, "消せません"), Is.True, "消せなかったことを結果の画面で知らせる");
            return flow;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedDelete_IsHiddenFromContinue_AndRetried(bool landed)
        {
            var store = new ProbeStore { DeleteLands = landed };
            var flow = FinishWithUndeletable(store);
            Assert.That(store.Content == null, Is.EqualTo(landed));
            if (landed)
            {
                // 消えていたのに失敗と返っていた。読み直して「もう無い」と分かる
                ResultToTitle(flow);
                Assert.That((flow.CanContinue, flow.Notice, store.DeleteCalls), Is.EqualTo((false, "", 1)));
                return;
            }

            ResultToTitle(flow);
            Assert.That((flow.CanContinue, Has(flow.Notice, "消せません")), Is.EqualTo((false, true)));
            Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, flow.State), Is.EqualTo((FlowScreen.Title, (FarmState?)null)));
            store.DeleteFailure = null;
            Choose(flow, FarmFlow.TitleContinue);
            Assert.That((flow.Screen, store.Content, Has(flow.Notice, "続きのセーブがありません")), Is.EqualTo((FlowScreen.Title, (string?)null, true)));
            Assert.That(AppLab.NewFlow(store: store).CanContinue, Is.False, "再起動しても戻らない");
        }

        /// <summary>消せないまま次の試合を始めた。失うセーブは無いので確かめず、前の削除のやり直しは新しいセーブを消さない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void FailedDelete_ThenANewGame_KeepsTheNewSave(bool fromResult)
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            if (fromResult) { Choose(flow, FarmFlow.ResultAgain); }
            else
            {
                ResultToTitle(flow);
                AppLab.StartFarm(flow);
            }

            Assert.That((flow.Screen, flow.SaveProblem, Read(flow, store.Content).Seed), Is.EqualTo((FlowScreen.Farm, "", flow.State!.Seed)));
            store.DeleteFailure = null;
            var deletes = store.DeleteCalls;
            var seed = flow.State!.Seed;
            SaveAndTitle(flow);
            Assert.That((flow.CanContinue, store.DeleteCalls, Read(flow, store.Content).Seed), Is.EqualTo((true, deletes, seed)));
        }

        /// <summary>消し直しに失敗した直後、新規開始の読み直しまでの間に別のセーブへ替わった。消し残しとみなさずに確かめる。</summary>
        [Test]
        public void SaveReplacedBetweenTheRetryAndTheStart_IsAskedAbout()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.BeforeRead = () => store.BeforeRead = () => store.Content = _a;
            Choose(flow, FarmFlow.ResultAgain);
            Assert.That((flow.Screen, flow.Confirming, store.Content), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.StartNew, _a)));
        }

        /// <summary>消せないまま始めた試合が 1 度も保存できずに終わっても、消すのは前の試合のセーブだけ。</summary>
        [Test]
        public void FailedDelete_ThenAnUnsavedGame_OnlyRemovesTheFinishedSave()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.WriteFailure = "容量が足りません";
            Choose(flow, FarmFlow.ResultAgain);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            store.DeleteFailure = null;
            store.Content = _a;
            OverwriteRegressionTests.SleepToResult(flow);
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        [Test]
        public void FailedDelete_WhileUnreadable_DoesNotBlockTheNextGameForever()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.ReadFailure = Locked;
            Choose(flow, FarmFlow.ResultAgain);
            Assert.That((flow.Screen, Has(flow.SaveProblem, "保留")), Is.EqualTo((FlowScreen.Farm, true)));
            store.ReadFailure = null;
            store.DeleteFailure = null;
            OverwriteRegressionTests.SleepToMorning(flow);
            Assert.That((flow.SaveProblem, Read(flow, store.Content).Seed, Read(flow, store.Content).Day), Is.EqualTo(("", flow.State!.Seed, 2)));
        }

        [Test]
        public void ExceptionsFromTheStore_KeepTheGameAndTheProtection()
        {
            var store = new ProbeStore();
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            var first = store.Content;
            store.WriteThrows = true;
            Assert.Throws<NotSupportedException>(() => AppLab.Sleep(flow));
            Assert.That((flow.Screen, flow.SaveProblem.Length > 0, store.Content), Is.EqualTo((FlowScreen.Night, true, first)));
            store.WriteThrows = false;
            AppLab.Tap(flow, InputButton.Confirm);
            while (flow.State!.Day < 7) { OverwriteRegressionTests.SleepToMorning(flow); }
            store.DeleteThrows = true;
            Assert.Throws<NotSupportedException>(() => AppLab.Sleep(flow));
            Assert.That((flow.Screen, flow.CanContinue), Is.EqualTo((FlowScreen.Night, false)));
            store.DeleteThrows = false;
            AppLab.Tap(flow, InputButton.Confirm);
            ResultToTitle(flow);
            Assert.That((store.Content, flow.CanContinue), Is.EqualTo(((string?)null, false)));
        }

        /// <summary>確認の「はい」で保存領域が例外を投げた。確認を閉じて元の画面へ戻り、次はもう一度確かめる。</summary>
        [Test]
        public void ExceptionWhileOverwriting_ClosesTheConfirm()
        {
            var store = new ProbeStore { Content = _a, WriteThrows = true };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Assert.Throws<NotSupportedException>(() => AppLab.AnswerYes(flow));
            Assert.That((flow.Screen, flow.Confirming, flow.State, store.Content), Is.EqualTo((FlowScreen.Title, ConfirmKind.None, (FarmState?)null, _a)));
            store.WriteThrows = false;
            AppLab.StartOver(flow);
            Assert.That(Read(flow, store.Content).Seed, Is.EqualTo(7));
        }

        // ---- 入力 ----

        /// <summary>時計を使う経路（製品と同じ）で連打しても、初めの選択が「やめる」なので上書きしない。</summary>
        [TestCase(InputButton.Confirm)]
        [TestCase(InputButton.Use)]
        public void Mashing_NeverOverwrites(InputButton button)
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            var opened = 0;
            for (var i = 0; i < 400; i++)
            {
                var now = 10 + (i * 0.03);
                flow.Press(button, 0, now);
                flow.Press(button, 1, now);
                flow.Release(button, 0, now + 0.01);
                flow.Advance(now + 0.02);
                if (flow.Screen == FlowScreen.Confirm) { opened++; }
            }

            Assert.That(opened, Is.GreaterThan(100));
            Assert.That((flow.State, store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo(((FarmState?)null, _a, 0, 0)));
        }

        /// <summary>確認を開いた・閉じた直後の決定・使う・戻るは、次の画面で効かない。移動と選択は止めない。</summary>
        [Test]
        public void InputRightAfterTheConfirm_DoesNotLeak()
        {
            var store = new ProbeStore { Content = _a, ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Pause(flow);
            store.ReadFailure = null;
            var now = 100.0;
            void Send(InputButton button, double after)
            {
                now += after;
                flow.Press(button, 0, now);
                flow.Release(button, 0, now);
                flow.Advance(now);
            }

            flow.Advance(now);
            Send(InputButton.Down, 1);
            Send(InputButton.Confirm, 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Send(InputButton.Cancel, 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm), "開いた直後は閉じない");
            Send(InputButton.Cancel, FarmFlow.ConfirmGuardSeconds);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Send(InputButton.Cancel, 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "Esc の 2 回押しで農場へ戻らない");
            Send(InputButton.Confirm, FarmFlow.ConfirmGuardSeconds);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Send(InputButton.Down, 0.1);
            Assert.That(flow.MenuCursor, Is.EqualTo(FarmFlow.ConfirmYes), "選ぶ操作は止めない");
            Send(InputButton.Confirm, 0.1);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Confirm, 0)));
            Send(InputButton.Confirm, FarmFlow.ConfirmGuardSeconds);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Title, 1)));

            // 「はい」で始めた直後の Space で畑を耕さない。歩くのは止めない
            Send(InputButton.Confirm, 1);
            Send(InputButton.Down, 0.1);
            Send(InputButton.Use, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            flow.Press(InputButton.Use, 0, now + 0.1);
            flow.Press(InputButton.Left, 0, now + 0.1);
            flow.Advance(now + 0.11);
            Assert.That((flow.HeldDir, flow.Pending.Count), Is.EqualTo(((int)Dir.Left, 0)));
            Assert.That(flow.State!.Energy, Is.EqualTo(flow.Rules.MaxEnergy));
        }

        [Test]
        public void InputsOfOneFrame_StopAtTheConfirm()
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            foreach (var b in new[] { InputButton.Confirm, InputButton.Down, InputButton.Confirm, InputButton.Down, InputButton.Use }) { flow.Press(b); }
            flow.FlushIntents();
            Assert.That((flow.Screen, flow.MenuCursor, store.Content), Is.EqualTo((FlowScreen.Confirm, FarmFlow.ConfirmNo, _a)));

            // フォーカスを失っても、確認は開いたまま何も決めない
            flow.Press(InputButton.Down);
            flow.OnFocusChanged(false);
            flow.Press(InputButton.Confirm);
            flow.OnFocusChanged(true);
            flow.StepTicks(1);
            Assert.That((flow.Screen, flow.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.Confirm, FarmFlow.ConfirmNo, 0)));
        }

        // ---- 実ファイル ----

        [Test]
        public void RealFile_LockRecoverSaveDeleteAndRestart()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game061-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                FarmFlow Launch() => new(new FarmConfig(), new FileSaveStore(path, FarmSaveCodec.MaxFileBytes), 7);
                File.WriteAllText(path, _a);
                var before = File.ReadAllBytes(path);
                FarmFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = Launch();
                    AppLab.StartFarm(flow);
                    OverwriteRegressionTests.SleepToMorning(flow);
                }

                // ロックが解けても、朝のセーブ・試合の終わりは元のファイルに触れない
                OverwriteRegressionTests.SleepToResult(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));

                flow = Launch();
                Choose(flow, FarmFlow.TitleContinue);
                Assert.That((flow.State!.Seed, flow.State.Day), Is.EqualTo((11, 3)));
                while (flow.State!.Day < 7) { OverwriteRegressionTests.SleepToMorning(flow); }
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { OverwriteRegressionTests.SleepToResult(flow); }
                if (File.Exists(path)) { Assert.That(flow.Notice, Is.Not.Empty); }
                ResultToTitle(flow);
                Assert.That((File.Exists(path), flow.CanContinue, Directory.GetFiles(folder).Length), Is.EqualTo((false, false, 0)));

                AppLab.StartFarm(flow);
                SaveAndTitle(flow);
                var seed = Read(flow, File.ReadAllText(path)).Seed;
                flow = Launch();
                Choose(flow, FarmFlow.TitleContinue);
                Assert.That(flow.State!.Seed, Is.EqualTo(seed));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void LateDirectionAndDecision([Values(0, 300)] int origin, [Values(30, 60, 120)] int fps,
            [Values("old", "new", "none", "up", "held")] string direction, [Values(false, true)] bool late)
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            flow.Advance(origin);
            void Send(InputButton button, double at, double now)
            {
                flow.Press(button, 2, origin + at);
                if (direction != "held" || button != InputButton.Down) { flow.Release(button, 2, origin + at); }
                flow.Advance(origin + now);
            }

            Send(InputButton.Confirm, 10, 10);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            if (direction != "none")
            {
                Send(direction == "up" ? InputButton.Up : InputButton.Down, direction == "new" ? 10.01 : 1, 10.01);
            }

            for (var i = 1; i <= fps / 2; i++) { flow.Advance(origin + 10 + ((double)i / fps)); }
            var cursor = flow.MenuCursor;
            Send(InputButton.Confirm, late ? 1 : 10.6, 10.6);
            var approved = direction == "new" && !late;
            Assert.That(store.WriteCalls, Is.EqualTo(approved ? 1 : 0));
            Assert.That(cursor, Is.EqualTo(direction == "new" ? 1 : 0));
            Assert.That(flow.Screen, Is.EqualTo(late ? FlowScreen.Confirm : approved ? FlowScreen.Farm : FlowScreen.Title));
            if (!approved) { Assert.That(store.Content, Is.EqualTo(_a)); }

            flow = AppLab.NewFlow(store: store);
            flow.Advance(origin + 20);
            Send(InputButton.Down, 21, 21);
            Send(InputButton.Confirm, 22, 22);
            Assert.That(flow.State!.Day, Is.EqualTo(approved ? 1 : 3));
            Assert.That(flow.State.Seed, Is.EqualTo(approved ? 7 : 11));
        }

        [Test]
        public void ReopenedQuestionTime([Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            flow.Advance(0);
            void Send(InputButton button, double at, double now)
            {
                flow.Press(button, 2, at);
                flow.Release(button, 2, at);
                flow.Advance(now);
            }

            Send(InputButton.Confirm, 10, 10);
            Send(InputButton.Cancel, 11, 11);
            Send(InputButton.Confirm, 12, 12);
            Send(InputButton.Down, 12 + (offset * 0.0001), 22);
            Assert.That(flow.MenuCursor, Is.EqualTo(offset < 0 ? 0 : 1));
            Send(InputButton.Cancel, 11, 22);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Send(InputButton.Cancel, 22, 22);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        [Test]
        public void LatePressBeforeHudOrFocus([Values(false, true)] bool restore)
        {
            var flow = AppLab.NewFlow(store: new ProbeStore { Content = _a });
            void Tap(InputButton button, double time)
            {
                flow.Press(button, 1, time);
                flow.Release(button, 1, time);
                flow.Advance(Math.Max(10, time));
            }

            Tap(InputButton.Confirm, 10);
            flow.MarkConfirmationDrawn(11);
            if (restore)
            {
                flow.OnFocusChanged(false, 11.1);
                flow.OnFocusChanged(true, 12);
                flow.MarkConfirmationDrawn(12);
                flow.OnFocusChanged(true, 13);
            }

            flow.MarkConfirmationDrawn(14);
            var boundary = restore ? 12 : 11;
            Tap(InputButton.Down, boundary - 0.001);
            Assert.That(flow.MenuCursor, Is.Zero);
            Tap(InputButton.Down, boundary);
            Assert.That(flow.MenuCursor, Is.EqualTo(1));
        }

        [Test]
        public void LateManualConfirmAndCancel([Values(false, true)] bool cancel)
        {
            var store = new ProbeStore { Content = _a };
            var flow = AppLab.NewFlow(store: store);
            void Tap(InputButton button, double time = double.NaN)
            {
                flow.Press(button, 3, time);
                flow.Release(button, 3, time);
                flow.FlushIntents();
            }

            Tap(InputButton.Confirm, 10);
            Tap(InputButton.Down, 10);
            Tap(cancel ? InputButton.Cancel : InputButton.Confirm, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(store.WriteCalls, Is.Zero);
            Tap(InputButton.Use);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void PendingDirectionAfterException([Values] bool manual)
        {
            var store = new ProbeStore { Content = _a, WriteThrows = true };
            var flow = AppLab.NewFlow(store: store);
            flow.Press(InputButton.Confirm, time: 10);
            flow.Advance(10);
            flow.Press(InputButton.Down, time: 11);
            flow.Press(InputButton.Confirm, time: 11);
            flow.Press(InputButton.Down, time: 11);
            void Run()
            {
                if (manual) { flow.FlushIntents(); }
                else { flow.Advance(11); }
            }

            Assert.Throws<NotSupportedException>(Run);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            var cursor = flow.MenuCursor;
            Run();
            Assert.That(flow.MenuCursor, Is.EqualTo(cursor));
            Assert.That(store.Content, Is.EqualTo(_a));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void ExceptionWhilePausedDropsTheRest()
        {
            var store = new ProbeStore();
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Pause(flow);
            for (var i = 0; i < FarmFlow.PauseSaveTitle; i++) { AppLab.Tap(flow, InputButton.Down); }
            store.WriteThrows = true;
            flow.Press(InputButton.Confirm);
            flow.Press(InputButton.Cancel);
            Assert.Throws<NotSupportedException>(flow.FlushIntents);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }
    }
}
