using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・時計と速さ・クリックの照合・命令の記録。</summary>
    public sealed class FlowTests
    {
        private static LifeFlow Playing(int seed = 1)
        {
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(seed);
            return flow;
        }

        /// <summary>60fps のフレームで <paramref name="from"/> から <paramref name="to"/> 秒まで進める（1 フレームの刻みには上限がある）。</summary>
        private static void Frames(LifeFlow flow, double from, double to)
        {
            for (var i = 1; from + (i / 60.0) <= to + 1e-9; i++) { flow.Advance(from + (i / 60.0)); }
        }

        private static int First(LifeFlow flow, FurnitureKind kind) => CarePlan.First(flow.Run!, kind);

        private static void Click(LifeFlow flow, int furniture)
        {
            flow.Enqueue(Intent.PickFurniture(furniture, flow.Selected, flow.PickVersion));
            flow.FlushIntents();
        }

        [Test]
        public void TitleStartsTheDayStopped()
        {
            var flow = new LifeFlow(new LifeConfig(), 7);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Assert.That(flow.Seed, Is.EqualTo(LifeFlow.SeedFor(7, 1)));
            Assert.That(flow.Selected, Is.EqualTo(0), "最初の住人を選んだ状態で始まる");

            // 止めている間は Core が進まない
            flow.Advance(0);
            flow.Advance(5);
            Assert.That(flow.Run!.Tick, Is.EqualTo(0));
        }

        [Test]
        public void HowToReturnsToTitle()
        {
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Enqueue(Intent.Pick(PickTarget.Next, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void SpeedControlsTicks()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 0));
            Frames(flow, 0, 1);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
            Assert.That(flow.Run!.Tick, Is.EqualTo(2), "1 倍は 2 Tick/秒");

            flow.Enqueue(Intent.Press(InputKey.Fast, 1));
            Frames(flow, 1, 2);
            Assert.That(flow.Run.Tick, Is.EqualTo(2 + 6));

            flow.Enqueue(Intent.Press(InputKey.Faster, 2));
            Frames(flow, 2, 3);
            Assert.That(flow.Run.Tick, Is.EqualTo(8 + 16));

            // Space で止めて、もう一度で直前の速さに戻る
            flow.Enqueue(Intent.Press(InputKey.Stop, 3));
            Frames(flow, 3, 4);
            Assert.That(flow.Run.Tick, Is.EqualTo(24));
            flow.Enqueue(Intent.Press(InputKey.Stop, 4));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Faster));

            flow.Enqueue(Intent.Pick(PickTarget.Speed, (int)GameSpeed.Normal, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
        }

        [Test]
        public void OrdersWhileStoppedTakeEffectAfterResuming()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            Click(flow, tv);
            var r = flow.Run!.ResidentAt(0);
            Assert.That(r.Queue.Count, Is.EqualTo(1));
            Assert.That(flow.Run.Tick, Is.EqualTo(0));
            Assert.That(flow.Executed, Is.EqualTo(1));
            Assert.That(flow.Log[0].Command, Is.EqualTo(LifeCommand.Queue(0, tv)));
            Assert.That(flow.Log[0].Accepted, Is.True);
            Assert.That(flow.Cues.Queued, Is.EqualTo(1));

            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.StepTicks(1);
            Assert.That(r.Action, Is.EqualTo(ActionKind.Watch));
            Assert.That(r.ActionReason, Is.EqualTo(ReasonKind.Queued));
        }

        [Test]
        public void AFurnitureClickGoesOnlyToTheResidentSelectedWhenPressed()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);

            // 押したときは住人 0 を選んでいた。当てる前に住人 1 を選び直したら、住人 1 には積まない（063）
            flow.Enqueue(Intent.PickFurniture(tv, 0, flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.NextResident));
            var stale = Intent.PickFurniture(tv, 0, flow.PickVersion);
            flow.FlushIntents();
            Assert.That(flow.Run!.ResidentAt(0).Queue.Count, Is.EqualTo(1));
            Assert.That(flow.Selected, Is.EqualTo(1));
            flow.Enqueue(stale);
            flow.FlushIntents();
            Assert.That(flow.Run.ResidentAt(1).Queue, Is.Empty);
            Assert.That(flow.Run.ResidentAt(0).Queue.Count, Is.EqualTo(1));
            Assert.That(flow.Executed, Is.EqualTo(1));

            // 住人を選んでいなければ拒否の案内だけ
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(LifeFlow.NoResident));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "選択を外すのが先で、一時停止はしない");
            var rejects = flow.Cues.Reject;
            Click(flow, tv);
            Assert.That(flow.Cues.Reject, Is.EqualTo(rejects + 1));
            Assert.That(flow.Notice, Is.EqualTo(Texts.RejectText(Refusal.NoResident)));
            Assert.That(flow.Executed, Is.EqualTo(1));

            // もう一度 Esc で一時停止
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void SelectingByClickAndFloorClearsIt()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Pick(PickTarget.Resident, 1, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(1));
            flow.Enqueue(Intent.Pick(PickTarget.Resident, 2, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(1), "範囲外の住人は無視");
            flow.Enqueue(Intent.Pick(PickTarget.Floor, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(LifeFlow.NoResident));
        }

        [Test]
        public void DequeueUsesTheEntryIdNotThePosition()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            var shower = First(flow, FurnitureKind.Shower);
            Click(flow, tv);
            Click(flow, shower);
            var r = flow.Run!.ResidentAt(0);
            var first = r.Queue[0].Id;
            var second = r.Queue[1].Id;

            // 先頭の × を押した後、当てる前に先頭が別の手段で消えていても、2 番目は取り消さない
            var press = Intent.PickDequeue(0, first, flow.PickVersion);
            flow.Run.Apply(LifeCommand.Cancel(0, first));
            flow.Enqueue(press);
            flow.FlushIntents();
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(Refusal.NoEntry));
            Assert.That(r.Queue.Count, Is.EqualTo(1));
            Assert.That(r.Queue[0].Id, Is.EqualTo(second));

            // Delete は選んでいる住人の最後の指示を取り消す
            Click(flow, tv);
            var last = r.Queue[1].Id;
            flow.Enqueue(Intent.Press(InputKey.DropLast));
            flow.FlushIntents();
            Assert.That(r.Queue.Count, Is.EqualTo(1));
            Assert.That(r.Queue[0].Id, Is.EqualTo(second));
            Assert.That(flow.Log[flow.Log.Count - 1].Command, Is.EqualTo(LifeCommand.Cancel(0, last)));
            Assert.That(flow.Cues.Cancelled, Is.EqualTo(1));
        }

        [Test]
        public void CancellingTheRunningOrderEndsItRightAway()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            Click(flow, tv);
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.StepTicks(1);
            var r = flow.Run!.ResidentAt(0);
            Assert.That(r.ActionQueueEntry, Is.EqualTo(r.Queue[0].Id));
            flow.Enqueue(Intent.PickDequeue(0, r.Queue[0].Id, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(r.HasActivity, Is.False, "取り消した行動はその場で終わり、席を返す");
            Assert.That(flow.Run.Reservations.SeatOf(0), Is.LessThan(0));
        }

        [Test]
        public void QueueLimitIsRefusedWithAReason()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            for (var i = 0; i < flow.Rules.QueueCapacity; i++) { Click(flow, tv); }
            Click(flow, tv);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(Refusal.QueueFull));
            Assert.That(flow.Notice, Is.EqualTo(Texts.RejectText(Refusal.QueueFull)));
            Assert.That(flow.NoticeIsWarning, Is.True);
        }

        [Test]
        public void ClicksFromAnEarlierScreenAreDropped()
        {
            var flow = Playing();
            var old = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.Pick(PickTarget.Resident, 0, flow.PickVersion));
            flow.FlushIntents();
            flow.Enqueue(Intent.PickFurniture(First(flow, FurnitureKind.Tv), 0, old));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void InputQueuedBeyondTheEndOfTheDayIsDropped()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 0));
            flow.FlushIntents();
            flow.StepTicks(flow.Rules.DayTicks - 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));

            // 最後の Tick は 0.5 秒（30 刻み）で進む。0.55 秒に押したクリックは結果の画面に移った後なので当てない（061）
            Frames(flow, 0, 29 / 60.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var version = flow.PickVersion;
            flow.Enqueue(Intent.PickFurniture(First(flow, FurnitureKind.Tv), 0, version, 0.55));
            flow.Enqueue(Intent.Press(InputKey.Confirm, 0.55));
            flow.Advance(0.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Executed, Is.Zero);
            Assert.That(flow.Serial, Is.EqualTo(1), "結果の画面の決定（もう 1 日）も当てない");
        }

        [Test]
        public void FocusLossPausesAndTheRegainingClickIsDropped()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.FlushIntents();
            flow.OnFocusChanged(false, 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスがない間の入力は捨てる");

            flow.OnFocusChanged(true, 2.0);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, LifeFlow.PauseResume, flow.PickVersion, 2.05));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "ウィンドウを選び直すクリックは捨てる（010）");
            flow.Enqueue(Intent.Pick(PickTarget.Menu, LifeFlow.PauseResume, flow.PickVersion, 2.5));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void TheResultScreenShowsEitherLogAndStartsANewSeed()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.StepTicks(flow.Rules.DayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Run!.Finished, Is.True);
            Assert.That(flow.Cues.Win + flow.Cues.Lose, Is.EqualTo(1));
            var selected = flow.Selected;
            flow.Enqueue(Intent.Press(InputKey.NextResident));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo((selected + 1) % HouseMap.ResidentCount));
            flow.Enqueue(Intent.Pick(PickTarget.Resident, selected, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(selected));

            var seed = flow.Seed;
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Serial, Is.EqualTo(2));
            Assert.That(flow.Seed, Is.Not.EqualTo(seed));
            Assert.That(flow.Run!.Tick, Is.Zero);
        }

        [Test]
        public void TheLogScrollsWithinTheEntriesAndResetsWhenTheResidentChanges()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.StepTicks(flow.Rules.DayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            var count = flow.Run!.ResidentAt(flow.Selected).Log.Count;
            Assert.That(count, Is.GreaterThan(LifeFlow.LogStep * 2));

            void Key(InputKey k, int times = 1)
            {
                for (var i = 0; i < times; i++) { flow.Enqueue(Intent.Press(k)); }
                flow.FlushIntents();
            }

            Key(InputKey.LogNewer);
            Assert.That(flow.LogScroll, Is.Zero);
            Key(InputKey.LogOlder);
            Assert.That(flow.LogScroll, Is.EqualTo(LifeFlow.LogStep));
            Key(InputKey.LogOlder, count);
            Assert.That(flow.LogScroll, Is.EqualTo(count - 1));
            Key(InputKey.LogNewer);
            Assert.That(flow.LogScroll, Is.EqualTo(count - 1 - LifeFlow.LogStep));
            Key(InputKey.NextResident);
            Assert.That(flow.LogScroll, Is.Zero);
        }

        [Test]
        public void PauseMenuLeadsBackToTheTitle()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.MenuCursor, Is.EqualTo(LifeFlow.PauseResume), "画面が替わったら、同じ列の残りの入力は捨てる");
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);
            Assert.That(flow.Selected, Is.EqualTo(LifeFlow.NoResident));
        }

        [Test]
        public void PausedMenuStopsTheClock()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 0));
            Frames(flow, 0, 1);
            Assert.That(flow.Run!.Tick, Is.EqualTo(2));
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1));
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1));
            Frames(flow, 1, 3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Run.Tick, Is.EqualTo(2));
        }

        [Test]
        public void PreviewTellsWhatAClickWouldDo()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            Assert.That(flow.Preview(tv), Is.EqualTo((LifeCommand.Queue(0, tv), Refusal.None)));
            Assert.That(flow.Preview(-1), Is.Null);
            Assert.That(flow.IsFurnitureTaken(tv), Is.False);
            for (var i = 0; i < flow.Rules.QueueCapacity; i++) { Click(flow, tv); }
            Assert.That(flow.Preview(tv)!.Value.Refusal, Is.EqualTo(Refusal.QueueFull));
        }

        [Test]
        public void EventsBecomeCuesAndNotices()
        {
            var flow = Playing(3);
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.FlushIntents();
            var goals = 0;
            while (flow.Screen == FlowScreen.Playing)
            {
                flow.StepTicks(1);
                goals = flow.Cues.Goal;
            }

            Assert.That(flow.Cues.Use, Is.GreaterThan(0));
            Assert.That(flow.Cues.Door, Is.EqualTo(2), "出勤と帰宅");
            Assert.That(goals, Is.GreaterThan(0));
        }

        [Test]
        public void TheCommandLogKeepsTheLatestEntries()
        {
            var flow = Playing();
            var tv = First(flow, FurnitureKind.Tv);
            for (var i = 0; i < 70; i++)
            {
                Click(flow, tv);
                flow.Enqueue(Intent.Press(InputKey.DropLast));
                flow.FlushIntents();
            }

            Assert.That(flow.Executed, Is.EqualTo(140));
            Assert.That(flow.Log.Count, Is.EqualTo(64));
            Assert.That(flow.Find(140)!.Value.Index, Is.EqualTo(140));
            Assert.That(flow.Find(1), Is.Null);
        }
        [Test]
        public void TimestampedInputsGiveTheSameDayAtAnyFrameRate([Values(30, 144)] int fps)
        {
            Assert.That(Play(fps), Is.EqualTo(Play(60)));
        }

        /// <summary>同じ時刻に押した入力を、決まったフレームレートで 40 秒届ける。最後の状態のハッシュ。</summary>
        private static uint Play(int fps)
        {
            var flow = Playing(5);
            var tv = First(flow, FurnitureKind.Tv);
            var shower = First(flow, FurnitureKind.Shower);
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 0));
            var sent = new bool[3];
            for (var i = 1; i <= fps * 40; i++)
            {
                var now = (double)i / fps;
                if (!sent[0] && now >= 3.01)
                {
                    sent[0] = true;
                    flow.Enqueue(Intent.PickFurniture(tv, 0, flow.PickVersion, 3.01));
                }

                if (!sent[1] && now >= 7.33)
                {
                    sent[1] = true;
                    flow.Enqueue(Intent.Press(InputKey.Fast, 7.33));
                    flow.Enqueue(Intent.Pick(PickTarget.Resident, 1, flow.PickVersion, 7.33));
                    flow.Enqueue(Intent.PickFurniture(shower, 1, flow.PickVersion, 7.34));
                }

                if (!sent[2] && now >= 21.7)
                {
                    sent[2] = true;
                    flow.Enqueue(Intent.Press(InputKey.Faster, 21.7));
                }

                flow.Advance(now);
            }

            Assert.That(flow.Executed, Is.EqualTo(2));
            return flow.Run!.StateHash();
        }
    }
}
