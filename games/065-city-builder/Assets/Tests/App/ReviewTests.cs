using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>コードレビュー（2026-12-02）への対応の回帰テスト：ドラッグの意図の順序と、操縦役の照合。</summary>
    public sealed class ReviewTests
    {
        private const int Y = 11;

        private static Vec2i P(int x, int y) => new(x, y);

        private static CityFlow Started(int seed = 3)
        {
            var flow = new CityFlow(new CityConfig(), seed);
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            flow.Advance(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            return flow;
        }

        // ---- P2-6：道具の選択とドラッグの順序 ----

        [Test]
        public void ToolChosenBeforePressIsUsed()
        {
            var flow = Started();
            var v = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.ToolResidential, 1.00));
            flow.Enqueue(Intent.DragBegin(P(2, 3), v, 1.01));
            flow.Enqueue(Intent.DragEnd(P(2, 3), P(4, 3), v, 1.20));
            flow.Advance(1.3);
            Assert.That(flow.Run!.Tile(3, 3).Facility, Is.EqualTo(Facility.Residential), "押す前に選んだ住宅で建てる");
        }

        [Test]
        public void ToolChosenDuringDragIsNotUsed()
        {
            var flow = Started();
            var v = flow.PickVersion;
            flow.Enqueue(Intent.DragBegin(P(1, Y), v, 1.00));
            flow.Enqueue(Intent.Press(InputKey.ToolResidential, 1.01));
            flow.Enqueue(Intent.DragEnd(P(1, Y), P(4, Y), v, 1.20));
            flow.Advance(1.3);
            Assert.That(flow.Run!.Tile(3, Y).Facility, Is.EqualTo(Facility.Road), "押した時点の道路で建てる");
            Assert.That(flow.Tool, Is.EqualTo(BuildTool.Residential), "選んだ道具は次のドラッグから");
            Assert.That(flow.DragTool, Is.Null);
        }

        [Test]
        public void SameTimeInputsApplyInQueueOrder()
        {
            var flow = Started();
            var v = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.ToolIndustrial, 2.0));
            flow.Enqueue(Intent.DragBegin(P(5, 5), v, 2.0));
            flow.Enqueue(Intent.DragEnd(P(5, 5), P(5, 5), v, 2.0));
            flow.Advance(2.0);
            Assert.That(flow.Run!.Tile(5, 5).Facility, Is.EqualTo(Facility.Industrial));
        }

        [Test]
        public void PauseOrCancelDuringDragBuildsNothing()
        {
            // 道具を選ぶ → 押す → 一時停止 → 再開 → 離す
            var flow = Started();
            var v = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.ToolResidential, 1.0));
            flow.Enqueue(Intent.DragBegin(P(2, 3), v, 1.1));
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1.2));
            flow.Advance(1.3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.DragTool, Is.Null, "画面が替わるとドラッグを捨てる");
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1.4));
            flow.Advance(1.4);
            flow.Enqueue(Intent.DragEnd(P(2, 3), P(4, 3), v, 1.5));
            flow.Enqueue(Intent.DragEnd(P(2, 3), P(4, 3), flow.PickVersion, 1.5));
            flow.Advance(1.6);
            Assert.That(flow.Executed, Is.Zero, "古い版の離す・始めていない離すは建てない");

            // 押す → 取り消し → 離す
            v = flow.PickVersion;
            flow.Enqueue(Intent.DragBegin(P(2, 3), v, 2.0));
            flow.Enqueue(Intent.DragCancel(2.1));
            flow.Enqueue(Intent.DragEnd(P(2, 3), P(4, 3), v, 2.2));
            flow.Advance(2.3);
            Assert.That(flow.Executed, Is.Zero, "取り消したドラッグは建てない");

            // 押す → 離す は建つ（対照）
            flow.Enqueue(Intent.DragBegin(P(2, 3), v, 3.0));
            flow.Enqueue(Intent.DragEnd(P(2, 3), P(4, 3), v, 3.1));
            flow.Advance(3.2);
            Assert.That(flow.Executed, Is.EqualTo(1));
            Assert.That(flow.Run!.Tile(4, 3).Facility, Is.EqualTo(Facility.Residential));
        }

        [Test]
        public void PressRightAfterFocusReturnStartsNoDrag()
        {
            var flow = Started();
            flow.Enqueue(Intent.Press(InputKey.Cancel, 0.5));
            flow.Advance(0.5);
            flow.OnFocusChanged(false, 1.0);
            flow.OnFocusChanged(true, 2.0);
            flow.Enqueue(Intent.Press(InputKey.Cancel, 2.01));
            flow.Advance(2.01);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var v = flow.PickVersion;
            flow.Enqueue(Intent.DragBegin(P(1, Y), v, 2.05));
            flow.Enqueue(Intent.DragEnd(P(1, Y), P(3, Y), v, 2.5));
            flow.Advance(2.6);
            Assert.That(flow.Executed, Is.Zero, "フォーカスを戻した直後に押したドラッグは始まらない");
        }

        // ---- P2-8〜P2-10：操縦役の照合 ----

        private static void AssertBalanced(Mayor m) =>
            Assert.That(m.Sent, Is.EqualTo(m.Accepted + m.Rejected + m.Mismatched + m.Changed + m.Dropped + m.Missing + (m.Pending ? 1 : 0)), "送った ＝ 受理 ＋ 拒否 ＋ 取り違え ＋ 状態の変化 ＋ 届かず ＋ 行方不明 ＋ 保留");

        [Test]
        public void FullRunAcceptsEveryBuild()
        {
            var (_, mayor) = Playability.PlayFlow(new CityConfig(), 3, MayorStrategy.Balanced);
            AssertBalanced(mayor);
            Assert.That(mayor.Sent, Is.GreaterThan(30));
            Assert.That(mayor.Accepted, Is.EqualTo(mayor.Sent));
            Assert.That(mayor.Pending, Is.False);
        }

        [Test]
        public void LostIntentBecomesMissing()
        {
            var flow = Started();
            var mayor = new Mayor();
            Assert.That(mayor.Next(flow).Count, Is.EqualTo(1));
            for (var i = 0; i <= Mayor.MaxWait; i++)
            {
                // 送った意図を Flow に渡さない（入力の変換で失われた）
                Assert.That(mayor.Next(flow), Is.Empty);
            }

            mayor.Verify(flow);
            Assert.That(mayor.Missing, Is.EqualTo(1));
            Assert.That(mayor.Failures, Has.Count.EqualTo(1));
            Assert.That(mayor.Pending, Is.False);
            AssertBalanced(mayor);
            flow.StepTicks(mayor.DecisionTicks);
            Assert.That(mayor.Next(flow).Count, Is.EqualTo(1), "行方不明の後は次の建設を計画する");
        }

        /// <summary>操縦役が行の道路（2 マス以上）を送るところまで進める（それまでの建設は Flow に当てる）。</summary>
        private static (CityFlow Flow, Mayor Mayor, Intent Sent) UntilRowRoad(int seed)
        {
            var flow = Started(seed);
            var mayor = new Mayor();
            for (var i = 0; i < 500; i++)
            {
                var sent = mayor.Next(flow);
                if (sent.Count == 1 && sent[0].Tool == BuildTool.Road && sent[0].From.Y == sent[0].To.Y && sent[0].To.X - sent[0].From.X >= 2) { return (flow, mayor, sent[0]); }
                foreach (var x in sent) { flow.Enqueue(x); }
                flow.StepTicks(1);
            }

            Assert.Fail("行の道路を送らない");
            return default;
        }

        [Test]
        public void InterleavedCommandIsMismatch()
        {
            // 送った建設より先に別の建設が Flow に当たった → 記録の番号の建設が違う取り違え
            var (flow, mayor, sent) = UntilRowRoad(3);
            flow.Enqueue(Intent.Drag(BuildTool.Road, sent.From, P(sent.From.X + 1, sent.From.Y), flow.PickVersion));
            flow.Enqueue(sent);
            flow.FlushIntents();
            mayor.Verify(flow);
            Assert.That(mayor.Mismatched, Is.EqualTo(1));
            Assert.That(mayor.Failures, Is.Not.Empty);
            AssertBalanced(mayor);
        }

        [Test]
        public void SameTickDifferenceIsMismatchLaterIsChange()
        {
            // 同じ Tick：送ってから当たるまでに地図が変わった（Flow を通さず Core で 2 マスを埋めた）→ 置いたマスと費用が見積もりと違う取り違え
            var (flow, mayor, sent) = UntilRowRoad(3);
            Assert.That(flow.Run!.Build(BuildTool.Road, sent.From, P(sent.From.X + 1, sent.From.Y)).Accepted, Is.True);
            flow.Enqueue(sent);
            flow.FlushIntents();
            mayor.Verify(flow);
            Assert.That(mayor.Mismatched, Is.EqualTo(1));
            Assert.That(mayor.Failures[0], Does.Contain("見積もり"));
            AssertBalanced(mayor);

            // Tick が進んでから当たった：計画時点から状態が変わった（失敗ではない）
            var (later, m2, s2) = UntilRowRoad(3);
            later.Advance(0);
            Assert.That(later.Run!.Build(BuildTool.Road, s2.From, P(s2.From.X + 1, s2.From.Y)).Accepted, Is.True);
            later.Enqueue(s2.At(1.0));
            later.Advance(1.0);
            m2.Verify(later);
            Assert.That(m2.Changed, Is.EqualTo(1));
            Assert.That(m2.Failures, Is.Empty);
            AssertBalanced(m2);
        }

        [Test]
        public void ReusingMayorOnAnotherFlowDropsItsPending()
        {
            var a = Started(1);
            var b = Started(2);
            var mayor = new Mayor();
            Assert.That(mayor.Next(a).Count, Is.EqualTo(1));
            Assert.That(a.Serial, Is.EqualTo(b.Serial), "どちらも 1 試合目");
            var sent = mayor.Next(b);
            Assert.That(mayor.Dropped, Is.EqualTo(1), "前の Flow の保留は届かずに数える");
            Assert.That(sent.Count, Is.EqualTo(1), "新しい Flow で判断し直す");
            foreach (var i in sent) { b.Enqueue(i); }
            b.FlushIntents();
            mayor.Verify(b);
            Assert.That(mayor.Accepted, Is.EqualTo(1));
            AssertBalanced(mayor);
        }

        [Test]
        public void PlayCoreRejectsZeroDecisionTicks()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => Mayor.PlayCore(CityRules.Default, 1, MayorStrategy.Balanced, decisionTicks: 0));
        }

        [Test]
        public void RecordHoldsBuiltTilesAndTicks()
        {
            var flow = Started();
            flow.StepTicks(7);
            flow.Enqueue(Intent.Drag(BuildTool.Residential, P(2, 2), P(4, 3), flow.PickVersion));
            flow.FlushIntents();
            var r = flow.Find(1)!.Value;
            Assert.That(r.Ticks, Is.EqualTo(7));
            Assert.That(r.Tiles.Count, Is.EqualTo(6));
            Assert.That(r.Tiles.All(i => flow.Run!.Tile(i).Facility == Facility.Residential), Is.True);
        }
    }
}
