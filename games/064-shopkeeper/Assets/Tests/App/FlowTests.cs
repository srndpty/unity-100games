using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・朝の操作・交渉・時刻付きの入力・一時停止とフォーカス・セーブと続きから。</summary>
    public sealed class FlowTests
    {
        private static ShopFlow Flow(MemorySaveStore? store = null, FlowSettings? settings = null) =>
            new(new ShopConfig(), store ?? new MemorySaveStore(), 7, settings ?? new FlowSettings { EnterTicks = 3, LeaveTicks = 2 });

        private static void Key(ShopFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key));
            flow.FlushIntents();
        }

        private static void Pick(ShopFlow flow, PickTarget target, int value = 0)
        {
            flow.Enqueue(Intent.Pick(target, value, flow.PickVersion));
            flow.FlushIntents();
        }

        /// <summary>朝に薬草を 3 個並べて開店し、品を手に取る客がカウンターに来るまで進めた Flow。</summary>
        private static ShopFlow Haggling(MemorySaveStore? store = null)
        {
            var flow = Flow(store);
            flow.StartNew();
            for (int i = 0; i < 3; i++)
            {
                Pick(flow, PickTarget.Buy, 0);
                Pick(flow, PickTarget.Shelve, 0);
            }

            Pick(flow, PickTarget.Open);
            for (int t = 0; t < 2000 && flow.Visit != Visit.Haggling; t++) { flow.StepTicks(1); }
            Assert.That(flow.Visit, Is.EqualTo(Visit.Haggling));
            return flow;
        }

        [Test]
        public void TitleHowToMorningBusinessNightResultAgainOrder()
        {
            var flow = Flow();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));

            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            var first = flow.Run!;
            var merchant = new Merchant();
            var screens = new System.Collections.Generic.List<FlowScreen>();
            for (int t = 0; t < 100_000 && flow.Screen != FlowScreen.Result; t++)
            {
                foreach (var i in merchant.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
                if (screens.Count == 0 || screens[screens.Count - 1] != flow.Screen) { screens.Add(flow.Screen); }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(first.Finished, Is.True);
            var expected = Enumerable.Range(0, 7).SelectMany(_ => new[] { FlowScreen.Morning, FlowScreen.Business, FlowScreen.Night }).ToList();
            expected.Add(FlowScreen.Result);
            Assert.That(screens, Is.EqualTo(expected), "朝 → 営業 → 夜 を 7 回、最後は結果");
            Assert.That(flow.Cues.Success + flow.Cues.Failure, Is.EqualTo(1));
            Assert.That(merchant.Failures, Is.Empty);

            // 結果の後の操作は試合を変えない
            var hash = first.StateHash();
            flow.Enqueue(Intent.Press(InputKey.Buy));
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(first.StateHash(), Is.EqualTo(hash));

            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Seed, Is.Not.EqualTo(first.Seed), "再プレイは新しいシード");
            Assert.That(flow.Serial, Is.EqualTo(2));
        }

        [Test]
        public void QuitFromTitle()
        {
            var flow = Flow();
            Key(flow, InputKey.Up);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void MorningKeysMoveRowBuyShelveAndTag()
        {
            var flow = Flow();
            flow.StartNew();
            var run = flow.Run!;
            Key(flow, InputKey.Down);
            Assert.That(flow.Row, Is.EqualTo(1));
            Key(flow, InputKey.Up);
            Key(flow, InputKey.Up);
            Assert.That(flow.Row, Is.EqualTo(ShopConfig.ItemCount - 1), "上の端から下の端へ回る");
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Buy);
            Key(flow, InputKey.Buy);
            Assert.That(run.Warehouse[0], Is.EqualTo(2));
            Key(flow, InputKey.Shelve);
            Assert.That(run.Shelf[0], Is.EqualTo(1));
            Key(flow, InputKey.Unshelve);
            Assert.That(run.Shelf[0], Is.EqualTo(0));
            Key(flow, InputKey.Right);
            Assert.That(run.Tags[0], Is.EqualTo(105));
            Key(flow, InputKey.Left);
            Key(flow, InputKey.Left);
            Assert.That(run.Tags[0], Is.EqualTo(95));
            Assert.That(flow.LastCommand, Is.EqualTo(CommandKind.SetTag));
        }

        [Test]
        public void RejectedMorningCommandShowsReasonAndChangesNothing()
        {
            var flow = Flow();
            flow.StartNew();
            var run = flow.Run!;
            var hash = run.StateHash();
            Pick(flow, PickTarget.Shelve, 3);
            Assert.That(flow.LastOutcome.Reason, Is.EqualTo(Reject.NotInWarehouse));
            Assert.That(flow.Notice, Is.EqualTo(ShopFlow.RejectText(Reject.NotInWarehouse)));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(run.StateHash(), Is.EqualTo(hash));

            // 値札の端を超える操作は Core に送る前に止める
            for (int i = 0; i < 30; i++) { Pick(flow, PickTarget.TagUp, 3); }
            Assert.That(run.Tags[3], Is.EqualTo(ShopConfig.MaxTag));
        }

        [Test]
        public void RowButtonsActOnTheirOwnItemAndDoublePickBuysTwo()
        {
            var flow = Flow();
            flow.StartNew();
            var run = flow.Run!;

            // 同じフレームの 2 回押し（同じ版）は 2 個になる。行の選択が変わっても押した品に効く
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 4, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Row, 7, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 4, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(run.Warehouse[4], Is.EqualTo(2));
            Assert.That(run.Warehouse[7], Is.EqualTo(0));
            Assert.That(flow.Row, Is.EqualTo(4));
        }

        [Test]
        public void OfferAcceptAndDeclineThroughTheFlow()
        {
            var flow = Haggling();
            var run = flow.Run!;
            var d = run.Deal!;
            Assert.That(flow.OfferPrice, Is.EqualTo(d.TagPrice), "はじめは値札の額");
            var step = flow.OfferStep(d.Item);
            Key(flow, InputKey.Up);
            Assert.That(flow.OfferPrice, Is.EqualTo(d.TagPrice + step));
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Down);
            Assert.That(flow.OfferPrice, Is.EqualTo(d.TagPrice - step));

            // 期待を超える値なら言い返される → 受け入れると売れる
            while (flow.OfferPrice <= d.Expect) { Key(flow, InputKey.Up); }
            Key(flow, InputKey.Confirm);
            if (d.State == DealState.Countered)
            {
                var counter = d.Counter;
                Key(flow, InputKey.Accept);
                Assert.That(d.State, Is.EqualTo(DealState.Sold));
                Assert.That(d.Price, Is.EqualTo(counter));
            }

            Assert.That(flow.Visit, Is.EqualTo(Visit.Leaving));
            Assert.That(run.Deal, Is.Null);

            // 次の客で断る
            for (int t = 0; t < 2000 && flow.Visit != Visit.Haggling && flow.Screen == FlowScreen.Business; t++) { flow.StepTicks(1); }
            if (flow.Visit == Visit.Haggling)
            {
                var shelf = run.OnShelf(run.Deal!.Item);
                Key(flow, InputKey.Decline);
                Assert.That(run.LastDeal!.State, Is.EqualTo(DealState.Walked));
                Assert.That(run.Shelf[run.LastDeal.Item], Is.EqualTo(shelf), "品は棚へ戻る");
            }
        }

        [Test]
        public void DoubleClickOnOfferIsNotASecondOffer()
        {
            var flow = Haggling();
            var d = flow.Run!.Deal!;
            while (flow.OfferPrice <= d.Expect) { Key(flow, InputKey.Up); }

            // 同じ版で 2 回押す：2 回目は 1 回目で版が進んだので捨てる
            var v = flow.PickVersion;
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, v));
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, v));
            flow.FlushIntents();
            Assert.That(d.Offers, Is.EqualTo(1));
        }

        [Test]
        public void KeysDuringEnteringAreIgnored()
        {
            var flow = Flow(settings: new FlowSettings { EnterTicks = 30, LeaveTicks = 2 });
            flow.StartNew();
            Pick(flow, PickTarget.Buy, 0);
            Pick(flow, PickTarget.Shelve, 0);
            Pick(flow, PickTarget.Open);
            Assert.That(flow.Visit, Is.EqualTo(Visit.Entering));
            var executed = flow.Executed;
            Key(flow, InputKey.Confirm);
            Key(flow, InputKey.Accept);
            Key(flow, InputKey.Decline);
            Assert.That(flow.Executed, Is.EqualTo(executed));
        }

        [Test]
        public void PauseStopsTheClockAndPickVersionDropsOldClicks()
        {
            var flow = Flow(settings: new FlowSettings { EnterTicks = 30, LeaveTicks = 2 });
            flow.StartNew();
            Pick(flow, PickTarget.Open);
            var ticks = flow.VisitTicks;
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.StepTicks(100);
            Assert.That(flow.VisitTicks, Is.EqualTo(ticks), "一時停止の間は進まない");
            var stale = Intent.Pick(PickTarget.Open, 0, flow.PickVersion - 1);
            flow.Enqueue(stale);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "前の画面の版のクリックは捨てる");
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Business));
            flow.StepTicks(1);
            Assert.That(flow.VisitTicks, Is.EqualTo(ticks - 1));
        }

        [Test]
        public void FocusLossPausesAndDropsPendingInputAndReturningClick()
        {
            var flow = Flow();
            flow.StartNew();
            flow.Advance(10.0);
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion, 10.01));
            flow.OnFocusChanged(false, 10.02);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Press(InputKey.Cancel, 10.03));
            flow.Advance(10.05);
            Assert.That(flow.Run!.Warehouse[0], Is.EqualTo(0), "失う前の保留の入力も捨てる");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "失っている間の入力で再開しない");

            flow.OnFocusChanged(true, 11.0);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.PauseResume, flow.PickVersion, 11.05));
            flow.Advance(11.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "ウィンドウを選び直すクリックは捨てる");
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.PauseResume, flow.PickVersion, 11.5));
            flow.Advance(11.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
        }

        [Test]
        public void ClickPressedBeforeTheVisitChangedIsDropped()
        {
            // 客が入ってくる間に押した「値段を出す」は、時刻まで進めた間に交渉の段へ変わったので当てない（060・061）
            var flow = new ShopFlow(new ShopConfig { BrowseWeight = 0 }, new MemorySaveStore(), 7, new FlowSettings { EnterTicks = 12, LeaveTicks = 10, MaxTicksPerFrame = 60 });
            flow.StartNew();
            Pick(flow, PickTarget.Buy, 0);
            Pick(flow, PickTarget.Shelve, 0);
            flow.Advance(0);
            flow.Enqueue(Intent.Pick(PickTarget.Open, 0, flow.PickVersion, 0));
            flow.Advance(0.05);
            Assert.That(flow.Visit, Is.EqualTo(Visit.Entering));

            // 0.05 秒の画面（入ってくる段）を見て 0.4 秒に押したクリックを、0.5 秒のフレームで当てる。0.2 秒で交渉の段に変わっている
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion, 0.4));
            flow.Advance(0.5);
            Assert.That(flow.Visit, Is.EqualTo(Visit.Haggling));
            var d = flow.Run!.Deal!;
            Assert.That(d.Offers, Is.EqualTo(0), "前の段で押したクリックは当てない");

            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion, 0.6));
            flow.Advance(0.7);
            Assert.That(d.Offers, Is.EqualTo(1), "今の段で押せば当たる");
        }

        [Test]
        public void SameClicksAtDifferentFrameRatesGiveTheSameState([Values(30, 60, 144, 240)] int fps)
        {
            uint Play(int rate)
            {
                var flow = Flow(settings: new FlowSettings { EnterTicks = 20, LeaveTicks = 15 });
                flow.StartNew();
                var script = new (double Time, Intent Intent)[]
                {
                    (0.10, Intent.Press(InputKey.Buy)),
                    (0.20, Intent.Press(InputKey.Buy)),
                    (0.30, Intent.Press(InputKey.Shelve)),
                    (0.40, Intent.Press(InputKey.Shelve)),
                    (0.50, Intent.Press(InputKey.Right)),
                    (0.60, Intent.Press(InputKey.Confirm)),
                };
                var next = 0;
                for (int frame = 0; frame <= rate * 6; frame++)
                {
                    var now = frame / (double)rate;
                    while (next < script.Length && script[next].Time <= now)
                    {
                        flow.Enqueue(Intent.Press(script[next].Intent.Key, script[next].Time));
                        next++;
                    }

                    flow.Advance(now);
                }

                return flow.Run!.StateHash() ^ (uint)flow.Visit ^ ((uint)flow.VisitTicks << 8);
            }

            Assert.That(Play(fps), Is.EqualTo(Play(60)));
        }

        [Test]
        public void SaveIsWrittenEachMorningAndContinueRestoresIt()
        {
            var store = new MemorySaveStore();
            var flow = Flow(store);
            Assert.That(flow.CanContinue, Is.False);
            flow.StartNew();
            Assert.That(store.Writes, Is.EqualTo(1), "1 日目の朝");
            var merchant = new Merchant();
            for (int t = 0; t < 100_000 && !(flow.Screen == FlowScreen.Morning && flow.Run!.Day == 3); t++)
            {
                foreach (var i in merchant.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            Assert.That(store.Writes, Is.EqualTo(3));
            var morning = flow.Run!.StateHash();

            // 朝に少し操作してからタイトルへ（今朝のセーブから続ける）
            Pick(flow, PickTarget.TagUp, 2);
            Key(flow, InputKey.Cancel);
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.True);

            var again = new ShopFlow(new ShopConfig(), store, 99);
            Assert.That(again.CanContinue, Is.True);
            Key(again, InputKey.Down);
            Key(again, InputKey.Confirm);
            Assert.That(again.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(again.Run!.Day, Is.EqualTo(3));
            Assert.That(again.Run.StateHash(), Is.EqualTo(morning));
        }

        [Test]
        public void SaveFailureKeepsPlayingAndFinishedRunDeletesTheSave()
        {
            var store = new MemorySaveStore { WriteFailure = "容量が足りません" };
            var flow = Flow(store);
            flow.StartNew();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(flow.SaveProblem, Does.StartWith("朝のセーブに失敗しました"));
            Assert.That(flow.Notice, Is.Empty, "取引の案内とは混ぜない");
            Assert.That(flow.CanContinue, Is.False);

            var done = new MemorySaveStore();
            var f2 = new ShopFlow(new ShopConfig { Days = 1 }, done, 3, new FlowSettings { EnterTicks = 1, LeaveTicks = 1 });
            f2.StartNew();
            Assert.That(done.Content, Is.Not.Null);
            var m = new Merchant();
            for (int t = 0; t < 10_000 && f2.Screen != FlowScreen.Result; t++)
            {
                foreach (var i in m.Next(f2)) { f2.Enqueue(i); }
                f2.StepTicks(1);
            }

            Assert.That(f2.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(done.Content, Is.Null, "終わった試合のセーブは消す");
            Assert.That(f2.CanContinue, Is.False);
        }

        [Test]
        public void UnreadableSaveIsReportedOnTitle()
        {
            var store = new MemorySaveStore { Content = "kind=shop-064\n" };
            var flow = Flow(store);
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Notice, Does.StartWith("セーブを読めません"));
            Key(flow, InputKey.Down);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }
    }
}
