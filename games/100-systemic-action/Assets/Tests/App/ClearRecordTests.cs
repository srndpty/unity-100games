using System;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>どの足場のクリアとして、何回数えるか。</summary>
    public sealed class ClearRecordTests
    {
        [TestCase(CrossingRoute.Bridge, SaveSteps.Bridge)]
        [TestCase(CrossingRoute.FloatingPlank, SaveSteps.Plank)]
        public void EachRouteIsRecordedAsItsOwnSolution(CrossingRoute route, int mask)
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            for (var run = 1; run <= 3; run++)
            {
                SaveSteps.Clear(flow, route);
                Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((run, mask)));
                Assert.That(flow.Route, Is.EqualTo(route));
                Assert.That(store.WriteCalls, Is.EqualTo(run));
            }
        }

        /// <summary>今回の経路と、通算で記録した解法は別。過去に橋、今回は板なら「浮いた板」と「解法2種」を出す。</summary>
        [Test]
        public void ThisRouteAndTheRecordedSolutionsAreSeparate([Values(true, false)] bool readable)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            if (!readable) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            Assert.That(ResultOf(flow), Is.EqualTo(new[]
            {
                "祭壇に到達した！", "今回の経路　浮いた板",
                readable ? "通算8回クリア／解法2種を記録" : "今回の起動ぶん：1回クリア／解法1種",
            }));
            store.Memory.ReadFailure = null;
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(ResultOf(flow)[1], Is.EqualTo("今回の経路　木の橋"));
            Assert.That(ResultOf(flow)[2], Is.EqualTo("通算9回クリア／解法2種を記録"));
        }

        private static string[] ResultOf(ShrineFlow flow) =>
            Texts.ResultLines(
                flow.Clears, flow.Solutions, flow.Route == CrossingRoute.FloatingPlank, flow.IsProtected, flow.HasUnsaved);

        /// <summary>保存できていないクリアを「記録した」と書かない。再試行で書けたら書く。</summary>
        [Test]
        public void ResultSaysRecordedOnlyAfterSaving()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            store.Memory.WriteFailure = "書き込み不可";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            Assert.That(ResultOf(flow)[2], Is.EqualTo("通算8回クリア／解法2種（未保存分を含む）"));
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(ResultOf(flow)[2], Is.EqualTo("通算8回クリア／解法2種を記録"));
        }

        /// <summary>クリアした後に体が落ちても、結果の経路は変わらない。遊び直せば空に戻る。</summary>
        [Test]
        public void FallingAfterTheClearKeepsTheRoute()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            flow.ResetCrossing();
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            flow.ResetCrossing();
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            SaveSteps.Choose(flow, SaveSteps.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            SaveSteps.Choose(flow, "もう一度");
            Assert.That((flow.Screen, flow.Route), Is.EqualTo((FlowScreen.Play, CrossingRoute.None)));
        }

        /// <summary>仕掛けがそろう前と、足場が決まる前の到達は数えない。そろってから着けば 1 回だけ数える。</summary>
        [Test]
        public void EarlyArrivalIsNotCounted()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            flow.ReachAltar();
            SaveSteps.Begin(flow);
            flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            flow.ObserveCrossingBank(east: true);
            flow.ReachAltar();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "仕掛けが未完成");
            flow.ResetCrossing();
            SaveSteps.ReadyAltar(flow);
            flow.ReachAltar();
            flow.ObserveCrossingBank(east: true);
            flow.ReachAltar();
            flow.ObserveCrossingSupport(CrossingRoute.None);
            flow.ObserveCrossingSupport((CrossingRoute)9);
            flow.ObserveCrossingBank(east: true);
            flow.ReachAltar();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "足場が未確定");
            Assert.That(store.WriteCalls, Is.Zero);
            flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank);
            flow.ReachAltar();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "対岸に着くまでは候補のまま");
            flow.ObserveCrossingBank(east: true);
            flow.ReachAltar();
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, SaveSteps.Plank)));
        }

        /// <summary>最後に踏んだ足場で渡ったとみなす。着いた後は、手前の岸に戻るまで変わらない。</summary>
        [Test]
        public void TheLastFootingBeforeTheFarBankDecides()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Begin(flow);
            SaveSteps.ReadyAltar(flow);
            flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank);
            flow.ObserveCrossingBank(east: true);
            flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            flow.ObserveCrossingBank(east: true);
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            flow.ObserveCrossingBank(east: false);
            flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            flow.ObserveCrossingBank(east: true);
            flow.ReachAltar();
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, SaveSteps.Bridge)));
        }

        /// <summary>保存に失敗しても例外でも、着き直しの観測は数えない。遊び直したクリアは数える。</summary>
        [Test]
        public void ObservingAgainAfterAFailureIsNotCounted(
            [Values("成功", "失敗", "例外")] string kind, [Values(true, false)] bool sameTick)
        {
            var store = new ProbeStore();
            if (kind == "失敗") { store.Memory.WriteFailure = "書き込み不可"; }
            store.WriteThrows = kind == "例外";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            for (var i = 0; i < 3; i++)
            {
                if (!sameTick) { flow.StepOneTick(); }
                Assert.That(SaveSteps.Catch(flow.ReachAltar), Is.Null);
            }

            Assert.That(flow.Clears, Is.EqualTo(1));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
            store.Memory.WriteFailure = null;
            store.WriteThrows = false;
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2, SaveSteps.Bridge)));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
        }

        /// <summary>結果の画面で保存の操作や確認をしても、今回の経路は変わらない。</summary>
        [Test]
        public void RouteSurvivesTheSaveMenu()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            var hash = flow.Session.World.Hash();
            SaveSteps.Choose(flow, SaveSteps.Retry);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.Cancel);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            Assert.That(flow.Session.World.Hash(), Is.EqualTo(hash));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
        }
    }
}
