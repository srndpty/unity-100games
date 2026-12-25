using System;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>F24：画面が替わる前に受け取ったキーで、替わった後の画面の項目を選ばない。同じ画面で続ける操作と、キーの解放は捨てない。</summary>
    public sealed class StaleInputTests
    {
        private static NovelFlow At(string place, out ProbeStore quick, out ProbeStore read)
        {
            (quick, read) = (new ProbeStore(), new ProbeStore());
            if (place == "タイトル（つづきから）") { quick.Content = SaveSteps.QuickAt(0); }
            if (place == "作り直しの確認") { read.Content = "kind=read\nbroken\n"; }
            var f = SaveSteps.NewFlow(quick, read);
            switch (place)
            {
                case "タイトル（はじめから）":
                    break;
                case "タイトル（つづきから）":
                    SaveSteps.Now(f, InputButton.Down);
                    break;
                case "操作説明":
                    SaveSteps.Click(f, NovelFlow.TitleHowTo);
                    break;
                case "作り直しの確認":
                    SaveSteps.Click(f, NovelFlow.TitleRemake);
                    break;
                case "結果":
                    new ChoicePilot(AppLab.Route(AppLab.Script.Endings[0].Id)).RunToEnd(f);
                    break;
                default:
                    SaveSteps.Click(f, NovelFlow.TitleNew);
                    f.StepTicks(600);
                    if (place == "一時停止") { SaveSteps.Now(f, InputButton.Cancel); }
                    break;
            }

            SaveSteps.Rest(f);
            return f;
        }

        private static void Send(NovelFlow f, string keys)
        {
            foreach (var key in keys)
            {
                switch (key)
                {
                    case '決': f.Press(InputButton.Confirm, 0); break;
                    case '定': f.Press(InputButton.Confirm, 1); break;
                    case '離': f.Release(InputButton.Confirm, 0); break;
                    case '下': f.Press(InputButton.Down, 0); break;
                    case '消': f.Press(InputButton.Cancel, 0); break;
                    case '存': f.Press(InputButton.QuickSave); break;
                    case '読': f.Press(InputButton.QuickLoad); break;
                    case '飛': f.Press(InputButton.SkipToggle); break;
                    default: throw new ArgumentException(key.ToString());
                }
            }
        }

        /// <summary>1 つ目の操作で替わった画面に、同じフレームの残りは当たらない。1 つ目だけを送ったのと同じ所にいる。</summary>
        [Test]
        public void InputReceivedBeforeTheScreenChanged_DoesNothingAfterIt(
            [Values("タイトル（はじめから）", "タイトル（つづきから）", "操作説明", "結果", "一時停止")] string place,
            [Values("決定", "決離決離", "決下定", "決消", "決下下定", "決定定定", "決読", "決飛")] string keys, [Values] bool frame)
        {
            (FlowScreen, int, string, uint, int, bool, int) Play(string sent)
            {
                var f = At(place, out _, out _);
                Send(f, sent);
                if (frame) { f.UpdateFrame(0); }
                else { f.FlushIntents(); }
                return (f.Screen, f.MenuCursor, f.VisibleText, f.StoryHash, f.ReadCount, f.SkipToggled, f.Cues.Load);
            }

            Assert.That(Play(keys), Is.EqualTo(Play("決")));
        }

        [Test]
        public void ClosingHowToTwice_StaysOnTheTitle([Values("決定", "消決", "決下定")] string keys)
        {
            var f = At("操作説明", out var quick, out var read);
            Send(f, keys);
            f.FlushIntents();
            Assert.That((f.Screen, f.InStory, quick.WriteCalls, read.WriteCalls), Is.EqualTo((FlowScreen.Title, false, 0, 0)));

            // 画面を見てから押し直せば、待たずに始められる
            Send(f, "離決");
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
        }

        /// <summary>同じフレームに受け取った 2 つ目は当たらず、替わった画面を見てから次のフレームで押したものは当たる。1 フレームの入力は、そのフレームで全て処理する。</summary>
        [Test]
        public void SecondConfirmCounts_OnlyWhenReceivedAfterTheScreenChanged()
        {
            var f = At("操作説明", out _, out _);
            f.Press(InputButton.Confirm, 1);
            f.Press(InputButton.Confirm, 0);
            f.UpdateFrame(0);
            f.UpdateFrame(1.0 / 60);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));

            var g = At("操作説明", out _, out _);
            g.Press(InputButton.Confirm, 1);
            g.UpdateFrame(1.0 / 60);
            g.Press(InputButton.Confirm, 0);
            g.UpdateFrame(1.0 / 60);
            Assert.That(g.Screen, Is.EqualTo(FlowScreen.Reading), "替わった画面で受け取った入力は当てる");
        }

        /// <summary>前の画面で押したクリックは、替わった後の画面に当てない。</summary>
        [Test]
        public void ClickReceivedBeforeTheScreenChanged_IsDropped([Values(true, false)] bool keyFirst)
        {
            var f = At("操作説明", out _, out _);
            if (keyFirst) { Send(f, "決"); }
            else { f.Click(-1); }
            f.Click(NovelFlow.TitleNew);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>最後の文を送って選択肢が出たら、同じフレームの決定では選ばない。</summary>
        [Test]
        public void ConfirmReceivedWithTheLastText_DoesNotChoose([Values("決定", "決下定", "下定", "決定定")] string keys)
        {
            var f = At("読む", out _, out _);
            while (!NextIsChoice(f)) { AppLab.Next(f); }
            f.StepTicks(600);
            Send(f, keys);
            f.FlushIntents();
            Assert.That((f.IsChoice, f.ChoiceCursor), Is.EqualTo((true, 0)));
            Send(f, "離下決");
            f.FlushIntents();
            Assert.That(f.IsChoice, Is.False, "選択肢を見てからなら、すぐ選べる");
        }

        private static bool NextIsChoice(NovelFlow f)
        {
            var copy = f.Runner!.Clone();
            copy.Advance();
            return copy.Phase == Game.Core.Runtime.RunnerPhase.Choice;
        }

        /// <summary>文字送りは同じ画面の続きなので、同じフレームに届いた決定を捨てない。</summary>
        [Test]
        public void TextAdvancesAsFastAsBefore()
        {
            var f = At("読む", out _, out _);
            var reads = f.ReadCount;
            Send(f, "決定決定決");
            f.FlushIntents();
            Assert.That(f.ReadCount, Is.EqualTo(reads + 3), "送る・全文・送る・全文・送る");
        }

        /// <summary>一時停止と F5 は、選択肢が出た直後の列でも効く（意味が変わらない）。</summary>
        [Test]
        public void PauseAndQuickSaveKeepTheirMeaning_WhenAChoiceAppears()
        {
            var f = At("読む", out var quick, out _);
            while (!NextIsChoice(f)) { AppLab.Next(f); }
            f.StepTicks(600);
            Send(f, "決存消");
            f.FlushIntents();
            Assert.That((f.Screen, f.IsChoice, quick.SuccessfulWrites), Is.EqualTo((FlowScreen.Paused, true, 1)));
        }

        /// <summary>替わった画面でも、押し続けのスキップの押下と解放は必ず反映する。</summary>
        [Test]
        public void HeldSkipIsNeverStuck([Values] bool releasedBefore)
        {
            var read = new ProbeStore(SaveSteps.ReadAfter(AppLab.Script.Endings[0].Id));
            var f = SaveSteps.Started(new ProbeStore(), read);
            f.Press(InputButton.SkipHold, 3);
            f.FlushIntents();
            Assert.That(f.SkipActive, Is.True);
            Send(f, "消");
            if (releasedBefore) { f.Release(InputButton.SkipHold, 3); }
            f.FlushIntents();
            Send(f, "消");
            if (!releasedBefore) { f.Release(InputButton.SkipHold, 3); }
            f.FlushIntents();
            Assert.That((f.Screen, f.SkipActive), Is.EqualTo((FlowScreen.Reading, false)));
        }

        [Test]
        public void FocusLossDropsWhatWasReceived_AndNothingIsLeftOver()
        {
            var f = At("操作説明", out _, out _);
            Send(f, "決定");
            f.OnFocusChanged(false);
            f.UpdateFrame(0);
            Send(f, "決定");
            f.UpdateFrame(0);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HowTo));
            f.OnFocusChanged(true);
            Send(f, "離決定");
            f.UpdateFrame(0);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>F9 で替わった場面に、前の場面で押した決定を当てない。</summary>
        [Test]
        public void ConfirmReceivedWithALoad_DoesNotAdvanceTheLoadedStory()
        {
            var saved = SaveSteps.QuickAt(0);
            var quick = new ProbeStore(saved);
            var f = SaveSteps.Started(quick);
            f.StepTicks(600);
            Send(f, "読定決定");
            f.FlushIntents();
            Assert.That((SaveSteps.Story(f), f.VisibleChars), Is.EqualTo((saved, 1)));
        }

        /// <summary>作り直し・上書きの確認は、開く前に受け取ったどの入力でも通らない。取り消しだけは効く。</summary>
        [Test]
        public void ConfirmationsAreNeverPassedByOldInput([Values("決定", "決下定", "決下下下定", "決離下決")] string keys)
        {
            var broken = "kind=read\nbroken\n";
            var read = new ProbeStore(broken);
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            while (f.MenuCursor != NovelFlow.TitleRemake) { SaveSteps.Now(f, InputButton.Down); }
            SaveSteps.Rest(f);
            Send(f, keys);
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor, read.Content, read.WriteCalls), Is.EqualTo((FlowScreen.ReadLogConfirm, NovelFlow.RemakeCancel, broken, 0)));
        }
    }
}
