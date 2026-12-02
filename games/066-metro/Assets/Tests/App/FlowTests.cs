using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ、ドラッグの解決、時刻付きの入力、一時停止とフォーカス。</summary>
    public sealed class FlowTests
    {
        private const int C0 = 0;
        private const int T1 = 1;
        private const int C2 = 2;
        private const int S3 = 3;
        private const int T4 = 4;
        private const int C5 = 5;

        private static MetroCommand LastCommand(MetroFlow flow) => flow.Log[flow.Log.Count - 1].Command;

        private static MetroFlow Playing(int seed = 3)
        {
            var flow = new MetroFlow(new MetroConfig(), seed);
            flow.StartNew();
            return flow;
        }

        private static Vec2i At(MetroFlow flow, int station) => flow.Rules.Position(station);

        private static void Drag(MetroFlow flow, int from, int to)
        {
            flow.Enqueue(Intent.DragBegin(At(flow, from), flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(At(flow, to), flow.PickVersion));
            flow.FlushIntents();
        }

        // ---- 画面の流れ ----

        [Test]
        public void TitleHowToPlayResultAgain()
        {
            var flow = new MetroFlow(new MetroConfig(), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "画面が変わったら同じ回の残りの入力は捨てる");
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var first = flow.Run!;

            // 何もしなければ混雑で終わり、結果から再プレイすると新しいシードの試合
            for (var i = 0; i < 100_000 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(first.Result, Is.EqualTo(MetroOutcome.Overcrowded));
            var ticks = first.Ticks;
            flow.StepTicks(50);
            Assert.That(first.Ticks, Is.EqualTo(ticks), "結果の画面では進まない");
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Seed, Is.Not.EqualTo(first.Seed));
            Assert.That(flow.Serial, Is.EqualTo(2));
        }

        [Test]
        public void ResultScreenIgnoresEdits()
        {
            var flow = Playing();
            for (var i = 0; i < 100_000 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            var executed = flow.Executed;
            Drag(flow, C0, T1);
            flow.Enqueue(Intent.Press(InputKey.Delete));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(executed), "結果の画面では編集を送らない");
            Assert.That(flow.Run!.Lines.All(l => l == null), Is.True);
        }

        [Test]
        public void PauseMenuStopsTicksAndReturnsToTitle()
        {
            var flow = Playing();
            flow.StepTicks(10);
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var ticks = flow.Run!.Ticks;
            flow.Step(100);
            flow.StepTicks(10);
            Assert.That(flow.Run.Ticks, Is.EqualTo(ticks), "一時停止メニューでは進まない");
            Drag(flow, C0, T1);
            Assert.That(flow.Executed, Is.Zero, "一時停止メニューでは編集しない");
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void StoppedTimeStillAcceptsEdits()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            flow.Step(200);
            Assert.That(flow.Run!.Ticks, Is.Zero, "時間を止めたら Core は進まない");
            Drag(flow, C0, T1);
            Assert.That(flow.LastOutcome.Accepted, Is.True, "止めていても路線は引ける");
            flow.Enqueue(Intent.Press(InputKey.Stop));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
        }

        [Test]
        public void SpeedSetsTicksPerStep()
        {
            var flow = Playing();
            flow.Step(60);
            Assert.That(flow.Run!.Ticks, Is.EqualTo(30), "1 倍は 30 Tick/秒");
            flow.Enqueue(Intent.Press(InputKey.Fast));
            flow.FlushIntents();
            flow.Step(60);
            Assert.That(flow.Run.Ticks, Is.EqualTo(90), "2 倍は 60 Tick/秒");
        }

        // ---- ドラッグの解決 ----

        [Test]
        public void DragOpensExtendsAndTrimsLikePlanned()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Open(C0, T1, 0)));
            Assert.That(flow.SelectedLine, Is.Zero);
            Drag(flow, T1, C2);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Extend(0, T1, C2)));
            Drag(flow, C0, C5);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Extend(0, C0, C5)), "先頭の端からも延ばせる");
            Drag(flow, C2, T1);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Trim(0, C2)), "端から隣の駅へ引くと端を外す");
            Assert.That(flow.Run!.Lines[0]!.Stops, Is.EqualTo(new[] { C5, C0, T1 }));
            Assert.That(flow.Log.All(r => r.Outcome.Accepted), Is.True);
        }

        [Test]
        public void SelectingEmptySlotOpensNewLineFromAnEnd()
        {
            var flow = Playing();
            Drag(flow, C0, T1);

            // ○0 は路線 1 の端だが、空いている路線 3 を選んでいると新設になる
            flow.Enqueue(Intent.Press(InputKey.Line3));
            flow.FlushIntents();
            Drag(flow, C0, C5);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Open(C0, C5, 2)));
            Assert.That(flow.Run!.Lines[2]!.Stops, Is.EqualTo(new[] { C0, C5 }));
            Assert.That(flow.SelectedLine, Is.EqualTo(2));
        }

        [Test]
        public void CrowdCueSoundsForEachStationThatStartsCrowding()
        {
            // 路線を引かずに待つと、駅が順に混雑し始める。ある駅の混雑が続いている間に別の駅が混雑し始めても鳴る
            var flow = Playing();
            var run = flow.Run!;
            var before = new bool[run.Rules.StationCount];
            var starts = 0;
            var overlapped = false;
            while (flow.Screen == FlowScreen.Playing)
            {
                flow.StepTicks(1);
                var any = false;
                for (var s = 0; s < before.Length; s++)
                {
                    var now = run.Crowd(s) > 0;
                    if (now && !before[s])
                    {
                        if (before.Any(b => b)) { overlapped = true; }
                        any = true;
                    }

                    before[s] = now;
                }

                if (any) { starts++; }
            }

            Assert.That(overlapped, Is.True, "別の駅の混雑中に混雑し始める場面を通る");
            Assert.That(flow.Cues.Crowd, Is.EqualTo(starts));
        }

        [Test]
        public void OnlySelectedLineIsEdited()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            Drag(flow, T1, C2);

            // 選んでいる赤線の途中の駅からは新設せず、端でないと理由付きで拒否する
            Drag(flow, T1, T4);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Extend(0, T1, T4)));
            Assert.That(flow.LastOutcome.Reason, Is.EqualTo(Reject.NotEnd));
            Assert.That(flow.Notice, Does.StartWith("赤線の端の駅から"));
            Assert.That(flow.Run!.Lines[1], Is.Null);

            // 青線を開いて選んでいる間は、赤線の端から引いても赤線を延ばさず・外さない
            flow.Enqueue(Intent.Press(InputKey.Line2));
            flow.FlushIntents();
            Drag(flow, T4, C5);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Open(T4, C5, 1)));
            var hash = flow.Run.StateHash();
            Drag(flow, C2, S3);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Extend(1, C2, S3)));
            Assert.That(flow.LastOutcome.Reason, Is.EqualTo(Reject.NotEnd));
            Drag(flow, C2, T1);
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Extend(1, C2, T1)), "赤線の端の区間を外さない");
            Assert.That(flow.Run.StateHash(), Is.EqualTo(hash));
            Assert.That(flow.Run.Lines[0]!.Stops, Is.EqualTo(new[] { C0, T1, C2 }));
            Assert.That(MetroFlow.Describe(MetroCommand.Trim(0, C2)), Is.EqualTo("赤線の端を外す"));
        }

        [Test]
        public void RetiringLineIsNotEditedNorReplaced()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            Drag(flow, T1, C2);
            flow.StepTicks(5);
            flow.Enqueue(Intent.Press(InputKey.Delete));
            flow.FlushIntents();
            Assume.That(flow.Run!.Lines[0]!.Retiring, Is.True);

            // 廃止中の赤線を選んだまま引いても、別の色で新設しない
            Drag(flow, C2, S3);
            Assert.That(flow.LastOutcome.Reason, Is.EqualTo(Reject.Retiring));
            Assert.That(flow.Run.Lines[1], Is.Null);
            Assert.That(flow.Run.Lines[2], Is.Null);
        }

        [Test]
        public void DragOffStationsOrCancelledDoesNothing()
        {
            var flow = Playing();
            var off = new Vec2i(8000, 4500);
            Assert.That(flow.StationAt(off), Is.EqualTo(-1));
            flow.Enqueue(Intent.DragBegin(off, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(At(flow, T1), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "駅の外で押した");

            flow.Enqueue(Intent.DragBegin(At(flow, C0), flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(off, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "駅の外で離した");

            flow.Enqueue(Intent.DragBegin(At(flow, C0), flow.PickVersion));
            flow.Enqueue(Intent.DragCancel());
            flow.Enqueue(Intent.DragEnd(At(flow, T1), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "取り消した");

            flow.Enqueue(Intent.DragBegin(At(flow, C0), flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.Enqueue(Intent.DragEnd(At(flow, T1), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "Esc はドラッグ中なら取り消し");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "一時停止にはならない");
        }

        [Test]
        public void PickRadiusFindsStationNearCenter()
        {
            var flow = Playing();
            var p = At(flow, S3);
            Assert.That(flow.StationAt(p + new Vec2i(699, 0)), Is.EqualTo(S3));
            Assert.That(flow.StationAt(p + new Vec2i(700, 0)), Is.EqualTo(S3), "ちょうどの距離は含む");
            Assert.That(flow.StationAt(p + new Vec2i(701, 0)), Is.EqualTo(-1));
        }

        [Test]
        public void SelectionAtPressDecidesEvenIfChangedBeforeRelease()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            flow.Enqueue(Intent.Press(InputKey.Line2));
            flow.FlushIntents();

            // 路線 2（空き）を選んで押し、離す前に路線 1 を選び直しても、押した時点の選択（新設）になる
            flow.Enqueue(Intent.DragBegin(At(flow, C0), flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Line1));
            flow.Enqueue(Intent.DragEnd(At(flow, C5), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Open(C0, C5, 1)));
        }

        [Test]
        public void LinesChangedDuringDragCancelIt()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            Drag(flow, T1, C2);
            flow.Enqueue(Intent.DragBegin(At(flow, C2), flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Preview(At(flow, S3))!.Value.Command, Is.EqualTo(MetroCommand.Extend(0, C2, S3)));
            Assert.That(flow.Preview(At(flow, S3))!.Value.Outcome.Accepted, Is.True);

            // 押してから離すまでに路線が変わった（ここでは削除）なら、離しても編集しない
            flow.Enqueue(Intent.Pick(PickTarget.Remove, 0, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(At(flow, S3), flow.PickVersion));
            var executed = flow.Executed;
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(executed + 1), "削除だけが送られた");
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Remove(0)));
            Assert.That(flow.NoticeIsWarning, Is.True);
        }

        [Test]
        public void RemoveByKeyAndChip()
        {
            var flow = Playing();
            Drag(flow, C0, T1);
            flow.Enqueue(Intent.Press(InputKey.Delete));
            flow.FlushIntents();
            Assert.That(LastCommand(flow), Is.EqualTo(MetroCommand.Remove(0)));
            Assert.That(flow.Run!.Lines[0]!.Retiring, Is.True);
            flow.Enqueue(Intent.Pick(PickTarget.Remove, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.LastOutcome.Reason, Is.EqualTo(Reject.Retiring));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(flow.Notice, Is.EqualTo(MetroFlow.RejectText(Reject.Retiring)));
        }

        // ---- 時刻付きの入力 ----

        [Test]
        public void IntentsApplyAtTheirTimeRegardlessOfFrameRate()
        {
            // 同じ操作を 30〜240fps・不規則な間隔で届けて、最終ハッシュが一致する
            uint? expected = null;
            foreach (var fps in new[] { 30.0, 60.0, 144.0, 240.0, -1.0 })
            {
                var flow = Playing(11);
                var rng = new RandomSeries(5);
                var events = new (double Time, Intent Intent)[]
                {
                    (0.50, Intent.DragBegin(At(flow, C0), flow.PickVersion)),
                    (0.70, Intent.DragEnd(At(flow, T1), flow.PickVersion)),
                    (2.13, Intent.DragBegin(At(flow, T1), flow.PickVersion)),
                    (2.40, Intent.DragEnd(At(flow, S3), flow.PickVersion)),
                    (5.01, Intent.Press(InputKey.Fast)),
                    (9.37, Intent.Press(InputKey.Line2)),
                    (9.90, Intent.DragBegin(At(flow, C5), flow.PickVersion)),
                    (10.31, Intent.DragEnd(At(flow, T4), flow.PickVersion)),
                    (14.02, Intent.Press(InputKey.Stop)),
                    (15.5, Intent.Press(InputKey.Stop)),
                };
                var now = 0.0;
                var next = 0;
                flow.Advance(0);
                while (now < 20)
                {
                    now += fps > 0 ? 1.0 / fps : 0.002 + (rng.Next(60) / 1000.0);
                    while (next < events.Length && events[next].Time <= now) { flow.Enqueue(events[next++].Intent.WithTime(events[next - 1].Time)); }
                    flow.Advance(now);
                }

                var hash = flow.Run!.StateHash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected), $"fps {fps}");
                Assert.That(flow.Executed, Is.EqualTo(3));
                Assert.That(flow.Log.All(r => r.Outcome.Accepted), Is.True);
            }
        }

        [Test]
        public void FocusLossPausesAndDropsPendingInput()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.DragBegin(At(flow, C0), flow.PickVersion, 0.1));
            flow.OnFocusChanged(false, 0.2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.DragEnd(At(flow, T1), flow.PickVersion, 0.3));
            flow.Advance(0.4);
            Assert.That(flow.Executed, Is.Zero);

            // 戻した直後のクリック（ウィンドウを選び直すクリック）は捨て、少し後のクリックは効く
            flow.OnFocusChanged(true, 1.0);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, MetroFlow.PauseResume, flow.PickVersion, 1.05));
            flow.Advance(1.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Pick(PickTarget.Menu, MetroFlow.PauseResume, flow.PickVersion, 1.5));
            flow.Advance(1.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void ClickFromPreviousScreenIsDropped()
        {
            var flow = new MetroFlow(new MetroConfig(), 1);
            var titleVersion = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.Enqueue(Intent.Pick(PickTarget.Line, 2, titleVersion));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.SelectedLine, Is.Zero, "タイトルの版のクリックは試合に効かない");
        }

        [Test]
        public void InputBeforeGameOverIsNotAppliedAfterResult()
        {
            // 時刻まで Tick を進めた結果で試合が終わったら、その時刻の入力は当てない（061）
            var flow = Playing();
            flow.Advance(0);
            var now = 0.0;
            while (flow.Screen == FlowScreen.Playing)
            {
                now += 0.5;
                flow.Advance(now);
            }

            // 同じフレームの列を、終わるフレームの直前まで再生し、終わるフレームの時刻に押した入力を足す
            var end = now;
            var flow2 = Playing();
            flow2.Advance(0);
            for (var t = 0.5; t < end; t += 0.5) { flow2.Advance(t); }
            Assert.That(flow2.Screen, Is.EqualTo(FlowScreen.Playing));
            flow2.Enqueue(Intent.DragBegin(At(flow2, C0), flow2.PickVersion, end));
            flow2.Enqueue(Intent.DragEnd(At(flow2, T1), flow2.PickVersion, end));
            flow2.Advance(end);
            Assert.That(flow2.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow2.Executed, Is.Zero, "結果に移った後に前の画面の入力を当てない");
        }

        [Test]
        public void SettingsAreValidated()
        {
            Assert.Throws<System.ArgumentException>(() => new MetroFlow(new MetroConfig(), 1, new FlowSettings { PickRadius = 1000 }), "駅の間隔の半分以上");
            Assert.Throws<System.ArgumentException>(() => new MetroFlow(new MetroConfig { CrowdLimit = 0 }, 1));
        }
    }
}
