using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>F23：保存の途中で保存領域が例外を投げても、保存できていないことが分かる。遊びの進み方は、失敗を値で返したときと同じ。</summary>
    public sealed class SaveExceptionTests
    {
        private const long T0 = 1_700_000_000;
        private const string Broken = "kind=incremental\nversion=1\nこわれた本文\n";
        private const string Success = "セーブしました。";

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        private static IncrementalFlow NewFlow(ProbeStore store, FakeClock? clock = null, decimal? goal = null)
        {
            var config = IncrementalConfig.CreateDefault();
            if (goal != null) { config.GoalAmount = goal.Value; }
            return new IncrementalFlow(config, store, clock ?? new FakeClock(T0));
        }

        /// <summary>受付停止を過ごしてから操作する。</summary>
        private static bool Do(IncrementalFlow flow, Intent intent)
        {
            for (var i = 0; i < 4 && !flow.IsInputReady; i++) { flow.StepRealTime(0.25f); }
            return flow.Apply(intent);
        }

        private static void Throws(ProbeStore store, Action operation)
        {
            var error = Assert.Throws<NotSupportedException>(() => operation());
            Assert.That(error, Is.SameAs(store.LastInjected), "元の例外をそのまま伝える");
        }

        private static void AssertUnsaved(string notice)
        {
            Assert.That(Has(notice, "保存できていません"), Is.True, $"「{notice}」");
            Assert.That(Has(notice, Success), Is.False);
        }

        // ---- 手動の保存 ----

        [Test]
        public void ManualSaveException_SaysTheProgressIsNotSaved(
            [Values("なし", "成功", "失敗", "例外", "拒否")] string before, [Values(ScreenState.Playing, ScreenState.Paused)] ScreenState screen)
        {
            var store = new ProbeStore();
            var clock = new FakeClock(T0);
            var flow = NewFlow(store, clock);
            flow.Apply(Intent.StartNew());
            flow.Apply(Intent.ClickProduce());
            if (screen == ScreenState.Paused) { flow.Apply(Intent.Pause()); }
            switch (before)
            {
                case "成功":
                    flow.Apply(Intent.ManualSave());
                    break;
                case "失敗":
                    store.WriteFailure = "満杯";
                    flow.Apply(Intent.ManualSave());
                    Assert.That(Has(flow.StatusMessage, "満杯"), Is.True);
                    store.WriteFailure = null;
                    break;
                case "例外":
                    store.ThrowAtWrite = 1;
                    Throws(store, () => flow.Apply(Intent.ManualSave()));
                    break;
                case "拒否":
                    flow.Apply(Intent.BuyFacility(0));
                    break;
            }

            var (hash, content) = (flow.Game!.ComputeHash(), store.Content);
            clock.Advance(30);
            store.ThrowAtWrite = 1;
            Throws(store, () => flow.Apply(Intent.ManualSave()));
            AssertUnsaved(flow.StatusMessage);
            Assert.That(Has(flow.StatusMessage, "満杯"), Is.False, "前の失敗の理由は、今の理由ではない");
            Assert.That(flow.ConsumeEvent(), Is.Not.EqualTo(FlowEventKind.Saved));
            Assert.That((flow.Screen, flow.Game!.ComputeHash(), store.Content), Is.EqualTo((screen, hash, content)));

            Assert.That(flow.Apply(Intent.ManualSave()), Is.True);
            Assert.That((flow.StatusMessage, flow.ConsumeEvent()), Is.EqualTo((Success, FlowEventKind.Saved)));
        }

        /// <summary>守りを確かめる読み込みで起きても同じ。</summary>
        [Test]
        public void ReadExceptionBeforeWriting_IsUnsavedToo()
        {
            var store = new ProbeStore(Broken) { ReadFailure = "使用中" };
            var flow = NewFlow(store);
            Do(flow, Intent.StartNew());
            store.ReadFailure = null;
            store.ReadThrows = true;
            Throws(store, () => flow.Apply(Intent.ManualSave()));
            AssertUnsaved(flow.StatusMessage);
            Assert.That((flow.Screen, store.Content, store.WriteCalls), Is.EqualTo((ScreenState.Playing, Broken, 0)));
        }

        // ---- 自動の保存 ----

        [Test]
        public void AutoSaveException_IsShown_AndTheNextSuccessClearsIt([Values("購入", "時間", "中断")] string by)
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            flow.Apply(Intent.StartNew());
            for (var i = 0; i < 40; i++) { flow.Apply(Intent.ClickProduce()); }
            store.WriteThrows = true;
            Throws(store, () =>
            {
                switch (by)
                {
                    case "購入": flow.Apply(Intent.BuyFacility(0)); break;
                    case "時間": flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks); break;
                    default: flow.Apply(Intent.AutoSave()); break;
                }
            });
            AssertUnsaved(flow.StatusMessage);
            Assert.That(flow.Game!.OwnedCount(0), Is.EqualTo(by == "購入" ? 1 : 0), "買った物は失わない");

            store.WriteThrows = false;
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks);
            Assert.That(flow.StatusMessage, Is.Empty, "保存できたら、できていない案内を残さない");
            Assert.That(store.Content, Is.EqualTo(IncrementalSaveCodec.Encode(flow.Game)));
        }

        /// <summary>裏で成功した保存は、関係のない案内を消さず、成功の音も出さない。</summary>
        [Test]
        public void SilentSuccess_KeepsOtherMessages()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            flow.Apply(Intent.StartNew());
            flow.Apply(Intent.BuyFacility(0));
            var refused = flow.StatusMessage;
            Assert.That(refused, Is.Not.Empty);
            var writes = store.SuccessfulWrites;
            flow.ConsumeEvent();
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks);
            Assert.That((flow.StatusMessage, flow.ConsumeEvent(), store.SuccessfulWrites), Is.EqualTo((refused, FlowEventKind.None, writes + 1)));

            for (var i = 0; i < 15; i++) { flow.Apply(Intent.ClickProduce()); }
            flow.Apply(Intent.BuyFacility(0));
            Assert.That(Has(flow.StatusMessage, "購入しました"), Is.True);
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.Purchased));
        }

        /// <summary>1 回の失敗で知らせるのは 1 回だけ。</summary>
        [Test]
        public void OneFailureIsToldOnce()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            flow.Apply(Intent.StartNew());
            store.WriteFailure = "満杯";
            Assert.That(flow.Apply(Intent.ManualSave()), Is.False);
            Assert.That((flow.StatusMessage, flow.ConsumeEvent(), flow.ConsumeEvent()), Is.EqualTo(("保存に失敗しました：満杯", FlowEventKind.Refused, FlowEventKind.None)));
        }

        // ---- 結果画面 ----

        [Test]
        public void ResultIsNotShownAsSavedAfterAnException([Values(true, false)] bool savedBefore)
        {
            var store = new ProbeStore();
            var flow = NewFlow(store, goal: 3m);
            flow.Apply(Intent.StartNew());
            flow.Apply(Intent.ClickProduce());
            flow.Apply(Intent.ClickProduce());
            store.WriteThrows = !savedBefore;
            if (savedBefore) { flow.Apply(Intent.ClickProduce()); }
            else { Throws(store, () => flow.Apply(Intent.ClickProduce())); }
            Assert.That((flow.Screen, flow.IsResultSaved), Is.EqualTo((ScreenState.Result, savedBefore)));
            if (savedBefore)
            {
                store.WriteThrows = true;
                Throws(store, () => Do(flow, Intent.ManualSave()));
            }

            Assert.That(flow.IsResultSaved, Is.False);
            AssertUnsaved(flow.ResultSaveNotice);
            store.WriteThrows = false;
            Assert.That(Do(flow, Intent.ManualSave()), Is.True);
            Assert.That((flow.IsResultSaved, flow.ResultSaveNotice), Is.EqualTo((true, "")));
        }

        // ---- 確認 ----

        /// <summary>「はい」の後の例外でも、元の画面へ戻って未保存と分かる。同意は使い切り、次は確かめ直す。</summary>
        [Test]
        public void ExceptionAfterYes_IsUnsaved_AndTheConsentIsGone(
            [Values(ConfirmKind.Save, ConfirmKind.SaveAndReturnToTitle, ConfirmKind.StartNew)] ConfirmKind kind, [Values] bool reading)
        {
            var store = new ProbeStore(Broken);
            var clock = new FakeClock(T0);
            var flow = NewFlow(store, clock);
            var from = ScreenState.Title;
            var ask = Intent.StartNew();
            if (kind != ConfirmKind.StartNew)
            {
                store.ReadFailure = "使用中";
                Do(flow, Intent.RereadSave());
                Do(flow, Intent.StartNew());
                store.ReadFailure = null;
                flow.Apply(Intent.ClickProduce());
                if (kind == ConfirmKind.SaveAndReturnToTitle) { flow.Apply(Intent.Pause()); }
                (from, ask) = (flow.Screen, kind == ConfirmKind.Save ? Intent.ManualSave() : Intent.SaveAndReturnToTitle());
            }

            Do(flow, ask);
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((ScreenState.Confirm, kind)));
            var (game, hash) = (flow.Game, flow.Game?.ComputeHash());
            clock.Advance(5);
            store.ReadThrows = reading;
            store.WriteThrows = !reading;
            Throws(store, () => Do(flow, Intent.ConfirmYes()));
            AssertUnsaved(flow.StatusMessage);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((from, Broken)));
            Assert.That(flow.Game, Is.SameAs(game));
            Assert.That(flow.Game?.ComputeHash(), Is.EqualTo(hash));

            store.ReadThrows = store.WriteThrows = false;
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.False, "前の同意では書かない");
            Assert.That(store.Content, Is.EqualTo(Broken));
            Do(flow, ask);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm), "確かめ直す");
            Assert.That(Do(flow, Intent.ConfirmYes()), Is.True);
            Assert.That(store.SuccessfulWrites, Is.EqualTo(1));
            Assert.That(flow.StatusMessage, Is.EqualTo(kind == ConfirmKind.Save ? Success : ""));
        }

        [Test]
        public void SaveAndReturnToTitleException_KeepsTheGame()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            flow.Apply(Intent.StartNew());
            flow.Apply(Intent.ClickProduce());
            flow.Apply(Intent.Pause());
            var game = flow.Game;
            store.WriteThrows = true;
            Throws(store, () => flow.Apply(Intent.SaveAndReturnToTitle()));
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Paused));
            Assert.That(flow.Game, Is.SameAs(game));
            AssertUnsaved(flow.StatusMessage);
            store.WriteThrows = false;
            Assert.That(flow.Apply(Intent.SaveAndReturnToTitle()), Is.True);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((ScreenState.Title, IncrementalSaveCodec.Encode(game!))));
        }

        // ---- 時間と精算 ----

        /// <summary>「続きから」の精算を書く途中の例外：始めずに理由を出し、書けた 1 回だけ精算する。</summary>
        [Test]
        public void SettlementException_IsExplained_AndPaidExactlyOnce([Values(1, 3)] int failures)
        {
            var original = OverwriteRegressionTests.ProgressedSave(T0);
            var store = new ProbeStore(original);
            var clock = new FakeClock(T0 + 600);
            var flow = NewFlow(store, clock);
            store.WriteThrows = true;
            for (var i = 0; i < failures; i++)
            {
                Throws(store, () => Do(flow, Intent.ContinueSave()));
                Assert.That((flow.Screen, flow.Game, store.Content), Is.EqualTo((ScreenState.Title, (IncrementalGame?)null, original)));
                Assert.That(Has(flow.StatusMessage, "読み込みを中止しました"), Is.True, $"「{flow.StatusMessage}」");
            }

            store.WriteThrows = false;
            Assert.That(Do(flow, Intent.ContinueSave()), Is.True);
            var reference = NewFlow(new ProbeStore(original), new FakeClock(T0 + 600));
            Do(reference, Intent.ContinueSave());
            Assert.That((flow.Game!.ComputeHash(), flow.StatusMessage), Is.EqualTo((reference.Game!.ComputeHash(), "")));
            Assert.That(flow.LastOfflineResult!.Value.AppliedSeconds, Is.EqualTo(600));
        }

        /// <summary>同じ操作と時計なら、保存が成功・失敗・例外のどれでも、生産・購入・時間の進み方は同じ。</summary>
        [Test]
        public void ProgressIsTheSame_WhetherSavingSucceedsFailsOrThrows([Values(1f / 60, 0.05f, 0.25f)] float frame)
        {
            (string Progress, uint Hash, string Reloaded) Play(string how)
            {
                var store = new ProbeStore();
                var clock = new FakeClock(T0);
                var flow = NewFlow(store, clock);
                flow.Apply(Intent.StartNew());
                store.WriteFailure = how == "失敗" ? "満杯" : null;
                store.WriteThrows = how == "例外";
                void Try(Action a)
                {
                    try { a(); }
                    catch (NotSupportedException e) { Assert.That(e, Is.SameAs(store.LastInjected)); }
                }

                var frames = (int)(40 / frame);
                for (var i = 0; i < frames; i++)
                {
                    if (i % 7 == 0) { Try(() => flow.Apply(Intent.ClickProduce())); }
                    if (i % 50 == 0) { Try(() => flow.Apply(Intent.BuyFacility(0))); }
                    if (i % 90 == 0) { Try(() => flow.Apply(Intent.ManualSave())); }
                    if (i % 60 == 0) { clock.Advance(1); }
                    Try(() => flow.StepRealTime(frame));
                }

                // 例外で抜けた・1 フレームの上限を超えた分の Tick は、続くフレームで進む
                for (var i = 0; i < 200; i++) { Try(() => flow.StepRealTime(1e-6f)); }
                var game = flow.Game!;
                var progress = $"{game.Balance} {game.TotalProduced} {game.OnlineTicks} {game.OwnedCount(0)}";
                var hash = game.ComputeHash();
                store.WriteFailure = null;
                store.WriteThrows = false;
                Assert.That(flow.Apply(Intent.ManualSave()), Is.True);
                clock.Advance(100);
                var next = NewFlow(store, clock);
                Assert.That(Do(next, Intent.ContinueSave()), Is.True);
                return (progress, hash, $"{next.Game!.Balance} {next.Game.TotalProduced} {next.LastOfflineResult!.Value.AppliedSeconds}");
            }

            var (saved, failed, thrown) = (Play("成功"), Play("失敗"), Play("例外"));
            Assert.That(failed.Progress, Is.EqualTo(saved.Progress));
            Assert.That(thrown.Progress, Is.EqualTo(saved.Progress));
            Assert.That(thrown.Hash, Is.EqualTo(failed.Hash), "保存時刻まで同じ");
            Assert.That((failed.Reloaded, thrown.Reloaded), Is.EqualTo((saved.Reloaded, saved.Reloaded)), "次の起動の精算も同じ");
        }
    }
}
