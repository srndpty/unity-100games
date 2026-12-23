using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 既存のセーブを知らせずに失う不具合（F02）の再現。画面とキーと保存先の中身だけを見て、保存の仕組みには触れない。
    /// どれも移行前のコードでは失敗する。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "別のプログラムが使用中です。";

        private static string SavedWorld()
        {
            var config = new VoxelConfig();
            return SaveCodec.Encode(new VoxelRun(config, 7), config);
        }

        private static VoxelFlow Launch(ISaveStore store)
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), store, 42);
            flow.Start(0);
            return flow;
        }

        private static void Tap(VoxelFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        /// <summary>「あたらしい世界」は、いつも下から 2 番目にある。</summary>
        private static void StartNew(VoxelFlow flow)
        {
            while (flow.Cursor < flow.TitleItems - 2) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
        }

        private static void SaveFromPause(VoxelFlow flow)
        {
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
        }

        [Test]
        public void LaunchWhileLocked_TellsThePlayer()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedWorld(), ReadFailure = Locked });
            Assert.That(flow.TitleItems, Is.EqualTo(3), "読み直す手段がある");
        }

        [Test]
        public void SaveRecoveredAfterLaunch_IsNotOverwritten()
        {
            var saved = SavedWorld();
            var store = new MemorySaveStore { Content = saved, ReadFailure = Locked };
            var flow = Launch(store);
            StartNew(flow);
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
            StartNew(flow);
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void BrokenSave_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = Launch(store);
            StartNew(flow);
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo("garbage"));
        }

        [Test]
        public void SaveThatAppearedAfterLaunch_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore();
            var flow = Launch(store);
            StartNew(flow);
            var saved = store.Content = SavedWorld();
            SaveFromPause(flow);
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        [Test]
        public void ReadableSave_AsksBeforeANewWorldStarts()
        {
            var flow = Launch(new MemorySaveStore { Content = SavedWorld() });
            StartNew(flow);
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void RealFileLockedAtLaunch_IsNotOverwritten()
        {
            var folder = Path.Combine(Path.GetTempPath(), "g091-regression-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, SavedWorld());
                var before = File.ReadAllBytes(path);
                VoxelFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    flow = Launch(new FileSaveStore(path));
                    StartNew(flow);
                }

                SaveFromPause(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
