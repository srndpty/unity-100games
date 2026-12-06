using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役：人と同じ入力で方針の命令を送り、Flow の記録で照合する。</summary>
    public sealed class CaretakerTests
    {
        private static LifeFlow Day(Caretaker care, int seed) => Playability.PlayWithCaretaker(new LifeConfig(), seed, care);

        private static int[] CheckSeeds => Playability.CheckSeeds;

        [TestCaseSource(nameof(CheckSeeds))]
        public void TheCaretakerWinsThroughTheSameInputsAsAPlayer(int seed)
        {
            var care = new Caretaker();
            var flow = Day(care, seed);
            Assert.That(care.Resumed, Is.True);
            Assert.That(care.Failures, Is.Empty);
            Assert.That(care.Clean, Is.True);
            Assert.That(care.Accepted, Is.GreaterThan(0));
            Assert.That(flow.Run!.Outcome, Is.EqualTo(DayOutcome.Won));
            Assert.That(flow.Executed, Is.EqualTo(care.Accepted), "送った命令は全て記録され、全て受理された");
        }

        // 速さを指定したら、その速さになったことを確かめる（レビュー P2-3：止まっていないだけで成功にしていた）
        [Test]
        public void TheCaretakerRunsAtTheRequestedSpeed()
        {
            var care = new Caretaker { RunSpeed = GameSpeed.Faster };
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);
            flow.StepTicks(1);
            care.Act(flow);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Faster));
            Assert.That(care.Resumed, Is.True);
            Assert.That(care.Failures, Is.Empty);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => care.RunSpeed = GameSpeed.Stopped);
        }

        [Test]
        public void ADroppedResumeIsRecordedOnceAndNotRetried()
        {
            var care = new Caretaker { RunSpeed = GameSpeed.Fast };
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);

            // 当てる前にフォーカスを失うと、Space と速さのキーは捨てられる（一時停止になるので Esc で手で戻す）
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true);
            flow.Enqueue(Intent.Press(InputKey.Cancel, double.NaN));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            for (var i = 0; i < 5; i++)
            {
                care.Act(flow);
                flow.StepTicks(1);
            }

            Assert.That(care.Resumed, Is.False);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped), "送り直さない");
            Assert.That(care.Failures.Count(f => f.StartsWith("再開できない", System.StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(care.Clean, Is.False);
        }

        [Test]
        public void AStopByThePlayerIsRecordedAndNotUndone()
        {
            var care = new Caretaker();
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);
            flow.StepTicks(1);
            care.Act(flow);
            Assert.That(care.Resumed, Is.True);
            flow.Enqueue(Intent.Press(InputKey.Stop, double.NaN));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            for (var i = 0; i < 5; i++)
            {
                care.Act(flow);
                flow.StepTicks(1);
            }

            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped), "操縦役は勝手に動かし直さない");
            Assert.That(care.Failures.Count(f => f.StartsWith("速さが変わった", System.StringComparison.Ordinal)), Is.EqualTo(1));
        }

        [Test]
        public void CountsStartOverForEachDay()
        {
            var care = new Caretaker();
            var flow = Day(care, 101);
            var first = care.Accepted;
            Assert.That(first, Is.GreaterThan(0));
            flow.StartNew(102);
            care.Act(flow);
            Assert.That(care.Accepted, Is.Zero);
            Assert.That(care.Resumed, Is.False, "新しい日はまた時間を動かす");
        }

        [Test]
        public void ADroppedInputIsCountedAsLost()
        {
            var care = new Caretaker();
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);
            flow.FlushIntents();
            while (!care.Waiting && flow.Screen == FlowScreen.Playing)
            {
                flow.StepTicks(1);
                care.Act(flow);
            }

            Assert.That(care.Waiting, Is.True, "命令を送った");

            // 当てる前にフォーカスを失うと、ためた入力は捨てられる
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true);
            care.Act(flow);
            Assert.That(care.Lost, Is.EqualTo(1));
            Assert.That(care.Clean, Is.False);
            Assert.That(care.Failures.Count, Is.EqualTo(1));
        }

        [Test]
        public void TheLastOrderIsVerifiedOnTheResultScreen()
        {
            var care = new Caretaker();
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);
            flow.StepTicks(flow.Rules.DayTicks - 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));

            // 最後の Tick：住人 0 を起こしておくと、方針はベッドを積む
            var run = flow.Run!;
            var r = run.ResidentAt(0);
            if (r.HasActivity) { run.EndActivity(r, ReasonKind.Completed); }
            while (r.Queue.Count > 0) { run.Apply(LifeCommand.Cancel(0, r.Queue[0].Id)); }
            care.Act(flow);
            Assert.That(care.Waiting, Is.True);

            // 命令はその Tick の始めに当たり、Tick の終わりで 1 日が終わる。照合は結果の画面で行う
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            care.Act(flow);
            care.Finish(flow);
            Assert.That(care.Waiting, Is.False);
            Assert.That(care.Accepted, Is.GreaterThan(0));
            Assert.That(care.Failures, Is.Empty);
        }

        [Test]
        public void AnOrderPressedAfterTheDayEndedIsLost()
        {
            var care = new Caretaker();
            var flow = new LifeFlow(new LifeConfig(), 7);
            flow.StartNew(101);
            care.Act(flow);
            flow.StepTicks(flow.Rules.DayTicks - 1);
            var run = flow.Run!;
            var r = run.ResidentAt(0);
            if (r.HasActivity) { run.EndActivity(r, ReasonKind.Completed); }
            while (r.Queue.Count > 0) { run.Apply(LifeCommand.Cancel(0, r.Queue[0].Id)); }
            flow.Advance(0);

            for (var i = 1; i <= 29; i++) { flow.Advance(i / 60.0); }

            // 0.55 秒に押した入力。最後の Tick は 0.5 秒（30 刻み）で進み、1 日が終わって画面が替わるので、この入力は当てない（061）
            care.Act(flow, 0.55);
            Assert.That(care.Waiting, Is.True);
            flow.Advance(0.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            care.Finish(flow);
            Assert.That(care.Waiting, Is.False);
            Assert.That(care.Lost, Is.EqualTo(1));
            Assert.That(care.Accepted, Is.Zero);
            Assert.That(care.Clean, Is.False);
        }
    }
}
