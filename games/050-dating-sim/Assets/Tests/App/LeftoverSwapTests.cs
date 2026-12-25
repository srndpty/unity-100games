using System;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 終わった夏休み A を消せないまま、保存先が別のセーブ B に替わり、続けて読むたびに結果が違う場合。
    /// 案内・カーソル・「つづきから」は、いつも最後に読んだ中身と合い、A は再開させず、B は書き換えも消しもしない。
    /// </summary>
    public sealed class LeftoverSwapTests
    {
        private const string FoundNotice = "セーブを読めるようになりました。「つづきから」で再開できます";

        private static readonly string _b = SaveSteps.Morning(4, 7);
        private static readonly ScriptedRead _locked = ScriptedRead.Failed("ロック");

        private ProbeStore _store = null!;
        private ScriptedReadStore _reads = null!;
        private SummerFlow _flow = null!;
        private string _a = "";
        private (int Writes, int Deletes) _calls;

        /// <summary>A の ED まで遊び、A を消せないまま結果画面にいる。その後、保存先は B に替わり、消せるようになる。</summary>
        [SetUp]
        public void FinishAWithoutDeletingIt()
        {
            _store = new ProbeStore { DeleteFailure = "使用中" };
            _reads = new ScriptedReadStore(_store);
            _flow = SaveSteps.Open(_reads);
            SaveSteps.New(_flow);
            SaveSteps.Finish(_flow);
            _a = _store.Content!;
            _store.Content = _b;
            _store.DeleteFailure = null;
            _calls = (_store.WriteCalls, _store.DeleteCalls);
        }

        /// <summary>消し直しの読み込みだけが失敗し、次の読み込みで B が読めたら、勧めたとおりに B を再開できる。</summary>
        [Test]
        public void AnotherSaveSeenOnlyByTheSecondRead_CanBeResumed([Values("結果", "はじめから", "操作説明")] string from)
        {
            if (from != "結果")
            {
                _reads.Script(_locked, _locked);
                AppLab.Tap(_flow, InputButton.Confirm);
                Assert.That(SaveSteps.CanContinue(_flow), Is.False);
            }

            _reads.Script(_locked, ScriptedRead.Loaded(_b));
            if (from == "結果") { AppLab.Tap(_flow, InputButton.Confirm); }
            else if (from == "はじめから") { SaveSteps.New(_flow); }
            else { SaveSteps.HowToAndBack(_flow); }
            AssertOffersB();

            _reads.Script(ScriptedRead.Loaded(_b));
            SaveSteps.WaitGuard(_flow);
            AppLab.Tap(_flow, InputButton.Confirm);
            Assert.That((_flow.Screen, _flow.Day, _reads.Remaining), Is.EqualTo((FlowScreen.Playing, 4, 0)));
            AssertBUntouched();
        }

        /// <summary>A は読めたが消せず、その直後に B へ替わった場合も同じ。</summary>
        [Test]
        public void SwapRightAfterAFailedDelete_CanBeResumed()
        {
            _store.DeleteFailure = "使用中";
            _reads.Script(ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_b));
            AppLab.Tap(_flow, InputButton.Confirm);
            AssertOffersB();
            Assert.That((_store.Content, _store.WriteCalls), Is.EqualTo((_b, _calls.Writes)));
        }

        /// <summary>読めるようになったのが A 自身なら、勧めず、再開させない。</summary>
        [Test]
        public void TheFinishedSaveItself_IsNotOffered()
        {
            _reads.Script(_locked, ScriptedRead.Loaded(_a));
            AppLab.Tap(_flow, InputButton.Confirm);
            AssertNothingToResume("終わった夏休みのセーブを消せていません：ロック");
        }

        /// <summary>B を勧めた後、再開する直前に A が戻ってきたら、A を再開させず片付ける。消せなければ残っていると伝える。</summary>
        [Test]
        public void TheFinishedSaveComingBackInsteadOfB_IsNotResumed([Values(true, false)] bool deletable)
        {
            _reads.Script(_locked, ScriptedRead.Loaded(_b));
            AppLab.Tap(_flow, InputButton.Confirm);
            AssertOffersB();
            _store.Content = _a;
            _store.DeleteFailure = deletable ? null : "使用中";
            var a = ScriptedRead.Loaded(_a);
            _reads.Script(a, a, deletable ? ScriptedRead.Missing : a);
            SaveSteps.WaitGuard(_flow);
            AppLab.Tap(_flow, InputButton.Confirm);
            Assert.That((_flow.Screen, SaveSteps.CanContinue(_flow)), Is.EqualTo((FlowScreen.Title, false)));
            Assert.That((_store.Content, _store.WriteCalls), Is.EqualTo((deletable ? null : _a, _calls.Writes)));
            if (!deletable) { Assert.That(_flow.Notice, Does.Contain("消せていません")); }
        }

        /// <summary>2 回目の読み込みが、壊れている・無い・まだ読めないなら、再開できると案内しない。</summary>
        [Test]
        public void UnusableSecondRead_IsNotOffered([Values("壊れている", "無い", "読めない")] string second)
        {
            _reads.Script(_locked, second == "壊れている" ? ScriptedRead.Loaded(SaveSteps.Broken) : second == "無い" ? ScriptedRead.Missing : _locked);
            AppLab.Tap(_flow, InputButton.Confirm);
            AssertNothingToResume(second == "壊れている" ? "セーブを読めませんでした" : "終わった夏休みのセーブを消せていません");
        }

        /// <summary>勧めた B を再開しようとして読めなくなったら、始めず、案内と「つづきから」を最後の結果に合わせる。</summary>
        [Test]
        public void BUnreadableAgain_IsNotResumed()
        {
            _reads.Script(_locked, ScriptedRead.Loaded(_b));
            AppLab.Tap(_flow, InputButton.Confirm);
            _reads.Script(_locked, _locked);
            SaveSteps.WaitGuard(_flow);
            AppLab.Tap(_flow, InputButton.Confirm);
            Assert.That((_flow.Screen, SaveSteps.CanContinue(_flow)), Is.EqualTo((FlowScreen.Title, false)));
            Assert.That(_flow.Notice, Is.Not.EqualTo(FoundNotice));
            AssertBUntouched();
        }

        /// <summary>勧めた B を捨てて「はじめから」を選んでも、確かめずには上書きしない。</summary>
        [Test]
        public void ChoosingNewOverB_AsksFirst()
        {
            _reads.Script(_locked, ScriptedRead.Loaded(_b));
            AppLab.Tap(_flow, InputButton.Confirm);
            _reads.Script(ScriptedRead.Loaded(_b), ScriptedRead.Loaded(_b));
            SaveSteps.New(_flow);
            Assert.That(_flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(_flow.OverwriteMessage, Does.Contain("4 日目"));
            AssertBUntouched();
        }

        /// <summary>B を勧めた後で A と B が入れ替わり続けても、「はじめから」で B を確かめずに上書きしない。</summary>
        [Test]
        public void FlippingBetweenAAndB_NeverOverwritesBWithoutAsking()
        {
            _store.DeleteFailure = "使用中";
            for (int i = 0; i < 3; i++)
            {
                _reads.Script(ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_b));
                if (i == 0) { AppLab.Tap(_flow, InputButton.Confirm); }
                else { SaveSteps.New(_flow); }
                AssertOffersB();
                Assert.That((_store.Content, _store.WriteCalls), Is.EqualTo((_b, _calls.Writes)));
            }
        }

        /// <summary>再開した B の夏休みに、A の削除要求を持ち越さない。B の ED で消すのは B の最後の朝だけで、替わったセーブは消さない。</summary>
        [Test]
        public void OldDeleteRequest_IsNotAppliedToTheResumedSummer([Values(true, false)] bool swapped)
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.Finish(f);
            var a = store.Content!;
            store.Content = _b;
            store.DeleteFailure = null;
            store.BeforeRead = () =>
            {
                store.ReadFailure = "ロック";
                store.BeforeRead = () => store.ReadFailure = null;
            };
            AppLab.Tap(f, InputButton.Confirm);
            SaveSteps.WaitGuard(f);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((f.Screen, f.Day), Is.EqualTo((FlowScreen.Playing, 4)));
            var deletes = store.DeleteCalls;
            SaveSteps.NextMorning(f);
            Assert.That((store.DeleteCalls, f.SaveProblem), Is.EqualTo((deletes, "")));
            SaveSteps.Until(f, () => f.View == PlayView.Ending);
            if (swapped) { store.Content = a; }
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((swapped ? a : null, deletes + (swapped ? 0 : 1))));
        }

        private void AssertOffersB()
        {
            var item = _flow.TitleItems[SummerFlow.TitleContinue];
            Assert.That((_flow.Screen, _flow.Notice, _flow.MenuCursor), Is.EqualTo((FlowScreen.Title, FoundNotice, SummerFlow.TitleContinue)));
            Assert.That((item.Enabled, item.Detail, _reads.Remaining), Is.EqualTo((true, "4 日目の朝から", 0)));
        }

        private void AssertNothingToResume(string detail)
        {
            var item = _flow.TitleItems[SummerFlow.TitleContinue];
            Assert.That((_flow.Screen, _flow.Notice, _flow.MenuCursor), Is.EqualTo((FlowScreen.Title, "", SummerFlow.TitleNew)));
            Assert.That((item.Enabled, _reads.Remaining), Is.EqualTo((false, 0)));
            Assert.That(item.Detail.StartsWith(detail, StringComparison.Ordinal), Is.True, item.Detail);
            AssertBUntouched();
        }

        private void AssertBUntouched() =>
            Assert.That((_store.Content, _store.WriteCalls, _store.DeleteCalls), Is.EqualTo((_b, _calls.Writes, _calls.Deletes)));
    }
}
