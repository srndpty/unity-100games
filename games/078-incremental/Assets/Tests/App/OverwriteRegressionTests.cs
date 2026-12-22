using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>F01：読めないセーブがあるときの新規開始が、確認なしに既存のファイルを書き換えない。</summary>
    public sealed class OverwriteRegressionTests
    {
        private const long BaseUtc = 1_700_000_000;

        /// <summary>施設を 1 つ買い、残高 25 まで進めたセーブ。</summary>
        internal static string ProgressedSave(long savedUtc, int extraClicks = 25)
        {
            var game = new IncrementalGame(IncrementalConfig.CreateDefault(), savedUtc);
            for (var i = 0; i < 15 + extraClicks; i++)
            {
                game.Click(out _);
                if (i == 14) { Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None)); }
            }

            return IncrementalSaveCodec.Encode(game);
        }

        [Test]
        public void F01_LockedAtLaunchThenReleased_StartNewKeepsTheSave()
        {
            var original = ProgressedSave(BaseUtc);
            var store = new MemorySaveStore { Content = original, ReadFailure = "他のプロセスが使用中です" };
            var flow = new IncrementalFlow(IncrementalConfig.CreateDefault(), store, new FakeClock(BaseUtc + 60));
            store.ReadFailure = null;
            flow.Apply(Intent.StartNew());
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [Test]
        public void F01_StillLockedForReading_StartNewKeepsTheSave()
        {
            var original = ProgressedSave(BaseUtc);
            var store = new MemorySaveStore { Content = original, ReadFailure = "他のプロセスが使用中です" };
            var flow = new IncrementalFlow(IncrementalConfig.CreateDefault(), store, new FakeClock(BaseUtc + 60));
            flow.Apply(Intent.StartNew());
            flow.StepFixedTicks(IncrementalFlow.AutoSaveIntervalTicks * 2);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        [Test]
        public void F01_BrokenSave_StartNewKeepsTheFile()
        {
            var broken = ProgressedSave(BaseUtc).Replace("balance=25", "balance=26", StringComparison.Ordinal);
            var store = new MemorySaveStore { Content = broken };
            var flow = new IncrementalFlow(IncrementalConfig.CreateDefault(), store, new FakeClock(BaseUtc + 60));
            flow.Apply(Intent.StartNew());
            Assert.That(store.Content, Is.EqualTo(broken));
        }

        [Test]
        public void F01_RealFileLockedAtLaunch_StartNewKeepsTheBytes()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game078-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "incremental.sav");
                File.WriteAllText(path, ProgressedSave(BaseUtc));
                var before = File.ReadAllBytes(path);
                IncrementalFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = new IncrementalFlow(IncrementalConfig.CreateDefault(), new FileSaveStore(path), new FakeClock(BaseUtc + 60));
                    Assert.That(flow.SaveStatus, Is.EqualTo(SaveSlotStatus.IoFailed));
                }

                flow.Apply(Intent.StartNew());
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
