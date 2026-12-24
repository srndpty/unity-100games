using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 移行前の不具合の再現。既存のセーブを知らせずに失う（F02・F18）、保存できていない達成と機械を確かめずに捨てる、
    /// 自動保存の例外で達成した Tick が終わらない。画面とキーと保存先の中身だけを見て、保存の仕組みには触れない。
    /// どれも移行前のコードでは失敗する。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "別のプログラムが使用中です。";

        private static string Saved(params bool[] cleared)
        {
            var machines = new[] { SampleDesigns.For(0), SampleDesigns.For(1), SampleDesigns.For(2) };
            var challenge = Math.Max(0, Array.IndexOf(cleared, false));
            return SaveCodec.Encode(new ContraptionConfig(), machines, cleared, challenge, 600);
        }

        private static string SavedRun() => Saved(true, false, false);

        private static ContraptionFlow Launch(ISaveStore store)
        {
            var flow = new ContraptionFlow(new ContraptionConfig(), new FlowSettings(), store);
            flow.Start(0);
            return flow;
        }

        private static void Tap(ContraptionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        private static void Pick(ContraptionFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), item);
            while (flow.Cursor != index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        private static void SaveFromPause(ContraptionFlow flow)
        {
            Tap(flow, FlowKey.Back);
            Pick(flow, "保存する");
        }

        /// <summary>実行して → を押し続け、次の Tick でゴールする（達成する）ところまで進める。</summary>
        private static void RunUntilGoal(ContraptionFlow flow)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.ToggleRun, true, 1);
            flow.Key(time, FlowKey.ToggleRun, false, 1);
            flow.StepOneTick();
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, true, 1);
            for (var i = 0; i < 3600 && !flow.GoalPending; i++) { flow.StepOneTick(); }
            Assert.That(flow.GoalPending, Is.True);
        }

        private static ContraptionFlow FailedFinish(MemorySaveStore store)
        {
            store.Content = Saved(true, true, false);
            var flow = Launch(store);
            Pick(flow, "つづきから");
            store.WriteFailure = "disk full";
            RunUntilGoal(flow);
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            return flow;
        }

        [Test]
        public void LaunchWhileLocked_TellsThePlayer()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedRun(), ReadFailure = Locked });
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(3), "読み直す手段がある");
        }

        [Test]
        public void SaveRecoveredAfterLaunch_IsNotOverwritten()
        {
            var saved = SavedRun();
            var store = new MemorySaveStore { Content = saved, ReadFailure = Locked };
            var flow = Launch(store);
            Pick(flow, "最初から");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            store.ReadFailure = null;
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void SaveThatIsStillUnreadable_IsNotOverwritten()
        {
            var saved = SavedRun();
            var store = new MemorySaveStore { Content = saved, ReadFailure = Locked };
            var flow = Launch(store);
            Pick(flow, "最初から");
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void BrokenSave_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = Launch(store);
            Pick(flow, "最初から");
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo("garbage"));
        }

        /// <summary>復号できないセーブに「つづきから」を出さない（F18）。</summary>
        [Test]
        public void BrokenSave_IsNotOfferedAsContinue()
        {
            var flow = Launch(new MemorySaveStore { Content = "garbage" });
            Assert.That(flow.CurrentItems, Has.No.Member("つづきから"));
        }

        [Test]
        public void SaveThatAppearedAfterLaunch_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore();
            var flow = Launch(store);
            Pick(flow, "最初から");
            var saved = store.Content = SavedRun();
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void ReadableSave_AsksBeforeANewRunStarts()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedRun() });
            Pick(flow, "最初から");
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Edit));
        }

        [Test]
        public void RealFileLockedAtLaunch_IsNotOverwritten()
        {
            var folder = Path.Combine(Path.GetTempPath(), "g094-regression-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, SavedRun());
                var before = File.ReadAllBytes(path);
                ContraptionFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    flow = Launch(new FileSaveStore(path));
                    Pick(flow, "最初から");
                }

                SaveFromPause(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>保存できていない全課題の達成と機械を、確かめずに捨てない。</summary>
        [TestCase("もう一度")]
        [TestCase("タイトルへ")]
        public void UnsavedFinish_IsNotDiscardedWithoutAsking(string item)
        {
            var flow = FailedFinish(new MemorySaveStore());
            var machine = flow.MachineBytes(2);
            Pick(flow, item);
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Edit).And.Not.EqualTo(FlowScreen.Title));
            Assert.That(flow.AllCleared, Is.True);
            Assert.That(flow.MachineBytes(2), Is.EqualTo(machine));
        }

        /// <summary>自動保存が例外を投げても、その Tick は終わっていて、次の課題へ進む。</summary>
        [Test]
        public void ExceptionInTheAutosave_DoesNotStopTheChallenge()
        {
            var flow = Launch(new ThrowingStore(SavedRun()));
            Pick(flow, "つづきから");
            var last = flow.Tick;
            Assert.Throws<NotSupportedException>(() =>
            {
                RunUntilGoal(flow);
                last = -1;
            });
            Assert.That(last, Is.Not.EqualTo(-1));
            var ran = flow.TotalRunTicks - 600;
            Assert.That(flow.Tick, Is.EqualTo(last + ran), "達成した Tick も数える");
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That((flow.Screen, flow.Challenge), Is.EqualTo((FlowScreen.Edit, 2)));
        }

        /// <summary>保存できない理由は、課題を切り替えて案内が替わっても、保存できるまで分かる。</summary>
        [Test]
        public void ReasonOfAFailedSave_SurvivesOtherNotices()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = Launch(store);
            Pick(flow, "最初から");
            SaveFromPause(flow);
            Pick(flow, "つづける");
            Tap(flow, FlowKey.NextChallenge);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(4), "保存できていないことが、一時停止の項目に残る");
        }

        private sealed class ThrowingStore : ISaveStore
        {
            private readonly string _content;

            public ThrowingStore(string content) => _content = content;

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                (content, failure) = (_content, string.Empty);
                return SaveReadStatus.Loaded;
            }

            public bool TryWrite(string content, out string failure) => throw new NotSupportedException("書く");

            public bool TryDelete(out string failure) => throw new NotSupportedException("消す");
        }
    }
}
