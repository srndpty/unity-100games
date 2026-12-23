using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 移行前の不具合の再現。既存のセーブを知らせずに失う（F02）、保存できない理由が別の案内で消える、
    /// 達成の自動保存が Tick の途中の盤面を書く。画面とキーと保存先の中身だけを見て、保存の仕組みには触れない。
    /// どれも移行前のコードでは失敗する。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "別のプログラムが使用中です。";

        private static string SavedWorld()
        {
            var config = new SandConfig();
            return SaveCodec.Encode(new SandRun(config, 7), config);
        }

        private static SandFlow Launch(ISaveStore store, SandConfig? config = null)
        {
            var flow = new SandFlow(config ?? new SandConfig(), new FlowSettings(), store, 42);
            flow.Start(0);
            return flow;
        }

        private static void Tap(SandFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        private static void Pick(SandFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), item);
            while (flow.Cursor != index) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        private static void SaveFromPause(SandFlow flow)
        {
            Tap(flow, FlowKey.Back);
            Pick(flow, "保存する");
        }

        [Test]
        public void LaunchWhileLocked_TellsThePlayer()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedWorld(), ReadFailure = Locked });
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(3), "読み直す手段がある");
        }

        [Test]
        public void SaveRecoveredAfterLaunch_IsNotOverwritten()
        {
            var saved = SavedWorld();
            var store = new MemorySaveStore { Content = saved, ReadFailure = Locked };
            var flow = Launch(store);
            Pick(flow, "新しい世界");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            store.ReadFailure = null;
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void SaveThatIsStillUnreadable_IsNotOverwritten()
        {
            var saved = SavedWorld();
            var store = new MemorySaveStore { Content = saved, ReadFailure = Locked };
            var flow = Launch(store);
            Pick(flow, "新しい世界");
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void BrokenSave_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = Launch(store);
            Pick(flow, "新しい世界");
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo("garbage"));
        }

        [Test]
        public void SaveThatAppearedAfterLaunch_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore();
            var flow = Launch(store);
            Pick(flow, "新しい世界");
            var saved = store.Content = SavedWorld();
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void ReadableSave_AsksBeforeANewWorldStarts()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedWorld() });
            Pick(flow, "新しい世界");
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void RealFileLockedAtLaunch_IsNotOverwritten()
        {
            var folder = Path.Combine(Path.GetTempPath(), "g092-regression-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, SavedWorld());
                var before = File.ReadAllBytes(path);
                SandFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    flow = Launch(new FileSaveStore(path));
                    Pick(flow, "新しい世界");
                }

                SaveFromPause(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>ブラシで達成した Tick に書かれるのは、その Tick を進め終えた、画面と同じ盤面であること。</summary>
        [Test]
        public void GoalReachedByTheBrush_SavesTheFinishedTick()
        {
            var config = new SandConfig { WaterGoalCount = SandWorld.CellCount - SandWorld.Width + 1, SandGoalHeight = 1 };
            var start = new SandRun(config, 7);
            var cells = new byte[SandWorld.CellCount];
            Array.Fill(cells, (byte)Material.Water);
            Array.Fill(cells, (byte)Material.Air, SandWorld.CellCount - SandWorld.Width, SandWorld.Width);
            var almost = SandRun.Restore(
                SandWorld.Restore(config, 7, 0, cells, new short[cells.Length], 0, start.InitialWood),
                start.InitialWood, new GoalState(false, true, true), -1);
            var store = new MemorySaveStore { Content = SaveCodec.Encode(almost, config) };
            var flow = Launch(store, config);
            Pick(flow, "つづきから");
            Tap(flow, FlowKey.Digit2);
            Assert.That(flow.Run!.Goal.All, Is.False);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.BrushPointer(time, 0, SandWorld.Height - 1, 0, true);
            flow.BrushPointer(time, 0, SandWorld.Height - 1, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Run!.Goal.All, Is.True);
            Assert.That(store.Content, Is.EqualTo(SaveCodec.Encode(flow.Run, config)));
        }

        /// <summary>保存できない理由は、時間停止などの案内に替わっても、保存できるまでどこかに出ている。</summary>
        [Test]
        public void ReasonOfAFailedSave_SurvivesOtherNotices()
        {
            var store = new MemorySaveStore { WriteFailure = "disk full" };
            var flow = Launch(store);
            Pick(flow, "新しい世界");
            SaveFromPause(flow);
            Pick(flow, "つづける");
            Tap(flow, FlowKey.PauseToggle);
            Tap(flow, FlowKey.PauseToggle);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.CurrentItems.Length, Is.EqualTo(4), "保存できていないことが、一時停止の項目に残る");
        }
    }
}
