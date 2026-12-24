using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 移行前の不具合の再現。既存のセーブを知らせずに失う（F02・F18）、最終問の保存をやり直せない（F07）、
    /// 自動保存の例外で問のクリアが止まる。画面とキーと保存先の中身だけを見て、保存の仕組みには触れない。
    /// どれも移行前のコードでは失敗する。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "別のプログラムが使用中です。";

        private static string SavedRun()
        {
            var config = new EchoConfig();
            return SaveCodec.Encode(new EchoRun(config, 7), config);
        }

        private static string BeforeGoal(EchoConfig config) =>
            SaveCodec.Encode(GoalStep.BeforeGoal(config, 2026).Run, config);

        private static EchoFlow Launch(ISaveStore store, EchoConfig? config = null)
        {
            var flow = new EchoFlow(config ?? new EchoConfig(), new FlowSettings(), store, 42);
            flow.Start(0);
            return flow;
        }

        private static void Tap(EchoFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        private static void Pick(EchoFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), item);
            while (flow.Cursor != index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        private static void SaveFromPause(EchoFlow flow)
        {
            Tap(flow, FlowKey.Back);
            Pick(flow, "保存する");
        }

        /// <summary>ゴールの 1 歩手前から W で着く Tick だけを進める。</summary>
        private static void StepIntoTheGoal(EchoFlow flow)
        {
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Up, true, 1);
            flow.StepOneTick();
        }

        private static EchoFlow FailedFinish(MemorySaveStore store)
        {
            var config = new EchoConfig { StageCount = 1 };
            store.Content = BeforeGoal(config);
            var flow = Launch(store, config);
            Pick(flow, "つづきから");
            store.WriteFailure = "disk full";
            StepIntoTheGoal(flow);
            Assert.That(flow.Run!.Finished, Is.True);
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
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
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void RealFileLockedAtLaunch_IsNotOverwritten()
        {
            var folder = Path.Combine(Path.GetTempPath(), "g093-regression-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, SavedRun());
                var before = File.ReadAllBytes(path);
                EchoFlow flow;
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

        /// <summary>F07：全問クリアの保存に失敗しても、結果の画面でやり直せる。</summary>
        [Test]
        public void FailedFinalSave_CanBeRetriedOnTheResult()
        {
            var store = new MemorySaveStore();
            var flow = FailedFinish(store);
            store.WriteFailure = null;
            Pick(flow, "保存をやり直す");
            Assert.That(store.Content, Is.EqualTo(SaveCodec.Encode(flow.Run!, new EchoConfig { StageCount = 1 })));
        }

        /// <summary>F07：保存できていない全問クリアを、確かめずに捨てない。</summary>
        [TestCase("もう一度")]
        [TestCase("タイトルへ")]
        public void UnsavedFinish_IsNotDiscardedWithoutAsking(string item)
        {
            var flow = FailedFinish(new MemorySaveStore());
            var run = flow.Run;
            Pick(flow, item);
            Assert.That(flow.Run, Is.SameAs(run));
        }

        /// <summary>自動保存が例外を投げても、その Tick は終わっていて、クリアの画面へ進み、失敗として数える。</summary>
        [Test]
        public void ExceptionInTheAutosave_DoesNotStopTheStage()
        {
            var config = new EchoConfig();
            var store = new ThrowingStore(BeforeGoal(config));
            var flow = Launch(store);
            Pick(flow, "つづきから");
            var tick = flow.Tick;
            Assert.Throws<NotSupportedException>(() => StepIntoTheGoal(flow));
            Assert.That(flow.Tick, Is.EqualTo(tick + 1));
            Assert.That((flow.AutoSaves, flow.AutoSaveFailures), Is.EqualTo((0, 1)));
            var hash = flow.Run!.Hash();
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.StageClear));
            Assert.That(flow.Run.Hash(), Is.EqualTo(hash), "次の問を勝手に進めない");
        }

        /// <summary>保存できない理由は、補助表示などの案内に替わっても、保存できるまで分かる。</summary>
        [Test]
        public void ReasonOfAFailedSave_SurvivesOtherNotices()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = Launch(store);
            Pick(flow, "最初から");
            SaveFromPause(flow);
            Pick(flow, "つづける");
            Tap(flow, FlowKey.Assist);
            Tap(flow, FlowKey.Assist);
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
