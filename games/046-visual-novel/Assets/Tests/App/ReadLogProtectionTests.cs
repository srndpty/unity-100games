using System;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>既読の記録の保護：読めない記録を上書きせず、復旧したら和集合を書き、書けない間も既読を失わない。</summary>
    public sealed class ReadLogProtectionTests
    {
        private const string Remake = "既読の記録をつくりなおす";

        /// <summary>1 つの結末まで読んだ記録（文は 100 以上）。</summary>
        private static string Saved(string ending = "truth")
        {
            var read = new MemorySaveStore();
            new ChoicePilot(AppLab.Route(ending)).RunToEnd(AppLab.NewFlow(read: read));
            return read.Content!;
        }

        private static ReadLog Decode(string? content)
        {
            Assert.That(NovelSaveCodec.TryDecodeRead(AppLab.Script, content, out var log, out var error), Is.True, error?.ToString());
            return log!;
        }

        /// <summary>もとの既読と結末が全て含まれる。</summary>
        private static void AssertContains(ReadLog all, ReadLog part)
        {
            foreach (var id in part.ReadIdsInOrder()) { Assert.That(all.IsRead(id), Is.True, id); }
            for (int i = 0; i < AppLab.Script.Endings.Count; i++)
            {
                if (part.Reached(i)) { Assert.That(all.Reached(i), Is.True, AppLab.Script.Endings[i].Id); }
            }
        }

        private static void ToTitle(NovelFlow f)
        {
            f.Tap(InputButton.Cancel);
            f.FlushIntents();
            f.Click(NovelFlow.PauseTitle);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>確認を開いた・閉じた直後の連打と見なされない間を置いて、クリックする。</summary>
        private static void ClickNow(NovelFlow f, int index)
        {
            f.StepTicks(NovelFlow.GuardTicks);
            f.Click(index);
            f.FlushIntents();
        }

        private static int IndexOf(NovelFlow f, string label)
        {
            for (int i = 0; i < f.MenuItems.Count; i++)
            {
                if (string.Equals(f.MenuItems[i].Label, label, StringComparison.Ordinal)) { return i; }
            }

            return -1;
        }

        [Test]
        public void ReadFailureAtStartup_DoesNotLoseTheOldLog()
        {
            var before = Saved();
            var read = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            read.ReadFailure = null;
            AppLab.Choose(f, 0);
            var after = Decode(read.Content);
            Assert.That(Decode(before).ReadCount, Is.GreaterThan(100));
            AssertContains(after, Decode(before));
            AssertContains(after, f.Log);
            Assert.That(after.ReadCount, Is.EqualTo(f.ReadCount), "画面の既読も和集合になる");
        }

        [Test]
        public void RecoveryMakesTheUnion_WithOverlap()
        {
            // 「bad」の既読と「truth」の既読は、共通の始まりが重なり、終わりが違う。
            var bad = Decode(Saved("bad"));
            var truth = Decode(Saved("truth"));
            var read = new MemorySaveStore { Content = Saved("bad"), ReadFailure = "ロックされています" };
            var f = AppLab.NewFlow(read: read);
            new ChoicePilot(AppLab.Route("truth")).RunToEnd(f);
            Assert.That(read.Content, Is.EqualTo(Saved("bad")), "読めない間は書かない");
            read.ReadFailure = null;
            f.Tap(InputButton.Confirm);
            f.FlushIntents();

            var expected = 0;
            var overlap = 0;
            foreach (var id in AppLab.Script.TextIds)
            {
                if (bad.IsRead(id) || truth.IsRead(id)) { expected++; }
                if (bad.IsRead(id) && truth.IsRead(id)) { overlap++; }
            }

            var after = Decode(read.Content);
            Assert.That(overlap, Is.GreaterThan(0));
            Assert.That(after.ReadCount, Is.EqualTo(expected));
            Assert.That(after.EndingsReached, Is.EqualTo(2));
        }

        [Test]
        public void RecoveredReadThenWriteFailures_KeepEverythingUntilTheRetry()
        {
            var before = Saved();
            var read = new MemorySaveStore { Content = before, ReadFailure = "ロックされています" };
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            read.ReadFailure = null;
            read.WriteFailure = "容量が足りません";
            AppLab.Choose(f, 0);
            for (int i = 0; i < 3; i++) { f.SaveReadLog(); }
            Assert.That(read.Content, Is.EqualTo(before));
            Assert.That(f.Notice, Does.Contain("容量が足りません"));
            read.WriteFailure = null;
            ToTitle(f);
            var after = Decode(read.Content);
            AssertContains(after, Decode(before));
            AssertContains(after, f.Log);
        }

        [Test]
        public void RejectedLogIsKept_OnEverySavePath()
        {
            var broken = Saved().Replace("version=1", "version=9", StringComparison.Ordinal);
            var read = new MemorySaveStore { Content = broken };

            // 選択 → タイトルへ
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            AppLab.Choose(f, 0);
            Assert.That(read.Content, Is.EqualTo(broken), "選択");
            AppLab.Next(f);
            ToTitle(f);
            Assert.That(read.Content, Is.EqualTo(broken), "タイトルへ戻る");

            // 終了（メニューとウィンドウ）
            f.SaveReadLog();
            Assert.That(read.Content, Is.EqualTo(broken), "ウィンドウを閉じる");
            ClickNow(f, NovelFlow.TitleQuit);
            Assert.That(read.Content, Is.EqualTo(broken), "終了");

            // 結末
            var g = AppLab.NewFlow(read: read);
            new ChoicePilot(AppLab.Route("bad")).RunToEnd(g);
            Assert.That(read.Content, Is.EqualTo(broken), "結末");
            Assert.That(read.Writes, Is.EqualTo(0));
        }

        [Test]
        public void RejectedLogIsRemadeOnlyAfterConfirming()
        {
            var broken = Saved().Replace("version=1", "version=9", StringComparison.Ordinal);
            var read = new MemorySaveStore { Content = broken };
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            AppLab.Choose(f, 0);
            ToTitle(f);

            // 確認の既定は「やめる」。同じフレームの連打や長押しの繰り返しでは消えない。
            var version = f.Version;
            f.Enqueue(Intent.Click(IndexOf(f, Remake), version));
            f.Enqueue(Intent.Click(1, version));
            f.Tap(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm), "開く前に押した決定では、確認に答えたことにしない（F24。以前は「やめる」で閉じた）");
            Assert.That(read.Content, Is.EqualTo(broken));
            f.StepTicks(NovelFlow.GuardTicks);
            f.Tap(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title), "見てからの決定は、既定の「やめる」");
            Assert.That(read.Content, Is.EqualTo(broken));

            ClickNow(f, IndexOf(f, Remake));
            ClickNow(f, 1);
            Assert.That(Decode(read.Content).ReadCount, Is.EqualTo(f.ReadCount));
            Assert.That(IndexOf(f, Remake), Is.EqualTo(-1));
        }

        [Test]
        public void LogThatVanishesAfterAReadFailure_IsNotRecreatedSilently()
        {
            var read = new MemorySaveStore { Content = Saved(), ReadFailure = "ロックされています" };
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            read.ReadFailure = null;
            read.Content = null;
            AppLab.Choose(f, 0);
            Assert.That(read.Content, Is.Null);
            ToTitle(f);
            Assert.That(read.Content, Is.Null);
            ClickNow(f, IndexOf(f, Remake));
            ClickNow(f, 1);
            Assert.That(Decode(read.Content).ReadCount, Is.EqualTo(f.ReadCount));
        }

        [Test]
        public void ConfirmedRemakeKeepsALogThatBecameReadable_AndAFailedOneLeavesNoPermission()
        {
            var before = Saved();
            var broken = before.Replace("version=1", "version=9", StringComparison.Ordinal);
            var read = new MemorySaveStore { Content = broken };
            var f = AppLab.Started(read: read);
            AppLab.ToChoice(f);
            AppLab.Choose(f, 0);
            ToTitle(f);
            read.WriteFailure = "容量が足りません";
            ClickNow(f, IndexOf(f, Remake));
            ClickNow(f, 1);
            read.WriteFailure = null;
            f.SaveReadLog();
            Assert.That(read.Content, Is.EqualTo(broken), "前の確認を次の保存に使わない");

            ClickNow(f, IndexOf(f, Remake));
            read.Content = before;
            ClickNow(f, 1);
            AssertContains(Decode(read.Content), Decode(before));
        }

        [Test]
        public void ReturningToTheTitleRecoversTheLog_SoSkipWorksAgain()
        {
            var read = new MemorySaveStore { Content = Saved(), ReadFailure = "ロックされています" };
            var f = AppLab.Started(read: read);
            Assert.That(f.IsCurrentRead, Is.False);
            read.ReadFailure = null;
            ToTitle(f);
            Assert.That(f.ReadCount, Is.EqualTo(Decode(read.Content).ReadCount));
            ClickNow(f, NovelFlow.TitleNew);
            Assert.That(f.IsCurrentRead, Is.True);
            f.Tap(InputButton.SkipToggle);
            f.StepTicks(2000);
            Assert.That(f.IsChoice, Is.True, "既読の文を最初の選択肢まで飛ばす");
        }

        [Test]
        public void QuickSaveAndReadLogDoNotAffectEachOther()
        {
            var broken = Saved().Replace("version=1", "version=9", StringComparison.Ordinal);
            var quick = new MemorySaveStore();
            var read = new MemorySaveStore { Content = broken };
            var f = AppLab.Started(quick, read);
            f.Tap(InputButton.QuickSave);
            f.FlushIntents();
            Assert.That(quick.Content, Is.Not.Null, "既読が読めなくてもクイックセーブはできる");
            Assert.That(read.Content, Is.EqualTo(broken));

            var brokenQuick = new MemorySaveStore { Content = "壊れたデータ\n" };
            var good = new MemorySaveStore();
            var g = AppLab.Started(brokenQuick, good);
            AppLab.ToChoice(g);
            AppLab.Choose(g, 0);
            Assert.That(Decode(good.Content).ReadCount, Is.EqualTo(g.ReadCount), "クイックセーブが壊れていても既読は書ける");
            Assert.That(brokenQuick.Content, Is.EqualTo("壊れたデータ\n"));
        }
    }
}
