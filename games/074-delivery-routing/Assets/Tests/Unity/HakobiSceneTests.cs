#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、再生の Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD の札も押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class HakobiSceneTests
    {
        private const string SceneName = "Hakobi";
        private const int FirstSeed = 4242;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private HakobiSettings _settings = null!;
        private HakobiGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HakobiSettings>();
            HakobiGame.SetOverridesForTests(FirstSeed, _settings);
            _quits = 0;
            HakobiGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HakobiGame.SetOverridesForTests(null, null);
            HakobiGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HakobiGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private RoutingFlow Flow => _game.Flow;

        private HakobiStage Stage => _game.Stage;

        private HakobiHud Hud => _game.Hud!;

        private bool Visible(string name) => Hud.Root.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        /// <summary>修飾キーを押したまま <paramref name="key"/> を 1 フレーム押して、両方離す。</summary>
        private IEnumerator Chord(Key modifier, Key key)
        {
            _keyboard.Hold(modifier);
            yield return null;
            _keyboard.Hold(modifier, key);
            yield return null;
            _keyboard.Hold();
            yield return null;
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator Click(PickTarget target, int value, int index = 0)
        {
            yield return Frames(1);
            yield return ClickPanel(Hud.ButtonBounds(target, value, index));
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, RoutingFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("panel"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
        }

        /// <summary>案 <paramref name="goal"/> を HUD の札のクリックで組む。</summary>
        private IEnumerator Build(Plan goal)
        {
            for (var v = 0; v < goal.VehicleCount; v++)
            {
                if (goal.JobCount(v) == 0) { continue; }
                yield return Click(PickTarget.Vehicle, v);
                foreach (var job in goal.Route(v)) { yield return Click(PickTarget.Order, job.Order); }
            }
        }

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClicksAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("panel"), Is.False);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return _mouse.Click(new Vector2(Screen.width / 2f, Screen.height / 2f));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Flow.Seed, Is.EqualTo(FirstSeed));
            Assert.That(Hud.SiteLabel(0), Is.EqualTo(Flow.Map.SiteName(0)));
        }

        [UnityTest]
        public IEnumerator ThePlanPanelHoldsTheLargestPlan()
        {
            // 注文が最大の 9 件で、全てを 1 台に割り当てる（作業の札が最大の 18 個）
            _settings.Routing.OrderCountMin = RoutingConfig.MaxOrders;
            _settings.Routing.OrderCountMax = RoutingConfig.MaxOrders;
            _game.Reinitialize(FirstSeed);
            yield return Frames(2);
            yield return Start();
            for (var o = 0; o < RoutingConfig.MaxOrders; o++)
            {
                yield return Click(PickTarget.Order, o);
                yield return Click(PickTarget.Order, o);
            }
            Assert.That(Flow.Plan.JobCount(0), Is.EqualTo(HakobiHud.JobSlots));
            yield return Frames(2);

            // 子要素は縮むので、あふれると下の帯に隠れる。全ての札とボタンが右の板の中にあることを確かめる。
            var panel = Hud.Root.Q("panel").worldBound;
            void Inside(Rect r, string what)
            {
                Assert.That(r.width, Is.GreaterThan(0), what);
                Assert.That(r.xMin >= panel.xMin - 0.5f && r.xMax <= panel.xMax + 0.5f && r.yMin >= panel.yMin - 0.5f && r.yMax <= panel.yMax + 0.5f,
                    Is.True, $"{what} {r} が右の板 {panel} に収まる");
            }
            for (var v = 0; v < Flow.Round!.Vehicles.Count; v++) { Inside(Hud.ButtonBounds(PickTarget.Vehicle, v), "トラック " + v); }
            for (var o = 0; o < RoutingConfig.MaxOrders; o++) { Inside(Hud.ButtonBounds(PickTarget.Order, o), "注文 " + o); }
            for (var i = 0; i < HakobiHud.JobSlots; i++) { Inside(Hud.ButtonBounds(PickTarget.Job, 0, i), "作業 " + i); }
            Inside(Hud.ButtonBounds(PickTarget.Undo, 0), "戻す");
            Inside(Hud.ButtonBounds(PickTarget.Redo, 0), "やり直す");
            Inside(Hud.ButtonBounds(PickTarget.RemoveLast, 0), "末尾を外す");
            Inside(Hud.ButtonBounds(PickTarget.Depart, 0), "出発");
        }

        [UnityTest]
        public IEnumerator OrderCardsAddJobsAndTheHudMatchesTheEvaluation()
        {
            yield return Start();
            var round = Flow.Round!;
            yield return Click(PickTarget.Vehicle, 1);
            Assert.That(Flow.SelectedVehicle, Is.EqualTo(1));
            yield return Click(PickTarget.Order, 0);
            yield return Click(PickTarget.Order, 0);
            Assert.That(Flow.Plan.Route(1).ToArray(), Is.EqualTo(new[] { Job.Pickup(0), Job.Deliver(0) }));
            Assert.That(Hud.OrderText(0), Does.Contain(Texts.Order(round, 0)));
            Assert.That(Hud.OrderText(0), Does.Contain("積む→届ける"));
            Assert.That(Hud.JobText(0), Is.EqualTo("1. 積 #1"));
            Assert.That(Hud.JobText(1), Is.EqualTo("2. 届 #1"));
            Assert.That(Hud.DistanceText, Does.StartWith($"総距離 {Flow.Evaluation!.TotalDistance} km"));
            Assert.That(Hud.VehicleText(1), Does.Contain($"距離 {Flow.Evaluation.Vehicles[1].Distance}/{round.Vehicles[1].Range}"));
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.Added(round, 1, Job.Deliver(0))));

            // 作業の札を押すと外れる（積むを外すと届けるも外れる）
            yield return Click(PickTarget.Job, 1, 0);
            Assert.That(Flow.Plan.JobCount(1), Is.EqualTo(0));
            Assert.That(Hud.NoticeText, Does.StartWith("まだ出発できません：" + Texts.Issue(round, Flow.Evaluation!.Issues[0])));
        }

        [UnityTest]
        public IEnumerator RightClickBackspaceAndCtrlZEditTheTail()
        {
            yield return Start();
            yield return Click(PickTarget.Order, 0);
            yield return Click(PickTarget.Order, 1);
            yield return Click(PickTarget.Order, 2);
            yield return _mouse.Click(new Vector2(Screen.width * 0.3f, Screen.height * 0.5f), right: true);
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(0), Job.Pickup(1) }));
            yield return Press(Key.Backspace);
            Assert.That(Flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(0) }));

            // Tap は押したキーだけの状態を送るので、Ctrl と一緒に押す状態を直接送る。
            yield return Chord(Key.LeftCtrl, Key.Z);
            Assert.That(Flow.Plan.JobCount(0), Is.EqualTo(2), "Ctrl+Z で 1 つ戻る");
            yield return Chord(Key.LeftCtrl, Key.Y);
            Assert.That(Flow.Plan.JobCount(0), Is.EqualTo(1), "Ctrl+Y でやり直す");

            // Ctrl なしの Z は何もしない
            var executed = Flow.Executed;
            yield return Press(Key.Z);
            Assert.That(Flow.Executed, Is.EqualTo(executed));
        }

        [UnityTest]
        public IEnumerator RouteLinesFollowTheRoadsOfTheEvaluation()
        {
            yield return Start();
            var round = Flow.Round!;
            yield return Build(Flow.Optimization!.Initial);
            var nodes = new List<int>();
            var points = new Vector3[HakobiStage.MaxPoints];
            for (var v = 0; v < round.Vehicles.Count; v++)
            {
                var lr = Stage.Routes[v];
                if (Flow.Plan.JobCount(v) == 0)
                {
                    Assert.That(lr.enabled, Is.False);
                    continue;
                }

                Assert.That(lr.enabled, Is.True);
                var count = HakobiStage.RoutePoints(round, Flow.Evaluation!.Vehicles[v], v, points, nodes);
                Assert.That(lr.positionCount, Is.EqualTo(count));
                for (var i = 0; i < count; i++) { Assert.That((lr.GetPosition(i) - points[i]).magnitude, Is.LessThan(1e-4f)); }

                // ずらした点は通るノードから車両のずれの量ほどしか離れない（道路の上を通る）
                Assert.That(nodes.First(), Is.EqualTo(round.Map.NodeOfSite(round.Vehicles[v].Home)));
                Assert.That(nodes.Last(), Is.EqualTo(nodes.First()), "所属倉庫へ戻る");
                for (var i = 1; i < nodes.Count; i++)
                {
                    var a = nodes[i - 1];
                    var b = nodes[i];
                    Assert.That(round.Map.Roads.Any(r => (r.A == a && r.B == b) || (r.A == b && r.B == a)), Is.True, $"{a}–{b} は道路");
                }
            }

            for (var r = 0; r < round.Map.Roads.Count; r++) { Assert.That(Stage.Closures[r].enabled, Is.EqualTo(round.Closed[r]), $"道路 {r} の通行止めの印"); }
        }

        [UnityTest]
        public IEnumerator DepartPlayAndResultCompareTheFourPlans()
        {
            yield return Start();
            var round = Flow.Round!;

            // 不備のある案は出発できず、理由が出る
            yield return Click(PickTarget.Order, 0);
            yield return Click(PickTarget.Depart, 0);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.Issue(round, Flow.Evaluation!.Issues[0])));
            yield return Press(Key.Backspace);

            yield return Build(Flow.Optimization!.Optimized);
            Assert.That(Flow.Evaluation!.IsComplete, Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playback));
            Assert.That(Visible("play"), Is.True);

            // 再生：配達の Tick の前は荷物が倉庫か荷台、着いた Tick から配送先
            var playback = Flow.Playback!;
            var first = Enumerable.Range(0, round.Orders.Count).OrderBy(playback.DeliverTick).First();
            Flow.AdvanceTicks(playback.DeliverTick(first) - 1);
            yield return Frames(1);
            Assert.That(playback.IsDelivered(first), Is.False);
            Assert.That(Hud.ProgressText, Does.StartWith($"届けた注文 0 / {round.Orders.Count} 件"));
            Flow.AdvanceTicks(1);
            yield return Frames(1);
            Assert.That(playback.IsDelivered(first), Is.True);
            var customer = HakobiStage.NodeWorld(round.Map, round.Map.NodeOfSite(round.Orders[first].Customer));
            Assert.That((Stage.Parcels[first].transform.position - customer).magnitude, Is.LessThan(1.2f), "届けた荷物は配送先のそば");

            yield return Press(Key.Space);
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);
            for (var k = 0; k < 4; k++)
            {
                var shown = (ShownPlan)k;
                Assert.That(Hud.ViewText(k), Does.Contain($"{Flow.TotalOf(shown)} km"), Texts.Shown(shown));
            }

            Assert.That(Hud.OutcomeText, Is.EqualTo(Texts.Grade(Flow.HumanGrade!.Value)));
            yield return Click(PickTarget.View, (int)ShownPlan.Exact);
            Assert.That(Flow.Shown, Is.EqualTo(ShownPlan.Exact));
            Assert.That(Hud.DistanceText, Does.StartWith($"総距離 {Flow.Exact!.Total} km"));

            // 同じ注文でもう一度
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, RoutingFlow.ResultRetry));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(Flow.Seed, Is.EqualTo(FirstSeed));
            Assert.That(Stage.Routes.All(r => !r.enabled), Is.True, "空の案は線を描かない");
        }

        [UnityTest]
        public IEnumerator EveryTickOfPlaybackDrawsTrucksAndParcelsWhereCoreHasThem()
        {
            yield return Start();
            var round = Flow.Round!;
            yield return Build(Flow.Optimization!.Optimized);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playback));
            var playback = Flow.Playback!;
            var plan = Flow.Plan;
            var map = round.Map;
            int NearestSite(Vector3 p) => Enumerable.Range(0, map.SiteCount).OrderBy(s => (NodeWorld(s) - p).sqrMagnitude).First();
            Vector3 NodeWorld(int site) => HakobiStage.NodeWorld(map, map.NodeOfSite(site));

            // 描画の後に 1 Tick ずつ進め、毎 Tick 照合する（Update の時計は進めない）
            for (var tick = 0; ; tick++)
            {
                _game.Render();
                Assert.That(playback.Tick, Is.EqualTo(tick));
                for (var v = 0; v < round.Vehicles.Count; v++)
                {
                    var at = playback.Locate(v);
                    var a = HakobiStage.NodeWorld(map, at.From);
                    var b = HakobiStage.NodeWorld(map, at.To);
                    var on = Vector3.Lerp(a, b, (float)((double)at.Numerator / at.Denominator));
                    Assert.That((Stage.Trucks[v].transform.position - on).magnitude, Is.LessThan(0.6f), $"Tick {tick} のトラック {v} は Core の位置（{at.From}→{at.To}）");
                }

                for (var o = 0; o < round.Orders.Count; o++)
                {
                    var p = Stage.Parcels[o].transform.position;
                    var order = round.Orders[o];
                    if (playback.IsDelivered(o))
                    {
                        Assert.That(NearestSite(p), Is.EqualTo(order.Customer), $"Tick {tick} の注文 {o} は配送先");
                    }
                    else if (playback.IsLoaded(o))
                    {
                        Assert.That((p - Stage.Trucks[plan.VehicleOf(o)].transform.position).magnitude, Is.LessThan(0.8f), $"Tick {tick} の注文 {o} は荷台");
                    }
                    else
                    {
                        Assert.That(NearestSite(p), Is.EqualTo(order.Depot), $"Tick {tick} の注文 {o} は出荷倉庫");
                    }
                }

                Assert.That(Hud.ProgressText, Does.StartWith($"届けた注文 {playback.DeliveredCount} / {round.Orders.Count} 件"));
                if (playback.IsFinished) { break; }
                Flow.AdvanceTicks(1);
                if (Flow.Screen != FlowScreen.Playback) { break; }
            }

            Assert.That(playback.DeliveredCount, Is.EqualTo(round.Orders.Count));
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>
        /// 性能（記録用）：ラウンドの開始（盤の生成・最適化・厳密解）と、案の編集 1 回の意図の処理（評価を含む）＋描画の CPU 時間。
        /// 計るのは操縦役のクリックが受理された回だけ（066）。開発機・PlayMode・バッチ実行の値で、GPU の時間や UI Toolkit の配置の時間は含まない。
        /// </summary>
        [UnityTest]
        public IEnumerator PerformanceOfStartingRoundsAndEditingPlans()
        {
            var starts = new List<double>();
            var edits = new List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            for (var seed = 1; seed <= 20; seed++)
            {
                watch.Restart();
                Flow.StartRound(seed);
                starts.Add(watch.Elapsed.TotalMilliseconds);
                _game.Render();
                var pilot = new Dispatcher(Flow, ShownPlan.Optimized);
                for (var i = 0; i < 400 && !Flow.Evaluation!.IsComplete; i++)
                {
                    var executed = Flow.Executed;
                    watch.Restart();
                    pilot.Step();
                    Flow.FlushIntents();
                    _game.Render();
                    var ms = watch.Elapsed.TotalMilliseconds;
                    if (Flow.Executed == executed + 1) { edits.Add(ms); }
                }

                Assert.That(Flow.Evaluation!.IsComplete, Is.True, $"シード {seed} の案を組める");
                Assert.That(pilot.Failures, Is.Empty);
                yield return null;
            }

            double P95(List<double> xs) => xs.OrderBy(x => x).ElementAt((int)Math.Ceiling(xs.Count * 0.95) - 1);
            var report = $"ラウンドの開始 {starts.Count} 回 p95 {P95(starts):F1} ms・最大 {starts.Max():F1} ms／案の編集 {edits.Count} 回 p95 {P95(edits):F2} ms・最大 {edits.Max():F2} ms";
            Debug.Log("[性能] " + report);
            TestContext.WriteLine(report);
            Assert.That(edits.Count, Is.GreaterThan(200), "受理された編集を計る");
            Assert.That(P95(edits), Is.LessThan(8.0), "案の編集 1 回は 1 フレームの半分以内");
            Assert.That(starts.Max(), Is.LessThan(500.0), "ラウンドの開始は 0.5 秒以内");
        }

        [UnityTest]
        public IEnumerator PauseByEscAndTitleAfterPlayLooksLikeStartup()
        {
            var labels = Hud.Root.Q("site-labels").resolvedStyle.display;
            yield return Start();
            yield return Click(PickTarget.Order, 0);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, RoutingFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("panel"), Is.False);
            Assert.That(Hud.Root.Q("site-labels").resolvedStyle.display, Is.EqualTo(labels));
            Assert.That(Stage.Routes.All(r => !r.enabled), Is.True);
            Assert.That(Stage.Trucks.All(t => !t.enabled), Is.True);
            Assert.That(Stage.Parcels.All(p => !p.enabled), Is.True);
            Assert.That(Stage.Closures.All(c => !c.enabled), Is.True);
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, RoutingFlow.TitleQuit));
            yield return Frames(2);
            Assert.That(_quits, Is.EqualTo(1));
        }
    }
}
