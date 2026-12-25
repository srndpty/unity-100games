using System;
using System.Collections.Generic;
using Game.Core.Data;
using Game.Core.Play;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>セーブのテストの手順。セーブの文は、画面の流れを通さずに Core だけで作る。</summary>
    internal static class SaveSteps
    {
        public const int Cancel = SummerFlow.OverwriteCancel;
        public const int Yes = SummerFlow.OverwriteYes;

        public static readonly string Broken = "kind=summer\nversion=1\nbroken";

        private static readonly Dictionary<(int Day, int Seed), string> _mornings = new();

        /// <summary><paramref name="day"/> 日目の朝のセーブ。</summary>
        public static string Morning(int day, int seed, int playMs = 0)
        {
            if (playMs == 0 && _mornings.TryGetValue((day, seed), out var known)) { return known; }
            var text = SummerSaveCodec.Encode(AppLab.Book, At(day, seed, PilotPolicy.Drift).Snapshot(), playMs);
            if (playMs == 0) { _mornings[(day, seed)] = text; }
            return text;
        }

        public static Summer At(int day, int seed, PilotPolicy policy)
        {
            var s = new Summer(AppLab.Book, seed);
            var pilot = new Autopilot(AppLab.Book, policy, seed);
            while (s.Day < day || s.Phase != Phase.Action)
            {
                var r = s.Phase == Phase.Action ? s.ChooseAction(pilot.ChooseAction(s))
                    : AppLab.Book.Events[s.Scene].Choices.Count > 0 ? s.Choose(pilot.ChooseOption(s)) : s.Continue();
                Assert.That(r.Accepted, Is.True);
            }

            return s;
        }

        public static SummerFlow Open(ISaveStore store, int seed = 1) => new(AppLab.Book, store, seed, AppLab.Instant);

        public static void New(SummerFlow f) => AppLab.ClickNow(f, SummerFlow.TitleNew);

        /// <summary>遊べるセーブがあるときの「はじめから」。確かめてから始める。</summary>
        public static void NewOver(SummerFlow f)
        {
            New(f);
            Assert.That((f.Screen, f.MenuCursor), Is.EqualTo((FlowScreen.OverwriteConfirm, Cancel)));
            AppLab.ClickNow(f, Yes);
        }

        public static void Continue(SummerFlow f) => AppLab.ClickNow(f, SummerFlow.TitleContinue);

        public static void HowToAndBack(SummerFlow f)
        {
            AppLab.ClickNow(f, SummerFlow.TitleHowTo);
            AppLab.Tap(f, InputButton.Cancel);
        }

        /// <summary>タイトルへ戻った・セーブを見つけた直後の、連打を受け付けない間が過ぎるのを待つ。</summary>
        public static void WaitGuard(SummerFlow f) => f.StepTicks(SummerFlow.GuardTicks);

        public static void Leave(SummerFlow f)
        {
            AppLab.Tap(f, InputButton.Cancel);
            AppLab.ClickNow(f, SummerFlow.PauseTitle);
        }

        /// <summary>操縦役で <paramref name="done"/> まで進める。</summary>
        public static void Until(SummerFlow f, Func<bool> done, int seed = 1)
        {
            var pilot = new Autopilot(AppLab.Book, PilotPolicy.Drift, seed);
            for (int i = 0; i < 5000 && !done(); i++)
            {
                pilot.Drive(f);
                f.StepTicks(1);
            }

            Assert.That(done(), Is.True);
        }

        public static void NextMorning(SummerFlow f)
        {
            var day = f.Day;
            Until(f, () => f.Day == day + 1 && f.View == PlayView.Morning);
        }

        public static void ToLastText(SummerFlow f)
        {
            var lines = 0;
            Until(f, () => f.View == PlayView.Ending);
            var last = AppLab.Book.Endings[f.EndingIndex].Lines;
            while (f.FullText != last[last.Count - 1].Text && lines++ < 100) { AppLab.Tap(f, InputButton.Confirm); }
        }

        public static void Finish(SummerFlow f) => Until(f, () => f.Screen == FlowScreen.Result);

        public static bool CanContinue(SummerFlow f) => f.TitleItems[SummerFlow.TitleContinue].Enabled;

        /// <summary>起動したときは読めず、その後に読めるようになったセーブで、上書きの確認を開く。</summary>
        public static SummerFlow AskAbout(ProbeStore store)
        {
            store.ReadFailure = "ロック";
            var f = Open(store);
            store.ReadFailure = null;
            New(f);
            if (f.Screen == FlowScreen.Title) { New(f); }
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            return f;
        }

        public static Exception Throws(ProbeStore store, Action act)
        {
            Exception? caught = null;
            try { act(); }
            catch (Exception error) when (ReferenceEquals(error, store.LastInjected)) { caught = error; }
            Assert.That(caught, Is.Not.Null, "保存領域の例外は握りつぶさずに伝える");
            return caught!;
        }
    }
}
