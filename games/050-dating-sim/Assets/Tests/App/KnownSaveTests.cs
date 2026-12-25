using System;
using System.Collections.Generic;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>読めている「つづきから」のセーブを、「はじめから」で確かめずに失わない（F22）。</summary>
    public sealed class KnownSaveTests
    {
        private static readonly string _a = SaveSteps.Morning(29, 7);
        private static readonly string _b = SaveSteps.Morning(6, 8);

        private static string FirstMorning(int seed) => SaveSteps.Morning(1, seed);

        /// <summary>セーブ A があり、上書きの確認を開いたところ。</summary>
        private static SummerFlow Ask(ProbeStore store)
        {
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Cancel, 0)));
            return f;
        }

        // ---- F22 の再現 ----

        /// <summary>起動して決定を 1 回押しただけでは、終わりに近いセーブを失わない。</summary>
        [Test]
        public void OneConfirmAfterLaunch_DoesNotLoseTheSave([Values(29, 30)] int day)
        {
            var save = SaveSteps.Morning(day, 7);
            var store = new ProbeStore(save);
            var f = SaveSteps.Open(store);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((save, 0)));
            Assert.That((f.Screen, f.Day), Is.EqualTo((FlowScreen.Playing, day)), "初めに選ばれているのは「つづきから」");
        }

        /// <summary>「はじめから」を選んだだけでは書かず、失うものと既定の「やめる」を出す。</summary>
        [Test]
        public void ChoosingNew_AsksBeforeWriting([Values(29, 30)] int day)
        {
            var store = new ProbeStore(SaveSteps.Morning(day, 7));
            var f = Ask(store);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Morning(day, 7)));
            Assert.That(f.OverwriteMessage, Is.EqualTo($"今のセーブ（{day} 日目の朝から）を上書きして、1 日目からはじめます。\n元のセーブは戻せません。"));
            Assert.That(f.OverwriteItems[SaveSteps.Yes].Label, Is.EqualTo("上書きしてはじめる"));
        }

        // ---- やめる ----

        [Test]
        public void Cancelling_KeepsTheSave_AndAsksAgain([Values("決定", "Esc", "クリック")] string how)
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            for (int i = 0; i < 3; i++)
            {
                if (how == "クリック") { AppLab.ClickNow(f, SaveSteps.Cancel); }
                else { AppLab.Tap(f, how == "Esc" ? InputButton.Cancel : InputButton.Confirm); }
                Assert.That((f.Screen, f.MenuCursor, f.Notice), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, "")));
                SaveSteps.New(f);
                Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm), "やめた後も、選ぶたびに確かめる");
            }

            Assert.That((store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((_a, 0, 0)));
        }

        // ---- 始める ----

        /// <summary>1 日目を 1 回だけ書いてから始める。書いたセーブの権限を受け取り、ED で消える。</summary>
        [Test]
        public void Confirming_WritesTheFirstMorningOnce_AndOwnsIt()
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            var reads = store.ReadCalls;
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, f.Day, f.SaveProblem), Is.EqualTo((FlowScreen.Playing, 1, "")));
            Assert.That((store.WriteCalls, store.ReadCalls - reads), Is.EqualTo((1, 1)), "決めた時に 1 回読み、1 回書く");
            Assert.That(store.Content, Is.EqualTo(FirstMorning(1)));
            SaveSteps.NextMorning(f);
            Assert.That(store.WriteCalls, Is.EqualTo(2), "以後は毎朝の自動保存");
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((default(string), 1)));
        }

        /// <summary>確かめて始めた夏休みも、セーブなしで始めた夏休みと同じに進む。</summary>
        [Test]
        public void ConfirmedSummer_IsTheSameAsAFreshOne()
        {
            var over = SaveSteps.Open(new ProbeStore(_a), seed: 5);
            var fresh = SaveSteps.Open(new ProbeStore(), seed: 5);
            SaveSteps.NewOver(over);
            SaveSteps.New(fresh);
            for (int day = 1; day < 30; day++)
            {
                Assert.That((over.Day, over.SummerHash), Is.EqualTo((fresh.Day, fresh.SummerHash)));
                SaveSteps.NextMorning(over);
                SaveSteps.NextMorning(fresh);
            }

            SaveSteps.Finish(over);
            SaveSteps.Finish(fresh);
            Assert.That(over.EndingIndex, Is.EqualTo(fresh.EndingIndex));
        }

        // ---- 確かめている間の変化 ----

        /// <summary>説明した相手と違えば、書かず・始めず・シードも進めない。次はまた確かめる。</summary>
        [Test]
        public void SaveChangedWhileAsking_IsNotTouched([Values("別のセーブ", "破損", "消失", "読めない", "例外")] string change)
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            var now = change switch { "別のセーブ" => _b, "破損" => SaveSteps.Broken, "消失" => null, _ => _a };
            store.Content = now;
            store.ReadFailure = change == "読めない" ? "ロック" : null;
            store.ReadThrows = change == "例外";
            if (change == "例外") { SaveSteps.Throws(store, () => AppLab.ClickNow(f, SaveSteps.Yes)); }
            else
            {
                AppLab.ClickNow(f, SaveSteps.Yes);
                Assert.That(f.Notice, Does.StartWith("セーブを上書きできなかったので、始めていません："));
                Assert.That(f.Notice.Contains(change == "読めない" ? "ロック" : "変わりました", StringComparison.Ordinal), Is.True, f.Notice);
            }

            Assert.That((f.Screen, f.InSummer, store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, false, now, 0, 0)));
            store.ReadThrows = false;
            store.ReadFailure = null;

            // 例外・読めない間に見失った相手は「読めるようになった」と勧めてから、もう一度確かめる
            SaveSteps.New(f);
            if (f.Screen == FlowScreen.Title) { SaveSteps.New(f); }
            if (change == "消失")
            {
                Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Playing, 1)), "失うものがなければ、そのまま始める");
            }
            else
            {
                Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.OverwriteConfirm, now)));
                AppLab.ClickNow(f, SaveSteps.Yes);
            }

            Assert.That(store.Content, Is.EqualTo(FirstMorning(1)), "始めなかった回でシードを消費しない");
        }

        /// <summary>読むたびに中身が違っても、決めた時の 1 回の読み込みで比べ、違えば書かない。</summary>
        [Test]
        public void EachReadIsComparedOnce()
        {
            var probe = new ProbeStore(_a);
            var store = new ScriptedReadStore(probe);
            store.Script(ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_b), ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_a));
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            Assert.That((f.OverwriteMessage.Contains("6 日目", StringComparison.Ordinal), store.Remaining), Is.EqualTo((true, 2)), "説明するのは、選んだ時に読めたセーブ");
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That((f.Screen, probe.WriteCalls, store.Remaining), Is.EqualTo((FlowScreen.Title, 0, 0)));
        }

        // ---- 保存の失敗 ----

        /// <summary>書けなければ始めず、元のセーブを残し、消す権限も得ない。もう一度確かめれば始められる。</summary>
        [Test]
        public void FailedWrite_DoesNotStart([Values("失敗", "例外", "書けた後の例外")] string how)
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            store.WriteFailure = how == "失敗" ? "容量" : null;
            store.WriteThrows = how == "例外";
            if (how == "書けた後の例外") { store.AfterWrite = () => throw new InvalidOperationException(how); }
            if (how == "失敗") { AppLab.ClickNow(f, SaveSteps.Yes); }
            else { Assert.That(() => AppLab.ClickNow(f, SaveSteps.Yes), Throws.Exception); }
            Assert.That((f.Screen, f.InSummer, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, false, 1, 0)));
            Assert.That(store.Content, Is.EqualTo(how == "書けた後の例外" ? FirstMorning(1) : _a));
            if (how == "失敗") { Assert.That(f.Notice, Does.Contain("容量")); }

            // 続けて決定を押しても、書かず・始めない
            (store.WriteFailure, store.WriteThrows, store.AfterWrite) = (null, false, null);
            var content = store.Content;
            for (int i = 0; i < 10; i++) { AppLab.Tap(f, InputButton.Confirm); }
            Assert.That((f.Screen, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, content, 1)));
            SaveSteps.NewOver(f);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((FirstMorning(1), 2)), "シードは始められた時だけ進む");
            SaveSteps.Leave(f);
            SaveSteps.NewOver(f);
            Assert.That(store.Content, Is.Not.EqualTo(FirstMorning(1)), "次の夏休みは新しいシード");
        }

        /// <summary>前の周回で得た権限で、書けなかった後の別のセーブを消さない。</summary>
        [Test]
        public void FailedWrite_DoesNotReuseTheOldOwnership()
        {
            var store = new ProbeStore(_a);
            var f = SaveSteps.Open(store);
            SaveSteps.Continue(f);
            SaveSteps.Leave(f);
            SaveSteps.New(f);
            store.WriteFailure = "容量";
            AppLab.ClickNow(f, SaveSteps.Yes);
            store.Content = null;
            SaveSteps.HowToAndBack(f);
            SaveSteps.New(f);
            Assert.That((f.Screen, f.SaveProblem.Length > 0), Is.EqualTo((FlowScreen.Playing, true)), "セーブがなければ従来どおり、書けなくても始める");
            store.Content = _a;
            SaveSteps.Finish(f);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((_a, 0)));
        }

        // ---- 入力 ----

        /// <summary>同じフレームの「上 → 決定 → 下 → 決定」では、開いた確認に答えない。</summary>
        [Test]
        public void InputsInOneFrame_DoNotAnswerTheQuestion()
        {
            var store = new ProbeStore(_a);
            var f = SaveSteps.Open(store);
            foreach (var b in new[] { InputButton.Up, InputButton.Confirm, InputButton.Down, InputButton.Confirm }) { f.Press(b); }
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Cancel, 0)));
            f.Press(InputButton.Down);
            f.OnFocusChanged(false);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            f.OnFocusChanged(true);
            Assert.That((f.Screen, f.MenuCursor), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Cancel)), "フォーカスを失うと、待っていた入力を捨てる");
        }

        /// <summary>確認の前の画面に向けたクリックは、確認にも、やめた後のタイトルにも当たらない。</summary>
        [Test]
        public void ClicksOnAnOlderPicture_AreDropped()
        {
            var store = new ProbeStore(_a);
            var f = SaveSteps.Open(store);
            var title = f.Version;
            SaveSteps.New(f);
            f.Enqueue(Intent.Click(SaveSteps.Yes, title));
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            var question = f.Version;
            AppLab.Tap(f, InputButton.Cancel);
            f.Enqueue(Intent.Click(SummerFlow.TitleNew, question));
            f.FlushIntents();
            Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Title, 0)));
        }

        /// <summary>「やめる」の決定を続けて押しても、直後に「つづきから」が始まって朝の行動まで進まない。</summary>
        [Test]
        public void MashingCancel_StartsNothing([Values(1, 5, 29)] int gap)
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            for (int t = 0; t < SummerFlow.GuardTicks; t += gap)
            {
                f.Press(InputButton.Confirm);
                f.StepTicks(t + gap < SummerFlow.GuardTicks ? gap : 0);
            }

            Assert.That((f.Screen, f.MenuCursor, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, _a, 0)));
        }

        /// <summary>1 日目のセーブとの往復：形式は変わらず、起動し直して続けられる。</summary>
        [Test]
        public void TheReplacementCanBeContinued()
        {
            var store = new ProbeStore(_a);
            var f = Ask(store);
            AppLab.ClickNow(f, SaveSteps.Yes);
            Assert.That(SummerSaveCodec.TryDecode(AppLab.Book, store.Content!, out _, out _, out _), Is.True);
            var g = SaveSteps.Open(store, seed: 99);
            SaveSteps.Continue(g);
            Assert.That((g.Day, g.SummerHash), Is.EqualTo((1, f.SummerHash)));
        }
    }
}
