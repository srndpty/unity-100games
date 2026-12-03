#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD の札・枠・メニューも押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// 描画は Core の状態と照合する。シーンは実行ごとに別のシードで試合を作るので、操縦役の通しはシードを決めて始め直す。
    /// </summary>
    public sealed class TomoshibiSceneTests
    {
        private const string SceneName = "Tomoshibi";

        /// <summary>素直な操縦役（シード 1）の最終ハッシュ（App のテストと同じ値）。</summary>
        private const uint StraightSeed1Hash = 0xDF7B2559u;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private TomoshibiSettings _settings = null!;
        private TomoshibiGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<TomoshibiSettings>();
            TomoshibiGame.SetOverridesForTests(_settings);
            _quits = 0;
            TomoshibiGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<TomoshibiGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            TomoshibiGame.SetOverridesForTests(null);
            TomoshibiGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private SurvivalFlow Flow => _game.Flow;

        private SurvivalRun Run => Flow.Run!;

        private TomoshibiStage View => _game.Stage;

        private TomoshibiHud Hud => _game.Hud!;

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
            yield return Frames(1);
        }

        private IEnumerator ClickPanel(System.Func<Rect> bounds, bool right = false)
        {
            yield return Frames(2);
            Assert.That(bounds().width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds().center)!.Value, right);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Title, SurvivalFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
            Assert.That(Visible("side"), Is.True);
        }

        /// <summary>HUD の所持品の枠が Core の所持品と全て一致する。</summary>
        private void AssertSlotsMatch()
        {
            var inv = Run.Inventory;
            Assert.That(Hud.VisibleSlots, Is.EqualTo(inv.SlotCount));
            for (var i = 0; i < SurvivalConfig.MaxSlots; i++)
            {
                var expected = i < inv.SlotCount ? (inv.ItemAt(i), inv.CountAt(i)) : (ItemKind.None, 0);
                Assert.That(Hud.SlotShown(i), Is.EqualTo(expected), $"枠 {i}");
            }
        }

        /// <summary>闇のテクスチャの全ての画素が、Core の IsLit から決めた濃さと一致する。</summary>
        private void AssertDarknessMatches()
        {
            var d = View.Darkness;
            var rules = Run.Rules;
            var dusk = (Run.TimeOfDay - rules.DuskStart) / (float)(rules.NightStart - rules.DuskStart);
            for (var y = 0; y < d.Height; y++)
            {
                for (var x = 0; x < d.Width; x++)
                {
                    var expected = DarknessLayer.Alpha(Run.Phase, dusk, Run.IsLit(DarknessLayer.PointOf(x, y)));
                    Assert.That(d.AlphaAt(x, y), Is.EqualTo(expected).Within(0.5f / 255f), $"画素 ({x}, {y})");
                }
            }
        }

        private IEnumerator PlayOut(Wayfarer pilot)
        {
            for (var i = 0; i < Flow.Rules.TotalTicks + 10 && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Drive(Flow);
                Flow.StepTicks(1);
                if (i % 1000 == 0) { yield return Frames(1); }
            }

            yield return Frames(2);
        }

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClickAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return ClickPanel(() => Hud.Root.Q("howto-box").worldBound);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Hud.DayText, Is.EqualTo($"1 日目 / {Flow.Rules.Days}"));
            Assert.That(Hud.HealthText, Is.EqualTo($"体力 {Flow.Rules.HealthMax} / {Flow.Rules.HealthMax}"));
            AssertSlotsMatch();
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return Press(Key.S);
            yield return Press(Key.S);
            yield return Press(Key.Enter);
            yield return Frames(1);
            Assert.That(_quits, Is.EqualTo(1));
        }

        /// <summary>WASD で歩き、離すと止まる。E で前の枝の茂みを採り、HUD の枠に出る。歩くと採集は止まる。</summary>
        [UnityTest]
        public IEnumerator WalkAndGatherWithKeys()
        {
            yield return Start();
            var x0 = Run.PlayerCenter.X;
            _keyboard.Hold(Key.D);
            yield return null;
            Flow.FlushIntents();
            Flow.StepTicks(10);
            Assert.That(Run.PlayerCenter.X, Is.EqualTo(x0 + (10 * Flow.Rules.PlayerSpeed)), "押している間は歩く");
            Assert.That(Run.Facing, Is.EqualTo(Facing.Right));
            _keyboard.Hold();
            yield return null;
            Flow.FlushIntents();
            var x1 = Run.PlayerCenter.X;
            Flow.StepTicks(10);
            Assert.That(Run.PlayerCenter.X, Is.EqualTo(x1), "離すと止まる");

            // (11, 8) で左を向くと、前は枝の茂み (10, 8)
            Run.Stand(11, 8, Facing.Left);
            var bush = Run.Rules.Map.Cell(10, 8);
            Assert.That(Run.GatherTarget, Is.EqualTo(bush));
            yield return Press(Key.E);
            Assert.That(Run.GatherCell, Is.EqualTo(bush));
            var ticks = Run.GatherTotal;
            Flow.StepTicks(ticks);
            yield return Frames(1);
            Assert.That(Run.Inventory.Total(ItemKind.Twig), Is.EqualTo(Run.Rules.GatherYield(NodeKind.TwigBush)));
            Assert.That(Run.NodeReady(bush), Is.False);
            AssertSlotsMatch();

            // 草むら (18, 8) を採り始めて、歩くと止まる（進みは捨てる）
            Run.Stand(17, 8, Facing.Right);
            yield return Press(Key.E);
            Assert.That(Run.GatherCell, Is.GreaterThanOrEqualTo(0));
            Flow.StepTicks(5);
            _keyboard.Hold(Key.W);
            yield return null;
            Flow.FlushIntents();
            Flow.StepTicks(1);
            _keyboard.Hold();
            yield return null;
            Flow.FlushIntents();
            Assert.That(Run.GatherCell, Is.EqualTo(-1));
            Assert.That(Run.Inventory.Total(ItemKind.Grass), Is.Zero);
            Assert.That(Run.Violations(), Is.Empty);
        }

        /// <summary>数字キーとレシピの札のクリックでクラフト。材料不足は理由が出て、所持品と状態のハッシュが変わらない。</summary>
        [UnityTest]
        public IEnumerator CraftByKeyAndCardRefusalKeepsInventory()
        {
            yield return Start();
            Run.Give(ItemKind.Twig, 2);
            Run.Give(ItemKind.Stone, 1);
            yield return Frames(1);
            Assert.That(Hud.CardReady(0), Is.True, "斧の札は作れる色");
            Assert.That(Hud.CardReady(4), Is.False, "焚火の札は作れない色");
            Assert.That(Hud.CardText(4), Does.Contain("丸太 0/2"));
            var hash = Run.StateHash();
            yield return ClickPanel(() => Hud.CardBounds(4));
            Assert.That(Flow.LastRefusal, Is.EqualTo(Reject.MissingInput));
            Assert.That(Run.StateHash(), Is.EqualTo(hash), "拒否は状態を変えない");
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.Refusal(Reject.MissingInput)));
            AssertSlotsMatch();

            yield return Press(Key.Digit1);
            Assert.That(Run.Inventory.Total(ItemKind.Axe), Is.EqualTo(1));
            Assert.That(Run.Inventory.Total(ItemKind.Twig), Is.Zero);
            Assert.That(Run.Inventory.Total(ItemKind.Stone), Is.Zero);
            yield return Frames(1);
            AssertSlotsMatch();
            Assert.That(Run.Violations(), Is.Empty);
        }

        /// <summary>所持品の枠の左クリックで食べ、右クリックで 1 個捨てる。</summary>
        [UnityTest]
        public IEnumerator SlotClickEatsAndRightClickDiscards()
        {
            yield return Start();
            Run.Give(ItemKind.Berry, 3);
            Run.SetBody(Flow.Rules.HealthMax, 1000);
            yield return Frames(1);
            Assert.That(Hud.SlotShown(0), Is.EqualTo((ItemKind.Berry, 3)));
            yield return ClickPanel(() => Hud.SlotBounds(0));
            Assert.That(Run.Hunger, Is.EqualTo(1000 + Flow.Rules.FoodValue(ItemKind.Berry)));
            Assert.That(Run.Inventory.Total(ItemKind.Berry), Is.EqualTo(2));
            yield return ClickPanel(() => Hud.SlotBounds(0), right: true);
            Assert.That(Run.Inventory.Total(ItemKind.Berry), Is.EqualTo(1));
            Assert.That(Run.Ledger.Consumed(ItemKind.Berry), Is.EqualTo(2L));

            // 空として描いた枠のクリックは命令にならない（押した時刻までに物が入っても、見ていない物を捨てない）
            var sent = Flow.CommandsSent;
            Assert.That(Hud.SlotShown(1), Is.EqualTo((ItemKind.None, 0)));
            yield return ClickPanel(() => Hud.SlotBounds(1), right: true);
            yield return ClickPanel(() => Hud.SlotBounds(1));
            Assert.That(Flow.CommandsSent, Is.EqualTo(sent));
            Assert.That(Flow.LastRefusal, Is.EqualTo(Reject.None));
            AssertSlotsMatch();
            Assert.That(Run.Violations(), Is.Empty);
        }

        /// <summary>闇のテクスチャは Core の IsLit と一致する（昼・夕・夜、火とたいまつ）。夜に明かりの外にいると、猶予の後に体力が減る。</summary>
        [UnityTest]
        public IEnumerator DarknessMatchesIsLitAndHurtsOutsideTheLight()
        {
            yield return Start();
            yield return Frames(1);
            AssertDarknessMatches();
            var map = Run.Rules.Map;
            Run.SetFire(map.Cell(15, 8), FireKind.Campfire, Flow.Rules.FireMaxFuel(FireKind.Campfire));
            Run.SetTick(Flow.Rules.DuskStart + 300);
            yield return Frames(1);
            AssertDarknessMatches();
            Run.SetTick(Flow.Rules.NightStart);
            yield return Frames(1);
            AssertDarknessMatches();
            Assert.That(View.Darkness.AlphaAt(0, 0), Is.GreaterThan(0.5f), "明かりの外は暗い");
            Assert.That(Hud.ClockText, Does.StartWith("夜"));

            // 火のそば（14, 8）は明るく、闇を数えない
            Flow.StepTicks(Flow.Rules.DarkGrace + 10);
            Assert.That(Run.DarkTicks, Is.Zero);
            Assert.That(Run.Health, Is.EqualTo(Flow.Rules.HealthMax));

            // 離れた所（3, 8）は闇。猶予の後に体力が減る
            Run.Stand(3, 8, Facing.Down);
            Flow.StepTicks(Flow.Rules.DarkGrace + 1);
            yield return Frames(1);
            Assert.That(Run.Health, Is.LessThan(Flow.Rules.HealthMax));
            Assert.That(Hud.DarkText, Does.StartWith("闇に傷つけられている"));
            AssertDarknessMatches();

            // たいまつを持つと、自分の周りが明るい
            Run.SetTorch(Flow.Rules.TorchTicks);
            Flow.StepTicks(1);
            yield return Frames(1);
            Assert.That(Run.DarkTicks, Is.Zero);
            AssertDarknessMatches();
        }

        /// <summary>
        /// Tick を進めない命令で明かりが変わったら（焚火を置く・消えた火にくべる・たいまつを灯す）、同じ Tick のまま闇を塗り直す（レビュー P1-1）。
        /// 一時停止の直前や Tick を止めた撮影で、Core の <c>IsLit</c> と画面が食い違わない。
        /// </summary>
        [UnityTest]
        public IEnumerator LightChangedByACommandIsPaintedWithoutATick()
        {
            yield return Start();
            var map = Run.Rules.Map;
            Run.SetTick(Flow.Rules.NightStart);
            Run.SetBody(Flow.Rules.HealthMax, Flow.Rules.HungerMax);
            Run.Stand(16, 8, Facing.Left);
            Run.Give(ItemKind.Log, 2);
            Run.Give(ItemKind.Twig, 4);
            yield return Frames(1);
            var tick = Run.Tick;
            Assert.That(PlayerAlpha(), Is.GreaterThan(0.5f), "明かりがなく暗い");

            // 数字キーで焚火を置く
            var paints = View.Darkness.Paints;
            yield return Press(Key.Digit5);
            var fire = map.Cell(15, 8);
            Assert.That(Run.FireAt(fire), Is.EqualTo(FireKind.Campfire));
            Assert.That(Run.Tick, Is.EqualTo(tick), "Tick は進んでいない");
            Assert.That(View.Darkness.Paints, Is.GreaterThan(paints));
            Assert.That(PlayerAlpha(), Is.Zero, "置いた火の明かりが同じ Tick で描かれる");
            AssertDarknessMatches();

            // 消えた火に枝をくべて灯し直す
            Run.SetFire(fire, FireKind.Campfire, 0);
            yield return Frames(1);
            Assert.That(PlayerAlpha(), Is.GreaterThan(0.5f), "火が消えると暗い");
            paints = View.Darkness.Paints;
            yield return ClickPanel(() => Hud.SlotBounds(SlotOf(ItemKind.Twig)));
            Assert.That(Run.FuelAt(fire), Is.GreaterThan(0));
            Assert.That(Run.Tick, Is.EqualTo(tick));
            Assert.That(View.Darkness.Paints, Is.GreaterThan(paints));
            Assert.That(PlayerAlpha(), Is.Zero, "くべた火の明かりが同じ Tick で描かれる");
            AssertDarknessMatches();

            // 火から離れてたいまつを灯す
            Run.Stand(3, 8, Facing.Down);
            Run.Give(ItemKind.Torch, 1);
            yield return Frames(1);
            Assert.That(PlayerAlpha(), Is.GreaterThan(0.5f));
            yield return ClickPanel(() => Hud.SlotBounds(SlotOf(ItemKind.Torch)));
            Assert.That(Run.TorchFuel, Is.GreaterThan(0));
            Assert.That(Run.Tick, Is.EqualTo(tick));
            Assert.That(PlayerAlpha(), Is.Zero, "灯したたいまつの明かりが同じ Tick で描かれる");
            AssertDarknessMatches();
        }

        /// <summary>プレイヤーの中心の画素の闇の濃さ。</summary>
        private float PlayerAlpha()
        {
            var p = Run.PlayerCenter;
            const int step = TileMotion.Units.Tile / DarknessLayer.Sub;
            return View.Darkness.AlphaAt(p.X / step, p.Y / step);
        }

        private int SlotOf(ItemKind item)
        {
            for (var i = 0; i < Run.Inventory.SlotCount; i++)
            {
                if (Run.Inventory.ItemAt(i) == item) { return i; }
            }

            Assert.Fail($"{item} を持っていない");
            return -1;
        }

        /// <summary>素直な操縦役が人と同じ意図だけで 3 日を生き延び、最終ハッシュが App のテストと一致する。もう一度は新しい試合。</summary>
        [UnityTest]
        public IEnumerator StraightPilotWinsAndAgainStartsFresh()
        {
            yield return Start();
            Flow.StartWithSeed(1);
            yield return PlayOut(new Wayfarer(WayfarerPolicy.Straight));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Run.Result, Is.EqualTo(RunResult.Won));
            Assert.That(Run.StateHash(), Is.EqualTo(StraightSeed1Hash), $"0x{Run.StateHash():X8}");
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain("生き延びた"));
            Assert.That(Hud.ResultText, Does.Contain(TomoshibiHud.StarText(Run.Stars)));
            Assert.That(Hud.ClockText, Is.EqualTo("夜が明けた"));
            var serial = Flow.Serial;
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Result, SurvivalFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Serial, Is.EqualTo(serial + 1));
            Assert.That(Run.Tick, Is.Zero);
            Assert.That(Hud.DayText, Is.EqualTo($"1 日目 / {Flow.Rules.Days}"));
            AssertSlotsMatch();
            AssertDarknessMatches();
        }

        [UnityTest]
        public IEnumerator NoFirePilotFallsToDarknessAndResultSaysSo()
        {
            yield return Start();
            Flow.StartWithSeed(2);
            yield return PlayOut(new Wayfarer(WayfarerPolicy.NoFire));
            Assert.That(Run.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(Run.Cause, Is.EqualTo(LossCause.Darkness));
            Assert.That(Hud.ResultText, Does.Contain(Texts.Cause(LossCause.Darkness)));
            Assert.That(Hud.ResultText, Does.Contain(TomoshibiHud.StarText(0)));
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.Things.Count, View.Marks.Count, View.Darkness.AlphaAt(0, 0));
            yield return Start();
            Flow.StartWithSeed(1);
            var pilot = new Wayfarer(WayfarerPolicy.Straight);
            while (Run.Tick < Flow.Rules.NightStart + 300)
            {
                pilot.Drive(Flow);
                Flow.StepTicks(1);
            }

            yield return Frames(2);
            Assert.That(Run.FireCells.Count, Is.GreaterThan(0), "火を置いてから戻る");
            Assert.That(View.Darkness.AlphaAt(0, 0), Is.GreaterThan(0f), "夜の闇も描いてから戻る");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = Run.Tick;
            Flow.StepTicks(100);
            Assert.That(Run.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, SurvivalFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.Things.Count, View.Marks.Count, View.Darkness.AlphaAt(0, 0)), Is.EqualTo(startup));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossPausesDropsHeldKeysAndResumesByHand()
        {
            yield return Start();
            _keyboard.Hold(Key.D);
            yield return null;
            Flow.FlushIntents();
            Assert.That(Flow.HeldMove(), Is.EqualTo((1, 0)));
            _game.SendMessage("OnApplicationFocus", false);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Flow.HeldMove(), Is.EqualTo((0, 0)), "押していたキーは離したことにする");
            _keyboard.Hold();
            yield return null;
            _game.SendMessage("OnApplicationFocus", true);
            Assert.That(Flow.AcceptsPointerAt(TomoshibiGame.Now), Is.False, "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "戻ったら Esc で再開");
            Assert.That(Flow.CommandsSent, Is.Zero);
        }

        /// <summary>夜に火とたいまつがある間の Tick と 1 フレームの描画（Stage・闇の塗り直し・HUD）を計る。性能の記録用（README）。</summary>
        [UnityTest]
        public IEnumerator RenderCostAtNightWithFires()
        {
            yield return Start();
            var map = Run.Rules.Map;
            Run.SetFire(map.Cell(15, 8), FireKind.Campfire, Flow.Rules.FireMaxFuel(FireKind.Campfire));
            Run.SetFire(map.Cell(5, 4), FireKind.Hearth, Flow.Rules.FireMaxFuel(FireKind.Hearth));
            Run.SetFire(map.Cell(24, 12), FireKind.Brazier, Flow.Rules.FireMaxFuel(FireKind.Brazier));
            Run.SetTorch(Flow.Rules.TorchTicks);
            Run.SetTick(Flow.Rules.NightStart);
            var ticks = new List<double>();
            var frames = new List<double>();
            var sw = new Stopwatch();
            var paints = View.Darkness.Paints;
            for (var i = 0; i < 300 && Flow.Screen == FlowScreen.Playing; i++)
            {
                sw.Restart();
                Flow.StepTicks(1);
                ticks.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                _game.Render();
                frames.Add(sw.Elapsed.TotalMilliseconds);
                yield return null;
            }

            Assert.That(View.Darkness.Paints - paints, Is.GreaterThanOrEqualTo(frames.Count), "毎 Tick 闇を塗り直した描画を計る");
            ticks.Sort();
            frames.Sort();
            var tick95 = ticks[(int)(ticks.Count * 0.95)];
            var frame95 = frames[(int)(frames.Count * 0.95)];
            Debug.Log($"[TomoshibiPerf] 火 {Run.FireCells.Count}・たいまつ・物 {View.Things.Count}・印 {View.Marks.Count}・闇 {View.Darkness.Width}×{View.Darkness.Height}：Tick p95 {tick95:0.0000} ms、描画（Stage・闇・HUD）p95 {frame95:0.000} ms（{frames.Count} フレーム）");
            Assert.That(frame95, Is.LessThan(8.0), "1 フレームの描画");
        }
    }
}
