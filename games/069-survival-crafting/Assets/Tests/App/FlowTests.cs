using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・時刻付きの入力・一時停止とフォーカス・拒否の案内・出来事の合図。</summary>
    public class FlowTests
    {
        private static SurvivalFlow Playing(int seed = 7)
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), seed + 1000);
            flow.StartWithSeed(seed);
            return flow;
        }

        [Test]
        public void TitleHowToAndStart()
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.MenuCursor, Is.EqualTo(SurvivalFlow.TitleStart));
            flow.Press(InputButton.Gather);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run, Is.Not.Null);
            Assert.That(flow.Serial, Is.EqualTo(1));
        }

        [Test]
        public void QuitIsRequestedFromTitle()
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 1);
            flow.Press(InputButton.Up);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void PauseStopsTicksAndTitleDropsTheRun()
        {
            var flow = Playing();
            flow.StepTicks(10);
            Assert.That(flow.Run!.Tick, Is.EqualTo(10));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(10);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Run.Tick, Is.EqualTo(10));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run.Tick, Is.EqualTo(15));
            flow.Press(InputButton.Cancel);
            flow.Press(InputButton.Down);
            flow.FlushIntents();
            Assert.That(flow.MenuCursor, Is.EqualTo(SurvivalFlow.PauseResume), "画面が変わった後の同じ列の入力は捨てる");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void PauseStopsTheClockToo()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Advance(1.0);
            var ticks = flow.Run!.Tick;
            Assert.That(ticks, Is.EqualTo(6), "1 フレームの上限");
            flow.Press(InputButton.Cancel, 0, 1.0);
            flow.Advance(5.0);
            Assert.That(flow.Run.Tick, Is.EqualTo(ticks));
            flow.Press(InputButton.Cancel, 0, 5.0);
            flow.Advance(5.0);
            flow.Advance(5.125);
            Assert.That(flow.Run.Tick, Is.EqualTo(ticks + 3), "再開した時刻から数え直す");
        }

        [Test]
        public void FocusLossPausesAndDropsHeldKeysAndPendingIntents()
        {
            var flow = Playing();
            flow.Press(InputButton.Right);
            flow.StepTicks(1);
            Assert.That(flow.HeldMove(), Is.EqualTo((1, 0)));
            flow.Press(InputButton.Gather);
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.HeldMove(), Is.EqualTo((0, 0)));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスがない間の入力は捨てる");
            flow.OnFocusChanged(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            Assert.That(flow.CommandsSent, Is.EqualTo(0));
        }

        /// <summary>ウィンドウを選び直すクリックで一時停止のメニューを押さない。戻る通知とクリックのどちらが先でも（010）。</summary>
        [Test]
        public void ClicksAroundFocusReturnAreDropped()
        {
            var flow = Playing();
            flow.OnFocusChanged(false);
            flow.Enqueue(Intent.Menu(SurvivalFlow.PauseTitle, flow.Version, 9.9));
            flow.OnFocusChanged(true, 10.0);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスがない間に届いたクリック");
            flow.Enqueue(Intent.Menu(SurvivalFlow.PauseTitle, flow.Version, 9.95));
            flow.Enqueue(Intent.Menu(SurvivalFlow.PauseTitle, flow.Version, 10.1));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻る前後のクリック");
            Assert.That(flow.AcceptsPointerAt(10.3), Is.True);
            flow.Enqueue(Intent.Menu(SurvivalFlow.PauseResume, flow.Version, 10.3));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "少し後のクリックは効く");
        }

        [Test]
        public void OppositeKeysLaterPressWinsAndReleaseRestores()
        {
            var flow = Playing();
            flow.Press(InputButton.Left);
            flow.Press(InputButton.Right);
            flow.FlushIntents();
            Assert.That(flow.HeldMove(), Is.EqualTo((1, 0)));
            flow.Release(InputButton.Right);
            flow.FlushIntents();
            Assert.That(flow.HeldMove(), Is.EqualTo((-1, 0)));

            // 同じ操作の別のキー：片方を離しても、もう片方が押されていれば効く
            flow.Press(InputButton.Up, 0);
            flow.Press(InputButton.Up, 1);
            flow.Release(InputButton.Up, 0);
            flow.FlushIntents();
            Assert.That(flow.HeldMove(), Is.EqualTo((-1, 1)));
        }

        [Test]
        public void WalkingMovesThePlayerThroughTheCore()
        {
            var flow = Playing();
            var x = flow.Run!.Player.X;
            flow.Press(InputButton.Right);
            flow.StepTicks(3);
            Assert.That(flow.Run.Player.X, Is.EqualTo(x + (3 * flow.Rules.PlayerSpeed)));
            flow.Release(InputButton.Right);
            flow.StepTicks(3);
            Assert.That(flow.Run.Player.X, Is.EqualTo(x + (3 * flow.Rules.PlayerSpeed)));
        }

        [Test]
        public void RefusalShowsNoticeThenClears()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Craft(0));
            flow.StepTicks(1);
            Assert.That(flow.LastRefusal, Is.EqualTo(Reject.MissingInput));
            Assert.That(flow.Notice, Is.EqualTo(Texts.Refusal(Reject.MissingInput)));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            flow.StepTicks(new FlowSettings().NoticeTicks);
            Assert.That(flow.Notice, Is.Empty);
        }

        [Test]
        public void SlotClickWithStaleItemIsRefused()
        {
            var flow = Playing();
            flow.Run!.Give(ItemKind.Berry, 2);
            flow.Run.SetBody(flow.Run.Rules.HealthMax, 100);
            flow.Enqueue(Intent.Slot(0, ItemKind.Skewer, false));
            flow.FlushIntents();
            Assert.That(flow.LastRefusal, Is.EqualTo(Reject.SlotChanged));
            flow.Enqueue(Intent.Slot(0, ItemKind.Berry, false));
            flow.FlushIntents();
            Assert.That(flow.Run.Inventory.Total(ItemKind.Berry), Is.EqualTo(1));
            Assert.That(flow.Cues.Ate, Is.EqualTo(1));
            flow.Enqueue(Intent.Slot(0, ItemKind.Berry, true));
            flow.FlushIntents();
            Assert.That(flow.Run.Inventory.Total(ItemKind.Berry), Is.EqualTo(0));
        }

        /// <summary>
        /// 品目を持たない枠の意図（空として描いた枠のクリック）は当てない。押した時刻まで Tick を進める間に採集品が入っても、
        /// 見ていない物を捨てない・使わない（PR のレビュー）。
        /// </summary>
        [Test]
        public void SlotIntentWithoutADrawnItemIsDropped()
        {
            var flow = Playing();
            var run = flow.Run!;
            run.SetBody(run.Rules.HealthMax, 100);
            run.Stand(11, 8, Facing.Left);
            flow.Press(InputButton.Gather);
            flow.Release(InputButton.Gather);
            flow.FlushIntents();
            Assert.That(run.GatherCell, Is.GreaterThanOrEqualTo(0));
            flow.StepTicks(run.GatherTotal - 1);
            Assert.That(run.Inventory.ItemAt(0), Is.EqualTo(ItemKind.None), "まだ空");

            // 空の枠を右クリック・左クリックしたつもりの意図の前に、採集が終わって枠に入る
            flow.StepTicks(1);
            Assert.That(run.Inventory.ItemAt(0), Is.Not.EqualTo(ItemKind.None));
            var total = run.Inventory.Total(run.Inventory.ItemAt(0));
            flow.Enqueue(Intent.Slot(0, ItemKind.None, true));
            flow.Enqueue(Intent.Slot(0, ItemKind.None, false));
            flow.FlushIntents();
            Assert.That(flow.CommandsSent, Is.EqualTo(1), "採集の 1 件だけ");
            Assert.That(run.Inventory.Total(run.Inventory.ItemAt(0)), Is.EqualTo(total));
        }

        [Test]
        public void CommandEventsAreCountedOnce()
        {
            var flow = Playing();
            flow.Run!.Give(ItemKind.Twig, 2);
            flow.Run.Give(ItemKind.Stone, 1);
            flow.Enqueue(Intent.Craft(0));
            flow.StepTicks(3);
            Assert.That(flow.Cues.Crafted, Is.EqualTo(1));
            Assert.That(flow.CommandsAccepted, Is.EqualTo(1));
        }

        [Test]
        public void LosingGoesToResultAndAgainStartsANewSeed()
        {
            var flow = Playing();
            var seed = flow.Run!.Seed;
            flow.Run.SetBody(1, 0);
            flow.Press(InputButton.Right);
            flow.StepTicks(200);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Run.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(flow.Cues.Lost, Is.EqualTo(1));
            Assert.That(flow.HeldMove(), Is.EqualTo((0, 0)));
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run.Seed, Is.Not.EqualTo(seed));
            Assert.That(flow.Serial, Is.EqualTo(2));
        }

        [Test]
        public void WinningGoesToResult()
        {
            var flow = Playing();
            var run = flow.Run!;
            run.SetFire(run.Rules.Map.Cell(15, 7), FireKind.Hearth, 5000);
            run.SetTick(run.Rules.TotalTicks - 3);
            flow.StepTicks(3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(run.Result, Is.EqualTo(RunResult.Won));
            Assert.That(flow.Cues.Won, Is.EqualTo(1));
        }

        [Test]
        public void MenuClickWithStaleVersionIsDropped()
        {
            var flow = new SurvivalFlow(new SurvivalConfig(), 1);
            var version = flow.Version;
            flow.Press(InputButton.Down);
            flow.FlushIntents();
            flow.Enqueue(Intent.Menu(SurvivalFlow.TitleStart, version));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Menu(SurvivalFlow.TitleStart, flow.Version));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void IntentAfterTheRunEndsInTheSameFrameIsDropped()
        {
            var flow = Playing();
            var run = flow.Run!;
            run.SetBody(1, 0);
            run.Give(ItemKind.Berry, 1);
            flow.Advance(0);
            // 倒れる Tick（飢えの間隔）より後の時刻に押した入力は、結果の画面へ移った後なので当てない
            var interval = run.Rules.CopyConfig().StarveInterval;
            var late = (interval + 2) / (double)FlowSettings.TickRate;
            for (var frame = 1; frame * 3 < interval - 3; frame++) { flow.Advance(frame / 10.0); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.Slot(0, ItemKind.Berry, true, late));
            flow.Advance(late + 0.05);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.CommandsSent, Is.EqualTo(0));
            Assert.That(run.Inventory.Total(ItemKind.Berry), Is.EqualTo(1));
        }

        /// <summary>同じ時刻付きのキー操作を 30〜240fps と不規則な間隔で届けて、同じハッシュになる（022）。</summary>
        [Test]
        public void SameTimedInputsGiveSameHashAtAnyFrameRate()
        {
            var script = new List<Intent>
            {
                Intent.Press(InputButton.Right, 0, 0.10),
                Intent.Press(InputButton.Up, 0, 0.37),
                Intent.Release(InputButton.Right, 0, 0.71),
                Intent.Press(InputButton.Left, 0, 1.03),
                Intent.Release(InputButton.Up, 0, 1.30),
                Intent.Release(InputButton.Left, 0, 1.55),
                Intent.Press(InputButton.Gather, 0, 1.60),
                Intent.Release(InputButton.Gather, 0, 1.62),
                Intent.Press(InputButton.Down, 0, 2.20),
                Intent.Release(InputButton.Down, 0, 2.90),
            };

            uint Play(IReadOnlyList<double> frames)
            {
                var flow = Playing(3);
                flow.Advance(0);
                var next = 0;
                foreach (var now in frames)
                {
                    while (next < script.Count && script[next].Time <= now) { flow.Enqueue(script[next++]); }
                    flow.Advance(now);
                }

                return flow.Run!.StateHash();
            }

            List<double> Even(double fps)
            {
                var list = new List<double>();
                for (var t = 1.0 / fps; t <= 4.0; t += 1.0 / fps) { list.Add(t); }
                list.Add(4.0);
                return list;
            }

            var irregular = new List<double>();
            var rng = new IntGeometry.RandomSeries(11);
            for (var t = 0.0; t < 4.0;)
            {
                t = System.Math.Min(4.0, t + (rng.Range(3, 45) / 1000.0));
                irregular.Add(t);
            }

            var expected = Play(Even(60));
            Assert.That(Play(Even(30)), Is.EqualTo(expected));
            Assert.That(Play(Even(144)), Is.EqualTo(expected));
            Assert.That(Play(Even(240)), Is.EqualTo(expected));
            Assert.That(Play(irregular), Is.EqualTo(expected));
        }

        [Test]
        public void InvalidSettingsAreRejected()
        {
            Assert.Throws<System.ArgumentException>(() => new SurvivalFlow(new SurvivalConfig(), 1, new FlowSettings { MaxTicksPerFrame = 0 }));
            var bad = new SurvivalConfig { DarkDamage = 0 };
            Assert.Throws<System.ArgumentException>(() => new SurvivalFlow(bad, 1));
        }
    }
}
