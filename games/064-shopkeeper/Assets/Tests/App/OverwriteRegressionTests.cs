using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// F05：確認なしに、既存のセーブを自動保存で書き換えたり、試合の終わりに消したりしない。
    /// 移行前の公開 API だけで書いてあるので、修正前のコードにもそのまま当てられる。
    /// </summary>
    public sealed class OverwriteRegressionTests
    {
        private const string Locked = "他のプロセスが使用中です";
        private static readonly string _original = FlowLab.MorningSave();

        [Test]
        public void F05_LockedAtLaunchThenReleased_StartKeepsTheSave()
        {
            var store = new ProbeStore { Content = _original, ReadFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            store.ReadFailure = null;
            FlowLab.Start(flow);
            Assert.That(store.Content, Is.EqualTo(_original));
        }

        [Test]
        public void F05_StillLockedAtStart_KeepsTheSave()
        {
            var store = new ProbeStore { Content = _original, ReadFailure = Locked };
            FlowLab.Start(FlowLab.NewFlow(store));
            Assert.That(store.Content, Is.EqualTo(_original));
        }

        /// <summary>始めた時の書き込みも失敗していた。復旧した後の翌朝の自動保存だけを見る。</summary>
        [Test]
        public void F05_RecoveredWhilePlaying_NextMorningKeepsTheSave()
        {
            var store = new ProbeStore { Content = _original, ReadFailure = Locked, WriteFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            FlowLab.Start(flow);
            (store.ReadFailure, store.WriteFailure) = (null, null);
            FlowLab.PlayDay(flow);
            Assert.That((flow.Run!.Day, store.Content), Is.EqualTo((2, _original)));
        }

        /// <summary>読めなかったセーブが無くなった。戻ってくるかもしれないので、確かめるまで新しいセーブを置かない。</summary>
        [Test]
        public void F05_UnreadableSaveVanished_StartDoesNotTakeItsPlace()
        {
            var store = new ProbeStore { Content = _original, ReadFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            (store.ReadFailure, store.Content) = (null, null);
            FlowLab.Start(flow);
            Assert.That(store.Content, Is.Null);
        }

        [Test]
        public void F05_SaveThatAppearedAfterLaunch_StartKeepsIt()
        {
            var store = new ProbeStore();
            var flow = FlowLab.NewFlow(store);
            store.Content = _original;
            FlowLab.Start(flow);
            Assert.That(store.Content, Is.EqualTo(_original));
        }

        [Test]
        public void F05_BrokenSave_StartKeepsTheFile()
        {
            var broken = _original.Replace("day=3", "day=4", StringComparison.Ordinal);
            var store = new ProbeStore { Content = broken };
            FlowLab.Start(FlowLab.NewFlow(store));
            Assert.That(store.Content, Is.EqualTo(broken));
        }

        [Test]
        public void F05_ReadableSave_StartKeepsItUntilConfirmed()
        {
            var store = new ProbeStore { Content = _original };
            FlowLab.Start(FlowLab.NewFlow(store));
            Assert.That(store.Content, Is.EqualTo(_original));
        }

        /// <summary>この試合は 1 度も保存できていない。終わったときに消してよいセーブは無い。</summary>
        [Test]
        public void F05_FinishingAGameThatWasNeverSaved_DoesNotDeleteTheOldSave()
        {
            var store = new ProbeStore { Content = _original, ReadFailure = Locked, WriteFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            FlowLab.Start(flow);
            FlowLab.PlayToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((_original, 0)));
        }

        /// <summary>読めない別の試合のセーブがあっても、今の試合の復帰地点として数えない。</summary>
        [Test]
        public void SaveOfAnotherGame_IsNotTheReturnPointOfThisGame()
        {
            var store = new ProbeStore { Content = _original, WriteFailure = Locked, ReadFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            store.ReadFailure = null;
            FlowLab.Start(flow);
            if (flow.Screen == FlowScreen.Morning) { Assert.That((flow.SavedDay, flow.SaveBehind), Is.EqualTo((0, true))); }
        }

        /// <summary>「続きから」で始めただけでは書かない。</summary>
        [Test]
        public void ContinueAlone_DoesNotWrite()
        {
            var store = new ProbeStore { Content = _original };
            var flow = FlowLab.NewFlow(store);
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, flow.Run!.Day, store.WriteCalls), Is.EqualTo((FlowScreen.Morning, 3, 0)));
        }

        /// <summary>接客の案内（買わずに帰った）を、タイトルのセーブの案内として出さない。</summary>
        [Test]
        public void TradeNotice_IsNotCarriedToTheTitle()
        {
            var flow = FlowLab.NewFlow(new ProbeStore());
            FlowLab.Start(flow);
            FlowLab.Tap(flow, InputKey.Shelve);
            Assert.That((flow.NoticeIsWarning, flow.Notice.Length > 0), Is.EqualTo((true, true)));
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Choose(flow, ShopFlow.PauseTitle);
            Assert.That((flow.Screen, flow.Notice), Is.EqualTo((FlowScreen.Title, "")));
        }

        [Test]
        public void F05_RealFileLockedAtLaunch_StartKeepsTheBytes()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game064-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, _original);
                var before = File.ReadAllBytes(path);
                ShopFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = FlowLab.NewFlow(new FileSaveStore(path));
                    Assert.That(flow.CanContinue, Is.False);
                }

                FlowLab.Start(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
