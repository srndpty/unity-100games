#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、介入はマスの画面の点をクリック・ドラッグする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。描画は Core の状態と照合する。
    /// シーンは実行ごとに別のシードで試合を作るので、勝敗を待つテストは開始前の設定でシードを打ち込む。
    /// </summary>
    public sealed class YuragiSceneTests
    {
        private const string SceneName = "Yuragi";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private YuragiSettings _settings = null!;
        private YuragiGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<YuragiSettings>();
            YuragiGame.SetOverridesForTests(_settings);
            _quits = 0;
            YuragiGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<YuragiGame>();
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
            YuragiGame.SetOverridesForTests(null);
            YuragiGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private EcoFlow Flow => _game.Flow;

        private YuragiStage View => _game.Stage;

        private YuragiHud Hud => _game.Hud!;

        private EcoMap Map => Flow.Map;

        private Ecosystem Eco => Flow.Eco!;

        private int C(int x, int y) => Map.IndexOf(new Vec2i(x, y));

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

        private static Key DigitKey(int d) => d == 0 ? Key.Digit0 : Key.Digit1 + (d - 1);

        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        /// <summary>タイトルの「はじめる」から開始前の設定へ。<paramref name="seed"/> があれば数字キーで打ち込み、「はじめる」の行をクリックする。</summary>
        private IEnumerator Start(int? seed = null)
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, EcoFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Setup));
            if (seed is { } s)
            {
                while (Flow.MenuCursor != EcoFlow.SetupSeed) { yield return Press(Key.DownArrow); }
                for (var i = 0; i < EcoFlow.SeedDigits; i++) { yield return Press(Key.Backspace); }
                foreach (var c in s.ToString(System.Globalization.CultureInfo.InvariantCulture)) { yield return Press(DigitKey(c - '0')); }
                Assert.That(Flow.SetupValue.Seed, Is.EqualTo(s));
            }

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Setup, EcoFlow.SetupBegin));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped), "止まった状態で始まる");
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
            Assert.That(Visible("side"), Is.True);
        }

        private IEnumerator Tool(ToolKind tool)
        {
            yield return Press(DigitKey((int)tool + 1));
            Assert.That(Flow.Tool, Is.EqualTo(tool));
        }

        /// <summary>マス <paramref name="from"/> の画面の点を押し、<paramref name="to"/> まで動かし、離す（仮想マウスのドラッグ）。</summary>
        private IEnumerator Drag(int from, int to, bool release = true)
        {
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(from));
            yield return _mouse.Down(_game.ScreenOfCell(from), MouseButton.Left);
            Flow.FlushIntents();
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(to));
            yield return Frames(1);
            if (!release) { yield break; }
            yield return _mouse.Up(_game.ScreenOfCell(to), MouseButton.Left);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private InterventionRecord LastRecord => Flow.Find(Flow.Executed)!.Value;

        /// <summary>草・燠と動物の四角形が Core と一致する（数と、動物ごとの位置と大きさ）。</summary>
        private void AssertStageMatches()
        {
            var eco = Eco;
            var grass = 0;
            var embers = 0;
            for (var cell = 0; cell < Map.CellCount; cell++)
            {
                if (Map.GroundAt(cell) != Ground.Meadow) { continue; }
                if (eco.GrassAt(cell) > 0) { grass++; }
                else if (eco.BurnLeft(cell) > 0) { embers++; }
            }

            Assert.That(View.Grass.Count, Is.EqualTo(grass + embers), "草と燠");
            var config = eco.Config;
            var centers = new HashSet<Vector2Int>();
            for (var q = 0; q < View.Animals.Count; q++)
            {
                var c = View.Animals.CenterOf(q);
                centers.Add(new Vector2Int(Mathf.RoundToInt(c.x * 1000f), Mathf.RoundToInt(c.y * 1000f)));
            }

            var alive = 0;
            foreach (var cr in eco.Creatures)
            {
                if (cr.Gone) { continue; }
                alive++;
                var cell = Map.IndexOf(cr.Position);
                var at = cr.Animal == Animal.Herbivore ? YuragiStage.HerbivoreAt(Map, cell) : YuragiStage.CarnivoreAt(Map, cell);
                Assert.That(centers.Contains(new Vector2Int(Mathf.RoundToInt(at.x * 1000f), Mathf.RoundToInt(at.y * 1000f))), Is.True, $"{cr.Animal} #{cr.Id}");
            }

            Assert.That(alive, Is.EqualTo(eco.HerbivoreCount + eco.CarnivoreCount));
            Assert.That(View.Animals.Count, Is.EqualTo(alive), "動物");
            Assert.That(centers.Count, Is.EqualTo(alive), "同じ位置に 2 頭を描かない（同じ種は 1 マス 1 頭、種でずらす）");
            Assert.That(config.Herbivore.MatureTicks, Is.GreaterThan(0));
        }

        /// <summary>HUD の 3 種の数・日・グラフの最後の点が Core の統計の最後の点と一致する。</summary>
        private void AssertHudMatches()
        {
            var eco = Eco;
            var last = eco.Log.Last;
            Assert.That(last.Tick, Is.EqualTo(eco.Tick));
            Assert.That(Hud.CountText(Species.Herbivore), Is.EqualTo($"■ 草食　{YuragiHud.Count(eco.HerbivoreCount)} 頭"));
            Assert.That(Hud.CountText(Species.Carnivore), Is.EqualTo($"■ 肉食　{YuragiHud.Count(eco.CarnivoreCount)} 頭"));
            Assert.That(Hud.CountText(Species.Grass), Does.Contain($"草のあるマス {YuragiHud.Count(eco.GrassCells)}"));
            Assert.That(Hud.DayText, Is.EqualTo($"{eco.Day} / {eco.Config.Days} 日目"));
            Assert.That(Hud.GraphPoints, Is.EqualTo(eco.Log.Samples.Count));
            var g = Hud.GraphLast!.Value;
            Assert.That((g.Tick, g.Herbivores, g.Carnivores, g.GrassTotal), Is.EqualTo((last.Tick, last.Herbivores, last.Carnivores, last.GrassTotal)));
        }

        private int FindCell(System.Func<int, bool> ok)
        {
            for (var cell = 0; cell < Map.CellCount; cell++)
            {
                var p = Map.PointOf(cell);
                if (p.X <= Map.Width - 4 && ok(cell)) { return cell; }
            }

            Assert.Fail("条件に合うマスがない");
            return -1;
        }

        /// <summary>左上が <paramref name="from"/> の <paramref name="side"/> × <paramref name="side"/> の中の草食の数で、一番多い範囲。</summary>
        private (Vec2i From, Vec2i To, int Count) DensestHerbivores(int side)
        {
            var best = (From: new Vec2i(0, 0), To: new Vec2i(side - 1, side - 1), Count: -1);
            for (var y = 0; y + side <= Map.Height; y++)
            {
                for (var x = 0; x + side <= Map.Width - 3; x++)
                {
                    var n = 0;
                    for (var dy = 0; dy < side; dy++)
                    {
                        for (var dx = 0; dx < side; dx++)
                        {
                            if (Eco.HerbivoreAt(new Vec2i(x + dx, y + dy)) != null) { n++; }
                        }
                    }

                    if (n > best.Count) { best = (new Vec2i(x, y), new Vec2i(x + side - 1, y + side - 1), n); }
                }
            }

            return best;
        }

        private int CountMarks(Color32 color)
        {
            var n = 0;
            for (var q = 0; q < View.Marks.Count; q++)
            {
                if (View.Marks.ColorOf(q).Equals(color)) { n++; }
            }

            return n;
        }

        // ---- 画面の流れ ----

        [UnityTest]
        public IEnumerator TitleHowToSetupAndStart()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(View.Animals.Count, Is.Zero, "タイトルでは地図に何も置かない");
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, EcoFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));

            // 開始前の設定：左にこの設定で始まる配置を描き、＋で草食を増やすと 5 頭増える
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, EcoFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Setup));
            Assert.That(Visible("setup"), Is.True);
            var s = Flow.SetupValue;
            Assert.That(View.Animals.Count, Is.EqualTo(s.Herbivores + s.Carnivores));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Adjust, (EcoFlow.SetupHerbivores * 2) + 1));
            Assert.That(Flow.SetupValue.Herbivores, Is.EqualTo(s.Herbivores + 5));
            Assert.That(View.Animals.Count, Is.EqualTo(s.Herbivores + s.Carnivores + 5));
            Assert.That(Hud.SetupValueText(EcoFlow.SetupHerbivores), Does.Contain((s.Herbivores + 5).ToString(System.Globalization.CultureInfo.InvariantCulture)));

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Setup, EcoFlow.SetupBegin));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Eco.HerbivoreCount, Is.EqualTo(s.Herbivores + 5), "設定した数で始まる");
            Assert.That(Eco.Setup.Seed, Is.EqualTo(s.Seed), "設定の画面に出したシードで始まる");
            Assert.That(Hud.SpeedText, Does.StartWith("‖"));
            AssertStageMatches();
            AssertHudMatches();
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, EcoFlow.TitleQuit));
            Assert.That(_quits, Is.EqualTo(1));
        }

        // ---- 介入 ----

        [UnityTest]
        public IEnumerator ReleaseByClickAndRefusalLeavesStateAlone()
        {
            yield return Start();
            var cell = FindCell(c => Map.GroundAt(c) == Ground.Meadow && Eco.HerbivoreAt(Map.PointOf(c)) == null);
            var p = Map.PointOf(cell);
            var released = Eco.Tally.Released(Animal.Herbivore);
            var uses = Eco.UsesAvailable(InterventionKind.ReleaseHerbivore);
            yield return _mouse.Click(_game.ScreenOfCell(cell));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Executed, Is.EqualTo(1));
            Assert.That(LastRecord.Intervention, Is.EqualTo(new Intervention(InterventionKind.ReleaseHerbivore, Area.Cell(p))));
            Assert.That(LastRecord.Accepted, Is.True, LastRecord.ToString());
            Assert.That(Eco.Pending.Count, Is.EqualTo(1), "止まっている間は予定に積むだけ");
            Assert.That(Eco.HerbivoreAt(p), Is.Null);
            Assert.That(Hud.NoticeText, Does.Contain("予定しました"));
            Assert.That(CountMarks(YuragiStage.PendingFrame), Is.EqualTo(1), "予定の点");
            Assert.That(Hud.ToolText(ToolKind.ReleaseHerbivore), Is.EqualTo(YuragiHud.ToolLabel(ToolKind.ReleaseHerbivore, uses - 1)), "予定の分も残りから引く");

            // 水の上は拒否：理由が出て、状態・ハッシュ・予定・回数は変わらない
            var water = FindCell(c => Map.GroundAt(c) == Ground.Water);
            var hash = Eco.StateHash();
            yield return _mouse.Move(_game.ScreenOfCell(water));
            yield return Frames(1);
            Assert.That(Hud.HintText, Does.Contain(Texts.RefusalText(Refusal.Blocked)));
            Assert.That(CountMarks(YuragiStage.PreviewNg), Is.EqualTo(2), "赤いマスと×");
            yield return _mouse.Click(_game.ScreenOfCell(water));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Executed, Is.EqualTo(2));
            Assert.That(LastRecord.Refusal, Is.EqualTo(Refusal.Blocked));
            Assert.That(Hud.NoticeText, Does.Contain(Texts.RefusalText(Refusal.Blocked)));
            Assert.That(Eco.StateHash(), Is.EqualTo(hash));
            Assert.That(Eco.Pending.Count, Is.EqualTo(1));

            // 時間を進めると次の Tick の始めに当たる
            Flow.StepTicks(1);
            yield return Frames(2);
            Assert.That(Eco.Tally.Released(Animal.Herbivore), Is.EqualTo(released + 1));
            Assert.That(Eco.Pending.Count, Is.Zero);
            AssertStageMatches();
            AssertHudMatches();
        }

        [UnityTest]
        public IEnumerator CullDragShowsPreviewAndRightClickOrEscCancels()
        {
            yield return Start();
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Tool, (int)ToolKind.CullHerbivore));
            Assert.That(Flow.Tool, Is.EqualTo(ToolKind.CullHerbivore));
            var side = Eco.MaxAreaSide;
            var (from, to, count) = DensestHerbivores(side);
            Assert.That(count, Is.GreaterThan(0));

            // 押したまま動かすと緑の範囲と案内。離すまで何も予定しない
            yield return Drag(C(from.X, from.Y), C(to.X, to.Y), release: false);
            Assert.That(_game.Dragging, Is.True);
            Assert.That(CountMarks(YuragiStage.PreviewOk), Is.EqualTo(side * side));
            Assert.That(Hud.HintText, Is.EqualTo($"{Texts.ToolName(ToolKind.CullHerbivore)}（{side} × {side}）：離すと予定します"));
            Assert.That(Flow.Executed, Is.Zero);

            // 左を押したまま右を押すと取り消し。左を離しても何も起きない
            yield return _mouse.Down(_game.ScreenOfCell(C(to.X, to.Y)), MouseButton.Right);
            Flow.FlushIntents();
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
            Assert.That(_game.Dragging, Is.False);
            yield return _mouse.Up(_game.ScreenOfCell(C(to.X, to.Y)), MouseButton.Left);
            yield return _mouse.Up(_game.ScreenOfCell(C(to.X, to.Y)), MouseButton.Right);
            Flow.FlushIntents();
            Assert.That(Flow.Executed, Is.Zero);

            // ドラッグ中の Esc も取り消しで、一時停止にしない
            yield return Drag(C(from.X, from.Y), C(to.X, to.Y), release: false);
            yield return Press(Key.Escape);
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return _mouse.Up(_game.ScreenOfCell(C(to.X, to.Y)), MouseButton.Left);
            Flow.FlushIntents();
            Assert.That(Flow.Executed, Is.Zero);

            // 離すと 1 つの介入。次の Tick の始めに範囲の草食を全て除く
            yield return Drag(C(from.X, from.Y), C(to.X, to.Y));
            Assert.That(Flow.Executed, Is.EqualTo(1));
            Assert.That(LastRecord.Intervention, Is.EqualTo(new Intervention(InterventionKind.Cull, Area.FromCorners(from, to), Animal.Herbivore)));
            Assert.That(LastRecord.Accepted, Is.True, LastRecord.ToString());
            Assert.That(CountMarks(YuragiStage.PendingFrame), Is.EqualTo(1), "予定の枠");
            var culled = Eco.Tally.Culled(Animal.Herbivore);
            Flow.StepTicks(1);
            yield return Frames(2);
            Assert.That(Eco.Tally.Culled(Animal.Herbivore), Is.EqualTo(culled + count));
            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator InterventionsPlannedWhileStoppedApplyAfterResume()
        {
            yield return Start();

            // 焼く：3 × 3 の草地。止めたまま予定し、一時停止メニューの間は進まない
            var corner = FindCell(c =>
            {
                var p = Map.PointOf(c);
                for (var dy = 0; dy < 3; dy++)
                {
                    for (var dx = 0; dx < 3; dx++)
                    {
                        if (!Map.IsMeadow(new Vec2i(p.X + dx, p.Y + dy))) { return false; }
                    }
                }

                return true;
            });
            var a = Map.PointOf(corner);
            var b = new Vec2i(a.X + 2, a.Y + 2);
            yield return Tool(ToolKind.Burn);
            yield return Drag(corner, C(b.X, b.Y));
            Assert.That(LastRecord.Accepted, Is.True, LastRecord.ToString());
            var tick = Eco.Tick;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            Flow.Step(30);
            Assert.That(Eco.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            Assert.That(Eco.Pending.Count, Is.EqualTo(1));
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, EcoFlow.PauseResume));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));

            // Space で 1 倍。3 刻みで 1 Tick 進み、予定が当たる
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal));
            Assert.That(Hud.SpeedText, Is.EqualTo($"▶ {Texts.SpeedName(GameSpeed.Normal)}"));
            Flow.Step(FlowSettings.StepsPerTick);
            yield return Frames(2);
            Assert.That(Eco.Tick, Is.EqualTo(tick + 1));
            Assert.That(Eco.Tally.Burned, Is.EqualTo(1));
            for (var y = a.Y; y <= b.Y; y++)
            {
                for (var x = a.X; x <= b.X; x++)
                {
                    Assert.That(Eco.GrassAt(new Vec2i(x, y)), Is.Zero);
                    Assert.That(Eco.BurnLeft(C(x, y)), Is.GreaterThan(0));
                }
            }

            AssertStageMatches();
            Assert.That(Hud.ToolText(ToolKind.Burn), Is.EqualTo(YuragiHud.ToolLabel(ToolKind.Burn, Eco.UsesAvailable(InterventionKind.Burn))));

            // 速さは F キーと右下の札
            yield return Press(Key.F2);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Fast));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Fastest));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Fastest));
            Assert.That(Hud.SpeedText, Is.EqualTo($"▶ {Texts.SpeedName(GameSpeed.Fastest)}"));
            Flow.Step(FlowSettings.StepsPerTick);
            Assert.That(Eco.Tick, Is.EqualTo(tick + 1 + 16), "16 倍は 1 刻みで 16/3 Tick");
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Stopped));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
        }

        // ---- 描画・HUD と通し ----

        [UnityTest]
        public IEnumerator HudAndStageFollowCoreWhileRunning()
        {
            yield return Start();
            yield return Press(Key.Space);
            for (var step = 0; step < 4; step++)
            {
                Flow.StepTicks(60);
                yield return Frames(2);
                AssertStageMatches();
                AssertHudMatches();
            }

            // マウスの下のマスの説明は Core から
            var cell = FindCell(c => Map.GroundAt(c) == Ground.Meadow);
            yield return _mouse.Move(_game.ScreenOfCell(cell));
            yield return Frames(1);
            Assert.That(_game.Pointer, Is.EqualTo(cell));
            Assert.That(Hud.DetailText, Is.EqualTo(YuragiHud.DetailOf(Eco, cell)));
        }

        [UnityTest]
        public IEnumerator RangerWinsKnownSeedAndAgainStartsFresh()
        {
            const int seed = 1;
            yield return Start(seed);
            var ranger = new Ranger();
            var limit = Eco.EndTick + 10;
            for (var i = 0; i < limit && Flow.Screen == FlowScreen.Playing; i++)
            {
                ranger.Act(Flow);
                Flow.StepTicks(1);
            }

            ranger.Finish(Flow);
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Eco.Outcome, Is.EqualTo(Outcome.Won));
            Assert.That(ranger.Clean, Is.True, string.Join(" / ", ranger.Failures));
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain("共存"));
            Assert.That(Hud.ResultGraphPoints, Is.EqualTo(Eco.Log.Samples.Count));
            Assert.That(Hud.ResultGraphDrawn, Is.EqualTo(3 * Eco.Log.Samples.Count), "既定の長さでは間引かずに全点を描く");

            // 同じ設定・シード・操縦役なら、Core と App だけで回した試合と同じ統計の系列（.NET のテストと同じ経路）
            var config = _settings.ToConfig();
            Assert.That(Eco.Setup.Herbivores, Is.EqualTo(EcoSetup.Default(config, seed).Herbivores));
            var direct = new EcoFlow(config, 0);
            direct.StartNew(EcoSetup.Default(config, seed));
            Playability.RunToEnd(direct, new Ranger());
            Assert.That(Eco.SeriesHash(), Is.EqualTo(direct.Eco!.SeriesHash()));
            Assert.That(Eco.StateHash(), Is.EqualTo(direct.Eco.StateHash()));

            var serial = Flow.Serial;
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, EcoFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Serial, Is.EqualTo(serial + 1));
            Assert.That(Eco.Tick, Is.Zero);
            Assert.That(Eco.Setup.Seed, Is.Not.EqualTo(seed), "再戦は新しいシード");
            Assert.That(Flow.Executed, Is.Zero);
            AssertStageMatches();
            AssertHudMatches();
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.Grass.Count, View.Animals.Count, View.Marks.Count);
            yield return Start();
            yield return Press(Key.Space);
            Flow.StepTicks(100);
            yield return Frames(2);
            Assert.That(View.Animals.Count, Is.GreaterThan(0));
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, EcoFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.Grass.Count, View.Animals.Count, View.Marks.Count), Is.EqualTo(startup));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            Assert.That(Visible("bottom"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossPausesAndResumesByHand()
        {
            yield return Start();
            yield return Drag(C(5, 5), C(6, 6), release: false);
            _game.SendMessage("OnApplicationFocus", false);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Flow.DragCell, Is.EqualTo(-1), "ドラッグも捨てる");
            _game.SendMessage("OnApplicationFocus", true);
            Assert.That(Flow.AcceptsPointerAt(YuragiGame.Now), Is.False, "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            yield return _mouse.Up(_game.ScreenOfCell(C(6, 6)), MouseButton.Left);
            Flow.FlushIntents();
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "戻ったら Esc で再開");
            Assert.That(Flow.Executed, Is.Zero);
        }

        /// <summary>草食の山（数百頭）で、1 Tick と 1 フレームの描画（Stage・HUD）を計る。性能の記録用（README）。</summary>
        [UnityTest]
        public IEnumerator CostAtThePeakOfHerbivores()
        {
            yield return Start(1);
            yield return Press(Key.Space);
            var peak = 0;
            for (var i = 0; i < 300 && peak < 600; i++)
            {
                Flow.StepTicks(1);
                peak = Eco.HerbivoreCount;
            }

            var ticks = new List<double>();
            var frames = new List<double>();
            var sw = new Stopwatch();
            var most = 0;
            for (var i = 0; i < 240 && Flow.Screen == FlowScreen.Playing; i++)
            {
                sw.Restart();
                Flow.StepTicks(1);
                ticks.Add(sw.Elapsed.TotalMilliseconds);
                most = Mathf.Max(most, View.Animals.Count);
                sw.Restart();
                _game.Render();
                frames.Add(sw.Elapsed.TotalMilliseconds);
                yield return null;
            }

            Assert.That(most, Is.GreaterThan(600), $"草食の山を計る（Tick {Eco.Tick}）");
            ticks.Sort();
            frames.Sort();
            var tick95 = ticks[(int)(ticks.Count * 0.95)];
            var frame95 = frames[(int)(frames.Count * 0.95)];
            Debug.Log($"[YuragiPerf] 動物 最大 {most}・草 {View.Grass.Count}：Tick p95 {tick95:0.000} ms（最大 {ticks[ticks.Count - 1]:0.000}）、描画（Stage・HUD）p95 {frame95:0.000} ms（{frames.Count} フレーム）");
            Assert.That(frame95, Is.LessThan(8.0), "1 フレームの描画");

            // 16 倍・1 フレーム 6 刻みの最悪は 32 Tick。描画と合わせて 1 フレームに収まるかの目安
            Assert.That(tick95 * 32, Is.LessThan(33.0), "16 倍で 1 フレームに進める Tick");
        }

        /// <summary>
        /// 16 倍で実時間を動かし、草食の山の間に実際に進んだ Tick と理論値（128 Tick/秒）、フレーム時間、捨てた刻みを計る（レビュー P2-2）。
        /// 処理が重ければ上限を超えた時間は捨てるので、表示が 16 倍でも進みが遅くなる。その割合を記録する（README）。
        /// </summary>
        [UnityTest]
        public IEnumerator FastestSpeedKeepsUpInRealTime()
        {
            yield return Start(1);
            yield return Press(Key.Space);
            var ranger = new Ranger();
            while (Eco.Tick < 150 && Flow.Screen == FlowScreen.Playing)
            {
                ranger.Act(Flow);
                Flow.StepTicks(1);
            }

            yield return Press(Key.F3);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Fastest));
            var frames = new List<double>();
            Time.timeScale = 1f;

            // 止めていた間に溜まった時計の差は、ここで 1 フレームの上限として捨てる（計測に含めない）
            Flow.Advance(YuragiGame.Now);
            var tick = Eco.Tick;
            var dropped = Flow.DroppedSteps;
            var started = YuragiGame.Now;
            var last = started;
            const double Seconds = 5.0;
            while (YuragiGame.Now - started < Seconds && Flow.Screen == FlowScreen.Playing)
            {
                ranger.Act(Flow, YuragiGame.Now);
                yield return null;
                var now = YuragiGame.Now;
                frames.Add((now - last) * 1000.0);
                last = now;
            }

            Time.timeScale = 0f;
            var elapsed = last - started;
            var ticks = Eco.Tick - tick;
            var expected = elapsed * FlowSettings.StepRate * (int)GameSpeed.Fastest / FlowSettings.StepsPerTick;
            frames.Sort();
            double At(double q) => frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * q))];
            Debug.Log($"[YuragiSpeed] 16 倍で {elapsed:0.00} 秒：{ticks} Tick（理論 {expected:0}、{ticks / expected:P0}）、捨てた刻み {Flow.DroppedSteps - dropped}、フレーム p50 {At(0.5):0.00} ms・p95 {At(0.95):0.00} ms・p99 {At(0.99):0.00} ms・最大 {frames[frames.Count - 1]:0.00} ms（{frames.Count} フレーム、動物 {Eco.HerbivoreCount + Eco.CarnivoreCount}）");
            Assert.That(ticks, Is.GreaterThan(expected * 0.8), "16 倍の進みが大きく遅れない");
        }
    }
}
