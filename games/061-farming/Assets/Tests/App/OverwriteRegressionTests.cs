using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// F05：確認なしに、既存のセーブを新規開始の自動保存で書き換えたり、試合の終わりに消したりしない。
    /// 移行前の公開 API だけで書いてあるので、修正前のコードにもそのまま当てられる。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "他のプロセスが使用中です";

        /// <summary>3 日目の朝まで進めた、読める正しいセーブ。</summary>
        internal static string ProgressedSave(int seed = 11)
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(seed, store: store);
            AppLab.StartFarm(flow);
            for (var i = 0; i < 2; i++) { SleepToMorning(flow); }
            Assert.That(flow.State!.Day, Is.EqualTo(3));
            return store.Content!;
        }

        internal static void SleepToMorning(FarmFlow flow)
        {
            AppLab.Sleep(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night));
            AppLab.Tap(flow, InputButton.Confirm);
        }

        internal static void SleepToResult(FarmFlow flow)
        {
            while (flow.Screen == FlowScreen.Farm) { SleepToMorning(flow); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void F05_LockedAtLaunchThenReleased_StartKeepsTheSave()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original, ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            store.ReadFailure = null;
            AppLab.StartFarm(flow);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [Test]
        public void F05_StillLockedForReading_StartAndAutosaveKeepTheSave()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original, ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Assert.That(store.Content, Is.EqualTo(original), "はじめのセーブ");
            store.ReadFailure = null;
            if (flow.Screen == FlowScreen.Farm) { SleepToMorning(flow); }
            Assert.That(store.Content, Is.EqualTo(original), "ロックが解けた後の朝のセーブ");
        }

        [Test]
        public void F05_BrokenSave_StartKeepsTheFile()
        {
            var broken = ProgressedSave().Replace("day=3", "day=4", StringComparison.Ordinal);
            var store = new MemorySaveStore { Content = broken };
            AppLab.StartFarm(AppLab.NewFlow(store: store));
            Assert.That(store.Content, Is.EqualTo(broken));
        }

        [Test]
        public void F05_SaveThatAppearedAfterLaunch_StartKeepsIt()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(store: store);
            var original = ProgressedSave();
            store.Content = original;
            AppLab.StartFarm(flow);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [Test]
        public void F05_ReadableSave_StartKeepsItUntilConfirmed()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original };
            AppLab.StartFarm(AppLab.NewFlow(store: store));
            Assert.That(store.Content, Is.EqualTo(original));
        }

        /// <summary>この試合は 1 度も保存できていない。終わったときに消してよいセーブは無い。</summary>
        [Test]
        public void F05_FinishingAGameThatWasNeverSaved_DoesNotDeleteTheOldSave()
        {
            var original = ProgressedSave();
            var store = new UnwritableStore(original) { ReadFailure = Locked };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            SleepToResult(flow);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [Test]
        public void F05_RealFileLockedAtLaunch_StartKeepsTheBytes()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game061-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, ProgressedSave());
                var before = File.ReadAllBytes(path);
                FarmFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = new FarmFlow(new FarmConfig(), new FileSaveStore(path), 7);
                    Assert.That(flow.CanContinue, Is.False);
                }

                AppLab.StartFarm(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>書けないが、消すことはできる保存領域。</summary>
        private sealed class UnwritableStore : ISaveStore
        {
            public UnwritableStore(string content) => Content = content;

            public string? Content { get; private set; }

            public string? ReadFailure { get; set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                content = ReadFailure == null ? Content ?? "" : "";
                failure = ReadFailure ?? "";
                return ReadFailure != null ? SaveReadStatus.Failed : Content == null ? SaveReadStatus.Missing : SaveReadStatus.Loaded;
            }

            public bool TryWrite(string content, out string failure)
            {
                failure = "容量が足りません";
                return false;
            }

            public bool TryDelete(out string failure)
            {
                Content = null;
                failure = "";
                return true;
            }
        }
    }
}
