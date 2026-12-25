using System;
using Game.Core.Runtime;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う操作と、保存先の中身。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "ロックされています";
        public const string Broken = "kind=quick\nversion=1\nbroken\n";
        public const string Broken2 = "別の壊れたデータ\n";

        /// <summary>1 つ目の選択肢で <paramref name="first"/> を選び、<paramref name="texts"/> 文だけ進めた場面のクイックセーブ。</summary>
        public static string QuickAt(int first, int texts = 3) => NovelSaveCodec.EncodeQuick(RunnerAt(first, texts));

        public static string ReadAfter(string ending)
        {
            var read = new ProbeStore();
            new ChoicePilot(AppLab.Route(ending)).RunToEnd(NewFlow(new ProbeStore(), read));
            return read.Content!;
        }

        public static NovelFlow NewFlow(ISaveStore quick, ISaveStore? read = null) => new(AppLab.Script, quick, read ?? new ProbeStore());

        public static NovelFlow Started(ISaveStore quick, ISaveStore? read = null)
        {
            var f = NewFlow(quick, read);
            Click(f, NovelFlow.TitleNew);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
            return f;
        }

        /// <summary>連打と見なされない間を置く。</summary>
        public static void Rest(NovelFlow f) => f.StepTicks(NovelFlow.GuardTicks);

        public static void Key(NovelFlow f, InputButton button)
        {
            Rest(f);
            Now(f, button);
        }

        /// <summary>間を置かずに押す。</summary>
        public static void Now(NovelFlow f, InputButton button)
        {
            f.Tap(button);
            f.FlushIntents();
        }

        public static void Click(NovelFlow f, int index)
        {
            Rest(f);
            f.Click(index);
            f.FlushIntents();
        }

        public static void ToTitle(NovelFlow f)
        {
            Key(f, InputButton.Cancel);
            Click(f, NovelFlow.PauseTitle);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>クイックセーブを選び、上書きの確認が開くことを確かめる。</summary>
        public static void AskOverwrite(NovelFlow f)
        {
            Key(f, InputButton.QuickSave);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm), f.Notice);
            Assert.That(f.MenuCursor, Is.EqualTo(NovelFlow.OverwriteCancel), "既定はやめる");
        }

        public static string Story(NovelFlow f) => NovelSaveCodec.EncodeQuick(f.Runner!);

        public static ReadLog Decode(string? content)
        {
            Assert.That(NovelSaveCodec.TryDecodeRead(AppLab.Script, content, out var log, out var error), Is.True, error?.Message);
            return log!;
        }

        private static ScriptRunner RunnerAt(int first, int texts)
        {
            var r = new ScriptRunner(AppLab.Script);
            while (r.Phase == RunnerPhase.Text) { r.Advance(); }
            r.Choose(first);
            for (int i = 0; i < texts; i++) { r.Advance(); }
            if (r.Phase == RunnerPhase.Ended) { throw new InvalidOperationException("進めすぎ"); }
            return r;
        }
    }
}
