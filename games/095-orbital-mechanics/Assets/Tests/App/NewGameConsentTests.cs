using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>読めているセーブを、「最初から」「もう一度」で確かめずに失わない（F22）。確かめた同意は、そのセーブへの最初の 1 回の保存にだけ効く（F25）。</summary>
    public sealed class NewGameConsentTests
    {
        private const string Again = "もう一度";

        private static readonly string _a = Cleared(2);
        private static readonly string _b = Cleared(1, flying: true);
        private static readonly string _complete = Cleared(3);

        private static OrbitFlow Ask(ProbeStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.NewGame);
            Assert.That((flow.Screen, flow.Cursor, store.WriteCalls), Is.EqualTo((FlowScreen.NewGameConfirm, 0, 0)));
            return flow;
        }

        private static OrbitFlow Started(ProbeStore store)
        {
            var flow = Ask(store);
            Yes(flow);
            Assert.That((flow.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Flight, _a, 0)), "始めただけでは書かない");
            return flow;
        }

        /// <summary>自動（達成）か手動（一時停止の「保存する」）で 1 回保存する。例外は受け取って捨てる。</summary>
        private static void Save(OrbitFlow flow, bool auto)
        {
            try
            {
                if (auto) { Achieve(flow); }
                else { Pause(flow, PauseSave); }
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
            {
            }
        }

        private static void Change(ProbeStore store, string change)
        {
            store.Content = change switch { "別のセーブ" => _b, "破損" => Broken, "消失" => null, _ => store.Content };
            store.ReadFailure = change == "読めない" ? Locked : null;
            store.ReadThrows = change == "例外";
        }

        // ---- F22 の再現：失う時点ごと ----

        [Test]
        public void StartingOver_AsksFirst()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(Texts.Continue));
            Pick(flow, Texts.NewGame);
            Assert.That((flow.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.NewGameConfirm, _a, 0)));
        }

        /// <summary>確認で「はい」と答えていない限り、最初の達成でも手動の保存でも置き換わらない。</summary>
        [Test]
        public void WithoutAYes_TheSaveSurvives([Values(true, false)] bool auto)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewGame);
            if (flow.Screen == FlowScreen.Flight) { Save(flow, auto); }
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        [Test]
        public void AfterAYes_TheFirstSaveReplacesIt([Values(true, false)] bool auto)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            Launch(flow);
            Save(flow, auto);
            Assert.That((store.WriteCalls, flow.SaveFailed, flow.UnsavedRecords, flow.HasUnsaved), Is.EqualTo((1, false, 0, false)));
            Assert.That(store.Content, Is.Not.EqualTo(_a));
            if (auto) { Next(flow); }
            else { Resume(flow); }
            AssertSameWorld(Restart(store), flow);

            // 以後は自分のセーブなので、確かめずに書く
            Achieve(flow);
            Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((2, false)));
        }

        [Test]
        public void NoSave_StartsWithoutAsking()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Achieve(flow);
            Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((1, false)));
        }

        // ---- 確認の画面 ----

        [Test]
        public void TheQuestionSaysWhatIsLost()
        {
            var flow = Ask(new ProbeStore(_a));
            Assert.That(flow.ConfirmMessage, Does.StartWith("今あるセーブ：達成 2/3、ミッション 3 発射前、合計飛行時間 "));
            Assert.That(flow.ConfirmMessage.Contains("次の達成か保存で置き換わります", StringComparison.Ordinal), Is.True);
            Assert.That(string.Join("・", flow.CurrentItems), Is.EqualTo("やめる・最初から始める"));
        }

        [Test]
        public void Cancelling_ReturnsToTheSameRow_AndLeavesNoConsent([Values("やめる", "Esc", "クリック")] string way)
        {
            var store = new ProbeStore(_a);
            var flow = Ask(store);
            if (way == "やめる") { No(flow); }
            else if (way == "Esc") { Tap(flow, FlowKey.Back); }
            else
            {
                flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, 0);
                flow.StepOneTick();
            }

            Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor], store.Content), Is.EqualTo((FlowScreen.Title, Texts.NewGame, _a)));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm), "選ぶたびに確かめる");
            No(flow);

            // 続きから遊んでも、同意は残っていない（自分のセーブとしてふつうに書く）
            Pick(flow, Texts.Continue);
            Achieve(flow);
            Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((1, false)));
        }

        [Test]
        public void SaveChangedWhileAsking_DoesNotStart([Values("別のセーブ", "破損", "消失", "読めない", "例外")] string change)
        {
            var store = new ProbeStore(_a);
            var flow = Ask(store);
            Change(store, change);
            var content = store.Content;
            if (change == "例外")
            {
                Assert.That(() => Yes(flow), Throws.Exception);
                Assert.That((flow.Notice!.Contains("読めません", StringComparison.Ordinal), flow.CurrentItems[0]), Is.EqualTo((true, Texts.Reread)));
            }
            else
            {
                Yes(flow);
                Assert.That(flow.Notice, Does.StartWith("始めていません。"));
            }

            Assert.That((flow.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, content, 0)));
            (store.ReadFailure, store.ReadThrows) = (null, false);
            if (change != "別のセーブ") { return; }
            Pick(flow, Texts.NewGame);
            Assert.That(flow.ConfirmMessage, Does.Contain("達成 1/3"), "今あるセーブを改めて確かめる");
        }

        [Test]
        public void EachReadIsComparedOnce()
        {
            var probe = new ProbeStore(_a);
            var store = new ScriptedReadStore(probe);
            store.Script(
                ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_a), // 起動・確認を開く・決める
                ScriptedRead.Loaded(_b)); // 最初の保存の直前
            var flow = NewFlow(store);
            StartOver(flow);
            Achieve(flow);
            Assert.That((store.Remaining, probe.WriteCalls, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((0, 0, true, 1)));
        }

        // ---- 始めた後、最初の保存まで ----

        /// <summary>確かめた相手でなければ書かない。消えただけなら、失うものがないので新しく作る。</summary>
        [Test]
        public void SaveChangedAfterTheStart_IsProtected(
            [Values("別のセーブ", "破損", "消失", "読めない", "例外")] string change, [Values(true, false)] bool auto)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            Launch(flow);
            Change(store, change);
            var content = store.Content;
            Save(flow, auto);
            if (change == "消失")
            {
                Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((1, false)));
                return;
            }

            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((content, 0)));
            var asks = !auto && change is "別のセーブ" or "破損";
            Assert.That(flow.Screen, Is.EqualTo(auto ? FlowScreen.Victory : asks && !auto ? FlowScreen.OverwriteConfirm : FlowScreen.Paused));
            Assert.That(flow.SaveFailed, Is.EqualTo(auto || !asks));
            Assert.That(flow.UnsavedRecords, Is.EqualTo(auto ? 1 : 0));
        }

        /// <summary>試したら同意は消える。確かめたセーブが元どおり残っていても、次の自動保存は保留し、手動でもう一度確かめる。</summary>
        [Test]
        public void ConsentIsGoodForOneAttempt(
            [Values("読めない", "読み込みの例外", "別のセーブ", "書けない", "書き込みの例外", "書けた後の例外")] string trouble, [Values(true, false)] bool auto)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            switch (trouble)
            {
                case "読めない": store.ReadFailure = Locked; break;
                case "読み込みの例外": store.ReadThrows = true; break;
                case "別のセーブ": store.Content = _b; break;
                case "書けない": store.WriteFailure = "容量が足りません"; break;
                case "書き込みの例外": store.WriteThrows = true; break;
                default: store.AfterWrite = () => throw new InvalidOperationException(trouble); break;
            }

            Save(flow, auto);
            if (trouble == "別のセーブ" && !auto) { No(flow); }
            else { Assert.That((flow.SaveFailed, string.IsNullOrEmpty(flow.Notice)), Is.EqualTo((true, false)), "保存できたと見せない"); }

            // 直ったら、確かめたのと同じセーブに戻す
            (store.ReadFailure, store.ReadThrows, store.WriteFailure, store.WriteThrows, store.AfterWrite) = (null, false, null, false, null);
            store.Content = _a;
            var writes = store.WriteCalls;
            if (auto) { Next(flow); }
            else { Resume(flow); }
            var unsaved = flow.UnsavedRecords;
            Achieve(flow);
            Assert.That((store.Content, store.WriteCalls - writes, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((_a, 0, true, unsaved + 1)), "自動保存は保留");
            Next(flow);

            Pause(flow, PauseSave);
            Assert.That((flow.Screen, store.WriteCalls - writes), Is.EqualTo((FlowScreen.OverwriteConfirm, 0)));
            Assert.That(flow.ConfirmMessage, Does.Contain("失うセーブ：達成 2/3"));
            Yes(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed, flow.UnsavedRecords, flow.Notice), Is.EqualTo((1, false, 0, "保存しました。")));
            Resume(flow);
            Achieve(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed), Is.EqualTo((2, false)), "書けた後はふつうの保存");
        }

        /// <summary>一時的に読めなくなった後に消えたら、「元から無い」とはみなさない。</summary>
        [Test]
        public void VanishingAfterAFailedRead_IsProtected()
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            store.ReadFailure = Locked;
            AchieveAndNext(flow);
            (store.ReadFailure, store.Content) = (null, null);
            AchieveAndNext(flow);
            Assert.That((flow.Existing, store.WriteCalls, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((ExistingSave.Vanished, 0, true, 2)));
            Pause(flow, PauseSave);
            Yes(flow);
            Assert.That((store.WriteCalls, flow.UnsavedRecords), Is.EqualTo((1, 0)));
        }

        /// <summary>再確認の間に相手が替わったら書かない。答えは 1 回だけ。</summary>
        [Test]
        public void AskingAgain_IsAlsoBoundToTheExplainedSave([Values(PauseSave, PauseSaveAndTitle)] int item)
        {
            var store = new ProbeStore(_a) { WriteFailure = "容量が足りません" };
            var flow = Started(store);
            AchieveAndNext(flow);
            store.WriteFailure = null;
            Pause(flow, item);
            store.Content = _b;
            Yes(flow);
            Assert.That((flow.Screen, store.Content, flow.SaveFailed, flow.Notice), Is.EqualTo((FlowScreen.Paused, _b, true, Texts.SaveChanged)));
            Pick(flow, item);
            Assert.That(flow.ConfirmMessage, Does.Contain("失うセーブ：達成 1/3"));
            No(flow);
            Assert.That((store.Content, flow.UnsavedRecords), Is.EqualTo((_b, 1)));
            Pick(flow, item);
            Yes(flow);
            Assert.That((store.Content == _b, flow.Screen), Is.EqualTo((false, item == PauseSave ? FlowScreen.Paused : FlowScreen.Title)));
        }

        // ---- 使わなかった同意 ----

        [Test]
        public void UnusedConsent_DoesNotOutliveTheWorld([Values("最初から", "つづきから")] string next)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            Pause(flow, PauseTitle);
            Assert.That((flow.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, _a, 0)), "何も失わないので、確かめずに戻る");
            Pick(flow, next);
            if (next == Texts.NewGame)
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
                return;
            }

            Achieve(flow);
            Assert.That((store.WriteCalls, flow.SaveFailed, flow.AllCleared), Is.EqualTo((1, false, true)), "続きの進行のセーブとして書く");
        }

        /// <summary>捨てた進行の同意も、失敗して残った「前のセーブ」の印も、次の進行に持ち越さない。</summary>
        [Test]
        public void DiscardedWorld_LeavesNothingBehind([Values(true, false)] bool tried)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            if (tried)
            {
                store.WriteFailure = "容量が足りません";
                AchieveAndNext(flow);
                store.WriteFailure = null;
            }
            else { Launch(flow); }

            Pause(flow, PauseTitle);
            Yes(flow);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Title, _a)));
            StartOver(flow);
            Assert.That(flow.Notice, Is.Null);
            Achieve(flow);
            Assert.That((flow.SaveFailed, store.Content == _a), Is.EqualTo((false, false)), "新しい同意は 1 回効く");
        }

        /// <summary>始めた後の保存に失敗して捨てても、元のセーブを「つづきから」で続ければ、ふつうに自動保存する。</summary>
        [Test]
        public void ContinuingAfterADiscardedWorld_SavesAsUsual([Values(true, false)] bool replaced)
        {
            var store = new ProbeStore(_a) { WriteFailure = "容量が足りません" };
            var flow = Started(store);
            AchieveAndNext(flow);
            store.WriteFailure = null;
            if (replaced) { store.Content = _b; }
            Pause(flow, PauseTitle);
            Yes(flow);
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Flight, 0)));
            var writes = store.WriteCalls;
            Achieve(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed, flow.Notice), Is.EqualTo((1, false, default(string))));
        }

        /// <summary>確かめ直した答えも 1 回だけ。その書き込みが失敗したら、次の自動保存は保留する。</summary>
        [Test]
        public void AskingAgain_IsGoodForOneAttempt([Values("書けない", "例外")] string trouble)
        {
            var store = new ProbeStore(_a) { WriteFailure = "容量が足りません" };
            var flow = Started(store);
            AchieveAndNext(flow);
            Pause(flow, PauseSave);
            store.WriteThrows = trouble == "例外";
            if (store.WriteThrows) { Assert.That(() => Yes(flow), Throws.Exception); }
            else { Yes(flow); }
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, true)));
            (store.WriteFailure, store.WriteThrows) = (null, false);
            var writes = store.WriteCalls;
            Resume(flow);
            Achieve(flow);
            Assert.That((store.Content, store.WriteCalls - writes, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((_a, 0, true, 2)));
        }

        // ---- 結果画面の「もう一度」 ----

        /// <summary>今の進行で保存できた記録がそのまま残っていれば、従来どおり確かめない。</summary>
        [Test]
        public void ReplayingAfterMyOwnSave_DoesNotAsk([Values("自動保存", "再試行", "再確認")] string saved)
        {
            var store = new ProbeStore(_a);
            var flow = Started(store);
            AchieveAndNext(flow);
            AchieveAndNext(flow);
            if (saved != "自動保存") { store.WriteFailure = "容量が足りません"; }
            AchieveAndNext(flow);
            store.WriteFailure = null;
            if (flow.SaveFailed) { Pick(flow, "保存を再試行"); }
            var record = store.Content;
            Pick(flow, Again);
            Assert.That((flow.Screen, flow.Notice, store.Content), Is.EqualTo((FlowScreen.Flight, default(string), record)), "始めただけでは書かない");
            Achieve(flow);
            Assert.That((flow.SaveFailed, store.Content == record), Is.EqualTo((false, false)));
        }

        /// <summary>前からあったセーブを読んだだけの結果画面では、連打で失わないように確かめる。</summary>
        [Test]
        public void ReplayingALoadedRecord_Asks()
        {
            var store = new ProbeStore(_complete);
            var flow = Restart(store);
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.Screen, flow.ConfirmMessage.Contains("全ミッション達成", StringComparison.Ordinal)), Is.EqualTo((FlowScreen.NewGameConfirm, true)));
            No(flow);
            Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor], flow.AllCleared, store.Content), Is.EqualTo((FlowScreen.Result, Again, true, _complete)));
            StartOver(flow, Again);
            Achieve(flow);
            Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((1, false)));
        }

        /// <summary>結果画面にいる間に別のセーブに替わっていたら、確かめるか、守ったまま始める。</summary>
        [Test]
        public void ReplayingWhenTheFileChanged_ProtectsIt([Values("別のセーブ", "破損", "消失", "読めない", "例外")] string change, [Values(true, false)] bool resaved)
        {
            var store = new ProbeStore { WriteFailure = resaved ? "容量が足りません" : null };
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < 3; i++) { AchieveAndNext(flow); }
            if (resaved)
            {
                store.WriteFailure = null;
                Pick(flow, "保存を再試行");
            }

            var writes = store.WriteCalls;
            Change(store, change);
            var content = store.Content;
            if (change == "例外")
            {
                Assert.That(() => Pick(flow, Again), Throws.Exception);
                Assert.That((flow.Screen, flow.AllCleared, store.Content), Is.EqualTo((FlowScreen.Result, true, content)));
                return;
            }

            Pick(flow, Again);
            Assert.That(flow.Screen, Is.EqualTo(change == "別のセーブ" ? FlowScreen.NewGameConfirm : FlowScreen.Flight));
            if (change == "別のセーブ")
            {
                No(flow);
                Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor]), Is.EqualTo((FlowScreen.Result, Again)), "済んだ行が消えても、同じ項目に戻る");
                store.Content = _a;
                Pick(flow, Again);
                store.Content = _b;
                Yes(flow);
                Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Result, _b)));
                return;
            }

            Achieve(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed), Is.EqualTo(change == "消失" ? (1, false) : (0, true)));
            if (change != "消失") { Assert.That(store.Content, Is.EqualTo(content)); }
        }

        /// <summary>3 つの達成を自分で保存し、「もう一度」で確かめずに始めたところ。</summary>
        private static OrbitFlow Replayed(ProbeStore store, out string record)
        {
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < 3; i++) { AchieveAndNext(flow); }
            record = store.Content!;
            Pick(flow, Again);
            Assert.That((flow.Screen, flow.Notice, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Flight, default(string), record, 3)));
            return flow;
        }

        /// <summary>「もう一度」の後、最初の保存までに入れ替わったセーブは置き換えない。消えただけなら新しく作る。</summary>
        [Test]
        public void SaveChangedAfterReplaying_IsProtected(
            [Values("別のセーブ", "破損", "消失", "読めない", "例外")] string change, [Values(true, false)] bool auto)
        {
            var store = new ProbeStore();
            var flow = Replayed(store, out _);
            Launch(flow);
            Change(store, change);
            var content = store.Content;
            Save(flow, auto);
            if (change == "消失")
            {
                Assert.That((store.WriteCalls, flow.SaveFailed), Is.EqualTo((4, false)));
                return;
            }

            Assert.That((store.Content, store.WriteCalls, flow.UnsavedRecords), Is.EqualTo((content, 3, auto ? 1 : 0)));
            var asks = !auto && change is "別のセーブ" or "破損";
            Assert.That(flow.Screen, Is.EqualTo(auto ? FlowScreen.Victory : asks ? FlowScreen.OverwriteConfirm : FlowScreen.Paused));
        }

        /// <summary>「もう一度」の同意も 1 回だけ。失敗したら、前の記録は確かめ直すまで残る（ほかのプログラムがなくても起きる）。</summary>
        [Test]
        public void ReplayIsGoodForOneAttempt(
            [Values("読めない", "読み込みの例外", "書けない", "書き込みの例外")] string trouble, [Values(true, false)] bool auto)
        {
            var store = new ProbeStore();
            var flow = Replayed(store, out var record);
            switch (trouble)
            {
                case "読めない": store.ReadFailure = Locked; break;
                case "読み込みの例外": store.ReadThrows = true; break;
                case "書けない": store.WriteFailure = "容量が足りません"; break;
                default: store.WriteThrows = true; break;
            }

            Save(flow, auto);
            Assert.That((flow.SaveFailed, store.Content), Is.EqualTo((true, record)));
            (store.ReadFailure, store.ReadThrows, store.WriteFailure, store.WriteThrows) = (null, false, null, false);
            var writes = store.WriteCalls;
            if (auto) { Next(flow); }
            else { Resume(flow); }
            AchieveAndNext(flow);
            Assert.That((store.Content, store.WriteCalls - writes, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((record, 0, true, auto ? 2 : 1)), "自動保存は保留");

            Pause(flow, PauseSave);
            Assert.That((flow.Screen, flow.ConfirmMessage.Contains("失うセーブ：全ミッション達成", StringComparison.Ordinal)), Is.EqualTo((FlowScreen.OverwriteConfirm, true)));
            Yes(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((1, false, 0)));
            Resume(flow);
            Achieve(flow);
            Assert.That((store.WriteCalls - writes, flow.SaveFailed), Is.EqualTo((2, false)), "書けた後はふつうの保存");
        }

        /// <summary>保存しないまま離れたら、「もう一度」の同意は残らない。</summary>
        [Test]
        public void UnusedReplay_DoesNotOutliveTheWorld()
        {
            var store = new ProbeStore();
            var flow = Replayed(store, out var record);
            Pause(flow, PauseTitle);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Title, record)));
            Pick(flow, Texts.NewGame);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.NewGameConfirm, 3)));
        }

        // ---- 「もう一度」の確認で見つけたセーブ（F28） ----

        private static OrbitFlow ResultScreen(bool loaded, out ProbeStore store)
        {
            store = new ProbeStore(loaded ? _complete : null);
            if (loaded) { return Restart(store); }
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < 3; i++) { AchieveAndNext(flow); }
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Result, false, 3)));
            return flow;
        }

        /// <summary>
        /// 「もう一度」の確認で見つけた別のセーブは、やめた後も、開始を拒否された後も、確かめるまで置き換えない。
        /// この状態の結果画面には保存の項目がなく、書けるのは公開の SaveNow だけ（通常の UI からは届かない）。
        /// </summary>
        [Test]
        public void ASaveFoundByTheQuestion_StaysProtected([Values("やめる", "Cに替わって拒否", "やめてからCに替わる")] string scene, [Values] bool loaded)
        {
            var flow = ResultScreen(loaded, out var store);
            var (writes, mine) = (store.WriteCalls, store.Content);
            store.Content = _b;
            Pick(flow, Again);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
            if (scene == "Cに替わって拒否")
            {
                store.Content = _a;
                Yes(flow);
            }
            else { No(flow); }

            if (scene == "やめてからCに替わる") { store.Content = _a; }
            var other = scene == "やめる" ? _b : _a;
            Assert.That((flow.Screen, flow.AllCleared, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, true, false, false)));
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { Again, "タイトルへ" }), "通常の UI に保存の項目はない");
            for (var i = 0; i < 2; i++)
            {
                Assert.That((flow.SaveNow(), store.WriteCalls, store.Content), Is.EqualTo((false, writes, other)), $"{i}");
            }

            Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((true, Texts.HeldByTheOldSave)));
            Pick(flow, "保存を再試行");
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, writes)), "手動の保存は確かめる");
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Result, false, writes + 1, mine)), "達成は残っていて、確かめれば保存できる");
        }

        /// <summary>やめた後にもう一度選んで確かめたら、その相手への最初の 1 回だけ置き換える。見つけたことは、同意を減らしも増やしもしない。</summary>
        [Test]
        public void AskingAgainAfterACancel_AgreesOnce([Values("書ける", "書けない", "例外")] string trouble)
        {
            var flow = ResultScreen(false, out var store);
            store.Content = _b;
            Pick(flow, Again);
            No(flow);
            StartOver(flow, Again);
            var writes = store.WriteCalls;
            store.WriteFailure = trouble == "書けない" ? "容量が足りません" : null;
            store.WriteThrows = trouble == "例外";
            Save(flow, auto: true);
            (store.WriteFailure, store.WriteThrows) = (null, false);
            var saved = trouble == "書ける";
            Assert.That((store.WriteCalls, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((writes + 1, !saved, saved ? 0 : 1)));
            Assert.That(flow.SaveNow(), Is.EqualTo(saved), "失敗した後は保留する");
            Assert.That(store.Content == _b, Is.EqualTo(!saved));
        }

        /// <summary>見つけた別のセーブが、自分の書いた記録に戻った。「もう一度」は今までどおり確かめずに始まり、やめた後の保存も止めない。</summary>
        [Test]
        public void WhenMyRecordComesBack_ItIsMineAgain([Values] bool replay)
        {
            var flow = ResultScreen(false, out var store);
            var mine = store.Content;
            store.Content = _b;
            Pick(flow, Again);
            store.Content = mine;
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Result, false)), "B について答えたので、始めない");
            if (!replay)
            {
                Assert.That((flow.SaveNow(), store.Content), Is.EqualTo((true, mine)));
                return;
            }

            Pick(flow, Again);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
            Achieve(flow);
            Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((false, 4)));
        }

        /// <summary>続きから読んだ記録がそのまま残っていれば、確認をやめても、その記録は今の進行のもの。</summary>
        [Test]
        public void ALoadedRecordThatDidNotChange_IsStillMineAfterACancel()
        {
            var flow = ResultScreen(true, out var store);
            Pick(flow, Again);
            No(flow);
            Assert.That((flow.SaveNow(), store.Content), Is.EqualTo((true, _complete)));
        }

        /// <summary>見つけた後の読み直しが例外で抜けても、守りは残る。原因がなくなれば、もう一度確かめられる。</summary>
        [Test]
        public void AReadExceptionAfterTheDiscovery_KeepsTheProtection()
        {
            var flow = ResultScreen(false, out var store);
            var writes = store.WriteCalls;
            store.Content = _b;
            Pick(flow, Again);
            No(flow);
            store.ReadThrows = true;
            Assert.That(() => Pick(flow, Again), Throws.TypeOf<NotSupportedException>());
            Assert.That(() => flow.SaveNow(), Throws.TypeOf<NotSupportedException>());
            store.ReadThrows = false;
            Assert.That((flow.Screen, flow.SaveNow(), store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Result, false, writes, _b)));
            Pick(flow, "保存を再試行");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        /// <summary>
        /// 進行を捨てて（か、保存して）タイトルへ戻った後と、起動した直後は、保存する進行がない。
        /// 公開の SaveNow を呼んでも、捨てた進行や空の進行で既存のセーブを置き換えず、読み書きも知らせもしない（通常の UI からは届かない）。
        /// </summary>
        [Test]
        public void WithoutAWorld_SaveNowDoesNothing(
            [Values("起動した直後", "捨てた後", "保存した後")] string scene, [Values("別のセーブ", "そのまま", "消失")] string change, [Values] bool howTo)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            if (scene != "起動した直後")
            {
                Pick(flow, Texts.Continue);
                store.WriteFailure = scene == "捨てた後" ? "容量が足りません" : null;
                AchieveAndNext(flow);
                store.WriteFailure = null;
                Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Result, scene == "捨てた後")));
                Change(store, change);
                Pick(flow, flow.CurrentItems.Length - 1);
                if (scene == "捨てた後") { Yes(flow); }
            }
            else { Change(store, change); }

            if (howTo) { Pick(flow, Texts.HowTo); }
            var before = (flow.Screen, flow.Notice, flow.SaveFailed, flow.MenuVersion, store.Content, store.ReadCalls, store.WriteCalls);
            flow.TakeEvents();
            Assert.That(flow.Screen, Is.EqualTo(howTo ? FlowScreen.HowTo : FlowScreen.Title));
            for (var i = 0; i < 2; i++) { Assert.That(flow.SaveNow(), Is.False); }
            Assert.That((flow.Screen, flow.Notice, flow.SaveFailed, flow.MenuVersion, store.Content, store.ReadCalls, store.WriteCalls), Is.EqualTo(before));
            Assert.That(flow.TakeEvents(), Is.Empty);
        }

        // ---- 後から見つかったセーブ ----

        /// <summary>
        /// 後から見つかったセーブでは、「最初から」は確かめずに始まるが、守られたまま。自動保存は保留し、手動の保存で上書きを確かめる。
        /// 「つづきから」を先に勧めるのは、タイトルへ入り直すか、読み直しを選んだときだけ。
        /// </summary>
        [Test]
        public void FoundSave_StartsAtOnce_ButStaysProtected([Values("起動後に現れた", "読めなかった", "読み直した", "あそびかたから戻った", "確認中に読めなくなった")] string how)
        {
            var store = new ProbeStore(how == "起動後に現れた" ? null : _a) { ReadFailure = how is "起動後に現れた" or "確認中に読めなくなった" ? null : Locked };
            var flow = NewFlow(store);
            if (how == "確認中に読めなくなった")
            {
                Pick(flow, Texts.NewGame);
                store.ReadFailure = Locked;
                Yes(flow);
            }

            (store.Content, store.ReadFailure) = (_a, null);
            if (how == "読み直した") { Pick(flow, Texts.Reread); }
            if (how == "あそびかたから戻った")
            {
                Pick(flow, Texts.HowTo);
                Tap(flow, FlowKey.Back);
            }

            var offered = how is "読み直した" or "あそびかたから戻った";
            Assert.That((flow.Screen, Array.IndexOf(flow.CurrentItems, Texts.Continue) >= 0, flow.FoundSave), Is.EqualTo((FlowScreen.Title, offered, offered)));
            StartNew(flow);
            Assert.That((flow.FoundSave, flow.Notice, store.WriteCalls), Is.EqualTo((true, Texts.HoldingFromStart, 0)));
            AchieveAndNext(flow);
            Assert.That((flow.SaveFailed, flow.UnsavedRecords, store.WriteCalls, store.Content), Is.EqualTo((true, 1, 0, _a)));
            Pause(flow, PauseSave);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, 0)));
            No(flow);
            Assert.That((store.Content, flow.UnsavedRecords), Is.EqualTo((_a, 1)));
        }

        // ---- 未保存の数え方 ----

        /// <summary>保留の間の達成は数え続け、保存できないままの結果画面からは、確かめずに捨てない。</summary>
        [Test]
        public void HeldRecordsAreCounted_UntilASaveSucceeds()
        {
            var store = new ProbeStore(_a) { WriteFailure = "容量が足りません" };
            var flow = Started(store);
            AchieveAndNext(flow);
            store.WriteFailure = null;
            AchieveAndNext(flow);
            Assert.That(flow.Notice, Is.EqualTo(Texts.HeldByTheOldSave));
            AchieveAndNext(flow);
            Assert.That((flow.Screen, flow.UnsavedRecords, flow.SaveFailed, store.Content), Is.EqualTo((FlowScreen.Result, 3, true, _a)));
            Assert.That(Array.IndexOf(flow.CurrentItems, Again), Is.EqualTo(-1), "保存できるまで「もう一度」は出ない");
            Pick(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            No(flow);
            Pick(flow, "保存を再試行");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Yes(flow);
            Assert.That((flow.UnsavedRecords, flow.SaveFailed, flow.CurrentItems[0]), Is.EqualTo((0, false, "保存しました")));
        }

        /// <summary>前のセーブが始めたばかりの進行と同じ文字列でも、保存したことにはしない。</summary>
        [Test]
        public void IdenticalContent_IsNotTreatedAsSaved()
        {
            var same = Cleared(0);
            var store = new ProbeStore(same);
            var flow = NewFlow(store);
            StartOver(flow);
            Assert.That((flow.HasUnsaved, flow.Notice, store.WriteCalls), Is.EqualTo((false, default(string), 0)));
            store.WriteFailure = "容量が足りません";
            Pause(flow, PauseSave);
            Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((true, 1)), "書けていないのに「保存しました」と言わない");
            store.WriteFailure = null;
            Pick(flow, PauseSave);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm), "同意は済んでいるので、もう一度確かめる");
            Tap(flow, FlowKey.Back);
            Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((true, 1)));
        }

        // ---- 入力 ----

        [Test]
        public void InputsInOneFrame_DoNotAnswerTheQuestion([Values(true, false)] bool mouse)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Down);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            if (mouse)
            {
                flow.MenuClick(time, 1);
                flow.MenuClick(time, 1);
            }
            else
            {
                foreach (var key in new[] { FlowKey.Confirm, FlowKey.Right, FlowKey.Confirm })
                {
                    flow.Key(time, key, true, 9);
                    flow.Key(time, key, false, 9);
                }
            }

            flow.StepOneTick();
            Assert.That((flow.Screen, flow.Cursor, store.WriteCalls), Is.EqualTo((FlowScreen.NewGameConfirm, 0, 0)));
        }

        [Test]
        public void HoldingOrMashingConfirm_NeverStarts([Values(true, false)] bool hold)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Down);
            for (var i = 0; i < 120; i++)
            {
                if (hold && i == 0) { flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Confirm, true, 9); }
                if (hold) { flow.StepOneTick(); }
                else { Tap(flow, FlowKey.Confirm); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm).Or.EqualTo(FlowScreen.Title));
            }

            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((_a, 0)));
        }

        [Test]
        public void FocusLossDropsTheWaitingAnswer()
        {
            var store = new ProbeStore(_a);
            var flow = Ask(store);
            Tap(flow, FlowKey.Right);
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Confirm, true, 9);
            flow.FocusLost();
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
        }

        [Test]
        public void LongReasonIsCut()
        {
            var store = new ProbeStore(_a);
            var flow = Ask(store);
            store.ReadFailure = new string('長', 2000);
            Yes(flow);
            Assert.That(flow.Notice!.Length, Is.LessThan(300));
        }

        // ---- ゲームへの影響 ----

        /// <summary>前のセーブの有無・保存の成否・例外に依らず、同じ操縦で同じ飛行になる。</summary>
        [Test]
        public void ConsentNeverChangesTheFlight()
        {
            List<string> Fly(ProbeStore store, bool over)
            {
                var flow = NewFlow(store);
                if (over) { StartOver(flow); }
                else { StartNew(flow); }
                var trace = new List<string>();
                void Note() => trace.Add($"{flow.Screen},{flow.Mission},{flow.Ship.Hash()},{flow.TotalFlightTicks},{flow.HoldCount}");
                while (flow.Screen != FlowScreen.Result)
                {
                    Tap(flow, FlowKey.ThrustToggle);
                    flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, true, 9);
                    for (var i = 0; i < 200; i++)
                    {
                        flow.StepOneTick();
                        Note();
                    }

                    flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, false, 9);
                    Achieve(flow);
                    Note();
                    Next(flow);
                    Note();
                }

                return trace;
            }

            var fresh = Fly(new ProbeStore(), false);
            Assert.That(Fly(new ProbeStore(_a), true), Is.EqualTo(fresh));
            Assert.That(Fly(new ProbeStore(_a) { WriteFailure = "書けない" }, true), Is.EqualTo(fresh));
        }
    }
}
